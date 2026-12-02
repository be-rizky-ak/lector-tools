namespace LectorTools.Core.Models;

/// <summary>
/// Represents a raw row imported from a spreadsheet or CSV prior to validation and normalization.
/// </summary>
public sealed class RawSlotImportRow
{
    public required int SourceRowNumber { get; init; }
    public string? Day { get; init; }
    public string? Date { get; init; }
    public string? Time { get; init; }
    public string? Lector { get; init; }
    public string? IsPresent { get; init; }
    public string? SwapWith { get; init; }
    public string? Substitute { get; init; }
    public string? EmptySlot { get; init; }
    public string? CoveredBy { get; init; }

    /// <summary>
    /// Free-text notes preserved unmodified from the source file.
    /// </summary>
    public string? Notes { get; init; }

    /// <summary>
    /// Additional unrecognized columns preserved unmodified from the source file.
    /// </summary>
    public IReadOnlyDictionary<string, string> ExtraColumns { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>
/// Represents a batch of raw attendance rows imported from an .xlsx worksheet or .csv file.
/// </summary>
public sealed class SlotImportBatch
{
    public string? SourceFilePath { get; init; }
    public string? WorksheetName { get; init; }
    public IReadOnlyList<RawSlotImportRow> Rows { get; init; } = [];
    public IReadOnlyList<string> ExtraColumnHeaders { get; init; } = [];
    public IReadOnlyList<string> MissingRequiredHeaders { get; init; } = [];
    public IReadOnlyList<string> HeaderErrors { get; init; } = [];
    public bool HasCoveredByColumn { get; init; }
}
