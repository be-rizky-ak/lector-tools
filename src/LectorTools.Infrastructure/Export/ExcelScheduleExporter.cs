using System.Globalization;
using ClosedXML.Excel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Infrastructure.Export;

/// <summary>
/// Exports a generated duty schedule to a 4-sheet Excel workbook (.xlsx):
/// 1. schedule_harian
/// 2. schedule_mingguan
/// 3. checklist_harian (directly importable by Module A / LOM Calculator)
/// 4. checklist_mingguan (2 rows per Weekly Mass slot; directly importable by Module A / LOM Calculator)
/// </summary>
public sealed class ExcelScheduleExporter : IScheduleExporter
{
    public const string ScheduleHarianSheetName = "schedule_harian";
    public const string ScheduleMingguanSheetName = "schedule_mingguan";
    public const string ChecklistHarianSheetName = "checklist_harian";
    public const string ChecklistMingguanSheetName = "checklist_mingguan";

    private static readonly XLColor HeaderBackground = XLColor.FromHtml("#D9E2F3");
    private static readonly XLColor HeaderForeground = XLColor.FromHtml("#1F2937");
    private static readonly XLColor HeaderBorder = XLColor.FromHtml("#9CA3AF");
    private static readonly XLColor UnfilledCellFill = XLColor.FromHtml("#FEF3C7");

    public async Task ExportAsync(
        ScheduleGenerationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);

        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Cannot export an invalid schedule generation result. Resolve all validation errors first.");
        }

        ExportPathGuard.EnsureNotOverwritingSource(result.SourceFilePath, destinationFilePath);
        string fullDestPath = Path.GetFullPath(destinationFilePath);

        await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            string? directory = Path.GetDirectoryName(fullDestPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using var workbook = new XLWorkbook();

            BuildScheduleHarianSheet(workbook.Worksheets.Add(ScheduleHarianSheetName), result);
            cancellationToken.ThrowIfCancellationRequested();

            BuildScheduleMingguanSheet(workbook.Worksheets.Add(ScheduleMingguanSheetName), result);
            cancellationToken.ThrowIfCancellationRequested();

            BuildChecklistHarianSheet(workbook.Worksheets.Add(ChecklistHarianSheetName), result);
            cancellationToken.ThrowIfCancellationRequested();

            BuildChecklistMingguanSheet(workbook.Worksheets.Add(ChecklistMingguanSheetName), result);
            cancellationToken.ThrowIfCancellationRequested();

            workbook.SaveAs(fullDestPath);
        }, cancellationToken);
    }

    private const double ReadingTitleMinWidth = 48.0;
    private const double ReadingTitleMaxWidth = 65.0;

    private static void BuildScheduleHarianSheet(IXLWorksheet ws, ScheduleGenerationResult result)
    {
        string[] headers = ["day", "date", "time", "lector", "reading_title"];
        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (DailyScheduleAssignment item in result.DailyAssignments)
        {
            ws.Cell(rowIdx, 1).Value = item.Slot.DayNameIndonesian;
            WriteFormattedDateCell(ws.Cell(rowIdx, 2), item.Slot.Date);
            WriteFormattedTimeCell(ws.Cell(rowIdx, 3), item.Slot.Time);

            IXLCell lectorCell = ws.Cell(rowIdx, 4);
            lectorCell.Value = item.LectorName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(item.LectorName))
            {
                lectorCell.Style.Fill.BackgroundColor = UnfilledCellFill;
            }

            WriteReadingTitleCell(ws.Cell(rowIdx, 5), item.ReadingTitle);
            ws.Range(rowIdx, 1, rowIdx, 5).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            rowIdx++;
        }

        FinalizeWorksheetLayout(
            ws,
            headers.Length,
            Math.Max(1, rowIdx - 1),
            [12.0, 14.0, 10.0, 22.0, ReadingTitleMinWidth],
            maxWidth: ReadingTitleMaxWidth);

        ApplyMultilineRowHeights(ws, 2, rowIdx - 1, 5, ws.Column(5).Width);
    }

    private static void BuildScheduleMingguanSheet(IXLWorksheet ws, ScheduleGenerationResult result)
    {
        string[] headers = ["day", "date", "time", "lector_1", "lector_2", "reading_title"];
        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (WeeklyScheduleAssignment item in result.WeeklyAssignments)
        {
            ws.Cell(rowIdx, 1).Value = item.Slot.DayNameIndonesian;
            WriteFormattedDateCell(ws.Cell(rowIdx, 2), item.Slot.Date);
            WriteFormattedTimeCell(ws.Cell(rowIdx, 3), item.Slot.Time);

            IXLCell l1Cell = ws.Cell(rowIdx, 4);
            l1Cell.Value = item.Lector1Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(item.Lector1Name))
            {
                l1Cell.Style.Fill.BackgroundColor = UnfilledCellFill;
            }

            IXLCell l2Cell = ws.Cell(rowIdx, 5);
            l2Cell.Value = item.Lector2Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(item.Lector2Name))
            {
                l2Cell.Style.Fill.BackgroundColor = UnfilledCellFill;
            }

            WriteReadingTitleCell(ws.Cell(rowIdx, 6), item.ReadingTitle);
            ws.Range(rowIdx, 1, rowIdx, 6).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
            rowIdx++;
        }

        FinalizeWorksheetLayout(
            ws,
            headers.Length,
            Math.Max(1, rowIdx - 1),
            [12.0, 14.0, 10.0, 22.0, 22.0, ReadingTitleMinWidth],
            maxWidth: ReadingTitleMaxWidth);

        ApplyMultilineRowHeights(ws, 2, rowIdx - 1, 6, ws.Column(6).Width);
    }

    private static void BuildChecklistHarianSheet(IXLWorksheet ws, ScheduleGenerationResult result)
    {
        string[] headers = ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"];
        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (DailyScheduleAssignment item in result.DailyAssignments)
        {
            WriteChecklistRow(ws, rowIdx++, item.Slot, item.LectorName);
        }

        FinalizeWorksheetLayout(
            ws,
            headers.Length,
            Math.Max(1, rowIdx - 1),
            [12.0, 14.0, 10.0, 22.0, 11.0, 15.0, 15.0, 15.0, 28.0]);
    }

    private static void BuildChecklistMingguanSheet(IXLWorksheet ws, ScheduleGenerationResult result)
    {
        string[] headers = ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"];
        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (WeeklyScheduleAssignment item in result.WeeklyAssignments)
        {
            WriteChecklistRow(ws, rowIdx++, item.Slot, item.Lector1Name);
            WriteChecklistRow(ws, rowIdx++, item.Slot, item.Lector2Name);
        }

        FinalizeWorksheetLayout(
            ws,
            headers.Length,
            Math.Max(1, rowIdx - 1),
            [12.0, 14.0, 10.0, 22.0, 11.0, 15.0, 15.0, 15.0, 28.0]);
    }

    private static void WriteChecklistRow(IXLWorksheet ws, int rowIdx, MassSlot slot, string? lectorName)
    {
        ws.Cell(rowIdx, 1).Value = slot.DayNameIndonesian;
        WriteFormattedDateCell(ws.Cell(rowIdx, 2), slot.Date);
        WriteFormattedTimeCell(ws.Cell(rowIdx, 3), slot.Time);

        IXLCell lectorCell = ws.Cell(rowIdx, 4);
        lectorCell.Value = lectorName ?? string.Empty;
        if (string.IsNullOrWhiteSpace(lectorName))
        {
            lectorCell.Style.Fill.BackgroundColor = UnfilledCellFill;
        }

        ws.Cell(rowIdx, 5).Value = string.Empty; // present
        ws.Cell(rowIdx, 6).Value = string.Empty; // swap
        ws.Cell(rowIdx, 7).Value = string.Empty; // substituted
        ws.Cell(rowIdx, 8).Value = string.Empty; // empty
        ws.Cell(rowIdx, 9).Value = string.Empty; // notes
    }

    private static void WriteHeaderRow(IXLWorksheet ws, IReadOnlyList<string> headers)
    {
        for (int i = 0; i < headers.Count; i++)
        {
            IXLCell cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = HeaderForeground;
            cell.Style.Fill.BackgroundColor = HeaderBackground;
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.BottomBorderColor = HeaderBorder;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }

        ws.Row(1).Height = 24;
    }

    private static void WriteFormattedDateCell(IXLCell cell, DateOnly date)
    {
        cell.Value = date.ToDateTime(TimeOnly.MinValue);
        cell.Style.DateFormat.Format = "yyyy-MM-dd";
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static void WriteFormattedTimeCell(IXLCell cell, string normalizedTime)
    {
        if (TimeOnly.TryParseExact(
                normalizedTime,
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out TimeOnly parsed))
        {
            cell.Value = parsed.ToTimeSpan();
            cell.Style.DateFormat.Format = "HH:mm";
        }
        else
        {
            cell.Value = normalizedTime;
        }

        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
    }

    private static void WriteReadingTitleCell(IXLCell cell, string? readingTitle)
    {
        string normalized = string.IsNullOrWhiteSpace(readingTitle)
            ? string.Empty
            : readingTitle.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        cell.Value = normalized;
        cell.Style.Alignment.WrapText = true;
        cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
    }

    private static void ApplyMultilineRowHeights(
        IXLWorksheet ws,
        int firstDataRow,
        int lastDataRow,
        int readingTitleColumn,
        double columnWidth)
    {
        for (int r = firstDataRow; r <= lastDataRow; r++)
        {
            string text = ws.Cell(r, readingTitleColumn).GetString();
            ws.Row(r).Height = CalculateMultilineRowHeight(text, columnWidth);
        }
    }

    internal static double CalculateMultilineRowHeight(string? text, double columnWidth)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 20.0;
        }

        int effectiveCharsPerLine = Math.Max(20, (int)Math.Floor(columnWidth - 4.0));
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        int totalVisualLines = 0;

        foreach (string line in normalized.Split('\n'))
        {
            totalVisualLines += Math.Max(1, (int)Math.Ceiling(line.Length / (double)effectiveCharsPerLine));
        }

        return Math.Max(20.0, totalVisualLines * 15.0 + 8.0);
    }

    private static void FinalizeWorksheetLayout(
        IXLWorksheet ws,
        int columnCount,
        int lastRow,
        double[] minWidths,
        double maxWidth = 55.0)
    {
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, lastRow, columnCount).SetAutoFilter();

        for (int col = 1; col <= columnCount; col++)
        {
            double minWidth = col - 1 < minWidths.Length ? minWidths[col - 1] : 10.0;
            IXLColumn xlColumn = ws.Column(col);
            try
            {
                xlColumn.AdjustToContents(1, lastRow, minWidth, maxWidth);
                xlColumn.Width = Math.Clamp(xlColumn.Width + 2.0, minWidth, maxWidth);
            }
            catch
            {
                int maxChars = (int)Math.Ceiling(minWidth);
                for (int r = 1; r <= lastRow; r++)
                {
                    string text = ws.Cell(r, col).GetFormattedString();
                    foreach (string line in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
                    {
                        if (line.Length > maxChars)
                        {
                            maxChars = line.Length;
                        }
                    }
                }

                xlColumn.Width = Math.Clamp(maxChars * 1.15 + 4.0, minWidth, maxWidth);
            }
        }
    }
}
