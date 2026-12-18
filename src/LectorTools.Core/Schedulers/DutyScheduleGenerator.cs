using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Deterministic automated duty scheduler enforcing:
/// 1. Monthly meeting eligibility, quotas, General Availability, and hard Specific 'exclude' requests.
/// 2. Weekly Mass max 1 assignment per lector per scheduling week (liturgical weekend: Saturday Vigil + Sunday combined)
///    with 2 distinct lectors per Weekly Mass slot, solved globally via Min-Cost Max-Flow with convex fairness costs.
/// 3. Daily Mass non-consecutive-day spacing (no same-day and no consecutive-day Daily Mass duties, i.e., |d1 - d2| &lt;= 1 blocked)
///    with Phase 1 Min-Cost Max-Flow for min_harian = 1, Phase 2 constrained-slot-first assignment with 1-step augmenting
///    reassignment, and integrated convex workload balancing.
/// 4. Separate Daily and Weekly workload balance metrics and explicit warnings for any unavoidable imbalance or infeasibility.
/// </summary>
public sealed class DutyScheduleGenerator : IScheduleGenerator
{
    // Optimization cost hierarchy (strictly ordered to prevent priority inversions and long overflow):
    // Priority 4 (Minimum Quotas) > Priority 5 (Include Preferences) > Priority 6 (Convex Fairness) > Cross-type same-day > Priority 7 (Deterministic tie-break)
    private const long QuotaBonus = 1_000_000_000_000L;
    private const long IncludeScoreWeight = 10_000_000L;
    private const long FairnessStepWeight = 1_000_000L;
    private const long SameDayCrossTypePenalty = 10_000L;
    private const long LectorTieBreakScale = 1_000L;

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

    public ScheduleGenerationResult Generate(
        ScheduleInputBatch input,
        ScheduleCycleConfig cycleConfig)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(cycleConfig);

        ScheduleValidationResult validation = _validator.Validate(input);
        if (!validation.IsValid)
        {
            return new ScheduleGenerationResult
            {
                SourceFilePath = input.SourceFilePath,
                CycleConfig = cycleConfig,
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
        if (attendedLectors.Count > totalWeeklyPositions)
        {
            warnings.Add(new ScheduleWarning(
                ScheduleWarningCategory.InsufficientSlots,
                $"Minimum Weekly Mass quota demand ({attendedLectors.Count} attended lectors) exceeds available Weekly Mass positions ({totalWeeklyPositions})."));
        }

        // Per-weekend Weekly Mass capacity check under the hard max-1-per-lector-per-week rule
        foreach (IGrouping<DateOnly, MassSlot> weekendGroup in weeklySlots
            .GroupBy(GetWeeklyMassWeekendKey)
            .OrderBy(g => g.Key))
        {
            List<MassSlot> weekendSlots = weekendGroup.ToList();
            int requiredPositions = weekendSlots.Count * 2;
            int eligibleCount = attendedLectors.Count(l =>
                weekendSlots.Any(s => !excludedPairs.Contains((l.LectorId, s.SlotId))));

            if (eligibleCount < requiredPositions)
            {
                int displayWeek = weekendSlots.Min(s => s.Week);
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.InsufficientSlots,
                    $"Weekly Mass weekend ending {weekendGroup.Key:yyyy-MM-dd} (Week {displayWeek}) requires {requiredPositions} lector positions ({weekendSlots.Count} slots x 2 distinct lectors), but only {eligibleCount} eligible attended lector(s) are available under the max-1 Weekly Mass per lector per week rule."));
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
        // =========================================================================
        List<(int LectorId, int SlotId)> phase1DailyMatches = SolveDailyPhase1Matching(
            attendedLectors,
            dailySlots,
            excludedPairs,
            includeScores);

        foreach ((int lectorId, int slotId) in phase1DailyMatches)
        {
            dailyAssignedLectorBySlot[slotId] = lectorId;
            dailyCountByLector[lectorId]++;
            dailyDatesByLector[lectorId].Add(dailySlotById[slotId].Date);
        }

        // =========================================================================
        // PHASE 2A: Daily Mass Overflow Distribution (Hard Spacing + Convex Fairness)
        // =========================================================================
        List<LectorProfile> dailyEligiblePool = attendedLectors
            .Concat(excusedLectors)
            .OrderBy(l => l.LectorId)
            .ToList();

        List<MassSlot> remainingDailySlots = dailySlots
            .Where(s => !dailyAssignedLectorBySlot.ContainsKey(s.SlotId))
            .ToList();

        while (remainingDailySlots.Count > 0)
        {
            // Pick the most-constrained remaining Daily slot first (fewest spacing-valid candidates, then SlotId)
            MassSlot? nextSlot = null;
            List<LectorProfile>? nextCandidates = null;

            foreach (MassSlot slot in remainingDailySlots)
            {
                List<LectorProfile> candidates = dailyEligiblePool
                    .Where(l => CanAssignDailySlot(l, slot))
                    .ToList();

                if (nextSlot is null ||
                    candidates.Count < nextCandidates!.Count ||
                    (candidates.Count == nextCandidates.Count && slot.SlotId < nextSlot.SlotId))
                {
                    nextSlot = slot;
                    nextCandidates = candidates;
                }
            }

            remainingDailySlots.Remove(nextSlot!);

            if (nextCandidates!.Count == 0)
            {
                // Attempt a 1-step spacing-valid augmenting reassignment before leaving the slot unfilled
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
                    CanAssignDailySlot);

                if (!augmented)
                {
                    bool anyIgnoringSpacing = dailyEligiblePool.Any(l =>
                        !excludedPairs.Contains((l.LectorId, nextSlot!.SlotId)) &&
                        (!l.MaxHarian.HasValue || dailyCountByLector[l.LectorId] < l.MaxHarian.Value));

                    string reason = anyIgnoringSpacing
                        ? "all otherwise-eligible lectors are already assigned on the same or an adjacent calendar day (Daily Mass consecutive-day spacing rule)"
                        : "no eligible lector is available within exclusions and attendance caps";

                    warnings.Add(new ScheduleWarning(
                        ScheduleWarningCategory.UnfilledSlot,
                        $"Daily Mass slot {nextSlot!.DayNameIndonesian} {nextSlot.Date:yyyy-MM-dd} {nextSlot.Time} (Week {nextSlot.Week}) could not be filled ({reason}) and was left blank."));
                }

                continue;
            }

            LectorProfile chosen = nextCandidates
                .OrderBy(l =>
                    (-GetIncludeScore(l.LectorId, nextSlot!.SlotId) * IncludeScoreWeight) +
                    (FairnessStepWeight * dailyCountByLector[l.LectorId]) +
                    (LectorTieBreakScale * l.LectorId))
                .First();

            dailyAssignedLectorBySlot[nextSlot!.SlotId] = chosen.LectorId;
            dailyCountByLector[chosen.LectorId]++;
            dailyDatesByLector[chosen.LectorId].Add(nextSlot.Date);
        }

        // Integrated bounded convex fairness pass for Daily Mass (preserves all hard constraints & include scores)
        RebalanceDailyWorkload(
            dailySlots,
            dailyEligiblePool,
            lectorsById,
            dailyAssignedLectorBySlot,
            dailyCountByLector,
            dailyDatesByLector,
            excludedPairs,
            GetIncludeScore);

        // =========================================================================
        // WEEKLY MASS SOLVER: Unified Global Min-Cost Max-Flow
        // Enforces hard max-1 Weekly Mass per lector per liturgical weekend,
        // 2 distinct lectors per slot, min_mingguan = 1 priority, include priorities,
        // convex escalating workload fairness, and deterministic tie-breaking.
        // =========================================================================
        List<(int LectorId, int SlotId)> weeklyMatches = SolveWeeklyMinCostMaxFlow(
            attendedLectors,
            weeklySlots,
            excludedPairs,
            includeScores,
            dailyDatesByLector);

        foreach ((int lectorId, int slotId) in weeklyMatches)
        {
            weeklyAssignedLectorsBySlot[slotId].Add(lectorId);
            weeklyCountByLector[lectorId]++;
        }

        foreach (MassSlot slot in weeklySlots)
        {
            int assignedCount = weeklyAssignedLectorsBySlot[slot.SlotId].Count;
            if (assignedCount < 2)
            {
                int missingCount = 2 - assignedCount;
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.UnfilledSlot,
                    $"Weekly Mass slot {slot.DayNameIndonesian} {slot.Date:yyyy-MM-dd} {slot.Time} (Week {slot.Week}) has {missingCount} unfilled position(s) due to insufficient eligible lectors under the max-1 Weekly Mass per lector per week and distinct-lector rules."));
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
                    $"Could not satisfy min_mingguan = 1 for attended lector '{lector.Name}' due to competing exclusions, max-1/week restrictions, or slot scarcity."));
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
                Lector1PreferenceScore = l1Score,
                Lector2Id = l2Id,
                Lector2Name = l2Name,
                Lector2PreferenceScore = l2Score,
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

        return new ScheduleGenerationResult
        {
            SourceFilePath = input.SourceFilePath,
            CycleConfig = cycleConfig,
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
        Func<LectorProfile, MassSlot, bool> canAssignDailySlot)
    {
        MassSlot? bestOtherSlot = null;
        LectorProfile? bestReplacement = null;
        long bestCost = long.MaxValue;

        foreach (KeyValuePair<int, int> assigned in dailyAssignedLectorBySlot.OrderBy(kv => kv.Key))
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
                long candidateCost =
                    (-totalScoreDelta * IncludeScoreWeight) +
                    (FairnessStepWeight * dailyCountByLector[replacement.LectorId]) +
                    (LectorTieBreakScale * replacement.LectorId) +
                    otherSlot.SlotId;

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

    private static void RebalanceDailyWorkload(
        IReadOnlyList<MassSlot> dailySlots,
        IReadOnlyList<LectorProfile> dailyEligiblePool,
        Dictionary<int, LectorProfile> lectorsById,
        Dictionary<int, int> dailyAssignedLectorBySlot,
        Dictionary<int, int> dailyCountByLector,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Func<int, int, int> getIncludeScore)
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

                    bool isBetter =
                        bestSlot is null ||
                        gap > bestCountGap ||
                        (gap == bestCountGap && scoreDelta > bestScoreDelta) ||
                        (gap == bestCountGap && scoreDelta == bestScoreDelta && slot.SlotId < bestSlot.SlotId) ||
                        (gap == bestCountGap && scoreDelta == bestScoreDelta && slot.SlotId == bestSlot.SlotId && toId < bestToId);

                    if (isBetter)
                    {
                        bestSlot = slot;
                        bestFromId = fromId;
                        bestToId = toId;
                        bestCountGap = gap;
                        bestScoreDelta = scoreDelta;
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
    /// Phase 1A for Daily Mass: maximum-cardinality, maximum-preference-weight bipartite matching
    /// (SPFA min-cost max-flow) assigning at most 1 Daily Mass per attended lector to fulfill min_harian = 1.
    /// </summary>
    private static List<(int LectorId, int SlotId)> SolveDailyPhase1Matching(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> dailySlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores)
    {
        if (attendedLectors.Count == 0 || dailySlots.Count == 0)
        {
            return [];
        }

        int lectorCount = attendedLectors.Count;
        int slotCount = dailySlots.Count;
        int source = 0;
        int firstLectorNode = 1;
        int firstSlotNode = firstLectorNode + lectorCount;
        int sink = firstSlotNode + slotCount;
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
                long cost = (-includeScore * IncludeScoreWeight) + (li * LectorTieBreakScale) + si;
                AddFlowEdge(graph, lectorNode, firstSlotNode + si, capacity: 1, cost: cost);
            }
        }

        for (int si = 0; si < slotCount; si++)
        {
            AddFlowEdge(graph, firstSlotNode + si, sink, capacity: 1, cost: 0);
        }

        RunMinCostMaxFlow(graph, source, sink);

        var matches = new List<(int LectorId, int SlotId)>();
        for (int li = 0; li < lectorCount; li++)
        {
            int lectorNode = firstLectorNode + li;
            foreach (FlowEdge edge in graph[lectorNode])
            {
                if (edge.To >= firstSlotNode && edge.To < sink && edge.Capacity == 0)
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
    /// Unified global Min-Cost Max-Flow solver for Weekly Mass across all weeks in the cycle.
    /// Graph topology:
    ///   Source --(convex parallel edges k=0..W-1)--&gt; LectorNode(l)
    ///          --(cap 1, cost 0)--&gt; LectorWeekendNode(l, w)
    ///          --(cap 1, include/tie-break cost)--&gt; SlotNode(s)
    ///          --(cap 2, cost 0)--&gt; Sink
    /// Guarantees:
    /// - At most 1 Weekly Mass assignment per lector per liturgical weekend (Saturday Vigil + Sunday combined)
    /// - 2 distinct lectors per Weekly Mass slot
    /// - Maximum possible filled Weekly positions and maximum min_mingguan = 1 fulfillment
    /// - Convex escalating marginal cost per additional Weekly duty (natural even workload distribution)
    /// - Deterministic tie-breaking by LectorId and chronological SlotId.
    /// </summary>
    private static List<(int LectorId, int SlotId)> SolveWeeklyMinCostMaxFlow(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> weeklySlots,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, HashSet<DateOnly>> dailyDatesByLector)
    {
        if (attendedLectors.Count == 0 || weeklySlots.Count == 0)
        {
            return [];
        }

        List<DateOnly> weekends = weeklySlots
            .Select(GetWeeklyMassWeekendKey)
            .Distinct()
            .OrderBy(d => d)
            .ToList();
        Dictionary<DateOnly, int> weekendIndexByDate = weekends
            .Select((d, idx) => (d, idx))
            .ToDictionary(x => x.d, x => x.idx);

        int lectorCount = attendedLectors.Count;
        int weekendCount = weekends.Count;
        int slotCount = weeklySlots.Count;

        int source = 0;
        int firstLectorNode = 1;
        int firstLectorWeekendNode = firstLectorNode + lectorCount;
        int firstSlotNode = firstLectorWeekendNode + (lectorCount * weekendCount);
        int sink = firstSlotNode + slotCount;
        int nodeCount = sink + 1;

        List<FlowEdge>[] graph = CreateFlowGraph(nodeCount);

        // Source -> LectorNode with convex escalating parallel edges:
        // k = 0 satisfies min_mingguan = 1 (-QuotaBonus);
        // k >= 1 incurs FairnessStepWeight * k marginal cost so duties spread evenly across lectors.
        for (int li = 0; li < lectorCount; li++)
        {
            int lectorNode = firstLectorNode + li;
            for (int k = 0; k < weekendCount; k++)
            {
                long marginalCost = k == 0 ? -QuotaBonus : FairnessStepWeight * k;
                AddFlowEdge(graph, source, lectorNode, capacity: 1, cost: marginalCost);
            }

            // LectorNode -> LectorWeekendNode (cap = 1 enforces max 1 Weekly Mass per lector per week)
            for (int wi = 0; wi < weekendCount; wi++)
            {
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;
                AddFlowEdge(graph, lectorNode, lwNode, capacity: 1, cost: 0);
            }
        }

        // LectorWeekendNode -> Eligible Weekly SlotNode (cap = 1)
        for (int li = 0; li < lectorCount; li++)
        {
            LectorProfile lector = attendedLectors[li];
            HashSet<DateOnly> dailyDates = dailyDatesByLector[lector.LectorId];

            for (int si = 0; si < slotCount; si++)
            {
                MassSlot slot = weeklySlots[si];
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                int wi = weekendIndexByDate[GetWeeklyMassWeekendKey(slot)];
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;

                int includeScore = includeScores.TryGetValue((lector.LectorId, slot.SlotId), out int sc) ? sc : 0;
                long sameDayPenalty = dailyDates.Contains(slot.Date) ? SameDayCrossTypePenalty : 0L;
                long cost = (-includeScore * IncludeScoreWeight) + sameDayPenalty + (li * LectorTieBreakScale) + si;

                AddFlowEdge(graph, lwNode, firstSlotNode + si, capacity: 1, cost: cost);
            }
        }

        // SlotNode -> Sink (cap = 2 for 2 distinct lectors per Weekly Mass)
        for (int si = 0; si < slotCount; si++)
        {
            AddFlowEdge(graph, firstSlotNode + si, sink, capacity: 2, cost: 0);
        }

        RunMinCostMaxFlow(graph, source, sink);

        var matches = new List<(int LectorId, int SlotId)>();
        for (int li = 0; li < lectorCount; li++)
        {
            int lectorId = attendedLectors[li].LectorId;
            for (int wi = 0; wi < weekendCount; wi++)
            {
                int lwNode = firstLectorWeekendNode + (li * weekendCount) + wi;
                foreach (FlowEdge edge in graph[lwNode])
                {
                    if (edge.To >= firstSlotNode && edge.To < sink && edge.Capacity == 0)
                    {
                        int si = edge.To - firstSlotNode;
                        matches.Add((lectorId, weeklySlots[si].SlotId));
                        break;
                    }
                }
            }
        }

        return matches;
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

        if (reasons.Count == 0)
        {
            reasons.Add(massType == MassType.Harian
                ? "Daily Mass consecutive-day spacing and slot distribution constraints"
                : "Weekly Mass max-1-per-week and slot distribution constraints");
        }

        return $"caused by {string.Join(", ", reasons)}";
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

    private static void RunMinCostMaxFlow(List<FlowEdge>[] graph, int source, int sink)
    {
        int nodeCount = graph.Length;
        long[] dist = new long[nodeCount];
        int[] parentNode = new int[nodeCount];
        int[] parentEdgeIdx = new int[nodeCount];
        bool[] inQueue = new bool[nodeCount];
        var queue = new Queue<int>(nodeCount);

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
    }

    private sealed class FlowEdge(int to, int reverseIndex, int capacity, long cost)
    {
        public int To { get; } = to;
        public int ReverseIndex { get; } = reverseIndex;
        public int Capacity { get; set; } = capacity;
        public long Cost { get; } = cost;
    }
}
