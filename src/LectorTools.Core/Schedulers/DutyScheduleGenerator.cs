using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Deterministic two-phase automated duty scheduler implementing Section 3 of the Lector Tools specification.
/// Phase 1 satisfies minimum quotas (min_harian = 1, min_mingguan = 1 for attended lectors) via
/// minimum-cost maximum-flow bipartite matching so tight constraints are never starved by greedy picks.
/// Phase 2 fills remaining open Daily and Weekly slots using constrained-slot-first ordering with
/// preference-first, load-balanced, same-day-avoiding, deterministic tie-breaking.
/// </summary>
public sealed class DutyScheduleGenerator : IScheduleGenerator
{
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

        List<LectorProfile> attendedLectors = lectors
            .Where(l => l.Eligibility == LectorAttendanceEligibility.Attended)
            .ToList();
        List<LectorProfile> excusedLectors = lectors
            .Where(l => l.Eligibility == LectorAttendanceEligibility.Excused)
            .ToList();
        int unexcusedCount = lectors.Count(l => l.Eligibility == LectorAttendanceEligibility.Unexcused);

        // Pre-compute hard exclusions (General Availability + Specific 'exclude' requests)
        // and summed include preference scores (only for eligible slots)
        var excludedPairs = new HashSet<(int LectorId, int SlotId)>();
        var includeScores = new Dictionary<(int LectorId, int SlotId), int>();
        var includeMatchCounts = new Dictionary<(int LectorId, int SlotId), int>();

        Dictionary<int, List<LectorRequest>> requestsByLector = validation.Requests
            .GroupBy(r => r.LectorId)
            .ToDictionary(g => g.Key, g => g.ToList());

        foreach (LectorProfile lector in lectors)
        {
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
        var assignedDatesByLector = lectors.ToDictionary(l => l.LectorId, _ => new HashSet<DateOnly>());

        int GetIncludeScore(int lectorId, int slotId) =>
            includeScores.TryGetValue((lectorId, slotId), out int score) ? score : 0;

        // =========================================================================
        // PHASE 1A: Minimum Quota Fulfillment — Daily Mass (min_harian = 1)
        // =========================================================================
        List<(int LectorId, int SlotId)> phase1DailyMatches = SolvePhase1Matching(
            attendedLectors,
            dailySlots,
            slotCapacity: 1,
            excludedPairs,
            includeScores,
            assignedDatesByLector);

        foreach ((int lectorId, int slotId) in phase1DailyMatches)
        {
            dailyAssignedLectorBySlot[slotId] = lectorId;
            dailyCountByLector[lectorId]++;
            MassSlot slot = dailySlots.First(s => s.SlotId == slotId);
            assignedDatesByLector[lectorId].Add(slot.Date);
        }

        // =========================================================================
        // PHASE 1B: Minimum Quota Fulfillment — Weekly Mass (min_mingguan = 1)
        // =========================================================================
        List<(int LectorId, int SlotId)> phase1WeeklyMatches = SolvePhase1Matching(
            attendedLectors,
            weeklySlots,
            slotCapacity: 2,
            excludedPairs,
            includeScores,
            assignedDatesByLector);

        foreach ((int lectorId, int slotId) in phase1WeeklyMatches)
        {
            weeklyAssignedLectorsBySlot[slotId].Add(lectorId);
            weeklyCountByLector[lectorId]++;
            MassSlot slot = weeklySlots.First(s => s.SlotId == slotId);
            assignedDatesByLector[lectorId].Add(slot.Date);
        }

        // Report any attended lector whose minimum quota still could not be met due to shared bottlenecks
        foreach (LectorProfile lector in attendedLectors)
        {
            if (dailyCountByLector[lector.LectorId] < lector.MinHarian && !blockedFromAllDaily.Contains(lector.LectorId))
            {
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.QuotaNotMet,
                    $"Could not satisfy min_harian = 1 for attended lector '{lector.Name}' due to competing exclusions or slot scarcity."));
            }

            if (weeklyCountByLector[lector.LectorId] < lector.MinMingguan && !blockedFromAllWeekly.Contains(lector.LectorId))
            {
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.QuotaNotMet,
                    $"Could not satisfy min_mingguan = 1 for attended lector '{lector.Name}' due to competing exclusions or slot scarcity."));
            }
        }

        // =========================================================================
        // PHASE 2A: Overflow Distribution — Open Daily Mass Slots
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
            // Pick the most-constrained remaining Daily slot first (fewest eligible candidates, then chronological SlotId)
            MassSlot? nextSlot = null;
            List<LectorProfile>? nextCandidates = null;

            foreach (MassSlot slot in remainingDailySlots)
            {
                List<LectorProfile> candidates = dailyEligiblePool
                    .Where(l =>
                        !excludedPairs.Contains((l.LectorId, slot.SlotId)) &&
                        (!l.MaxHarian.HasValue || dailyCountByLector[l.LectorId] < l.MaxHarian.Value))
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
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.UnfilledSlot,
                    $"Daily Mass slot {nextSlot!.DayNameIndonesian} {nextSlot.Date:yyyy-MM-dd} {nextSlot.Time} (Week {nextSlot.Week}) has no eligible lector and was left blank."));
                continue;
            }

            LectorProfile chosen = nextCandidates
                .OrderByDescending(l => GetIncludeScore(l.LectorId, nextSlot!.SlotId))
                .ThenBy(l => dailyCountByLector[l.LectorId])
                .ThenBy(l => dailyCountByLector[l.LectorId] + weeklyCountByLector[l.LectorId])
                .ThenBy(l => assignedDatesByLector[l.LectorId].Contains(nextSlot!.Date) ? 1 : 0)
                .ThenBy(l => l.LectorId)
                .First();

            dailyAssignedLectorBySlot[nextSlot!.SlotId] = chosen.LectorId;
            dailyCountByLector[chosen.LectorId]++;
            assignedDatesByLector[chosen.LectorId].Add(nextSlot.Date);
        }

        // =========================================================================
        // PHASE 2B: Overflow Distribution — Open Weekly Mass Positions (lector_1 != lector_2)
        // =========================================================================
        List<MassSlot> openWeeklySlots = weeklySlots
            .Where(s => weeklyAssignedLectorsBySlot[s.SlotId].Count < 2)
            .ToList();

        while (openWeeklySlots.Count > 0)
        {
            // Pick the most-constrained open Weekly slot first
            MassSlot? nextSlot = null;
            List<LectorProfile>? nextCandidates = null;

            foreach (MassSlot slot in openWeeklySlots)
            {
                List<int> alreadyInSlot = weeklyAssignedLectorsBySlot[slot.SlotId];
                List<LectorProfile> candidates = attendedLectors
                    .Where(l =>
                        !excludedPairs.Contains((l.LectorId, slot.SlotId)) &&
                        !alreadyInSlot.Contains(l.LectorId))
                    .ToList();

                if (nextSlot is null ||
                    candidates.Count < nextCandidates!.Count ||
                    (candidates.Count == nextCandidates.Count && slot.SlotId < nextSlot.SlotId))
                {
                    nextSlot = slot;
                    nextCandidates = candidates;
                }
            }

            if (nextCandidates!.Count == 0)
            {
                int assignedCount = weeklyAssignedLectorsBySlot[nextSlot!.SlotId].Count;
                int missingCount = 2 - assignedCount;
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.UnfilledSlot,
                    $"Weekly Mass slot {nextSlot.DayNameIndonesian} {nextSlot.Date:yyyy-MM-dd} {nextSlot.Time} (Week {nextSlot.Week}) has {missingCount} unfilled position(s) due to insufficient distinct eligible lectors."));
                openWeeklySlots.Remove(nextSlot);
                continue;
            }

            LectorProfile chosen = nextCandidates
                .OrderByDescending(l => GetIncludeScore(l.LectorId, nextSlot!.SlotId))
                .ThenBy(l => weeklyCountByLector[l.LectorId])
                .ThenBy(l => dailyCountByLector[l.LectorId] + weeklyCountByLector[l.LectorId])
                .ThenBy(l => assignedDatesByLector[l.LectorId].Contains(nextSlot!.Date) ? 1 : 0)
                .ThenBy(l => l.LectorId)
                .First();

            weeklyAssignedLectorsBySlot[nextSlot!.SlotId].Add(chosen.LectorId);
            weeklyCountByLector[chosen.LectorId]++;
            assignedDatesByLector[chosen.LectorId].Add(nextSlot.Date);

            if (weeklyAssignedLectorsBySlot[nextSlot.SlotId].Count >= 2)
            {
                openWeeklySlots.Remove(nextSlot);
            }
        }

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
            ValidatedLectors = lectors,
            ValidatedRequests = validation.Requests,
            HasSpecificRequestFlagColumn = input.HasSpecificRequestFlagColumn ||
                input.LectorRows.Any(r => !string.IsNullOrWhiteSpace(r.HasSpecificRequest)),
            TotalLectors = lectors.Count,
            AttendedLectorCount = attendedLectors.Count,
            ExcusedLectorCount = excusedLectors.Count,
            UnexcusedLectorCount = unexcusedCount,
            TotalRequestCount = validation.Requests.Count
        };
    }

    /// <summary>
    /// Solves maximum-cardinality, maximum-preference-weight bipartite matching via
    /// successive shortest augmenting paths (SPFA min-cost max-flow).
    /// Each lector has capacity 1 and each (lector, slot) edge has capacity 1, which guarantees
    /// distinct lectors even when slotCapacity == 2 (Weekly Mass).
    /// </summary>
    private static List<(int LectorId, int SlotId)> SolvePhase1Matching(
        IReadOnlyList<LectorProfile> attendedLectors,
        IReadOnlyList<MassSlot> slots,
        int slotCapacity,
        HashSet<(int LectorId, int SlotId)> excludedPairs,
        Dictionary<(int LectorId, int SlotId), int> includeScores,
        Dictionary<int, HashSet<DateOnly>> existingDatesByLector)
    {
        if (attendedLectors.Count == 0 || slots.Count == 0)
        {
            return [];
        }

        int lectorCount = attendedLectors.Count;
        int slotCount = slots.Count;
        int source = 0;
        int firstLectorNode = 1;
        int firstSlotNode = firstLectorNode + lectorCount;
        int sink = firstSlotNode + slotCount;
        int nodeCount = sink + 1;

        var graph = new List<FlowEdge>[nodeCount];
        for (int i = 0; i < nodeCount; i++)
        {
            graph[i] = [];
        }

        void AddEdge(int from, int to, int capacity, long cost)
        {
            var forward = new FlowEdge(to, graph[to].Count, capacity, cost);
            var reverse = new FlowEdge(from, graph[from].Count, 0, -cost);
            graph[from].Add(forward);
            graph[to].Add(reverse);
        }

        // Source -> Attended Lector (cap 1, cost 0)
        for (int li = 0; li < lectorCount; li++)
        {
            AddEdge(source, firstLectorNode + li, capacity: 1, cost: 0);
        }

        // Attended Lector -> Eligible Slot (cap 1, cost = -includeScore * 1_000_000 + sameDayPenalty + deterministicSlotTieBreak)
        const long ScoreScale = 1_000_000L;
        const long SameDayPenalty = 100_000L;

        for (int li = 0; li < lectorCount; li++)
        {
            LectorProfile lector = attendedLectors[li];
            int lectorNode = firstLectorNode + li;
            HashSet<DateOnly> existingDates = existingDatesByLector[lector.LectorId];

            for (int si = 0; si < slotCount; si++)
            {
                MassSlot slot = slots[si];
                if (excludedPairs.Contains((lector.LectorId, slot.SlotId)))
                {
                    continue;
                }

                int includeScore = includeScores.TryGetValue((lector.LectorId, slot.SlotId), out int sc) ? sc : 0;
                long sameDayCost = existingDates.Contains(slot.Date) ? SameDayPenalty : 0L;
                long cost = (-includeScore * ScoreScale) + sameDayCost + si;

                AddEdge(lectorNode, firstSlotNode + si, capacity: 1, cost: cost);
            }
        }

        // Slot -> Sink (cap = slotCapacity, cost 0)
        for (int si = 0; si < slotCount; si++)
        {
            AddEdge(firstSlotNode + si, sink, capacity: slotCapacity, cost: 0);
        }

        // Successive Shortest Augmenting Path (SPFA)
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

            // Augment 1 unit of flow along shortest path from source to sink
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

        var matches = new List<(int LectorId, int SlotId)>();
        for (int li = 0; li < lectorCount; li++)
        {
            int lectorNode = firstLectorNode + li;
            foreach (FlowEdge edge in graph[lectorNode])
            {
                if (edge.To >= firstSlotNode && edge.To < sink && edge.Capacity == 0)
                {
                    int si = edge.To - firstSlotNode;
                    matches.Add((attendedLectors[li].LectorId, slots[si].SlotId));
                    break;
                }
            }
        }

        return matches;
    }

    private sealed class FlowEdge(int to, int reverseIndex, int capacity, long cost)
    {
        public int To { get; } = to;
        public int ReverseIndex { get; } = reverseIndex;
        public int Capacity { get; set; } = capacity;
        public long Cost { get; } = cost;
    }
}
