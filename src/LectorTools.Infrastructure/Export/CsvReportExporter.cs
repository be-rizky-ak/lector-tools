using System.Globalization;
using System.Text;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Infrastructure.Csv;

namespace LectorTools.Infrastructure.Export;

/// <summary>
/// Exports LOM calculation Summary or Per-Slot Details to UTF-8 encoded .csv files.
/// </summary>
public sealed class CsvReportExporter : IReportExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public Task ExportAsync(
        LomCalculationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default) =>
        ExportSummaryAsync(result, destinationFilePath, cancellationToken);

    public async Task ExportSummaryAsync(
        LomCalculationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ValidateExportRequest(result, destinationFilePath);
        string fullDestPath = Path.GetFullPath(destinationFilePath);

        string? directory = Path.GetDirectoryName(fullDestPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = new FileStream(
            fullDestPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None);
        await using var writer = new StreamWriter(stream, Utf8NoBom);

        await writer.WriteLineAsync(CsvSerializer.FormatLine(
        [
            "Rank",
            "Lector",
            "Present Points",
            "Swap Points",
            "Substitute Points",
            "Empty Penalty",
            "Coverage Bonus",
            "Total Points"
        ]));

        foreach (LectorSummaryRow row in result.Summaries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(CsvSerializer.FormatLine(
            [
                row.Rank.ToString(CultureInfo.InvariantCulture),
                row.Lector,
                row.PresentPoints.ToString(CultureInfo.InvariantCulture),
                row.SwapPoints.ToString(CultureInfo.InvariantCulture),
                row.SubstitutePoints.ToString(CultureInfo.InvariantCulture),
                row.EmptyPenalty.ToString(CultureInfo.InvariantCulture),
                row.CoverageBonus.ToString(CultureInfo.InvariantCulture),
                row.TotalPoints.ToString(CultureInfo.InvariantCulture)
            ]));
        }

        await writer.FlushAsync(cancellationToken);
    }

    public async Task ExportDetailsAsync(
        LomCalculationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ValidateExportRequest(result, destinationFilePath);
        string fullDestPath = Path.GetFullPath(destinationFilePath);

        string? directory = Path.GetDirectoryName(fullDestPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var stream = new FileStream(
            fullDestPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None);
        await using var writer = new StreamWriter(stream, Utf8NoBom);

        await writer.WriteLineAsync(CsvSerializer.FormatLine(
        [
            "Row",
            "Day",
            "Date",
            "Time",
            "Assigned Lector",
            "Outcome / Rule Applied",
            "Assigned Points",
            "Secondary Lector",
            "Secondary Points",
            "Notes"
        ]));

        foreach (SlotCalculationDetail detail in result.Details)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(CsvSerializer.FormatLine(
            [
                detail.SourceRowNumber.ToString(CultureInfo.InvariantCulture),
                detail.Day,
                detail.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                detail.Time,
                detail.AssignedLector,
                detail.OutcomeDescription,
                detail.AssignedPoints.ToString(CultureInfo.InvariantCulture),
                detail.SecondaryLector ?? string.Empty,
                detail.SecondaryLector is not null
                    ? detail.SecondaryPoints.ToString(CultureInfo.InvariantCulture)
                    : string.Empty,
                detail.Notes ?? string.Empty
            ]));
        }

        await writer.FlushAsync(cancellationToken);
    }

    private static void ValidateExportRequest(LomCalculationResult result, string destinationFilePath)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);

        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Cannot export an invalid LOM calculation result. Resolve all validation errors first.");
        }

        ExportPathGuard.EnsureNotOverwritingSource(result.SourceFilePath, destinationFilePath);
    }
}
