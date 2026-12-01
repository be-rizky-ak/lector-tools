namespace LectorTools.Core.Models;

/// <summary>
/// Validated and normalized attendance slot record ready for LOM point calculation.
/// </summary>
public sealed class NormalizedSlotRecord
{
    public required int SourceRowNumber { get; init; }
    public required string Day { get; init; }
    public required DateOnly Date { get; init; }

    /// <summary>
    /// Normalized 24-hour service time in HH:mm format.
    /// </summary>
    public required string Time { get; init; }

    public required string Lector { get; init; }
    public bool? IsPresent { get; init; }
    public string? SwapWith { get; init; }
    public string? Substitute { get; init; }
    public string? EmptySlot { get; init; }
    public string? CoveredBy { get; init; }

    /// <summary>
    /// Free-text notes preserved unmodified from the source file.
    /// </summary>
    public string? Notes { get; init; }

    public IReadOnlyDictionary<string, string> ExtraColumns { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public required SlotOutcomeType Outcome { get; init; }

    /// <summary>
    /// Resolved incoming lector (for Swap or Substitute) or covering lector (for Covered Empty Slot).
    /// </summary>
    public string? SecondaryLector { get; init; }
}

/// <summary>
/// Source-row-numbered validation error produced during record inspection.
/// </summary>
public sealed record ValidationError(
    int SourceRowNumber,
    string FieldName,
    string Message)
{
    public string FormattedMessage => $"Row {SourceRowNumber}: {Message}";

    public override string ToString() => FormattedMessage;
}

/// <summary>
/// Outcome of validating a batch of imported attendance rows.
/// </summary>
public sealed class SlotValidationResult
{
    public IReadOnlyList<ValidationError> Errors { get; init; } = [];
    public IReadOnlyList<NormalizedSlotRecord> ValidRecords { get; init; } = [];
    public bool IsValid => Errors.Count == 0;
}
