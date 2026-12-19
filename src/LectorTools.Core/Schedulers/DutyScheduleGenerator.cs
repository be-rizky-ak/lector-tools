using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Automated duty scheduler with controlled, seed-reproducible randomization enforcing:
/// 1. Monthly meeting eligibility, quotas, General Availability, and hard Specific 'exclude' requests.
/// 2. Weekly Mass max 1 assignment per lector per scheduling week (liturgical weekend: Saturday Vigil + Sunday combined)
///    with 2 distinct lectors per Weekly Mass slot (hard gender pairing: Laki-laki + Perempuan or Perempuan + Perempuan;
///    Laki-laki + Laki-laki is strictly disallowed), solved globally via Min-Cost Max-Flow with convex fairness costs.
/// 3. Daily Mass non-consecutive-day spacing (no same-day and no consecutive-day Daily Mass duties, i.e., |d1 - d2| &lt;= 1 blocked)
///    with Phase 1 Min-Cost Max-Flow for min_harian = 1, Phase 2 constrained-slot-first assignment with 1-step augmenting
///    reassignment, and integrated convex workload balancing.
/// 4. Separate Daily and Weekly workload balance metrics and explicit warnings for any unavoidable imbalance or infeasibility.
/// 5. Controlled randomization (Fisher-Yates shuffled traversal and bounded tie-break weights strictly below all hard/soft priorities)
///    so equivalent candidates and Weekly Mass pairs vary across runs while remaining 100% reproducible for any given seed.
/// </summary>
public sealed class DutyScheduleGenerator : IScheduleGenerator
{
    // Optimization cost hierarchy (strictly ordered to prevent priority inversions and long overflow):
    // Priority 4 (Minimum Quotas) > Priority 5 (Include Preferences) > Priority 6 (Convex Fairness)
    // > Cross-type same-day (50,000) > Cross-type consecutive-day (20,000 per adjacent day)
    // > Priority 7 (Controlled randomized tie-break strictly in [0, MaxTieBreakWeight - 1])
    private const long QuotaBonus = 1_000_000_000_000L;
    private const long IncludeScoreWeight = 100_000_000L;
    private const long FairnessStepWeight = 1_000_000L;
    private const long SameDayCrossTypePenalty = 50_000L;
    private const long ConsecutiveDayCrossTypePenalty = 20_000L;
    private const long Phase1DailyDaySpreadPenalty = 2_000L;
    private const int MaxTieBreakWeight = 500;

    private readonly ISchedulerInputValidator _validator;
    private readonly ILiturgicalReadingService? _liturgicalReadingService;
    private readonly MassTimePeriodMapping _periodMapping;

    public DutyScheduleGenerator(
        ISchedulerInputValidator? validator = null,
        ILiturgicalReadingService? liturgicalReadingService = null,
        MassTimePeriodMapping? periodMapping = null)
    {
        _periodMapping = periodMapping ?? MassTimePeriodMapping.Default;
        _validator = validator ?? new ScheduleInputValidator(_periodMapping);
        _liturgicalReadingService = liturgicalReadingService;
    }

    /// <summary>
    /// Maps a Weekly Mass slot to its liturgical weekend Sunday date so Saturday Vigil (d)
    /// and Sunday (d + 1) always belong to the same Weekly Mass scheduling week regardless
    /// of which day of the week the cycle starts on.
    /// </summary>
    internal static DateOnly GetWeeklyMassWeekendKey(MassSlot slot) =>
        slot.DayOfWeek == DayOfWeek.Saturday ? slot.Date.AddDays(1) : slot.Date;

    /// <summary>
    /// Returns true if assigning a Daily Mass on <paramref name="candidateDate"/> would violate
    /// the hard Daily Mass spacing rule (same calendar day or consecutive calendar days, |d1 - d2| &lt;= 1).
    /// </summary>
    internal static bool HasDailySpacingConflict(IReadOnlyCollection<DateOnly> assignedDailyDates, DateOnly candidateDate)
    {
        foreach (DateOnly existing in assignedDailyDates)
        {
            if (Math.Abs(existing.DayNumber - candidateDate.DayNumber) <= 1)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Counts how many dates in <paramref name="assignedDates"/> are immediately adjacent
    /// (<paramref name="targetDate"/> - 1 day or <paramref name="targetDate"/> + 1 day).
    /// Same-day matches (<paramref name="targetDate"/>) are intentionally excluded.
    /// </summary>
    internal static int CountAdjacentDates(IReadOnlySet<DateOnly> assignedDates, DateOnly targetDate)
    {
        int count = 0;
        if (assignedDates.Contains(targetDate.AddDays(-1)))
        {
            count++;
        }

        if (assignedDates.Contains(targetDate.AddDays(1)))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// Computes the combined soft cross-type penalty for assigning a lector on <paramref name="targetDate"/>
    /// given their existing assignments of the other Mass type: same-day penalty (50,000) plus
    /// consecutive-day penalty (20,000 per adjacent calendar day d-1 / d+1).
    /// </summary>
    internal static long ComputeCrossTypeDatePenalty(IReadOnlySet<DateOnly> otherTypeDates, DateOnly targetDate)
    {
        long penalty = otherTypeDates.Contains(targetDate) ? SameDayCrossTypePenalty : 0L;
        int adjacentCount = CountAdjacentDates(otherTypeDates, targetDate);
        return penalty + (adjacentCount * ConsecutiveDayCrossTypePenalty);
    }

    /// <summary>
    /// Detects all distinct unordered consecutive-day duty pairs (|dateB.DayNumber - dateA.DayNumber| == 1)
    /// for each lector across both Daily ('Harian') and Weekly ('Mingguan') assignments.
    /// Same-day assignments (dateA == dateB) are intentionally excluded, and each pair is reported once
    /// in chronological order (FirstDate &lt; SecondDate).
    /// </summary>
    public static IReadOnlyList<ConsecutiveDayAssignmentNotice> DetectConsecutiveDayAssignments(
        IReadOnlyList<DailyScheduleAssignment> dailyAssignments,
        IReadOnlyList<WeeklyScheduleAssignment> weeklyAssignments,
        Func<int, MassSlot, MassSlot, string>? reasonResolver = null)
    {
        ArgumentNullException.ThrowIfNull(dailyAssignments);
        ArgumentNullException.ThrowIfNull(weeklyAssignments);

        var slotsByLector = new Dictionary<int, (string LectorName, List<MassSlot> Slots)>();

        void AddAssignment(int? lectorId, string? lectorName, MassSlot slot)
        {
            if (!lectorId.HasValue || string.IsNullOrWhiteSpace(lectorName))
            {
                return;
            }

            if (!slotsByLector.TryGetValue(lectorId.Value, out (string LectorName, List<MassSlot> Slots) entry))
            {
                entry = (lectorName, []);
                slotsByLector[lectorId.Value] = entry;
            }

            entry.Slots.Add(slot);
        }

        foreach (DailyScheduleAssignment daily in dailyAssignments)
        {
            AddAssignment(daily.LectorId, daily.LectorName, daily.Slot);
        }

        foreach (WeeklyScheduleAssignment weekly in weeklyAssignments)
        {
            AddAssignment(weekly.Lector1Id, weekly.Lector1Name, weekly.Slot);
            AddAssignment(weekly.Lector2Id, weekly.Lector2Name, weekly.Slot);
        }

        var notices = new List<ConsecutiveDayAssignmentNotice>();

        foreach (KeyValuePair<int, (string LectorName, List<MassSlot> Slots)> kv in slotsByLector.OrderBy(k => k.Key))
        {
            int lectorId = kv.Key;
            string lectorName = kv.Value.LectorName;
            List<MassSlot> sortedSlots = kv.Value.Slots
                .GroupBy(s => s.SlotId)
                .Select(g => g.First())
                .OrderBy(s => s.Date)
                .ThenBy(s => s.MassType)
                .ThenBy(s => s.Time, StringComparer.Ordinal)
                .ThenBy(s => s.SlotId)
                .ToList();

            for (int i = 0; i < sortedSlots.Count; i++)
            {
                MassSlot first = sortedSlots[i];
                for (int j = i + 1; j < sortedSlots.Count; j++)
                {
                    MassSlot second = sortedSlots[j];
                    int dayDiff = second.Date.DayNumber - first.Date.DayNumber;
                    if (dayDiff == 0)
                    {
                        // Same-day duties are NOT consecutive-day assignments.
                        continue;
                    }

                    if (dayDiff > 1)
                    {
                        break;
                    }

                    string reason = reasonResolver?.Invoke(lectorId, first, second)
                        ?? "scheduling constraints or higher-priority scheduling objectives required this assignment";

                    notices.Add(new ConsecutiveDayAssignmentNotice
                    {
                        LectorId = lectorId,
                        LectorName = lectorName,
                        FirstSlot = first,
                        FirstDate = first.Date,
                        FirstMassType = first.MassType,
                        FirstDayNameIndonesian = first.DayNameIndonesian,
                        FirstTime = first.Time,
                        SecondSlot = second,
                        SecondDate = second.Date,
                        SecondMassType = second.MassType,
                        SecondDayNameIndonesian = second.DayNameIndonesian,
                        SecondTime = second.Time,
                        Reason = reason
                    });
                }
            }
        }

        return notices;
    }

    public ScheduleGenerationResult Generate(
        ScheduleInputBatch input,
        ScheduleCycleConfig cycleConfig)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(cycleConfig);

        int resolvedSeed = cycleConfig.RandomSeed ?? Random.Shared.Next();
        var rng = new Random(resolvedSeed);

        ScheduleValidationResult validation = _validator.Validate(input);
        if (!validation.IsValid)
        {
            return new ScheduleGenerationResult
            {
                SourceFilePath = input.SourceFilePath,
                CycleConfig = cycleConfig,
                RandomSeed = resolvedSeed,
                ValidationErrors = validation.Errors
            };
        }

        (DateOnly cycleStart, DateOnly cycleEnd) = MassSlotGenerator.ResolveCycleBounds(cycleConfig);
        IReadOnlyList<MassSlot> allSlots = MassSlotGenerator.GenerateSlots(cycleConfig);
        List<MassSlot> dailySlots = allSlots.Where(s => s.MassType == MassType.Harian).ToList();
        List<MassSlot> weeklySlots = allSlots.Where(s => s.MassType == MassType.Mingguan).ToList();

        List<LectorProfile> lectors = validation.Lectors
            .OrderBy(l => l.LectorId)
            .ToList();
        Dictionary<int, LectorProfile> lectorsById = lectors.ToDictionary(l => l.LectorId);

        // Apply hard leave (sedang_cuti) and TB attendance eligibility BEFORE assignment optimization:
        // OnLeave and Unexcused lectors are completely excluded from attendedLectors, excusedLectors,
        // dailyEligiblePool, minimum quota demands, workload balance pools, and all candidate assignments.
        List<LectorProfile> attendedLectors = lectors
            .Where(l => !l.SedangCuti && l.Eligibility == LectorAttendanceEligibility.Attended)
            .ToList();
        List<LectorProfile> excusedLectors = lectors
            .Where(l => !l.SedangCuti && l.Eligibility == LectorAttendanceEligibility.Excused)
            .ToList();
        int onLeaveCount = lectors.Count(l => l.SedangCuti || l.Eligibility == LectorAttendanceEligibility.OnLeave);
        int unexcusedCount = lectors.Count(l => !l.SedangCuti && l.Eligibility == LectorAttendanceEligibility.Unexcused);

        // Pre-compute hard exclusions (General Availability + Specific 'exclude' requests)
        // and summed include preference scores (only for eligible slots)
        var excludedPairs = new HashSet<(int LectorId, int SlotId)>();
        var specificExcludedPairs = new HashSet<(int LectorId, int SlotId)>();
        var includeScores = new Dictionary<(int LectorId, int SlotId), int>();
        var includeMatchCounts = new Dictionary<(int LectorId, int SlotId), int>();

        Dictionary<int, List<LectorRequest>> requestsByLector = validation.Requests
            .GroupBy(r => r.LectorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (LectorProfile lector in lectors)
        {
            // Hard eligibility barrier: ineligible lectors (sedang_cuti = Ya or unexcused TB absentees)
            // are excluded from all slots regardless of General Availability or Specific 'include' requests.
            if (lector.IsIneligibleForDuty)
            {
                foreach (MassSlot slot in allSlots)
                {
                    excludedPairs.Add((lector.LectorId, slot.SlotId));
                }

                continue;
            }

            requestsByLector.TryGetValue(lector.LectorId, out List<LectorRequest>? lectorRequests);

            foreach (MassSlot slot in allSlots)
            {
                // General Availability acts as a hard availability boundary:
                // periods not selected on the Lectors sheet are unavailable regardless of specific include requests.
                if (!lector.GeneralAvailability.IsAvailableForSlot(slot, _periodMapping))
                {
                    excludedPairs.Add((lector.LectorId, slot.SlotId));
                    continue;
                }

                if (lectorRequests is null)
                {
                    continue;
                }

                bool isExcluded = false;
                int scoreSum = 0;
                int matchedIncludes = 0;

                foreach (LectorRequest req in lectorRequests)
                {
                    if (!req.MatchesSlot(slot, _periodMapping))
                    {
                        continue;
                    }

                    if (req.Mode == RequestMode.Exclude)
                    {
                        isExcluded = true;
                        break;
                    }

                    scoreSum += req.Priority;
                    matchedIncludes++;
                }

                if (isExcluded)
                {
                    excludedPairs.Add((lector.LectorId, slot.SlotId));
                    specificExcludedPairs.Add((lector.LectorId, slot.SlotId));
                }
                else if (matchedIncludes > 0)
                {
                    includeScores[(lector.LectorId, slot.SlotId)] = scoreSum;
                    includeMatchCounts[(lector.LectorId, slot.SlotId)] = matchedIncludes;
                }
            }
        }

        var warnings = new List<ScheduleWarning>(validation.Warnings);

        // Feasibility pre-checks
        if (attendedLectors.Count > dailySlots.Count)
        {
            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.InsufficientSlots,
                $"Minimum Daily Mass quota demand ({attendedLectors.Count} attended lectors) exceeds available Daily Mass slots ({dailySlots.Count})."));
        }

        int totalWeeklyPositions = weeklySlots.Count * 2;
        int maleAttendedCount = attendedLectors.Count(l => l.Gender == LectorGender.LakiLaki);
        int femaleAttendedCount = attendedLectors.Count(l => l.Gender == LectorGender.Perempuan);

        if (attendedLectors.Count > totalWeeklyPositions)
        {
            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.InsufficientSlots,
                $"Minimum Weekly Mass quota demand ({attendedLectors.Count} attended lectors) exceeds available Weekly Mass positions ({totalWeeklyPositions})."));
        }
        else if (weeklySlots.Count > 0 && maleAttendedCount > weeklySlots.Count)
        {
            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.InsufficientSlots,
                $"Weekly Mass allows at most 1 Laki-laki per slot ({weeklySlots.Count} Laki-laki positions across {weeklySlots.Count} slots; Laki-laki + Laki-laki is disallowed), which cannot satisfy min_mingguan = 1 for all {maleAttendedCount} Laki-laki attended lectors."));
        }

        // Per-weekend Weekly Mass capacity check under the hard max-1-per-lector-per-week and gender pairing rules
        // (each filled slot requires 2 distinct lectors with at least 1 Perempuan -> S slots need >= S Perempuan and >= 2*S total)
        foreach (IGrouping<DateOnly, MassSlot> weekendGroup in weeklySlots
            .GroupBy(GetWeeklyMassWeekendKey)
            .OrderBy(g => g.Key))
        {
            List<MassSlot> weekendSlots = weekendGroup.ToList();
            int requiredSlots = weekendSlots.Count;
            int requiredPositions = requiredSlots * 2;
            int eligibleMaleCount = attendedLectors.Count(l =>
                l.Gender == LectorGender.LakiLaki &&
                weekendSlots.Any(s => !excludedPairs.Contains((l.LectorId, s.SlotId))));
            int eligibleFemaleCount = attendedLectors.Count(l =>
                l.Gender == LectorGender.Perempuan &&
                weekendSlots.Any(s => !excludedPairs.Contains((l.LectorId, s.SlotId))));
            int eligibleTotalCount = eligibleMaleCount + eligibleFemaleCount;

            if (eligibleFemaleCount < requiredSlots || eligibleTotalCount < requiredPositions)
            {
                int displayWeek = weekendSlots.Min(s => s.Week);
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.InsufficientSlots,
                    $"Weekly Mass weekend ending {weekendGroup.Key:yyyy-MM-dd} (Week {displayWeek}) requires at least {requiredSlots} eligible Perempuan and {requiredPositions} total eligible attended lector(s) ({requiredSlots} slots x 2 lectors, allowing Laki-laki + Perempuan or Perempuan + Perempuan; Laki-laki + Laki-laki is disallowed), but only {eligibleFemaleCount} eligible Perempuan and {eligibleTotalCount} total eligible attended lector(s) ({eligibleMaleCount} Laki-laki, {eligibleFemaleCount} Perempuan) are available under the max-1 Weekly Mass per lector per week and gender pairing rules."));
            }
        }

        var blockedFromAllDaily = new HashSet<int>();
        var blockedFromAllWeekly = new HashSet<int>();

        foreach (LectorProfile lector in attendedLectors)
        {
            bool hasValidDaily = dailySlots.Any(s => !excludedPairs.Contains((lector.LectorId, s.SlotId)));
            if (!hasValidDaily)
            {
                blockedFromAllDaily.Add(lector.LectorId);
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.InfeasibleQuota,
                    $"Attended lector '{lector.Name}' has exclusions blocking all Daily Mass slots; min_harian = 1 cannot be satisfied."));
            }

            bool hasValidWeekly = weeklySlots.Any(s => !excludedPairs.Contains((lector.LectorId, s.SlotId)));
            if (!hasValidWeekly)
            {
                blockedFromAllWeekly.Add(lector.LectorId);
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.InfeasibleQuota,
                    $"Attended lector '{lector.Name}' has exclusions blocking all Weekly Mass slots; min_mingguan = 1 cannot be satisfied."));
            }
        }

        // Assignment tracking state
        var dailyAssignedLectorBySlot = new Dictionary<int, int>();
        var weeklyAssignedLectorsBySlot = weeklySlots.ToDictionary(s => s.SlotId, _ => new List<int>(2));
        var dailyCountByLector = lectors.ToDictionary(l => l.LectorId, _ => 0);
        var weeklyCountByLector = lectors.ToDictionary(l => l.LectorId, _ => 0);
        var dailyDatesByLector = lectors.ToDictionary(l => l.LectorId, _ => new HashSet<DateOnly>());
        Dictionary<int, MassSlot> dailySlotById = dailySlots.ToDictionary(s => s.SlotId);

        int GetIncludeScore(int lectorId, int slotId) =>
            includeScores.TryGetValue((lectorId, slotId), out int score) ? score : 0;

        bool CanAssignDailySlot(LectorProfile lector, MassSlot slot) =>
            !excludedPairs.Contains((lector.LectorId, slot.SlotId)) &&
            (!lector.MaxHarian.HasValue || dailyCountByLector[lector.LectorId] < lector.MaxHarian.Value) &&
            !HasDailySpacingConflict(dailyDatesByLector[lector.LectorId], slot.Date);

        // =========================================================================
        // PHASE 1A: Daily Mass Minimum Quota Fulfillment (min_harian = 1)
        // Each attended lector receives at most 1 Daily Mass here, so Daily spacing
        // (|d1 - d2| >= 2) is automatically satisfied while preventing starvation.
        // Shuffled lector/slot orderings and bounded random tie-break weights ensure
        // varied Daily sequences across seeds without affecting quota or include scores.
        // Also softly avoids stealing slots coveted by Excused lectors when other slots exist.
        // =========================================================================
        var maxExcusedIncludeScoreBySlot = new Dictionary<int, int>(dailySlots.Count);
        foreach (MassSlot slot in dailySlots)
        {
            int maxExcusedScore = 0;
            foreach (LectorProfile excusedLector in excusedLectors)
            {
                if (!excludedPairs.Contains((excusedLector.LectorId, slot.SlotId)))
                {
                    int score = GetIncludeScore(excusedLector.LectorId, slot.SlotId);
                    if (score > maxExcusedScore)
                    {
                        maxExcusedScore = score;
                    }
                }
            }

            if (maxExcusedScore > 0)
            {
                maxExcusedIncludeScoreBySlot[slot.SlotId] = maxExcusedScore;
            }
        }

        List<LectorProfile> shuffledAttendedForDaily = ShuffleCopy(attendedLectors, rng);
        List<MassSlot> shuffledDailySlots = ShuffleCopy(dailySlots, rng);

        List<(int LectorId, int SlotId)> phase1DailyMatches = SolveDailyPhase1Matching(
            shuffledAttendedForDaily,
            shuffledDailySlots,
            excludedPairs,
            includeScores,
            maxExcusedIncludeScoreBySlot,
            rng);

        foreach ((int lectorId, int slotId) in phase1DailyMatches)
        {
            dailyAssignedLectorBySlot[slotId] = lectorId;
            dailyCountByLector[lectorId]++;
            dailyDatesByLector[lectorId].Add(dailySlotById[slotId].Date);
        }

        // =========================================================================
        // PHASE 2A: Daily Mass Overflow Distribution (Hard Spacing + Preference-First + Convex Fairness)
        // =========================================================================
        List<LectorProfile> dailyEligiblePool = ShuffleCopy(
            attendedLectors
                .Concat(excusedLectors)
                .OrderBy(l => l.LectorId)
                .ToList(),
            rng);

        Dictionary<int, int> dailySlotTieBreak = dailySlots.ToDictionary(s => s.SlotId, _ => rng.Next());

        List<MassSlot> remainingDailySlots = dailySlots
            .Where(s => !dailyAssignedLectorBySlot.ContainsKey(s.SlotId))
            .ToList();

        var unfilledDailySlots = new List<MassSlot>();

        while (remainingDailySlots.Count > 0)
        {
            // Pick next Daily slot:
            // 1. Critically constrained slots (<= 1 spacing-valid candidate) first so coverage is never lost.
            // 2. Preference-bearing slots (highest available includeScore descending) before zero-preference slots,
            //    preventing self-inflicted adjacent-day spacing conflicts or premature max_harian exhaustion.
            // 3. Fewest spacing-valid candidates, then Date, then random tie-break.
            MassSlot? nextSlot = null;
            List<LectorProfile>? nextCandidates = null;
            bool nextIsCritical = false;
            int nextBestIncludeScore = -1;

            foreach (MassSlot slot in remainingDailySlots)
            {
                List<LectorProfile> candidates = dailyEligiblePool
                    .Where(l => CanAssignDailySlot(l, slot))
                    .ToList();

                bool isCritical = candidates.Count <= 1;
                int bestIncludeScore = 0;
                foreach (LectorProfile candidate in candidates)
                {
                    int score = GetIncludeScore(candidate.LectorId, slot.SlotId);
                    if (score > bestIncludeScore)
                    {
                        bestIncludeScore = score;
                    }
                }

                bool isBetter = nextSlot is null;
                if (!isBetter)
                {
                    if (isCritical != nextIsCritical)
                    {
                        isBetter = isCritical;
                    }
                    else if (isCritical)
                    {
                        isBetter = candidates.Count < nextCandidates!.Count ||
                            (candidates.Count == nextCandidates.Count &&
                             (bestIncludeScore > nextBestIncludeScore ||
                              (bestIncludeScore == nextBestIncludeScore &&
                               (slot.Date < nextSlot!.Date ||
                                (slot.Date == nextSlot.Date && dailySlotTieBreak[slot.SlotId] < dailySlotTieBreak[nextSlot.SlotId])))));
                    }
                    else if (bestIncludeScore != nextBestIncludeScore)
                    {
                        isBetter = bestIncludeScore > nextBestIncludeScore;
                    }
                    else
                    {
                        isBetter = candidates.Count < nextCandidates!.Count ||
                            (candidates.Count == nextCandidates.Count &&
                             (slot.Date < nextSlot!.Date ||
                              (slot.Date == nextSlot.Date && dailySlotTieBreak[slot.SlotId] < dailySlotTieBreak[nextSlot.SlotId])));
                    }
                }

                if (isBetter)
                {
                    nextSlot = slot;
                    nextCandidates = candidates;
                    nextIsCritical = isCritical;
                    nextBestIncludeScore = bestIncludeScore;
                }
            }

            remainingDailySlots.Remove(nextSlot!);

            if (nextCandidates!.Count == 0)
            {
                // Attempt a 1-step spacing-valid augmenting reassignment before deferring the slot
                bool augmented = TryAugmentDailySlot(
                    nextSlot!,
                    dailyEligiblePool,
                    lectorsById,
                    dailySlotById,
                    dailyAssignedLectorBySlot,
                    dailyCountByLector,
                    dailyDatesByLector,
                    excludedPairs,
                    GetIncludeScore,
                    CanAssignDailySlot,
                    rng);

                if (!augmented)
                {
                    unfilledDailySlots.Add(nextSlot!);
                }

                continue;
            }

            LectorProfile chosen = nextCandidates[0];
            long chosenCost = long.MaxValue;
            foreach (LectorProfile candidate in nextCandidates)
            {
                long candidateCost =
                    (-GetIncludeScore(candidate.LectorId, nextSlot!.SlotId) * IncludeScoreWeight) +
                    (FairnessStepWeight * dailyCountByLector[candidate.LectorId]) +
                    rng.Next(MaxTieBreakWeight);

                if (candidateCost < chosenCost)
                {
                    chosen = candidate;
                    chosenCost = candidateCost;
                }
            }

            dailyAssignedLectorBySlot[nextSlot!.SlotId] = chosen.LectorId;
            dailyCountByLector[chosen.LectorId]++;
            dailyDatesByLector[chosen.LectorId].Add(nextSlot.Date);
        }

        // Post-pass repair for any unfilled Daily slots: try 1-step augmentation or 1-lector spacing slide
        // (e.g., shifting a lector from {Tue, Fri} -> {Tue, Thu, Sat}) so randomization never causes unnecessary unfilled slots.
        if (unfilledDailySlots.Count > 0)
        {
            bool repairedAny;
            do
            {
                repairedAny = false;
                for (int i = 0; i < unfilledDailySlots.Count; i++)
                {
                    MassSlot targetSlot = unfilledDailySlots[i];
                    if (dailyAssignedLectorBySlot.ContainsKey(targetSlot.SlotId))
                    {
                        unfilledDailySlots.RemoveAt(i);
                        i--;
                        continue;
                    }

                    bool filled =
                        TryAugmentDailySlot(
                            targetSlot,
                            dailyEligiblePool,
                            lectorsById,
                            dailySlotById,
                            dailyAssignedLectorBySlot,
                            dailyCountByLector,
                            dailyDatesByLector,
                            excludedPairs,
                            GetIncludeScore,
                            CanAssignDailySlot,
                            rng) ||
                        TrySlideRepairDailySlot(
                            targetSlot,
                            unfilledDailySlots,
                            dailyEligiblePool,
                            dailySlotById,
                            dailyAssignedLectorBySlot,
                            dailyCountByLector,
                            dailyDatesByLector,
                            excludedPairs,
                            GetIncludeScore,
                            rng);

                    if (filled)
                    {
                        unfilledDailySlots.RemoveAll(s => dailyAssignedLectorBySlot.ContainsKey(s.SlotId));
                        repairedAny = true;
                        break;
                    }
                }
            }
            while (repairedAny && unfilledDailySlots.Count > 0);

            foreach (MassSlot unfilled in unfilledDailySlots.OrderBy(s => s.SlotId))
            {
                if (dailyAssignedLectorBySlot.ContainsKey(unfilled.SlotId))
                {
                    continue;
                }

                bool anyIgnoringSpacing = dailyEligiblePool.Any(l =>
                    !excludedPairs.Contains((l.LectorId, unfilled.SlotId)) &&
                    (!l.MaxHarian.HasValue || dailyCountByLector[l.LectorId] < l.MaxHarian.Value));

                string reason = anyIgnoringSpacing
                    ? "all otherwise-eligible lectors are already assigned on the same or an adjacent calendar day (Daily Mass consecutive-day spacing rule)"
                    : "no eligible lector is available within exclusions and attendance caps";

                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.UnfilledSlot,
                    $"Daily Mass slot {unfilled.DayNameIndonesian} {unfilled.Date:yyyy-MM-dd} {unfilled.Time} (Week {unfilled.Week}) could not be filled ({reason}) and was left blank."));
            }
        }

        // Post-pass Daily include preference optimization (strictly score-improving swaps & transfers
        // preserving all hard constraints: eligibility, availability, exclude, min/max quotas, Daily spacing)
        OptimizeDailyIncludePreferences(
            ShuffleCopy(dailySlots, rng),
            dailyEligiblePool,
            lectorsById,
            dailyAssignedLectorBySlot,
            dailyCountByLector,
            dailyDatesByLector,
            excludedPairs,
            GetIncludeScore,
            rng);

        // Integrated bounded convex fairness pass for Daily Mass (preserves all hard constraints & include scores)
        RebalanceDailyWorkload(
            ShuffleCopy(dailySlots, rng),
            dailyEligiblePool,
            lectorsById,
            dailyAssignedLectorBySlot,
            dailyCountByLector,
            dailyDatesByLector,
            excludedPairs,
            GetIncludeScore,
            rng);

        // =========================================================================
        // WEEKLY MASS SOLVER: Unified Global Gender-Paired Min-Cost Max-Flow
        // Enforces hard gender pairing (at least 1 Perempuan / at most 1 Laki-laki
        // per Weekly slot -> accepts Laki-laki + Perempuan and Perempuan + Perempuan;
        // strictly rejects Laki-laki + Laki-laki; leaves unfillable slots completely
        // blank with zero partial 1-lector assignments and zero stranding), hard
        // max-1 Weekly Mass per lector per liturgical weekend, min_mingguan = 1
        // priority, include priorities, convex escalating workload fairness, and
        // controlled seed-based tie-breaking for genuine Weekly Mass pair variety.
        // =========================================================================
        List<LectorProfile> shuffledAttendedForWeekly = ShuffleCopy(attendedLectors, rng);
        List<(int Lector1Id, int Lector2Id, int SlotId)> weeklyMatches = SolveWeeklyMinCostMaxFlow(
            shuffledAttendedForWeekly,
            weeklySlots,
            excludedPairs,
            includeScores,
            dailyDatesByLector,
            rng);

        var assignedWeeklyLectorsByWeekend = new Dictionary<DateOnly, HashSet<int>>();
        var weeklyDatesByLector = lectors.ToDictionary(l => l.LectorId, _ => new HashSet<DateOnly>());
        Dictionary<int, MassSlot> weeklySlotById = weeklySlots.ToDictionary(s => s.SlotId);

        foreach ((int lector1Id, int lector2Id, int slotId) in weeklyMatches)
        {
            weeklyAssignedLectorsBySlot[slotId].Add(lector1Id);
            weeklyAssignedLectorsBySlot[slotId].Add(lector2Id);
            weeklyCountByLector[lector1Id]++;
            weeklyCountByLector[lector2Id]++;

            DateOnly slotDate = weeklySlotById[slotId].Date;
            weeklyDatesByLector[lector1Id].Add(slotDate);
            weeklyDatesByLector[lector2Id].Add(slotDate);

            DateOnly weekendKey = GetWeeklyMassWeekendKey(weeklySlotById[slotId]);
            if (!assignedWeeklyLectorsByWeekend.TryGetValue(weekendKey, out HashSet<int>? weekendSet))
            {
                weekendSet = [];
                assignedWeeklyLectorsByWeekend[weekendKey] = weekendSet;
            }

            weekendSet.Add(lector1Id);
            weekendSet.Add(lector2Id);
        }

        // Cross-type soft consecutive-day (and same-day) conflict reduction pass on Daily assignments
        // once Weekly assignments are finalized. Strictly reduces cross-type penalties while preserving
        // all hard constraints, quotas, include preference scores, and Daily workload fairness.
        ReduceCrossTypeConsecutiveDayConflicts(
            ShuffleCopy(dailySlots, rng),
            dailyEligiblePool,
            lectorsById,
            dailyAssignedLectorBySlot,
            dailyCountByLector,
            dailyDatesByLector,
            weeklyDatesByLector,
            excludedPairs,
            GetIncludeScore,
            rng);

        var weeklyUnfilledReasonBySlot = new Dictionary<int, string>();
        foreach (MassSlot slot in weeklySlots)
        {
            int assignedCount = weeklyAssignedLectorsBySlot[slot.SlotId].Count;
            if (assignedCount < 2)
            {
                string reason = DiagnoseWeeklyGenderPairingConflict(
                    slot,
                    attendedLectors,
                    excludedPairs,
                    assignedWeeklyLectorsByWeekend);
                weeklyUnfilledReasonBySlot[slot.SlotId] = reason;

                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.UnfilledSlot,
                    $"Weekly Mass slot {slot.DayNameIndonesian} {slot.Date:yyyy-MM-dd} {slot.Time} (Week {slot.Week}) was left unfilled due to gender pairing conflict: {reason}."));
            }
        }

        // Report any attended lector whose minimum quota could not be met
        foreach (LectorProfile lector in attendedLectors)
        {
            if (dailyCountByLector[lector.LectorId] < lector.MinHarian && !blockedFromAllDaily.Contains(lector.LectorId))
            {
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.QuotaNotMet,
                    $"Could not satisfy min_harian = 1 for attended lector '{lector.Name}' due to competing exclusions, spacing constraints, or slot scarcity."));
            }

            if (weeklyCountByLector[lector.LectorId] < lector.MinMingguan && !blockedFromAllWeekly.Contains(lector.LectorId))
            {
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.QuotaNotMet,
                    $"Could not satisfy min_mingguan = 1 for attended lector '{lector.Name}' due to competing exclusions, max-1/week restrictions, gender pairing constraints, or slot scarcity."));
            }
        }

        // Compute per-Mass-type workload balance metrics and emit warnings when spread > 1
        WorkloadDistributionMetrics workloadMetrics = ComputeWorkloadMetricsAndWarnings(
            attendedLectors,
            excusedLectors,
            dailySlots,
            weeklySlots,
            dailyCountByLector,
            weeklyCountByLector,
            specificExcludedPairs,
            includeScores,
            warnings);

        // Build final deterministic assignment lists and per-lector audit summaries
        var includeHitsByLector = lectors.ToDictionary(l => l.LectorId, _ => 0);
        var prefScoreByLector = lectors.ToDictionary(l => l.LectorId, _ => 0);

        var readingCache = new Dictionary<(DateOnly Date, MassType Type), LiturgicalReadingResolution>();

        LiturgicalReadingResolution? ResolveSlotReading(MassSlot slot)
        {
            if (_liturgicalReadingService is null)
            {
                return null;
            }

            var key = (slot.Date, slot.MassType);
            if (!readingCache.TryGetValue(key, out LiturgicalReadingResolution? resolved))
            {
                resolved = _liturgicalReadingService.ResolveReading(slot.Date, slot.MassType);
                readingCache[key] = resolved;
            }

            return resolved;
        }

        var dailyAssignments = new List<DailyScheduleAssignment>(dailySlots.Count);
        foreach (MassSlot slot in dailySlots)
        {
            LiturgicalReadingResolution? reading = ResolveSlotReading(slot);
            string? readingTitle = reading is { IsAvailable: true } ? reading.ReadingTitle : null;
            ReadingTitleStatus readingStatus = reading is { IsAvailable: true }
                ? ReadingTitleStatus.Auto
                : ReadingTitleStatus.Unavailable;

            if (dailyAssignedLectorBySlot.TryGetValue(slot.SlotId, out int lectorId))
            {
                LectorProfile lector = lectorsById[lectorId];
                int score = GetIncludeScore(lectorId, slot.SlotId);
                if (includeMatchCounts.TryGetValue((lectorId, slot.SlotId), out int hits))
                {
                    includeHitsByLector[lectorId] += hits;
                }

                prefScoreByLector[lectorId] += score;
                dailyAssignments.Add(new DailyScheduleAssignment
                {
                    Slot = slot,
                    LectorId = lectorId,
                    LectorName = lector.Name,
                    PreferenceScore = score,
                    ReadingTitle = readingTitle,
                    ReadingStatus = readingStatus,
                    LiturgicalReading = reading
                });
            }
            else
            {
                dailyAssignments.Add(new DailyScheduleAssignment
                {
                    Slot = slot,
                    ReadingTitle = readingTitle,
                    ReadingStatus = readingStatus,
                    LiturgicalReading = reading
                });
            }
        }

        var weeklyAssignments = new List<WeeklyScheduleAssignment>(weeklySlots.Count);
        foreach (MassSlot slot in weeklySlots)
        {
            LiturgicalReadingResolution? reading = ResolveSlotReading(slot);
            string? readingTitle = reading is { IsAvailable: true } ? reading.ReadingTitle : null;
            ReadingTitleStatus readingStatus = reading is { IsAvailable: true } && !string.IsNullOrWhiteSpace(readingTitle)
                ? ReadingTitleStatus.Auto
                : ReadingTitleStatus.Unavailable;
            List<int> assignedIds = weeklyAssignedLectorsBySlot[slot.SlotId]
                .OrderBy(id => id)
                .ToList();

            int? l1Id = assignedIds.Count > 0 ? assignedIds[0] : null;
            int? l2Id = assignedIds.Count > 1 ? assignedIds[1] : null;

            string? l1Name = l1Id.HasValue ? lectorsById[l1Id.Value].Name : null;
            string? l2Name = l2Id.HasValue ? lectorsById[l2Id.Value].Name : null;
            LectorGender? l1Gender = l1Id.HasValue ? lectorsById[l1Id.Value].Gender : null;
            LectorGender? l2Gender = l2Id.HasValue ? lectorsById[l2Id.Value].Gender : null;
            weeklyUnfilledReasonBySlot.TryGetValue(slot.SlotId, out string? unfilledReason);

            int l1Score = l1Id.HasValue ? GetIncludeScore(l1Id.Value, slot.SlotId) : 0;
            int l2Score = l2Id.HasValue ? GetIncludeScore(l2Id.Value, slot.SlotId) : 0;

            if (l1Id.HasValue)
            {
                if (includeMatchCounts.TryGetValue((l1Id.Value, slot.SlotId), out int hits))
                {
                    includeHitsByLector[l1Id.Value] += hits;
                }

                prefScoreByLector[l1Id.Value] += l1Score;
            }

            if (l2Id.HasValue)
            {
                if (includeMatchCounts.TryGetValue((l2Id.Value, slot.SlotId), out int hits))
                {
                    includeHitsByLector[l2Id.Value] += hits;
                }

                prefScoreByLector[l2Id.Value] += l2Score;
            }

            weeklyAssignments.Add(new WeeklyScheduleAssignment
            {
                Slot = slot,
                Lector1Id = l1Id,
                Lector1Name = l1Name,
                Lector1Gender = l1Gender,
                Lector1PreferenceScore = l1Score,
                Lector2Id = l2Id,
                Lector2Name = l2Name,
                Lector2Gender = l2Gender,
                Lector2PreferenceScore = l2Score,
                UnfilledReason = unfilledReason,
                ReadingTitle = readingTitle,
                ReadingStatus = readingStatus,
                LiturgicalReading = reading
            });
        }

        var summaries = new List<LectorDutySummary>(lectors.Count);
        foreach (LectorProfile lector in lectors)
        {
            int dCount = dailyCountByLector[lector.LectorId];
            int wCount = weeklyCountByLector[lector.LectorId];
            bool meetsMin = dCount >= lector.MinHarian && wCount >= lector.MinMingguan;

            summaries.Add(new LectorDutySummary
            {
                LectorId = lector.LectorId,
                LectorName = lector.Name,
                Gender = lector.Gender,
                Eligibility = lector.Eligibility,
                SedangCuti = lector.SedangCuti,
                DailyDuties = dCount,
                WeeklyDuties = wCount,
                MinDailyQuota = lector.MinHarian,
                MaxDailyQuota = lector.MaxHarian,
                MinWeeklyQuota = lector.MinMingguan,
                MaxWeeklyQuota = lector.MaxMingguan,
                MeetsMinimumQuotas = meetsMin,
                MatchedIncludePreferences = includeHitsByLector[lector.LectorId],
                TotalPreferenceScore = prefScoreByLector[lector.LectorId]
            });
        }

        List<RequestFulfillmentReport> requestFulfillments = EvaluateRequestFulfillments(
            validation.Requests,
            lectorsById,
            allSlots,
            cycleStart,
            cycleEnd,
            dailyAssignedLectorBySlot,
            weeklyAssignedLectorsBySlot,
            dailyCountByLector,
            dailyDatesByLector,
            assignedWeeklyLectorsByWeekend,
            specificExcludedPairs,
            includeScores,
            weeklyUnfilledReasonBySlot,
            _periodMapping);

        IReadOnlyList<ConsecutiveDayAssignmentNotice> consecutiveDayAssignments = DetectConsecutiveDayAssignments(
            dailyAssignments,
            weeklyAssignments,
            (lectorId, firstSlot, secondSlot) => BuildConsecutiveDayRetentionReason(
                lectorsById[lectorId],
                firstSlot,
                secondSlot,
                dailyCountByLector,
                weeklyCountByLector,
                includeScores,
                specificExcludedPairs,
                attendedLectors,
                excludedPairs));

        return new ScheduleGenerationResult
        {
            SourceFilePath = input.SourceFilePath,
            CycleConfig = cycleConfig,
            RandomSeed = resolvedSeed,
            CycleStartDate = cycleStart,
            CycleEndDate = cycleEnd,
            ValidationErrors = [],
            Warnings = warnings,
            DailyAssignments = dailyAssignments,
            WeeklyAssignments = weeklyAssignments,
            LectorSummaries = summaries,
            WorkloadMetrics = workloadMetrics,
            ValidatedLectors = lectors,
            ValidatedRequests = validation.Requests,
            RequestFulfillments = requestFulfillments,
            ConsecutiveDayAssignments = consecutiveDayAssignments,
            HasSpecificRequestFlagColumn = input.HasSpecificRequestFlagColumn ||
                input.LectorRows.Any(r => !string.IsNullOrWhiteSpace(r.HasSpecificRequest)),
            TotalLectors = lectors.Count,
            AttendedLectorCount = attendedLectors.Count,
            ExcusedLectorCount = excusedLectors.Count,
            OnLeaveLectorCount = onLeaveCount,
            UnexcusedLectorCount = unexcusedCount,
            TotalRequestCount = validation.Requests.Count
        };
    }

    private static List<T> ShuffleCopy<T>(IReadOnlyList<T> source, Random rng)
    {
        var copy = new List<T>(source);
        for (int i = copy.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (copy[i], copy[j]) = (copy[j], copy[i]);
        }

        return copy;
    }

    private static bool TryAugmentDailySlot(
        MassSlot targetSlot,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, MassSlot> dailySlotById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore,
        Func<LectorProfile, MassSlot, bool> canAssignDailySlot,
        Random rng)
    {
        MassSlot? bestOtherSlot = null;
        LectorProfile? bestReplacement = null;
        long bestCost = long.MaxValue;

        List<KeyValuePair<int, int>> assignedEntries = ShuffleCopy(
            dailyAssignedLectorBySlot.OrderBy(kv => kv.Key).ToList(),
            rng);

        foreach (KeyValuePair<int, int> assigned in assignedEntries)
        {
            MassSlot otherSlot = dailySlotById[assigned.Key];
            int movedLectorId = assigned.Value;

            if (excludedPairs.Contains((movedLectorId, targetSlot.SlotId)))
            {
                continue;
            }

            // Check if movedLector can legally take targetSlot once otherSlot is vacated
            HashSet<DateOnly> movedDates = dailyDatesByLector[movedLectorId];
            bool spacingConflictAfterRemoval = false;
            foreach (DateOnly d in movedDates)
            {
                if (d == otherSlot.Date)
                {
                    continue;
                }

                if (Math.Abs(d.DayNumber - targetSlot.Date.DayNumber) <= 1)
                {
                    spacingConflictAfterRemoval = true;
                    break;
                }
            }

            if (spacingConflictAfterRemoval)
            {
                continue;
            }

            int movedScoreDelta = getIncludeScore(movedLectorId, targetSlot.SlotId) -
                                  getIncludeScore(movedLectorId, otherSlot.SlotId);

            foreach (LectorProfile replacement in dailyEligiblePool)
            {
                if (replacement.LectorId == movedLectorId || !canAssignDailySlot(replacement, otherSlot))
                {
                    continue;
                }

                int totalScoreDelta = movedScoreDelta + getIncludeScore(replacement.LectorId, otherSlot.SlotId);
                if (totalScoreDelta < 0)
                {
                    continue;
                }

                long candidateCost =
                    (-totalScoreDelta * IncludeScoreWeight) +
                    (FairnessStepWeight * dailyCountByLector[replacement.LectorId]) +
                    rng.Next(MaxTieBreakWeight);

                if (bestOtherSlot is null || candidateCost < bestCost)
                {
                    bestOtherSlot = otherSlot;
                    bestReplacement = replacement;
                    bestCost = candidateCost;
                }
            }
        }

        if (bestOtherSlot is null || bestReplacement is null)
        {
            return false;
        }

        int oldLectorId = dailyAssignedLectorBySlot[bestOtherSlot.SlotId];
        dailyDatesByLector[oldLectorId].Remove(bestOtherSlot.Date);
        dailyDatesByLector[oldLectorId].Add(targetSlot.Date);
        dailyAssignedLectorBySlot[targetSlot.SlotId] = oldLectorId;

        dailyAssignedLectorBySlot[bestOtherSlot.SlotId] = bestReplacement.LectorId;
        dailyCountByLector[bestReplacement.LectorId]++;
        dailyDatesByLector[bestReplacement.LectorId].Add(bestOtherSlot.Date);
        return true;
    }

    /// <summary>
    /// Attempts an exact per-week spacing-valid repack for a single lector: if a lector currently holds k Daily slots
    /// in <paramref name="targetSlot"/>'s week, checks whether replacing those k slots with k + 1 currently unfilled
    /// slots in that week (including <paramref name="targetSlot"/>) is spacing-valid, exclusion-valid, and does not
    /// reduce summed include preference scores (net +1 filled Daily slot). Only runs when unfilled Daily slots exist.
    /// </summary>
    private static bool TrySlideRepairDailySlot(
        MassSlot targetSlot,
        List<MassSlot> unfilledDailySlots,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, MassSlot> dailySlotById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore,
        Random rng)
    {
        LectorProfile? bestLector = null;
        List<MassSlot>? bestOldSlots = null;
        List<MassSlot>? bestNewSlots = null;
        long bestCost = long.MaxValue;

        foreach (LectorProfile lector in dailyEligiblePool)
        {
            if (excludedPairs.Contains((lector.LectorId, targetSlot.SlotId)) ||
                (lector.MaxHarian.HasValue && dailyCountByLector[lector.LectorId] >= lector.MaxHarian.Value))
            {
                continue;
            }

            List<MassSlot> oldWeekSlots = dailyAssignedLectorBySlot
                .Where(kv => kv.Value == lector.LectorId)
                .Select(kv => dailySlotById[kv.Key])
                .Where(s => s.Week == targetSlot.Week)
                .OrderBy(s => s.SlotId)
                .ToList();

            if (oldWeekSlots.Count == 0)
            {
                continue;
            }

            var oldWeekDates = new HashSet<DateOnly>(oldWeekSlots.Select(s => s.Date));
            var otherWeekDates = new List<DateOnly>();
            foreach (DateOnly d in dailyDatesByLector[lector.LectorId])
            {
                if (!oldWeekDates.Contains(d))
                {
                    otherWeekDates.Add(d);
                }
            }

            if (HasDailySpacingConflict(otherWeekDates, targetSlot.Date))
            {
                continue;
            }

            // Collect candidate slots in this week that are either currently unfilled or currently held by this lector
            var candidateByDate = new Dictionary<DateOnly, (MassSlot Slot, int Score, int Tie)>();
            candidateByDate[targetSlot.Date] = (targetSlot, getIncludeScore(lector.LectorId, targetSlot.SlotId), rng.Next(MaxTieBreakWeight));

            IEnumerable<MassSlot> weekPool = unfilledDailySlots
                .Where(s => s.Week == targetSlot.Week && s.SlotId != targetSlot.SlotId && !dailyAssignedLectorBySlot.ContainsKey(s.SlotId))
                .Concat(oldWeekSlots);

            foreach (MassSlot slot in weekPool)
            {
                if (slot.Date == targetSlot.Date ||
                    excludedPairs.Contains((lector.LectorId, slot.SlotId)) ||
                    Math.Abs(slot.Date.DayNumber - targetSlot.Date.DayNumber) <= 1 ||
                    HasDailySpacingConflict(otherWeekDates, slot.Date))
                {
                    continue;
                }

                int score = getIncludeScore(lector.LectorId, slot.SlotId);
                int tie = rng.Next(MaxTieBreakWeight);
                if (!candidateByDate.TryGetValue(slot.Date, out (MassSlot Slot, int Score, int Tie) existing) ||
                    score > existing.Score ||
                    (score == existing.Score && tie < existing.Tie))
                {
                    candidateByDate[slot.Date] = (slot, score, tie);
                }
            }

            int neededCount = oldWeekSlots.Count + 1;
            if (candidateByDate.Count < neededCount)
            {
                continue;
            }

            List<(DateOnly Date, MassSlot Slot, int Score, int Tie)> otherCandidates = candidateByDate
                .Where(kv => kv.Key != targetSlot.Date)
                .OrderBy(kv => kv.Key)
                .Select(kv => (kv.Key, kv.Value.Slot, kv.Value.Score, kv.Value.Tie))
                .ToList();

            int oldScoreSum = oldWeekSlots.Sum(s => getIncludeScore(lector.LectorId, s.SlotId));
            int targetScore = getIncludeScore(lector.LectorId, targetSlot.SlotId);
            int additionalNeeded = neededCount - 1;
            var picked = new List<MassSlot>(additionalNeeded);

            void SearchWeekPack(int startIdx, DateOnly? lastPickedDate, int pickedScoreSum)
            {
                if (picked.Count == additionalNeeded)
                {
                    int scoreDelta = (targetScore + pickedScoreSum) - oldScoreSum;
                    if (scoreDelta < 0)
                    {
                        return;
                    }

                    long candidateCost =
                        (-scoreDelta * IncludeScoreWeight) +
                        (FairnessStepWeight * dailyCountByLector[lector.LectorId]) +
                        rng.Next(MaxTieBreakWeight);

                    if (bestLector is null || candidateCost < bestCost)
                    {
                        bestLector = lector;
                        bestOldSlots = oldWeekSlots;
                        bestNewSlots = [targetSlot, .. picked];
                        bestCost = candidateCost;
                    }

                    return;
                }

                int remainingToPick = additionalNeeded - picked.Count;
                for (int i = startIdx; i <= otherCandidates.Count - remainingToPick; i++)
                {
                    (DateOnly date, MassSlot slot, int score, _) = otherCandidates[i];
                    if (lastPickedDate.HasValue && Math.Abs(date.DayNumber - lastPickedDate.Value.DayNumber) <= 1)
                    {
                        continue;
                    }

                    picked.Add(slot);
                    SearchWeekPack(i + 1, date, pickedScoreSum + score);
                    picked.RemoveAt(picked.Count - 1);
                }
            }

            SearchWeekPack(0, null, 0);
        }

        if (bestLector is null || bestOldSlots is null || bestNewSlots is null)
        {
            return false;
        }

        var newSlotIds = new HashSet<int>(bestNewSlots.Select(s => s.SlotId));
        foreach (MassSlot oldSlot in bestOldSlots)
        {
            dailyAssignedLectorBySlot.Remove(oldSlot.SlotId);
            dailyDatesByLector[bestLector.LectorId].Remove(oldSlot.Date);
            if (!newSlotIds.Contains(oldSlot.SlotId))
            {
                unfilledDailySlots.Add(oldSlot);
            }
        }

        foreach (MassSlot newSlot in bestNewSlots)
        {
            dailyAssignedLectorBySlot[newSlot.SlotId] = bestLector.LectorId;
            dailyDatesByLector[bestLector.LectorId].Add(newSlot.Date);
        }

        dailyCountByLector[bestLector.LectorId]++;
        return true;
    }

    private static bool HasDailySpacingConflictExcludingDate(
        HashSet<DateOnly> assignedDailyDates,
        DateOnly excludedDate,
        DateOnly candidateDate)
    {
        foreach (DateOnly existing in assignedDailyDates)
        {
            if (existing == excludedDate)
            {
                continue;
            }

            if (Math.Abs(existing.DayNumber - candidateDate.DayNumber) <= 1)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Strictly score-improving post-pass for Daily Mass that executes constraint-preserving
    /// 1-to-1 swaps and direct transfers whenever a feasible move strictly increases summed include
    /// preference scores (e.g., when Phase 1A assigned a zero-preference lector to a slot desired by
    /// another eligible lector). Guaranteed to terminate because each accepted move strictly increases
    /// the bounded integer total include score.
    /// </summary>
    private static void OptimizeDailyIncludePreferences(
        IReadOnlyList<MassSlot> dailySlots,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore,
        Random rng)
    {
        List<MassSlot> assignedSlots = dailySlots
            .Where(s => dailyAssignedLectorBySlot.ContainsKey(s.SlotId))
            .ToList();

        if (assignedSlots.Count == 0)
        {
            return;
        }

        while (true)
        {
            bool bestIsSwap = false;
            MassSlot? bestSlotA = null;
            MassSlot? bestSlotB = null;
            int bestTargetLectorId = 0;
            long bestCost = long.MaxValue;

            // 1. Evaluate 1-to-1 swaps between two assigned Daily slots (preserves all duty counts & quotas)
            for (int i = 0; i < assignedSlots.Count; i++)
            {
                MassSlot slotA = assignedSlots[i];
                int lectorA = dailyAssignedLectorBySlot[slotA.SlotId];
                int scoreAA = getIncludeScore(lectorA, slotA.SlotId);

                for (int j = i + 1; j < assignedSlots.Count; j++)
                {
                    MassSlot slotB = assignedSlots[j];
                    int lectorB = dailyAssignedLectorBySlot[slotB.SlotId];
                    if (lectorA == lectorB)
                    {
                        continue;
                    }

                    if (excludedPairs.Contains((lectorA, slotB.SlotId)) ||
                        excludedPairs.Contains((lectorB, slotA.SlotId)))
                    {
                        continue;
                    }

                    int scoreDelta = (getIncludeScore(lectorA, slotB.SlotId) + getIncludeScore(lectorB, slotA.SlotId)) -
                                     (scoreAA + getIncludeScore(lectorB, slotB.SlotId));
                    if (scoreDelta <= 0)
                    {
                        continue;
                    }

                    if (HasDailySpacingConflictExcludingDate(dailyDatesByLector[lectorA], slotA.Date, slotB.Date) ||
                        HasDailySpacingConflictExcludingDate(dailyDatesByLector[lectorB], slotB.Date, slotA.Date))
                    {
                        continue;
                    }

                    long cost = (-scoreDelta * IncludeScoreWeight) + rng.Next(MaxTieBreakWeight);
                    if (bestSlotA is null || cost < bestCost)
                    {
                        bestIsSwap = true;
                        bestSlotA = slotA;
                        bestSlotB = slotB;
                        bestCost = cost;
                    }
                }

                // 2. Evaluate direct transfer of slotA from lectorA to another eligible lectorB
                LectorProfile profileA = lectorsById[lectorA];
                int countA = dailyCountByLector[lectorA];
                if (countA - 1 < profileA.MinHarian)
                {
                    continue;
                }

                foreach (LectorProfile profileB in dailyEligiblePool)
                {
                    int lectorB = profileB.LectorId;
                    if (lectorB == lectorA)
                    {
                        continue;
                    }

                    int countB = dailyCountByLector[lectorB];
                    if (profileB.MaxHarian.HasValue && countB >= profileB.MaxHarian.Value)
                    {
                        continue;
                    }

                    if (excludedPairs.Contains((lectorB, slotA.SlotId)))
                    {
                        continue;
                    }

                    int scoreDelta = getIncludeScore(lectorB, slotA.SlotId) - scoreAA;
                    if (scoreDelta <= 0)
                    {
                        continue;
                    }

                    if (HasDailySpacingConflict(dailyDatesByLector[lectorB], slotA.Date))
                    {
                        continue;
                    }

                    long fairnessDelta = 2L * (countB - countA + 1);
                    long cost = (-scoreDelta * IncludeScoreWeight) +
                                (fairnessDelta * FairnessStepWeight) +
                                rng.Next(MaxTieBreakWeight);

                    if (bestSlotA is null || cost < bestCost)
                    {
                        bestIsSwap = false;
                        bestSlotA = slotA;
                        bestSlotB = null;
                        bestTargetLectorId = lectorB;
                        bestCost = cost;
                    }
                }
            }

            if (bestSlotA is null)
            {
                break;
            }

            if (bestIsSwap && bestSlotB is not null)
            {
                int lectorA = dailyAssignedLectorBySlot[bestSlotA.SlotId];
                int lectorB = dailyAssignedLectorBySlot[bestSlotB.SlotId];

                dailyDatesByLector[lectorA].Remove(bestSlotA.Date);
                dailyDatesByLector[lectorB].Remove(bestSlotB.Date);
                dailyDatesByLector[lectorA].Add(bestSlotB.Date);
                dailyDatesByLector[lectorB].Add(bestSlotA.Date);

                dailyAssignedLectorBySlot[bestSlotA.SlotId] = lectorB;
                dailyAssignedLectorBySlot[bestSlotB.SlotId] = lectorA;
            }
            else
            {
                int fromId = dailyAssignedLectorBySlot[bestSlotA.SlotId];
                int toId = bestTargetLectorId;

                dailyAssignedLectorBySlot[bestSlotA.SlotId] = toId;
                dailyCountByLector[fromId]--;
                dailyDatesByLector[fromId].Remove(bestSlotA.Date);
                dailyCountByLector[toId]++;
                dailyDatesByLector[toId].Add(bestSlotA.Date);
            }
        }
    }

    private static void RebalanceDailyWorkload(
        IReadOnlyList<MassSlot> dailySlots,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore,
        Random rng)
    {
        // Strictly convex descent: each accepted transfer reduces Sum(count^2) by at least 2,
        // guarantees termination, preserves all hard constraints (eligibility, exclusions, caps,
        // min_harian, and Daily spacing |d1 - d2| >= 2), and never lowers summed include scores.
        while (true)
        {
            MassSlot? bestSlot = null;
            int bestFromId = 0;
            int bestToId = 0;
            int bestCountGap = 0;
            int bestScoreDelta = int.MinValue;
            int bestTieBreak = int.MaxValue;

            foreach (MassSlot slot in dailySlots)
            {
                if (!dailyAssignedLectorBySlot.TryGetValue(slot.SlotId, out int fromId))
                {
                    continue;
                }

                LectorProfile fromLector = lectorsById[fromId];
                int fromCount = dailyCountByLector[fromId];
                if (fromCount - 1 < fromLector.MinHarian)
                {
                    continue;
                }

                int fromScore = getIncludeScore(fromId, slot.SlotId);

                foreach (LectorProfile toLector in dailyEligiblePool)
                {
                    int toId = toLector.LectorId;
                    if (toId == fromId)
                    {
                        continue;
                    }

                    int toCount = dailyCountByLector[toId];
                    int gap = fromCount - toCount;
                    if (gap < 2)
                    {
                        continue;
                    }

                    if (toLector.MaxHarian.HasValue && toCount >= toLector.MaxHarian.Value)
                    {
                        continue;
                    }

                    if (excludedPairs.Contains((toId, slot.SlotId)) ||
                        HasDailySpacingConflict(dailyDatesByLector[toId], slot.Date))
                    {
                        continue;
                    }

                    int scoreDelta = getIncludeScore(toId, slot.SlotId) - fromScore;
                    if (scoreDelta < 0)
                    {
                        continue;
                    }

                    int candidateTieBreak = rng.Next();
                    bool isBetter =
                        bestSlot is null ||
                        gap > bestCountGap ||
                        (gap == bestCountGap && scoreDelta > bestScoreDelta) ||
                        (gap == bestCountGap && scoreDelta == bestScoreDelta && candidateTieBreak < bestTieBreak);

                    if (isBetter)
                    {
                        bestSlot = slot;
                        bestFromId = fromId;
                        bestToId = toId;
                        bestCountGap = gap;
                        bestScoreDelta = scoreDelta;
                        bestTieBreak = candidateTieBreak;
                    }
                }
            }

            if (bestSlot is null)
            {
                break;
            }

            dailyAssignedLectorBySlot[bestSlot.SlotId] = bestToId;
            dailyCountByLector[bestFromId]--;
            dailyDatesByLector[bestFromId].Remove(bestSlot.Date);
            dailyCountByLector[bestToId]++;
            dailyDatesByLector[bestToId].Add(bestSlot.Date);
        }
    }

    /// <summary>
    /// Strictly cross-type-penalty-reducing post-pass on Daily assignments executed after Weekly Mass
    /// assignments are finalized. Performs constraint-preserving 1-to-1 Daily swaps and same-pool
    /// fairness-preserving transfers (fromCount - toCount &gt;= 1) that strictly lower total cross-type
    /// same-day/consecutive-day penalties without ever degrading hard constraints, quotas, include
    /// preference scores, or Daily workload fairness.
    /// </summary>
    private static void ReduceCrossTypeConsecutiveDayConflicts(
        IReadOnlyList<MassSlot> dailySlots,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        Dictionary<int, HashSet<DateOnly>> weeklyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore,
        Random rng)
    {
        List<MassSlot> assignedSlots = dailySlots
            .Where(s => dailyAssignedLectorBySlot.ContainsKey(s.SlotId))
            .ToList();

        if (assignedSlots.Count == 0)
        {
            return;
        }

        while (true)
        {
            bool bestIsSwap = false;
            MassSlot? bestSlotA = null;
            MassSlot? bestSlotB = null;
            int bestTargetLectorId = 0;
            int bestScoreDelta = int.MinValue;
            long bestPenaltyDelta = 0L;
            int bestTieBreak = int.MaxValue;

            for (int i = 0; i < assignedSlots.Count; i++)
            {
                MassSlot slotA = assignedSlots[i];
                int lectorA = dailyAssignedLectorBySlot[slotA.SlotId];
                long currentPenaltyA = ComputeCrossTypeDatePenalty(weeklyDatesByLector[lectorA], slotA.Date);
                if (currentPenaltyA == 0L)
                {
                    continue;
                }

                int scoreAA = getIncludeScore(lectorA, slotA.SlotId);

                // 1. Evaluate 1-to-1 swaps between slotA (conflicting) and any other assigned Daily slotB
                for (int j = 0; j < assignedSlots.Count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    MassSlot slotB = assignedSlots[j];
                    int lectorB = dailyAssignedLectorBySlot[slotB.SlotId];
                    if (lectorA == lectorB)
                    {
                        continue;
                    }

                    if (excludedPairs.Contains((lectorA, slotB.SlotId)) ||
                        excludedPairs.Contains((lectorB, slotA.SlotId)))
                    {
                        continue;
                    }

                    int scoreDelta = (getIncludeScore(lectorA, slotB.SlotId) + getIncludeScore(lectorB, slotA.SlotId)) -
                                     (scoreAA + getIncludeScore(lectorB, slotB.SlotId));
                    if (scoreDelta < 0)
                    {
                        continue;
                    }

                    long currentPenaltyB = ComputeCrossTypeDatePenalty(weeklyDatesByLector[lectorB], slotB.Date);
                    long newPenaltyA = ComputeCrossTypeDatePenalty(weeklyDatesByLector[lectorA], slotB.Date);
                    long newPenaltyB = ComputeCrossTypeDatePenalty(weeklyDatesByLector[lectorB], slotA.Date);
                    long penaltyDelta = (newPenaltyA + newPenaltyB) - (currentPenaltyA + currentPenaltyB);
                    if (penaltyDelta >= 0L)
                    {
                        continue;
                    }

                    if (HasDailySpacingConflictExcludingDate(dailyDatesByLector[lectorA], slotA.Date, slotB.Date) ||
                        HasDailySpacingConflictExcludingDate(dailyDatesByLector[lectorB], slotB.Date, slotA.Date))
                    {
                        continue;
                    }

                    int tieBreak = rng.Next(MaxTieBreakWeight);
                    bool isBetter = bestSlotA is null ||
                                    scoreDelta > bestScoreDelta ||
                                    (scoreDelta == bestScoreDelta && penaltyDelta < bestPenaltyDelta) ||
                                    (scoreDelta == bestScoreDelta && penaltyDelta == bestPenaltyDelta && tieBreak < bestTieBreak);

                    if (isBetter)
                    {
                        bestIsSwap = true;
                        bestSlotA = slotA;
                        bestSlotB = slotB;
                        bestScoreDelta = scoreDelta;
                        bestPenaltyDelta = penaltyDelta;
                        bestTieBreak = tieBreak;
                    }
                }

                // 2. Evaluate fairness-preserving transfer of slotA within the same eligibility pool
                LectorProfile profileA = lectorsById[lectorA];
                int countA = dailyCountByLector[lectorA];
                if (countA - 1 < profileA.MinHarian)
                {
                    continue;
                }

                foreach (LectorProfile profileB in dailyEligiblePool)
                {
                    int lectorB = profileB.LectorId;
                    if (lectorB == lectorA || profileB.Eligibility != profileA.Eligibility)
                    {
                        continue;
                    }

                    int countB = dailyCountByLector[lectorB];
                    if (countA - countB < 1)
                    {
                        continue;
                    }

                    if (profileB.MaxHarian.HasValue && countB >= profileB.MaxHarian.Value)
                    {
                        continue;
                    }

                    if (excludedPairs.Contains((lectorB, slotA.SlotId)))
                    {
                        continue;
                    }

                    int scoreDelta = getIncludeScore(lectorB, slotA.SlotId) - scoreAA;
                    if (scoreDelta < 0)
                    {
                        continue;
                    }

                    long newPenaltyB = ComputeCrossTypeDatePenalty(weeklyDatesByLector[lectorB], slotA.Date);
                    long penaltyDelta = newPenaltyB - currentPenaltyA;
                    if (penaltyDelta >= 0L)
                    {
                        continue;
                    }

                    if (HasDailySpacingConflict(dailyDatesByLector[lectorB], slotA.Date))
                    {
                        continue;
                    }

                    int tieBreak = rng.Next(MaxTieBreakWeight);
                    bool isBetter = bestSlotA is null ||
                                    scoreDelta > bestScoreDelta ||
                                    (scoreDelta == bestScoreDelta && penaltyDelta < bestPenaltyDelta) ||
                                    (scoreDelta == bestScoreDelta && penaltyDelta == bestPenaltyDelta && tieBreak < bestTieBreak);

                    if (isBetter)
                    {
                        bestIsSwap = false;
                        bestSlotA = slotA;
                        bestSlotB = null;
                        bestTargetLectorId = lectorB;
                        bestScoreDelta = scoreDelta;
                        bestPenaltyDelta = penaltyDelta;
                        bestTieBreak = tieBreak;
                    }
                }
            }

            if (bestSlotA is null)
            {
                break;
            }

            if (bestIsSwap && bestSlotB is not null)
            {
                int lectorA = dailyAssignedLectorBySlot[bestSlotA.SlotId];
                int lectorB = dailyAssignedLectorBySlot[bestSlotB.SlotId];

                dailyDatesByLector[lectorA].Remove(bestSlotA.Date);
                dailyDatesByLector[lectorB].Remove(bestSlotB.Date);
                dailyDatesByLector[lectorA].Add(bestSlotB.Date);
                dailyDatesByLector[lectorB].Add(bestSlotA.Date);

                dailyAssignedLectorBySlot[bestSlotA.SlotId] = lectorB;
                dailyAssignedLectorBySlot[bestSlotB.SlotId] = lectorA;
            }
            else
            {
                int fromId = dailyAssignedLectorBySlot[bestSlotA.SlotId];
                int toId = bestTargetLectorId;

                dailyAssignedLectorBySlot[bestSlotA.SlotId] = toId;
                dailyCountByLector[fromId]--;
                dailyDatesByLector[fromId].Remove(bestSlotA.Date);
                dailyCountByLector[toId]++;
                dailyDatesByLector[toId].Add(bestSlotA.Date);
            }
        }
    }

    private static string BuildConsecutiveDayRetentionReason(
        LectorProfile lector,
        MassSlot firstSlot,
        MassSlot secondSlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, int> weeklyCountByLector,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        HashSet<(int LectorId, int SlotId)> specificExcludedPairs,
        IReadOnlyList<LectorProfile> attendedLectors,
        HashSet<(int LectorId, int SlotId)> excludedPairs)
    {
        var reasons = new List<string>();

        bool hasIncludeOnPair =
            (includeScores.TryGetValue((lector.LectorId, firstSlot.SlotId), out int s1) && s1 > 0) ||
            (includeScores.TryGetValue((lector.LectorId, secondSlot.SlotId), out int s2) && s2 > 0);
        if (hasIncludeOnPair)
        {
            reasons.Add("a higher-priority 'include' preference");
        }

        bool atMinDaily = (firstSlot.MassType == MassType.Harian || secondSlot.MassType == MassType.Harian) &&
                          lector.MinHarian > 0 && dailyCountByLector[lector.LectorId] <= lector.MinHarian;
        bool atMinWeekly = (firstSlot.MassType == MassType.Mingguan || secondSlot.MassType == MassType.Mingguan) &&
                           lector.MinMingguan > 0 && weeklyCountByLector[lector.LectorId] <= lector.MinMingguan;
        if (atMinDaily || atMinWeekly)
        {
            reasons.Add("minimum duty quota requirements");
        }

        bool hasAvailabilityRestriction =
            lector.GeneralAvailability.HasAvailabilityData &&
            (!lector.GeneralAvailability.IsHarianPagiAvailable ||
             !lector.GeneralAvailability.IsHarianSoreAvailable ||
             !lector.GeneralAvailability.IsMingguanPagiAvailable ||
             !lector.GeneralAvailability.IsMingguanSoreAvailable);
        bool hasExclusions = specificExcludedPairs.Any(p => p.LectorId == lector.LectorId);
        if (hasAvailabilityRestriction || hasExclusions)
        {
            reasons.Add("General Availability or exclusion constraints");
        }

        MassSlot? weeklySlot = firstSlot.MassType == MassType.Mingguan
            ? firstSlot
            : secondSlot.MassType == MassType.Mingguan
                ? secondSlot
                : null;
        if (weeklySlot is not null)
        {
            int eligibleForWeeklySlot = attendedLectors.Count(l => !excludedPairs.Contains((l.LectorId, weeklySlot.SlotId)));
            int eligibleFemalesForWeeklySlot = attendedLectors.Count(l =>
                l.Gender == LectorGender.Perempuan && !excludedPairs.Contains((l.LectorId, weeklySlot.SlotId)));
            if (eligibleForWeeklySlot <= 4 || eligibleFemalesForWeeklySlot <= 2)
            {
                reasons.Add("limited eligible candidates or Weekly Mass gender pairing constraints");
            }
        }

        if (reasons.Count == 0)
        {
            reasons.Add("higher-priority scheduling objectives (workload fairness, quotas, or limited non-conflicting alternatives)");
        }

        return string.Join("; ", reasons);
    }

    /// <summary>
    /// Phase 1A for Daily Mass: maximum-cardinality, maximum-preference-weight bipartite matching
    /// (SPFA min-cost max-flow) assigning at most 1 Daily Mass per attended lector to fulfill min_harian = 1.
    /// </summary>
    private static List<(int LectorId, int SlotId)> SolveDailyPhase1Matching(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> dailySlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, int> maxExcusedIncludeScoreBySlot,
        Random rng)
    {
        if (attendedLectors.Count == 0 || dailySlots.Count == 0)
        {
            return [];
        }

        int lectorCount = attendedLectors.Count;
        int slotCount = dailySlots.Count;
        List<DateOnly> distinctDates = dailySlots
            .Select(s => s.Date)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        Dictionary<DateOnly, int> dateIndexByDate = distinctDates
            .Select((d, idx) => (d, idx))
            .ToDictionary(x => x.d, x => x.idx);
        int[] slotCountByDateIdx = new int[distinctDates.Count];
        foreach (MassSlot slot in dailySlots)
        {
            slotCountByDateIdx[dateIndexByDate[slot.Date]]++;
        }

        int dateCount = distinctDates.Count;
        int source = 0;
        int firstLectorNode = 1;
        int firstSlotNode = firstLectorNode + lectorCount;
        int firstDateNode = firstSlotNode + slotCount;
        int sink = firstDateNode + dateCount;
        int nodeCount = sink + 1;

        List<FlowEdge>[] graph = CreateFlowGraph(nodeCount);

        for (int li = 0; li < lectorCount; li++)
        {
            AddFlowEdge(graph, source, firstLectorNode + li, capacity: 1, cost: 0);
        }

        for (int li = 0; li < lectorCount; li++)
        {
            LectorProfile lector = attendedLectors[li];
            int lectorNode = firstLectorNode + li;

            for (int si = 0; si < slotCount; si++)
            {
                MassSlot slot = dailySlots[si];
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                int includeScore = includeScores.TryGetValue((lector.LectorId, slot.SlotId), out int sc) ? sc : 0;
                int excusedReserve = maxExcusedIncludeScoreBySlot.TryGetValue(slot.SlotId, out int excScore)
                    ? excScore
                    : 0;
                long cost = (-(long)includeScore * IncludeScoreWeight)
                            + ((long)excusedReserve * IncludeScoreWeight)
                            + rng.Next(MaxTieBreakWeight);
                AddFlowEdge(graph, lectorNode, firstSlotNode + si, capacity: 1, cost: cost);
            }
        }

        for (int si = 0; si < slotCount; si++)
        {
            int di = dateIndexByDate[dailySlots[si].Date];
            AddFlowEdge(graph, firstSlotNode + si, firstDateNode + di, capacity: 1, cost: 0);
        }

        for (int di = 0; di < dateCount; di++)
        {
            // Convex day-spread penalty prevents piling multiple Phase 1A lectors onto the same day
            // when other days are empty, avoiding artificial Daily consecutive-day spacing stranding.
            for (int k = 0; k < slotCountByDateIdx[di]; k++)
            {
                AddFlowEdge(graph, firstDateNode + di, sink, capacity: 1, cost: k * Phase1DailyDaySpreadPenalty);
            }
        }

        RunMinCostMaxFlow(graph, source, sink);

        var matches = new List<(int LectorId, int SlotId)>();
        for (int li = 0; li < lectorCount; li++)
        {
            int lectorNode = firstLectorNode + li;
            foreach (FlowEdge edge in graph[lectorNode])
            {
                if (edge.To >= firstSlotNode && edge.To < firstDateNode && edge.Capacity == 0)
                {
                    int si = edge.To - firstSlotNode;
                    matches.Add((attendedLectors[li].LectorId, dailySlots[si].SlotId));
                    break;
                }
            }
        }

        return matches;
    }

    /// <summary>
    /// Unified global gender-paired Min-Cost Max-Flow solver for Weekly Mass across all weeks in the cycle.
    /// Stage 1: Per-weekend exact maximum-cardinality active slot selection (since Weekly Mass feasibility
    /// is independent across liturgical weekends and each weekend has &lt;= 6 slots), ensuring zero partial
    /// 1-lector assignments and preventing any unfillable slot from stranding/stealing a lector who can form
    /// a valid pair on another slot.
    /// Stage 2: Global multi-week Min-Cost Max-Flow over all active slots:
    ///   Source --(convex parallel edges k=0..W-1)--&gt; LectorNode(l)
    ///          --(cap 1, cost 0)--&gt; LectorWeekendNode(l, w)
    ///          [if Laki-laki] --(cap 1, cost)--&gt; SlotMaleGateNode(s) --(cap 1, cost 0)--&gt; SlotNode(s)
    ///          [if Perempuan] --(cap 1, cost)--&gt; SlotNode(s)
    ///   SlotNode(s) --(cap 2, cost 0)--&gt; Sink
    /// Guarantees:
    /// - Hard gender pairing: every filled Weekly Mass slot receives 2 distinct lectors with at most 1 Laki-laki
    ///   (i.e., Laki-laki + Perempuan or Perempuan + Perempuan; Laki-laki + Laki-laki is strictly disallowed,
    ///   never partial 1-lector assignment, never same lector twice)
    /// - At most 1 Weekly Mass assignment per lector per liturgical weekend (Saturday Vigil + Sunday combined)
    /// - Globally maximum number of valid Weekly Mass pairs and maximum min_mingguan = 1 fulfillment
    /// - Convex escalating marginal cost per additional Weekly duty across all lectors (even workload distribution)
    /// - Controlled seed-based tie-breaking strictly below all priority/fairness weights for genuine Weekly pair variety.
    /// </summary>
    private static List<(int Lector1Id, int Lector2Id, int SlotId)> SolveWeeklyMinCostMaxFlow(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> weeklySlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        Random rng)
    {
        if (attendedLectors.Count < 2 || weeklySlots.Count == 0)
        {
            return [];
        }

        if (!attendedLectors.Any(l => l.Gender == LectorGender.Perempuan))
        {
            return [];
        }

        // Stage 1: For each liturgical weekend independently, select the maximum-cardinality feasible
        // subset of Weekly Mass slots that can all be filled simultaneously with valid 2-lector pairs.
        var activeSlots = new List<MassSlot>(weeklySlots.Count);
        foreach (IGrouping<DateOnly, MassSlot> weekendGroup in weeklySlots
            .GroupBy(GetWeeklyMassWeekendKey)
            .OrderBy(g => g.Key))
        {
            List<MassSlot> weekendSlots = ShuffleCopy(
                weekendGroup.OrderBy(s => s.SlotId).ToList(),
                rng);

            List<MassSlot> selectedForWeekend = SelectMaxFeasibleWeekendSlots(
                attendedLectors,
                weekendSlots,
                excludedPairs,
                includeScores,
                dailyDatesByLector,
                rng);

            activeSlots.AddRange(selectedForWeekend);
        }

        if (activeSlots.Count == 0)
        {
            return [];
        }

        activeSlots.Sort((a, b) => a.SlotId.CompareTo(b.SlotId));
        activeSlots = ShuffleCopy(activeSlots, rng);

        // Stage 2: Unified global multi-week MCMF over activeSlots.
        // Because every weekend's subset is guaranteed feasible and weekends are feasibility-independent,
        // maximum flow is mathematically guaranteed to equal 2 * activeSlots.Count (exact 2 lectors per active slot).
        List<DateOnly> weekends = activeSlots
            .Select(GetWeeklyMassWeekendKey)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        Dictionary<DateOnly, int> weekendIndexByDate = weekends
            .Select((d, idx) => (d, idx))
            .ToDictionary(x => x.d, x => x.idx);

        int lectorCount = attendedLectors.Count;
        int weekendCount = weekends.Count;
        int slotCount = activeSlots.Count;

        int source = 0;
        int firstLectorNode = 1;
        int firstLectorWeekendNode = firstLectorNode + lectorCount;
        int firstSlotMaleGateNode = firstLectorWeekendNode + (lectorCount * weekendCount);
        int firstSlotNode = firstSlotMaleGateNode + slotCount;
        int sink = firstSlotNode + slotCount;
        int nodeCount = sink + 1;

        List<FlowEdge>[] graph = CreateFlowGraph(nodeCount);

        for (int li = 0; li < lectorCount; li++)
        {
            int lectorNode = firstLectorNode + li;
            for (int k = 0; k < weekendCount; k++)
            {
                long marginalCost = k == 0 ? -QuotaBonus : FairnessStepWeight * k;
                AddFlowEdge(graph, source, lectorNode, capacity: 1, cost: marginalCost);
            }

            for (int wi = 0; wi < weekendCount; wi++)
            {
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;
                AddFlowEdge(graph, lectorNode, lwNode, capacity: 1, cost: 0);
            }
        }

        for (int li = 0; li < lectorCount; li++)
        {
            LectorProfile lector = attendedLectors[li];
            HashSet<DateOnly> dailyDates = dailyDatesByLector[lector.LectorId];
            bool isMale = lector.Gender == LectorGender.LakiLaki;

            for (int si = 0; si < slotCount; si++)
            {
                MassSlot slot = activeSlots[si];
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                int wi = weekendIndexByDate[GetWeeklyMassWeekendKey(slot)];
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;

                int includeScore = includeScores.TryGetValue((lector.LectorId, slot.SlotId), out int sc) ? sc : 0;
                long crossTypePenalty = ComputeCrossTypeDatePenalty(dailyDates, slot.Date);
                long cost = (-includeScore * IncludeScoreWeight) + crossTypePenalty + rng.Next(MaxTieBreakWeight);

                int targetNode = isMale ? firstSlotMaleGateNode + si : firstSlotNode + si;
                AddFlowEdge(graph, lwNode, targetNode, capacity: 1, cost: cost);
            }
        }

        for (int si = 0; si < slotCount; si++)
        {
            // Gate capacity 1 strictly enforces at most 1 Laki-laki per Weekly Mass slot
            AddFlowEdge(graph, firstSlotMaleGateNode + si, firstSlotNode + si, capacity: 1, cost: 0);
            // Slot capacity 2 requires 2 distinct lectors (guaranteed >= 1 Perempuan)
            AddFlowEdge(graph, firstSlotNode + si, sink, capacity: 2, cost: 0);
        }

        _ = RunMinCostMaxFlow(graph, source, sink);

        var assignedBySlotIdx = new List<int>[slotCount];
        for (int si = 0; si < slotCount; si++)
        {
            assignedBySlotIdx[si] = new List<int>(2);
        }

        for (int li = 0; li < lectorCount; li++)
        {
            int lectorId = attendedLectors[li].LectorId;
            for (int wi = 0; wi < weekendCount; wi++)
            {
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;
                foreach (FlowEdge edge in graph[lwNode])
                {
                    if (edge.Capacity != 0)
                    {
                        continue;
                    }

                    if (edge.To >= firstSlotMaleGateNode && edge.To < firstSlotNode)
                    {
                        assignedBySlotIdx[edge.To - firstSlotMaleGateNode].Add(lectorId);
                        break;
                    }

                    if (edge.To >= firstSlotNode && edge.To < sink)
                    {
                        assignedBySlotIdx[edge.To - firstSlotNode].Add(lectorId);
                        break;
                    }
                }
            }
        }

        var matches = new List<(int Lector1Id, int Lector2Id, int SlotId)>(slotCount);
        for (int si = 0; si < slotCount; si++)
        {
            List<int> assigned = assignedBySlotIdx[si];
            if (assigned.Count == 2)
            {
                matches.Add((assigned[0], assigned[1], activeSlots[si].SlotId));
            }
        }

        return matches;
    }

    private static List<MassSlot> SelectMaxFeasibleWeekendSlots(
        IReadOnlyList<LectorProfile> attendedLectors,
        List<MassSlot> weekendSlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        Random rng)
    {
        // Prune slots that cannot even be filled individually (need >= 1 Perempuan and >= 2 total eligible lectors)
        var candidateSlots = new List<MassSlot>(weekendSlots.Count);
        foreach (MassSlot slot in weekendSlots)
        {
            int eligibleFemales = 0;
            int eligibleTotal = 0;
            foreach (LectorProfile lector in attendedLectors)
            {
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                eligibleTotal++;
                if (lector.Gender == LectorGender.Perempuan)
                {
                    eligibleFemales++;
                }
            }

            if (eligibleFemales >= 1 && eligibleTotal >= 2)
            {
                candidateSlots.Add(slot);
            }
        }

        if (candidateSlots.Count == 0)
        {
            return [];
        }

        // Fast path: check if all individually-fillable slots in this weekend can be filled simultaneously
        if (TrySolveSingleWeekendFlow(
            attendedLectors,
            candidateSlots,
            excludedPairs,
            includeScores,
            dailyDatesByLector,
            rng,
            out _))
        {
            return candidateSlots;
        }

        // Conflict path: find maximum-cardinality feasible subset (tie-broken by min single-weekend cost + random tie-break)
        int weekendEligibleFemales = attendedLectors.Count(l =>
            l.Gender == LectorGender.Perempuan &&
            candidateSlots.Any(s => !excludedPairs.Contains((l.LectorId, s.SlotId))));
        int weekendEligibleTotal = attendedLectors.Count(l =>
            candidateSlots.Any(s => !excludedPairs.Contains((l.LectorId, s.SlotId))));

        int maxK = Math.Min(
            candidateSlots.Count - 1,
            Math.Min(weekendEligibleFemales, weekendEligibleTotal / 2));

        for (int k = maxK; k >= 1; k--)
        {
            List<MassSlot>? bestSubset = null;
            long bestCost = long.MaxValue;
            var current = new List<MassSlot>(k);

            void SearchCombinations(int startIndex)
            {
                if (current.Count == k)
                {
                    if (TrySolveSingleWeekendFlow(
                        attendedLectors,
                        current,
                        excludedPairs,
                        includeScores,
                        dailyDatesByLector,
                        rng,
                        out long cost) &&
                        (bestSubset is null || cost < bestCost))
                    {
                        bestSubset = [.. current];
                        bestCost = cost;
                    }

                    return;
                }

                int needed = k - current.Count;
                for (int i = startIndex; i <= candidateSlots.Count - needed; i++)
                {
                    current.Add(candidateSlots[i]);
                    SearchCombinations(i + 1);
                    current.RemoveAt(current.Count - 1);
                }
            }

            SearchCombinations(0);

            if (bestSubset is not null)
            {
                return bestSubset;
            }
        }

        return [];
    }

    private static bool TrySolveSingleWeekendFlow(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> subsetSlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        Random rng,
        out long totalCost)
    {
        int lectorCount = attendedLectors.Count;
        int slotCount = subsetSlots.Count;

        int source = 0;
        int firstLectorNode = 1;
        int firstSlotMaleGateNode = firstLectorNode + lectorCount;
        int firstSlotNode = firstSlotMaleGateNode + slotCount;
        int sink = firstSlotNode + slotCount;
        int nodeCount = sink + 1;

        List<FlowEdge>[] graph = CreateFlowGraph(nodeCount);

        for (int li = 0; li < lectorCount; li++)
        {
            LectorProfile lector = attendedLectors[li];
            int lectorNode = firstLectorNode + li;
            AddFlowEdge(graph, source, lectorNode, capacity: 1, cost: 0);

            HashSet<DateOnly> dailyDates = dailyDatesByLector[lector.LectorId];
            bool isMale = lector.Gender == LectorGender.LakiLaki;

            for (int si = 0; si < slotCount; si++)
            {
                MassSlot slot = subsetSlots[si];
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                int includeScore = includeScores.TryGetValue((lector.LectorId, slot.SlotId), out int sc) ? sc : 0;
                long crossTypePenalty = ComputeCrossTypeDatePenalty(dailyDates, slot.Date);
                long cost = (-includeScore * IncludeScoreWeight) + crossTypePenalty + rng.Next(MaxTieBreakWeight);

                int targetNode = isMale ? firstSlotMaleGateNode + si : firstSlotNode + si;
                AddFlowEdge(graph, lectorNode, targetNode, capacity: 1, cost: cost);
            }
        }

        for (int si = 0; si < slotCount; si++)
        {
            AddFlowEdge(graph, firstSlotMaleGateNode + si, firstSlotNode + si, capacity: 1, cost: 0);
            AddFlowEdge(graph, firstSlotNode + si, sink, capacity: 2, cost: 0);
        }

        (int flow, long costSum) = RunMinCostMaxFlow(graph, source, sink);
        totalCost = costSum;
        return flow == slotCount * 2;
    }

    private static string DiagnoseWeeklyGenderPairingConflict(
        MassSlot slot,
        IReadOnlyList<LectorProfile> attendedLectors,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<DateOnly, HashSet<int>> assignedWeeklyLectorsByWeekend)
    {
        DateOnly weekendKey = GetWeeklyMassWeekendKey(slot);
        assignedWeeklyLectorsByWeekend.TryGetValue(weekendKey, out HashSet<int>? weekendAssigned);

        int slotEligibleMales = attendedLectors.Count(l =>
            l.Gender == LectorGender.LakiLaki &&
            !excludedPairs.Contains((l.LectorId, slot.SlotId)));
        int slotEligibleFemales = attendedLectors.Count(l =>
            l.Gender == LectorGender.Perempuan &&
            !excludedPairs.Contains((l.LectorId, slot.SlotId)));
        int slotEligibleTotal = slotEligibleMales + slotEligibleFemales;

        if (slotEligibleTotal == 0)
        {
            return "no eligible Laki-laki or Perempuan lectors are available for this slot";
        }

        if (slotEligibleFemales == 0)
        {
            return "no eligible Perempuan lector is available for this slot (only Laki-laki available; Laki-laki + Laki-laki pairing is disallowed — requires Laki-laki + Perempuan or Perempuan + Perempuan)";
        }

        if (slotEligibleTotal < 2)
        {
            return "only 1 eligible Perempuan lector is available for this slot (2 distinct lectors are required; partial 1-lector assignment is not allowed)";
        }

        int remainingMales = attendedLectors.Count(l =>
            l.Gender == LectorGender.LakiLaki &&
            !excludedPairs.Contains((l.LectorId, slot.SlotId)) &&
            (weekendAssigned is null || !weekendAssigned.Contains(l.LectorId)));
        int remainingFemales = attendedLectors.Count(l =>
            l.Gender == LectorGender.Perempuan &&
            !excludedPairs.Contains((l.LectorId, slot.SlotId)) &&
            (weekendAssigned is null || !weekendAssigned.Contains(l.LectorId)));
        int remainingTotal = remainingMales + remainingFemales;

        if (remainingTotal == 0)
        {
            return "all eligible lectors for this slot are already assigned to another Weekly Mass this weekend (max-1/week rule)";
        }

        if (remainingFemales == 0)
        {
            return "no remaining eligible Perempuan lector is available for this slot this weekend (only Laki-laki remain; Laki-laki + Laki-laki pairing is disallowed under max-1/week)";
        }

        if (remainingTotal < 2)
        {
            return "only 1 eligible lector remains available for this slot this weekend (2 distinct lectors are required under max-1/week; partial 1-lector assignment is not allowed)";
        }

        return "no valid Laki-laki + Perempuan or Perempuan + Perempuan pair could be formed within max-1/week and gender pairing constraints (Laki-laki + Laki-laki is disallowed)";
    }

    private static WorkloadDistributionMetrics ComputeWorkloadMetricsAndWarnings(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<LectorProfile> excusedLectors,
        IReadOnlyList<MassSlot> dailySlots,
        IReadOnlyList<MassSlot> weeklySlots,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, int> weeklyCountByLector,
        HashSet<(int LectorId, int SlotId)> specificExcludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        List<ScheduleWarning> warnings)
    {
        // Measure workload spread across equally eligible lectors (Attended pool; fall back to Excused for Daily if no Attended)
        IReadOnlyList<LectorProfile> dailyPool = attendedLectors.Count > 0 ? attendedLectors : excusedLectors;
        int dailyMin = dailyPool.Count > 0 ? dailyPool.Min(l => dailyCountByLector[l.LectorId]) : 0;
        int dailyMax = dailyPool.Count > 0 ? dailyPool.Max(l => dailyCountByLector[l.LectorId]) : 0;
        string? dailyReason = null;

        if (dailyPool.Count > 1 && dailyMax - dailyMin > 1)
        {
            dailyReason = BuildImbalanceReason(
                dailyPool,
                dailySlots,
                MassType.Harian,
                dailyCountByLector,
                dailyMin,
                dailyMax,
                specificExcludedPairs,
                includeScores);

            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.WorkloadImbalance,
                $"Daily Mass workload imbalance across {dailyPool.Count} eligible lector(s) (min={dailyMin}, max={dailyMax}, spread={dailyMax - dailyMin}): {dailyReason}."));
        }

        int weeklyMin = attendedLectors.Count > 0 ? attendedLectors.Min(l => weeklyCountByLector[l.LectorId]) : 0;
        int weeklyMax = attendedLectors.Count > 0 ? attendedLectors.Max(l => weeklyCountByLector[l.LectorId]) : 0;
        string? weeklyReason = null;

        if (attendedLectors.Count > 1 && weeklyMax - weeklyMin > 1)
        {
            weeklyReason = BuildImbalanceReason(
                attendedLectors,
                weeklySlots,
                MassType.Mingguan,
                weeklyCountByLector,
                weeklyMin,
                weeklyMax,
                specificExcludedPairs,
                includeScores);

            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.WorkloadImbalance,
                $"Weekly Mass workload imbalance across {attendedLectors.Count} eligible lector(s) (min={weeklyMin}, max={weeklyMax}, spread={weeklyMax - weeklyMin}): {weeklyReason}."));
        }

        return new WorkloadDistributionMetrics
        {
            DailyEligibleLectorCount = dailyPool.Count,
            DailyMinDuties = dailyMin,
            DailyMaxDuties = dailyMax,
            DailyImbalanceReason = dailyReason,
            WeeklyEligibleLectorCount = attendedLectors.Count,
            WeeklyMinDuties = weeklyMin,
            WeeklyMaxDuties = weeklyMax,
            WeeklyImbalanceReason = weeklyReason
        };
    }

    private static string BuildImbalanceReason(
        IReadOnlyList<LectorProfile> pool,
        IReadOnlyList<MassSlot> slots,
        MassType massType,
        Dictionary<int, int> countByLector,
        int minCount,
        int maxCount,
        HashSet<(int LectorId, int SlotId)> specificExcludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores)
    {
        var reasons = new List<string>();

        bool hasAvailabilityRestriction = pool.Any(l =>
            l.GeneralAvailability.HasAvailabilityData &&
            (massType == MassType.Harian
                ? !(l.GeneralAvailability.IsHarianPagiAvailable && l.GeneralAvailability.IsHarianSoreAvailable)
                : !(l.GeneralAvailability.IsMingguanPagiAvailable && l.GeneralAvailability.IsMingguanSoreAvailable)));

        if (hasAvailabilityRestriction)
        {
            reasons.Add("general availability restrictions");
        }

        bool hasSpecificExclusions = pool.Any(l =>
            countByLector[l.LectorId] == minCount &&
            slots.Any(s => specificExcludedPairs.Contains((l.LectorId, s.SlotId))));

        if (hasSpecificExclusions)
        {
            reasons.Add("specific exclusion requests");
        }

        bool hasIncludePreferences = pool.Any(l =>
            countByLector[l.LectorId] == maxCount &&
            slots.Any(s => includeScores.ContainsKey((l.LectorId, s.SlotId))));

        if (hasIncludePreferences)
        {
            reasons.Add("weighted include preferences");
        }

        if (massType == MassType.Mingguan)
        {
            int malePoolCount = pool.Count(l => l.Gender == LectorGender.LakiLaki);
            int femalePoolCount = pool.Count(l => l.Gender == LectorGender.Perempuan);
            if (malePoolCount > femalePoolCount)
            {
                reasons.Add($"gender pairing pool balance ({malePoolCount} Laki-laki vs {femalePoolCount} Perempuan; Laki-laki + Laki-laki disallowed)");
            }
        }

        if (reasons.Count == 0)
        {
            reasons.Add(massType == MassType.Harian
                ? "Daily Mass consecutive-day spacing and slot distribution constraints"
                : "Weekly Mass max-1-per-week, gender pairing, and slot distribution constraints");
        }

        return $"caused by {string.Join(", ", reasons)}";
    }

    private static List<RequestFulfillmentReport> EvaluateRequestFulfillments(
        IReadOnlyList<LectorRequest> requests,
        Dictionary<int, LectorProfile> lectorsById,
        IReadOnlyList<MassSlot> allSlots,
        DateOnly cycleStart,
        DateOnly cycleEnd,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, List<int>> weeklyAssignedLectorsBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        Dictionary<DateOnly, HashSet<int>> assignedWeeklyLectorsByWeekend,
        HashSet<(int LectorId, int SlotId)> specificExcludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, string> weeklyUnfilledReasonBySlot,
        MassTimePeriodMapping periodMapping)
    {
        var reports = new List<RequestFulfillmentReport>(requests.Count);

        foreach (LectorRequest req in requests)
        {
            LectorProfile lector = lectorsById[req.LectorId];
            string priorityLabel = req.Mode == RequestMode.Exclude
                ? "—"
                : SchedulerValueParser.FormatPriorityLabel(req.Priority, req.RawPriority);
            string filterSummary = FormatRequestFilterSummary(req);

            List<MassSlot> matchingSlots = allSlots
                .Where(s => req.MatchesSlot(s, periodMapping))
                .ToList();

            bool IsLectorAssignedToSlot(MassSlot slot) => slot.MassType == MassType.Harian
                ? dailyAssignedLectorBySlot.TryGetValue(slot.SlotId, out int assignedId) && assignedId == req.LectorId
                : weeklyAssignedLectorsBySlot.TryGetValue(slot.SlotId, out List<int>? assignedList) && assignedList.Contains(req.LectorId);

            if (req.Mode == RequestMode.Exclude)
            {
                List<MassSlot> violated = matchingSlots.Where(IsLectorAssignedToSlot).ToList();
                string excludeReason = violated.Count == 0
                    ? (matchingSlots.Count == 0
                        ? $"Enforced: hard exclusion had no matching slots in {cycleStart:yyyy-MM-dd}..{cycleEnd:yyyy-MM-dd}."
                        : $"Enforced: hard exclusion honored across {matchingSlots.Count} matching slot(s).")
                    : $"Violation: assigned to {violated.Count} excluded slot(s).";

                reports.Add(new RequestFulfillmentReport
                {
                    SourceRowNumber = req.SourceRowNumber,
                    RequestId = req.RequestId,
                    LectorId = req.LectorId,
                    LectorName = req.LectorName,
                    Mode = req.Mode,
                    Priority = req.Priority,
                    PriorityLabel = priorityLabel,
                    RequestedDate = req.SpecificDate,
                    RequestedTime = req.Time,
                    FilterSummary = filterSummary,
                    Status = violated.Count == 0
                        ? RequestFulfillmentStatus.Fulfilled
                        : RequestFulfillmentStatus.NotFulfilledSchedulingConstraint,
                    MatchingSlotCount = matchingSlots.Count,
                    FulfilledSlotCount = violated.Count == 0 ? matchingSlots.Count : 0,
                    Reason = excludeReason
                });
                continue;
            }

            // Include request: verify strictly against final assignments
            List<MassSlot> fulfilledSlots = matchingSlots
                .Where(IsLectorAssignedToSlot)
                .ToList();

            if (fulfilledSlots.Count > 0)
            {
                List<string> descriptions = fulfilledSlots
                    .Select(s => $"{s.DayNameIndonesian} {s.Date:yyyy-MM-dd} {s.Time} ({s.MassType})")
                    .ToList();
                string reason = fulfilledSlots.Count == 1
                    ? $"Fulfilled: '{req.LectorName}' (priority '{priorityLabel}') assigned to {descriptions[0]}."
                    : $"Fulfilled on {fulfilledSlots.Count} of {matchingSlots.Count} matching slot(s): {string.Join(", ", descriptions)}.";

                reports.Add(new RequestFulfillmentReport
                {
                    SourceRowNumber = req.SourceRowNumber,
                    RequestId = req.RequestId,
                    LectorId = req.LectorId,
                    LectorName = req.LectorName,
                    Mode = req.Mode,
                    Priority = req.Priority,
                    PriorityLabel = priorityLabel,
                    RequestedDate = req.SpecificDate,
                    RequestedTime = req.Time,
                    FilterSummary = filterSummary,
                    Status = RequestFulfillmentStatus.Fulfilled,
                    MatchingSlotCount = matchingSlots.Count,
                    FulfilledSlotCount = fulfilledSlots.Count,
                    AssignedSlotDescriptions = descriptions,
                    Reason = reason
                });
                continue;
            }

            // Not fulfilled: classify exact cause
            // 1. Hard eligibility restrictions (OnLeave / Unexcused / Excused targeting Mingguan)
            if (lector.SedangCuti || lector.Eligibility == LectorAttendanceEligibility.OnLeave)
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledHardEligibility,
                    $"Not fulfilled: '{req.LectorName}' is on leave (sedang_cuti = Ya; hard eligibility restriction)."));
                continue;
            }

            if (lector.Eligibility == LectorAttendanceEligibility.Unexcused)
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledHardEligibility,
                    $"Not fulfilled: '{req.LectorName}' has Unexcused TB attendance (0 duties allowed; hard eligibility restriction)."));
                continue;
            }

            if (matchingSlots.Count == 0)
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    0,
                    RequestFulfillmentStatus.NotFulfilledSchedulingConstraint,
                    $"Not fulfilled: no Mass slot in the selected cycle ({cycleStart:yyyy-MM-dd} to {cycleEnd:yyyy-MM-dd}) matches {filterSummary}."));
                continue;
            }

            if (lector.Eligibility == LectorAttendanceEligibility.Excused &&
                matchingSlots.All(s => s.MassType == MassType.Mingguan))
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledHardEligibility,
                    $"Not fulfilled: '{req.LectorName}' is Excused from TB monthly meeting and ineligible for Weekly Mass (max_mingguan = 0; hard eligibility restriction)."));
                continue;
            }

            // Filter to Mass types the lector is eligible for (e.g., Daily only for Excused)
            List<MassSlot> eligibleTypeSlots = matchingSlots
                .Where(s => s.MassType == MassType.Harian || lector.MaxMingguan is null or > 0)
                .ToList();

            // 2. General Availability restriction
            List<MassSlot> availabilitySlots = eligibleTypeSlots
                .Where(s => lector.GeneralAvailability.IsAvailableForSlot(s, periodMapping))
                .ToList();

            if (availabilitySlots.Count == 0)
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledSchedulingConstraint,
                    $"Not fulfilled: target slot(s) ({filterSummary}) are outside '{req.LectorName}'s General Availability on the 'Lectors' sheet."));
                continue;
            }

            // 3. Hard 'exclude' restriction
            List<MassSlot> nonExcludedSlots = availabilitySlots
                .Where(s => !specificExcludedPairs.Contains((lector.LectorId, s.SlotId)))
                .ToList();

            if (nonExcludedSlots.Count == 0)
            {
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledSchedulingConstraint,
                    $"Not fulfilled: target slot(s) ({filterSummary}) are blocked by a hard 'exclude' request for '{req.LectorName}'."));
                continue;
            }

            // 4. Evaluate whether any non-excluded slot was feasible vs blocked by a hard scheduling constraint
            var constraintReasons = new List<string>();
            var feasibleUnselectedSlots = new List<MassSlot>();

            foreach (MassSlot slot in nonExcludedSlots)
            {
                if (slot.MassType == MassType.Harian)
                {
                    if (HasDailySpacingConflict(dailyDatesByLector[lector.LectorId], slot.Date))
                    {
                        constraintReasons.Add("Daily Mass consecutive-day spacing restriction (|d1 - d2| <= 1)");
                        continue;
                    }

                    if (lector.MaxHarian.HasValue && dailyCountByLector[lector.LectorId] >= lector.MaxHarian.Value)
                    {
                        constraintReasons.Add($"Daily Mass cap reached (max_harian = {lector.MaxHarian.Value})");
                        continue;
                    }

                    feasibleUnselectedSlots.Add(slot);
                }
                else
                {
                    DateOnly weekendKey = GetWeeklyMassWeekendKey(slot);
                    if (assignedWeeklyLectorsByWeekend.TryGetValue(weekendKey, out HashSet<int>? weekendSet) &&
                        weekendSet.Contains(lector.LectorId))
                    {
                        constraintReasons.Add("Weekly Mass max-1-per-week restriction (already assigned that weekend)");
                        continue;
                    }

                    if (weeklyUnfilledReasonBySlot.ContainsKey(slot.SlotId))
                    {
                        constraintReasons.Add("Weekly Mass gender pairing restriction (Laki-laki + Laki-laki disallowed)");
                        continue;
                    }

                    if (lector.Gender == LectorGender.LakiLaki &&
                        weeklyAssignedLectorsBySlot.TryGetValue(slot.SlotId, out List<int>? assignedList) &&
                        assignedList.Count == 2)
                    {
                        bool hasAssignedMale = assignedList.Any(id => lectorsById[id].Gender == LectorGender.LakiLaki);
                        if (hasAssignedMale)
                        {
                            // Another Laki-laki took the single male position; check if they had >= include score or if feasible
                            feasibleUnselectedSlots.Add(slot);
                            continue;
                        }
                    }

                    feasibleUnselectedSlots.Add(slot);
                }
            }

            if (feasibleUnselectedSlots.Count == 0)
            {
                string distinctReasons = string.Join("; ", constraintReasons.Distinct(StringComparer.Ordinal));
                reports.Add(BuildUnfulfilledReport(
                    req,
                    priorityLabel,
                    filterSummary,
                    matchingSlots.Count,
                    RequestFulfillmentStatus.NotFulfilledSchedulingConstraint,
                    $"Not fulfilled due to scheduling constraint ({distinctReasons})."));
                continue;
            }

            // 5. Feasible slot(s) existed, but another lector was selected due to competing priorities or optimization
            MassSlot sampleSlot = feasibleUnselectedSlots[0];
            string occupantDescription = DescribeSlotOccupants(
                sampleSlot,
                lectorsById,
                dailyAssignedLectorBySlot,
                weeklyAssignedLectorsBySlot,
                includeScores);

            reports.Add(BuildUnfulfilledReport(
                req,
                priorityLabel,
                filterSummary,
                matchingSlots.Count,
                RequestFulfillmentStatus.NotSelectedDueToOptimization,
                $"Not selected despite being feasible (priority '{priorityLabel}'): {sampleSlot.DayNameIndonesian} {sampleSlot.Date:yyyy-MM-dd} {sampleSlot.Time} was assigned to {occupantDescription} due to competing priorities or optimization."));
        }

        return reports;
    }

    private static RequestFulfillmentReport BuildUnfulfilledReport(
        LectorRequest req,
        string priorityLabel,
        string filterSummary,
        int matchingSlotCount,
        RequestFulfillmentStatus status,
        string reason) => new()
        {
            SourceRowNumber = req.SourceRowNumber,
            RequestId = req.RequestId,
            LectorId = req.LectorId,
            LectorName = req.LectorName,
            Mode = req.Mode,
            Priority = req.Priority,
            PriorityLabel = priorityLabel,
            RequestedDate = req.SpecificDate,
            RequestedTime = req.Time,
            FilterSummary = filterSummary,
            Status = status,
            MatchingSlotCount = matchingSlotCount,
            FulfilledSlotCount = 0,
            Reason = reason
        };

    private static string DescribeSlotOccupants(
        MassSlot slot,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, List<int>> weeklyAssignedLectorsBySlot,
        Dictionary<(int LectorId, int SlotId), int> includeScores)
    {
        if (slot.MassType == MassType.Harian)
        {
            if (dailyAssignedLectorBySlot.TryGetValue(slot.SlotId, out int assignedId))
            {
                string name = lectorsById[assignedId].Name;
                int score = includeScores.TryGetValue((assignedId, slot.SlotId), out int sc) ? sc : 0;
                return score > 0 ? $"'{name}' (include score {score})" : $"'{name}'";
            }

            return "(unfilled)";
        }

        if (weeklyAssignedLectorsBySlot.TryGetValue(slot.SlotId, out List<int>? ids) && ids.Count > 0)
        {
            return string.Join(" & ", ids.Select(id =>
            {
                string name = lectorsById[id].Name;
                int score = includeScores.TryGetValue((id, slot.SlotId), out int sc) ? sc : 0;
                return score > 0 ? $"'{name}' (include score {score})" : $"'{name}'";
            }));
        }

        return "(unfilled)";
    }

    private static string FormatRequestFilterSummary(LectorRequest req)
    {
        var parts = new List<string>();
        if (req.MassType.HasValue)
        {
            parts.Add(req.MassType.Value.ToString().ToLowerInvariant());
        }

        if (req.SpecificDate.HasValue)
        {
            parts.Add(req.SpecificDate.Value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }

        if (req.DayOfWeek.HasValue)
        {
            parts.Add(MassSlotGenerator.GetIndonesianDayName(req.DayOfWeek.Value));
        }

        if (req.TimePeriod.HasValue)
        {
            parts.Add(MassTimePeriodMapping.ToCanonicalToken(req.TimePeriod.Value));
        }

        if (!string.IsNullOrWhiteSpace(req.Time))
        {
            parts.Add(req.Time);
        }

        if (req.DateStart.HasValue || req.DateEnd.HasValue)
        {
            string start = req.DateStart?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "...";
            string end = req.DateEnd?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "...";
            parts.Add($"{start}..{end}");
        }

        if (req.WeekStart.HasValue || req.WeekEnd.HasValue)
        {
            string start = req.WeekStart?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "...";
            string end = req.WeekEnd?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "...";
            parts.Add($"W{start}..W{end}");
        }

        return parts.Count > 0 ? string.Join(", ", parts) : "all slots";
    }

    private static List<FlowEdge>[] CreateFlowGraph(int nodeCount)
    {
        var graph = new List<FlowEdge>[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            graph[i] = [];
        }

        return graph;
    }

    private static void AddFlowEdge(List<FlowEdge>[] graph, int from, int to, int capacity, long cost)
    {
        var forward = new FlowEdge(to, graph[to].Count, capacity, cost);
        var reverse = new FlowEdge(from, graph[from].Count, 0, -cost);
        graph[from].Add(forward);
        graph[to].Add(reverse);
    }

    private static (int TotalFlow, long TotalCost) RunMinCostMaxFlow(List<FlowEdge>[] graph, int source, int sink)
    {
        int nodeCount = graph.Length;
        long[] dist = new long[nodeCount];
        int[] parentNode = new int[nodeCount];
        int[] parentEdgeIdx = new int[nodeCount];
        bool[] inQueue = new bool[nodeCount];
        var queue = new Queue<int>(nodeCount);
        int totalFlow = 0;
        long totalCost = 0;

        while (true)
        {
            Array.Fill(dist, long.MaxValue);
            Array.Fill(parentNode, -1);
            Array.Fill(parentEdgeIdx, -1);
            Array.Fill(inQueue, false);

            dist[source] = 0;
            queue.Clear();
            queue.Enqueue(source);
            inQueue[source] = true;

            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                inQueue[u] = false;

                List<FlowEdge> edges = graph[u];
                for (int ei = 0; ei < edges.Count; ei++)
                {
                    FlowEdge e = edges[ei];
                    if (e.Capacity <= 0)
                    {
                        continue;
                    }

                    long nextDist = dist[u] + e.Cost;
                    if (nextDist < dist[e.To])
                    {
                        dist[e.To] = nextDist;
                        parentNode[e.To] = u;
                        parentEdgeIdx[e.To] = ei;

                        if (!inQueue[e.To])
                        {
                            queue.Enqueue(e.To);
                            inQueue[e.To] = true;
                        }
                    }
                }
            }

            if (dist[sink] == long.MaxValue)
            {
                break;
            }

            totalFlow++;
            totalCost += dist[sink];

            int curr = sink;
            while (curr != source)
            {
                int prev = parentNode[curr];
                int edgeIdx = parentEdgeIdx[curr];
                FlowEdge forward = graph[prev][edgeIdx];
                FlowEdge reverse = graph[curr][forward.ReverseIndex];
                forward.Capacity -= 1;
                reverse.Capacity += 1;
                curr = prev;
            }
        }

        return (totalFlow, totalCost);
    }

    private sealed class FlowEdge(int to, int reverseIndex, int capacity, long cost)
    {
        public int To { get; } = to;
        public int ReverseIndex { get; } = reverseIndex;
        public int Capacity { get; set; } = capacity;
        public long Cost { get; } = cost;
    }
}
