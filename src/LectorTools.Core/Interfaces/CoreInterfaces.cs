using LectorTools.Core.Models;

namespace LectorTools.Core.Interfaces;

/// <summary>
/// Reads raw attendance records from an external file format (.xlsx or .csv).
/// </summary>
public interface IAttendanceReader
{
    /// <summary>
    /// Reads attendance rows from the specified file.
    /// </summary>
    Task<SlotImportBatch> ReadAsync(
        string filePath,
        string? worksheetName = null,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Provides worksheet discovery for multi-sheet workbook formats (.xlsx).
/// </summary>
public interface IWorkbookAttendanceReader : IAttendanceReader
{
    Task<IReadOnlyList<string>> GetWorksheetNamesAsync(
        string filePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates and normalizes imported attendance rows into canonical slot records.
/// </summary>
public interface ILomRecordValidator
{
    SlotValidationResult Validate(SlotImportBatch batch);
}

/// <summary>
/// Calculates LOM point summaries and per-slot breakdowns from imported attendance data.
/// </summary>
public interface ILomCalculator
{
    LomCalculationResult Calculate(
        SlotImportBatch batch,
        AppSettings? settings = null,
        LomSortOrder? sortOrder = null);

    IReadOnlyList<LectorSummaryRow> SortSummaries(
        IEnumerable<LectorSummaryRow> summaries,
        LomSortOrder sortOrder);
}

/// <summary>
/// Exports a validated LOM calculation report to a target file.
/// </summary>
public interface IReportExporter
{
    Task ExportAsync(
        LomCalculationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Generates a standardized downloadable LOM attendance Excel template (.xlsx).
/// </summary>
public interface ILomTemplateGenerator
{
    Task GenerateTemplateAsync(
        string destinationFilePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads and saves local application settings.
/// </summary>
public interface ISettingsService
{
    string SettingsFilePath { get; }

    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

/// <summary>
/// Validates and normalizes imported scheduler input tables ('Lectors' and 'Requests').
/// </summary>
public interface ISchedulerInputValidator
{
    ScheduleValidationResult Validate(ScheduleInputBatch batch);
}

/// <summary>
/// Generates a standardized downloadable scheduler input Excel template (.xlsx).
/// </summary>
public interface ISchedulerTemplateGenerator
{
    Task GenerateTemplateAsync(
        string destinationFilePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads normalized 'Lectors' and 'Requests' input tables from a scheduler Excel workbook (.xlsx).
/// </summary>
public interface ISchedulerInputReader
{
    Task<ScheduleInputBatch> ReadAsync(
        string filePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Exports a generated duty schedule to a 4-sheet Excel workbook (.xlsx)
/// containing schedule_harian, schedule_mingguan, checklist_harian, and checklist_mingguan.
/// </summary>
public interface IScheduleExporter
{
    Task ExportAsync(
        ScheduleGenerationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Loads the normalized offline Indonesian Catholic liturgical reading database.
/// </summary>
public interface ILiturgicalReadingRepository
{
    LiturgicalDatabase LoadDatabase();
}

/// <summary>
/// Resolves Indonesian Catholic liturgical readings (Scripture references and titles only)
/// for a given Mass date and MassType (including Saturday Vigil mapping and solemnity overrides).
/// </summary>
public interface ILiturgicalReadingService
{
    LiturgicalReadingResolution ResolveReading(DateOnly massDate, MassType massType);
}
