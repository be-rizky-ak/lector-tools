namespace LectorTools.Core.Models;

/// <summary>
/// Supported sort orders for the LOM Summary table.
/// </summary>
public enum LomSortOrder
{
    TotalPointsDescending = 0,
    TotalPointsAscending = 1,
    LectorAlphabetical = 2
}

/// <summary>
/// Default report export format preference.
/// </summary>
public enum ExportFormatPreference
{
    ExcelXlsx = 0,
    Csv = 1
}

/// <summary>
/// Canonical fields recognized during attendance spreadsheet/CSV header mapping.
/// </summary>
public enum CanonicalSlotField
{
    Day,
    Date,
    Time,
    Lector,
    IsPresent,
    SwapWith,
    Substitute,
    EmptySlot,
    CoveredBy,
    Notes
}

/// <summary>
/// Normalized per-slot attendance outcome used by the LOM scoring engine.
/// </summary>
public enum SlotOutcomeType
{
    Present,
    Swap,
    Substitute,
    EmptyUnfilled,
    EmptyCovered,
    NoAttendance
}
