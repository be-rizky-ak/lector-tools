using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Core.Calculators;

/// <summary>
/// Pure domain calculator implementing all LOM (Lector of the Month) scoring,
/// special group filtering, per-slot audit tracking, ranking, and sorting rules.
/// </summary>
public sealed class LomCalculator : ILomCalculator
{
    public const int PresentPointsValue = 1;
    public const int SwapIncomingPointsValue = 1;
    public const int SubstituteIncomingPointsValue = 2;
    public const int EmptyPenaltyValue = -1;
    public const int CoverageBonusValue = 3;

    private readonly ILomRecordValidator _validator;

    public LomCalculator(ILomRecordValidator? validator = null)
    {
        _validator = validator ?? new LomRecordValidator();
    }

    public LomCalculationResult Calculate(
        SlotImportBatch batch,
        AppSettings? settings = null,
        LomSortOrder? sortOrder = null)
    {
        ArgumentNullException.ThrowIfNull(batch);

        AppSettings effectiveSettings = settings ?? new AppSettings();
        LomSortOrder effectiveSort = sortOrder ?? effectiveSettings.DefaultSortOrder;

        SlotValidationResult validation = _validator.Validate(batch);
        if (!validation.IsValid)
        {
            return new LomCalculationResult
            {
                IsValid = false,
                ValidationErrors = validation.Errors,
                Summaries = [],
                Details = [],
                NormalizedSourceRecords = [],
                RawRows = batch.Rows,
                ExtraColumnHeaders = batch.ExtraColumnHeaders,
                HasCoveredByColumn = batch.HasCoveredByColumn,
                TotalRecordCount = batch.Rows.Count,
                ActiveUniqueLectorCount = 0,
                SourceFilePath = batch.SourceFilePath,
                WorksheetName = batch.WorksheetName
            };
        }

        var accumulators = new Dictionary<string, LectorScoreAccumulator>(StringComparer.OrdinalIgnoreCase);
        var details = new List<SlotCalculationDetail>(validation.ValidRecords.Count);

        LectorScoreAccumulator GetOrCreateAccumulator(string lectorName)
        {
            if (!accumulators.TryGetValue(lectorName, out LectorScoreAccumulator? acc))
            {
                acc = new LectorScoreAccumulator(lectorName);
                accumulators[lectorName] = acc;
            }

            return acc;
        }

        foreach (NormalizedSlotRecord record in validation.ValidRecords)
        {
            string? resolvedSecondaryLector = record.SecondaryLector ??
                (record.Outcome == SlotOutcomeType.EmptyCovered && !string.IsNullOrWhiteSpace(record.EmptySlot)
                    ? record.EmptySlot
                    : null);

            bool assignedIgnored = effectiveSettings.ShouldIgnoreIdentity(record.Lector);
            bool secondaryIgnored = resolvedSecondaryLector is not null &&
                                    effectiveSettings.ShouldIgnoreIdentity(resolvedSecondaryLector);

            (int rawAssigned, int rawSecondary, string baseDescription) = record.Outcome switch
            {
                SlotOutcomeType.Present => (
                    PresentPointsValue,
                    0,
                    "Present"),
                SlotOutcomeType.Swap => (
                    0,
                    SwapIncomingPointsValue,
                    $"Swap (Tukar) with {resolvedSecondaryLector}"),
                SlotOutcomeType.Substitute => (
                    0,
                    SubstituteIncomingPointsValue,
                    $"Substitute (Ganti) by {resolvedSecondaryLector}"),
                SlotOutcomeType.EmptyUnfilled => (
                    EmptyPenaltyValue,
                    0,
                    "Empty Slot (Unfilled)"),
                SlotOutcomeType.EmptyCovered => (
                    EmptyPenaltyValue,
                    CoverageBonusValue,
                    $"Empty Slot (Covered by {resolvedSecondaryLector})"),
                SlotOutcomeType.NoAttendance => (
                    EmptyPenaltyValue,
                    0,
                    "No Attendance / Blank Status"),
                _ => throw new InvalidOperationException($"Unsupported slot outcome '{record.Outcome}'.")
            };

            int appliedAssigned = assignedIgnored ? 0 : rawAssigned;
            int appliedSecondary = (resolvedSecondaryLector is null || secondaryIgnored) ? 0 : rawSecondary;

            if (!assignedIgnored)
            {
                LectorScoreAccumulator assignedAcc = GetOrCreateAccumulator(record.Lector);
                switch (record.Outcome)
                {
                    case SlotOutcomeType.Present:
                        assignedAcc.PresentPoints += appliedAssigned;
                        break;
                    case SlotOutcomeType.EmptyUnfilled:
                    case SlotOutcomeType.EmptyCovered:
                    case SlotOutcomeType.NoAttendance:
                        assignedAcc.EmptyPenalty += appliedAssigned;
                        break;
                }
            }

            if (resolvedSecondaryLector is not null && !secondaryIgnored)
            {
                LectorScoreAccumulator secondaryAcc = GetOrCreateAccumulator(resolvedSecondaryLector);
                switch (record.Outcome)
                {
                    case SlotOutcomeType.Swap:
                        secondaryAcc.SwapPoints += appliedSecondary;
                        break;
                    case SlotOutcomeType.Substitute:
                        secondaryAcc.SubstitutePoints += appliedSecondary;
                        break;
                    case SlotOutcomeType.EmptyCovered:
                        secondaryAcc.CoverageBonus += appliedSecondary;
                        break;
                }
            }

            string outcomeDescription = BuildOutcomeDescription(
                baseDescription,
                assignedIgnored,
                resolvedSecondaryLector is not null,
                secondaryIgnored);

            details.Add(new SlotCalculationDetail
            {
                SourceRowNumber = record.SourceRowNumber,
                Day = record.Day,
                Date = record.Date,
                Time = record.Time,
                AssignedLector = record.Lector,
                IsAssignedSpecialGroupIgnored = assignedIgnored,
                OutcomeType = record.Outcome,
                OutcomeDescription = outcomeDescription,
                AssignedPoints = appliedAssigned,
                SecondaryLector = resolvedSecondaryLector,
                IsSecondarySpecialGroupIgnored = secondaryIgnored,
                SecondaryPoints = appliedSecondary,
                Notes = record.Notes,
                SourceRecord = record
            });
        }

        IReadOnlyList<LectorSummaryRow> rankedSummaries = BuildRankedSummaries(accumulators.Values);
        IReadOnlyList<LectorSummaryRow> sortedSummaries = SortSummaries(rankedSummaries, effectiveSort);

        return new LomCalculationResult
        {
            IsValid = true,
            ValidationErrors = [],
            Summaries = sortedSummaries,
            Details = details,
            NormalizedSourceRecords = validation.ValidRecords,
            RawRows = batch.Rows,
            ExtraColumnHeaders = batch.ExtraColumnHeaders,
            HasCoveredByColumn = batch.HasCoveredByColumn,
            TotalRecordCount = validation.ValidRecords.Count,
            ActiveUniqueLectorCount = rankedSummaries.Count,
            SourceFilePath = batch.SourceFilePath,
            WorksheetName = batch.WorksheetName
        };
    }

    public IReadOnlyList<LectorSummaryRow> SortSummaries(
        IEnumerable<LectorSummaryRow> summaries,
        LomSortOrder sortOrder)
    {
        ArgumentNullException.ThrowIfNull(summaries);

        return sortOrder switch
        {
            LomSortOrder.LectorAlphabetical => summaries
                .OrderBy(s => s.Lector, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(s => s.TotalPoints)
                .ToList(),
            LomSortOrder.TotalPointsAscending => summaries
                .OrderBy(s => s.TotalPoints)
                .ThenBy(s => s.Lector, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            _ => summaries
                .OrderByDescending(s => s.TotalPoints)
                .ThenBy(s => s.Lector, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    private static IReadOnlyList<LectorSummaryRow> BuildRankedSummaries(
        IEnumerable<LectorScoreAccumulator> accumulators)
    {
        var ordered = accumulators
            .OrderByDescending(a => a.TotalPoints)
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (ordered.Count == 0)
        {
            return [];
        }

        int maxScore = ordered[0].TotalPoints;
        int minScore = ordered[^1].TotalPoints;
        bool hasSpread = ordered.Count > 1 && maxScore > minScore;

        var rows = new List<LectorSummaryRow>(ordered.Count);
        int currentRank = 1;

        for (int i = 0; i < ordered.Count; i++)
        {
            LectorScoreAccumulator acc = ordered[i];
            if (i > 0 && acc.TotalPoints < ordered[i - 1].TotalPoints)
            {
                currentRank = i + 1; // Standard competition ranking (1, 1, 3)
            }

            int total = acc.TotalPoints;
            rows.Add(new LectorSummaryRow
            {
                Rank = currentRank,
                Lector = acc.DisplayName,
                PresentPoints = acc.PresentPoints,
                SwapPoints = acc.SwapPoints,
                SubstitutePoints = acc.SubstitutePoints,
                EmptyPenalty = acc.EmptyPenalty,
                CoverageBonus = acc.CoverageBonus,
                TotalPoints = total,
                IsHighestScore = total == maxScore,
                IsLowestScore = hasSpread && total == minScore
            });
        }

        return rows;
    }

    private static string BuildOutcomeDescription(
        string baseDescription,
        bool assignedIgnored,
        bool hasSecondary,
        bool secondaryIgnored)
    {
        if (assignedIgnored && (!hasSecondary || secondaryIgnored))
        {
            return $"{baseDescription} (Special Group Ignored)";
        }

        if (assignedIgnored)
        {
            return $"{baseDescription} (Assigned Special Group Ignored)";
        }

        if (secondaryIgnored)
        {
            return $"{baseDescription} (Secondary Special Group Ignored)";
        }

        return baseDescription;
    }

    private sealed class LectorScoreAccumulator(string displayName)
    {
        public string DisplayName { get; } = displayName;
        public int PresentPoints { get; set; }
        public int SwapPoints { get; set; }
        public int SubstitutePoints { get; set; }
        public int EmptyPenalty { get; set; }
        public int CoverageBonus { get; set; }
        public int TotalPoints =>
            PresentPoints + SwapPoints + SubstitutePoints + EmptyPenalty + CoverageBonus;
    }
}
