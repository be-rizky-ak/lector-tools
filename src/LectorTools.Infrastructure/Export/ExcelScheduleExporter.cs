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

            ws.Cell(rowIdx, 5).Value = string.Empty; // Reserved for manual scripture reading title entry
            rowIdx++;
        }

        FinalizeWorksheetLayout(ws, headers.Length, Math.Max(1, rowIdx - 1), [12.0, 14.0, 10.0, 22.0, 32.0]);
    }

    private static void BuildScheduleMingguanSheet(IXLWorksheet ws, ScheduleGenerationResult result)
    {
        string[] headers = ["day", "date", "time", "lector_1", "lector_2"];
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

            rowIdx++;
        }

        FinalizeWorksheetLayout(ws, headers.Length, Math.Max(1, rowIdx - 1), [12.0, 14.0, 10.0, 22.0, 22.0]);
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

    private static void FinalizeWorksheetLayout(
        IXLWorksheet ws,
        int columnCount,
        int lastRow,
        double[] minWidths)
    {
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, lastRow, columnCount).SetAutoFilter();

        for (int col = 1; col <= columnCount; col++)
        {
            double minWidth = col - 1 < minWidths.Length ? minWidths[col - 1] : 10.0;
            IXLColumn xlColumn = ws.Column(col);
            try
            {
                xlColumn.AdjustToContents(1, lastRow, minWidth, 55.0);
                xlColumn.Width = Math.Clamp(xlColumn.Width + 2.0, minWidth, 55.0);
            }
            catch
            {
                int maxChars = (int)Math.Ceiling(minWidth);
                for (int r = 1; r <= lastRow; r++)
                {
                    string text = ws.Cell(r, col).GetFormattedString();
                    int firstLineLen = text.Split('\n')[0].Length;
                    if (firstLineLen > maxChars)
                    {
                        maxChars = firstLineLen;
                    }
                }

                xlColumn.Width = Math.Clamp(maxChars * 1.15 + 4.0, minWidth, 55.0);
            }
        }
    }
}
