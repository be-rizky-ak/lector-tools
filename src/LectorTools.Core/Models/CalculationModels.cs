namespace LectorTools.Core.Models;

/// <summary>
/// Auditable per-slot calculation breakdown explaining how every point or penalty was derived.
/// </summary>
public sealed class SlotCalculationDetail
{
    public required int SourceRowNumber { get; init; }
    public required string Day { get; init; }
    public required DateOnly Date { get; init; }
    public required string Time { get; init; }
    public required string AssignedLector { get; init; }
    public bool IsAssignedSpecialGroupIgnored { get; init; }
    public required SlotOutcomeType OutcomeType { get; init; }
    public required string OutcomeDescription { get; init; }
    public required int AssignedPoints { get; init; }
    public string? SecondaryLector { get; init; }
    public bool IsSecondarySpecialGroupIgnored { get; init; }
    public int SecondaryPoints { get; init; }
    public string? Notes { get; init; }
    public required NormalizedSlotRecord SourceRecord { get; init; }
}

/// <summary>
/// Aggregated monthly LOM point summary for a single active lector.
/// </summary>
public sealed class LectorSummaryRow
{
    public required int Rank { get; init; }
    public required string Lector { get; init; }
    public required int PresentPoints { get; init; }
    public required int SwapPoints { get; init; }
    public required int SubstitutePoints { get; init; }

    /// <summary>
    /// Total empty/unfilled/no-attendance penalties (0 or negative, e.g., -2).
    /// </summary>
    public required int EmptyPenalty { get; init; }

    public required int CoverageBonus { get; init; }
    public required int TotalPoints { get; init; }
    public bool IsHighestScore { get; init; }
    public bool IsLowestScore { get; init; }
    public bool HasNegativeScore => TotalPoints < 0;
}

/// <summary>
/// Complete LOM calculation output containing validation status, ranked lector summaries,
/// per-slot calculation details, and preserved source records for auditing and export.
/// </summary>
public sealed class LomCalculationResult
{
    public required bool IsValid { get; init; }
    public IReadOnlyList<ValidationError> ValidationErrors { get; init; } = [];
    public IReadOnlyList<LectorSummaryRow> Summaries { get; init; } = [];
    public IReadOnlyList<SlotCalculationDetail> Details { get; init; } = [];
    public IReadOnlyList<NormalizedSlotRecord> NormalizedSourceRecords { get; init; } = [];
    public IReadOnlyList<RawSlotImportRow> RawRows { get; init; } = [];
    public IReadOnlyList<string> ExtraColumnHeaders { get; init; } = [];
    public bool HasCoveredByColumn { get; init; }
    public int TotalRecordCount { get; init; }
    public int ActiveUniqueLectorCount { get; init; }
    public string? SourceFilePath { get; init; }
    public string? WorksheetName { get; init; }
}
