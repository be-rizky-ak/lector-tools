using System.Globalization;
using ClosedXML.Excel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Infrastructure.Export;

/// <summary>
/// Exports LOM calculation reports as formatted 3-worksheet .xlsx workbooks:
/// 1. Summary, 2. Details, 3. Source Data.
/// </summary>
public sealed class ExcelReportExporter : IReportExporter
{
    private static readonly XLColor HeaderBackground = XLColor.FromHtml("#D9E2F3");
    private static readonly XLColor HeaderForeground = XLColor.FromHtml("#1F2937");
    private static readonly XLColor HeaderBorder = XLColor.FromHtml("#9CA3AF");
    private static readonly XLColor NegativeFill = XLColor.FromHtml("#FCE8E6");
    private static readonly XLColor NegativeText = XLColor.FromHtml("#9C0006");
    private static readonly XLColor TopScoreFill = XLColor.FromHtml("#E6F4EA");
    private static readonly XLColor TopScoreText = XLColor.FromHtml("#137333");
    private static readonly XLColor MutedSpecialGroupText = XLColor.FromHtml("#6B7280");

    public async Task ExportAsync(
        LomCalculationResult result,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);

        if (!result.IsValid)
        {
            throw new InvalidOperationException(
                "Cannot export an invalid LOM calculation result. Resolve all validation errors first.");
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

            BuildSummarySheet(workbook.Worksheets.Add("Summary"), result);
            cancellationToken.ThrowIfCancellationRequested();

            BuildDetailsSheet(workbook.Worksheets.Add("Details"), result);
            cancellationToken.ThrowIfCancellationRequested();

            BuildSourceDataSheet(workbook.Worksheets.Add("Source Data"), result);
            cancellationToken.ThrowIfCancellationRequested();

            workbook.SaveAs(fullDestPath);
        }, cancellationToken);
    }

    private static void BuildSummarySheet(IXLWorksheet ws, LomCalculationResult result)
    {
        string[] headers =
        [
            "Rank",
            "Lector",
            "Present Points",
            "Swap Points",
            "Substitute Points",
            "Empty Penalty",
            "Coverage Bonus",
            "Total Points"
        ];

        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (LectorSummaryRow item in result.Summaries)
        {
            ws.Cell(rowIdx, 1).Value = item.Rank;
            ws.Cell(rowIdx, 2).Value = item.Lector;
            ws.Cell(rowIdx, 3).Value = item.PresentPoints;
            ws.Cell(rowIdx, 4).Value = item.SwapPoints;
            ws.Cell(rowIdx, 5).Value = item.SubstitutePoints;
            ws.Cell(rowIdx, 6).Value = item.EmptyPenalty;
            ws.Cell(rowIdx, 7).Value = item.CoverageBonus;
            ws.Cell(rowIdx, 8).Value = item.TotalPoints;

            ws.Cell(rowIdx, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Cell(rowIdx, 8).Style.Font.Bold = true;

            if (item.EmptyPenalty < 0)
            {
                ApplyNegativeStyle(ws.Cell(rowIdx, 6));
            }

            if (item.TotalPoints < 0)
            {
                ApplyNegativeStyle(ws.Cell(rowIdx, 8));
            }
            else if (item.IsHighestScore)
            {
                ws.Cell(rowIdx, 8).Style.Fill.BackgroundColor = TopScoreFill;
                ws.Cell(rowIdx, 8).Style.Font.FontColor = TopScoreText;
            }

            rowIdx++;
        }

        FinalizeWorksheetLayout(ws, headers.Length, Math.Max(1, rowIdx - 1));
    }

    private static void BuildDetailsSheet(IXLWorksheet ws, LomCalculationResult result)
    {
        string[] headers =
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
        ];

        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (SlotCalculationDetail detail in result.Details)
        {
            ws.Cell(rowIdx, 1).Value = detail.SourceRowNumber;
            ws.Cell(rowIdx, 2).Value = detail.Day;

            WriteFormattedDateCell(ws.Cell(rowIdx, 3), detail.Date);
            WriteFormattedTimeCell(ws.Cell(rowIdx, 4), detail.Time);

            ws.Cell(rowIdx, 5).Value = detail.AssignedLector;
            ws.Cell(rowIdx, 6).Value = detail.OutcomeDescription;
            ws.Cell(rowIdx, 7).Value = detail.AssignedPoints;
            ws.Cell(rowIdx, 8).Value = detail.SecondaryLector ?? string.Empty;

            if (detail.SecondaryLector is not null)
            {
                ws.Cell(rowIdx, 9).Value = detail.SecondaryPoints;
            }
            else
            {
                ws.Cell(rowIdx, 9).Value = string.Empty;
            }

            ws.Cell(rowIdx, 10).Value = detail.Notes ?? string.Empty;

            if (detail.IsAssignedSpecialGroupIgnored)
            {
                ws.Cell(rowIdx, 5).Style.Font.FontColor = MutedSpecialGroupText;
            }

            if (detail.AssignedPoints < 0)
            {
                ApplyNegativeStyle(ws.Cell(rowIdx, 7));
            }

            if (detail.SecondaryPoints < 0)
            {
                ApplyNegativeStyle(ws.Cell(rowIdx, 9));
            }

            rowIdx++;
        }

        FinalizeWorksheetLayout(ws, headers.Length, Math.Max(1, rowIdx - 1));
    }

    private static void BuildSourceDataSheet(IXLWorksheet ws, LomCalculationResult result)
    {
        bool includeCoveredBy = result.HasCoveredByColumn;

        var headers = new List<string>
        {
            "Row",
            "Day",
            "Date",
            "Time",
            "Lector",
            "Is Present",
            "Swap With",
            "Substitute",
            "Empty Slot"
        };

        if (includeCoveredBy)
        {
            headers.Add("Covered By");
        }

        headers.Add("Notes");
        headers.AddRange(result.ExtraColumnHeaders);

        WriteHeaderRow(ws, headers);

        int rowIdx = 2;
        foreach (NormalizedSlotRecord rec in result.NormalizedSourceRecords)
        {
            int col = 1;
            ws.Cell(rowIdx, col++).Value = rec.SourceRowNumber;
            ws.Cell(rowIdx, col++).Value = rec.Day;
            WriteFormattedDateCell(ws.Cell(rowIdx, col++), rec.Date);
            WriteFormattedTimeCell(ws.Cell(rowIdx, col++), rec.Time);
            ws.Cell(rowIdx, col++).Value = rec.Lector;

            ws.Cell(rowIdx, col++).Value = rec.IsPresent switch
            {
                true => "Yes",
                false => "No",
                null => string.Empty
            };

            ws.Cell(rowIdx, col++).Value = rec.SwapWith ?? string.Empty;
            ws.Cell(rowIdx, col++).Value = rec.Substitute ?? string.Empty;
            ws.Cell(rowIdx, col++).Value = rec.EmptySlot ?? string.Empty;

            if (includeCoveredBy)
            {
                ws.Cell(rowIdx, col++).Value = rec.CoveredBy ?? string.Empty;
            }

            ws.Cell(rowIdx, col++).Value = rec.Notes ?? string.Empty;

            foreach (string extraHeader in result.ExtraColumnHeaders)
            {
                string extraVal = rec.ExtraColumns.TryGetValue(extraHeader, out string? v)
                    ? v
                    : string.Empty;
                ws.Cell(rowIdx, col++).Value = extraVal;
            }

            rowIdx++;
        }

        FinalizeWorksheetLayout(ws, headers.Count, Math.Max(1, rowIdx - 1));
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

    private static void ApplyNegativeStyle(IXLCell cell)
    {
        cell.Style.Fill.BackgroundColor = NegativeFill;
        cell.Style.Font.FontColor = NegativeText;
        cell.Style.Font.Bold = true;
    }

    private static void FinalizeWorksheetLayout(IXLWorksheet ws, int columnCount, int lastRow)
    {
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, lastRow, columnCount).SetAutoFilter();

        for (int col = 1; col <= columnCount; col++)
        {
            IXLColumn xlColumn = ws.Column(col);
            try
            {
                xlColumn.AdjustToContents(1, lastRow, 10.0, 55.0);
                xlColumn.Width = Math.Clamp(xlColumn.Width + 2.0, 10.0, 55.0);
            }
            catch
            {
                // Fallback character-based column sizing when headless OS environments lack glyph fonts
                int maxChars = 8;
                for (int r = 1; r <= lastRow; r++)
                {
                    string text = ws.Cell(r, col).GetFormattedString();
                    int firstLineLen = text.Split('\n')[0].Length;
                    if (firstLineLen > maxChars)
                    {
                        maxChars = firstLineLen;
                    }
                }

                xlColumn.Width = Math.Clamp(maxChars * 1.15 + 4.0, 10.0, 55.0);
            }
        }
    }
}
