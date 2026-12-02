using ClosedXML.Excel;
using LectorTools.Core.Interfaces;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Generates a standardized downloadable LOM attendance input template (.xlsx)
/// containing a ready-to-import 'Attendance' worksheet and an 'Instructions' guide worksheet.
/// </summary>
public sealed class ExcelTemplateGenerator : ILomTemplateGenerator
{
    public const string AttendanceSheetName = "Attendance";
    public const string InstructionsSheetName = "Instructions";

    private static readonly XLColor RequiredHeaderBackground = XLColor.FromHtml("#DBEAFE");
    private static readonly XLColor RequiredHeaderForeground = XLColor.FromHtml("#1E3A8A");
    private static readonly XLColor RequiredAccentBorder = XLColor.FromHtml("#2563EB");

    private static readonly XLColor OptionalHeaderBackground = XLColor.FromHtml("#F3F4F6");
    private static readonly XLColor OptionalHeaderForeground = XLColor.FromHtml("#4B5563");
    private static readonly XLColor OptionalHeaderBorder = XLColor.FromHtml("#9CA3AF");

    private static readonly XLColor SectionBannerBackground = XLColor.FromHtml("#1E3A8A");
    private static readonly XLColor SectionBannerForeground = XLColor.White;
    private static readonly XLColor TableHeaderBackground = XLColor.FromHtml("#D9E2F3");
    private static readonly XLColor TableHeaderForeground = XLColor.FromHtml("#1F2937");
    private static readonly XLColor SubtleGridBorder = XLColor.FromHtml("#E5E7EB");
    private static readonly XLColor RequiredBadgeFill = XLColor.FromHtml("#DBEAFE");
    private static readonly XLColor OptionalBadgeFill = XLColor.FromHtml("#F3F4F6");

    private sealed record TemplateColumnSpec(
        string HeaderName,
        bool IsRequired,
        string InputPromptTitle,
        string InputPromptMessage,
        string AcceptedValuesDescription,
        string ScoringBehaviorDescription,
        string ExampleValue,
        double MinWidth);

    private static readonly TemplateColumnSpec[] Columns =
    [
        new(
            HeaderName: "day",
            IsRequired: true,
            InputPromptTitle: "day (Required)",
            InputPromptMessage: "Enter the service day name (e.g., Sunday, Saturday, Minggu, Sabtu).",
            AcceptedValuesDescription: "Non-empty liturgical or calendar day name (e.g., Sunday, Saturday, Minggu, Sabtu).",
            ScoringBehaviorDescription: "Required slot identifier preserved in Details and Source Data.",
            ExampleValue: "Sunday",
            MinWidth: 13.0),
        new(
            HeaderName: "date",
            IsRequired: true,
            InputPromptTitle: "date (Required)",
            InputPromptMessage: "Enter a valid service date formatted as YYYY-MM-DD (e.g., 2026-05-03).",
            AcceptedValuesDescription: "Excel Date cell or text in YYYY-MM-DD, DD/MM/YYYY, or named-month format (e.g., 2026-05-03).",
            ScoringBehaviorDescription: "Required slot date normalized to YYYY-MM-DD.",
            ExampleValue: "2026-05-03",
            MinWidth: 14.0),
        new(
            HeaderName: "time",
            IsRequired: true,
            InputPromptTitle: "time (Required)",
            InputPromptMessage: "Enter the 24-hour service start time as HH:mm (e.g., 07:00, 17:00).",
            AcceptedValuesDescription: "Excel Time cell or 24-hour HH:mm / HH.mm text (e.g., 07:00, 09:00, 17:30).",
            ScoringBehaviorDescription: "Required slot time normalized to 24-hour HH:mm. Multiple Masses on the same date are scored independently.",
            ExampleValue: "07:00",
            MinWidth: 11.0),
        new(
            HeaderName: "lector",
            IsRequired: true,
            InputPromptTitle: "lector (Required)",
            InputPromptMessage: "Enter the single originally scheduled lector name (or configured special group label such as EKA, KRISMA, EPJP).",
            AcceptedValuesDescription: "Single scheduled lector name (e.g., Maria) or configured special group label (EKA, KRISMA, EPJP).",
            ScoringBehaviorDescription: "Receives +1 when present, 0 on swap/substitute, or -1 when absent/empty.",
            ExampleValue: "Maria",
            MinWidth: 18.0),
        new(
            HeaderName: "is_present",
            IsRequired: false,
            InputPromptTitle: "is_present (Optional)",
            InputPromptMessage: "Enter Yes / 1 / Hadir if the assigned lector served, or No / 0 / blank if absent.",
            AcceptedValuesDescription: "Yes, No, true, false, 1, 0, v, Hadir, Tidak, status code T / G / K, or leave blank.",
            ScoringBehaviorDescription: "Yes awards +1 Present Point to the assigned lector. No or blank with no swap/substitute penalizes assigned lector -1.",
            ExampleValue: "Yes",
            MinWidth: 14.0),
        new(
            HeaderName: "swap_with",
            IsRequired: false,
            InputPromptTitle: "swap_with (Optional)",
            InputPromptMessage: "If swapped (Tukar), enter the incoming lector's name (e.g., Andi). Otherwise leave blank.",
            AcceptedValuesDescription: "Single incoming lector name (e.g., Andi), or leave blank.",
            ScoringBehaviorDescription: "Assigned lector receives 0 points; incoming swap lector receives +1 Swap Point.",
            ExampleValue: "Andi",
            MinWidth: 16.0),
        new(
            HeaderName: "substitute",
            IsRequired: false,
            InputPromptTitle: "substitute (Optional)",
            InputPromptMessage: "If substituted (Ganti), enter the incoming lector's name (e.g., Siti). Otherwise leave blank.",
            AcceptedValuesDescription: "Single incoming lector name (e.g., Siti), or leave blank.",
            ScoringBehaviorDescription: "Assigned lector receives 0 points; incoming substitute lector receives +2 Substitute Points.",
            ExampleValue: "Siti",
            MinWidth: 16.0),
        new(
            HeaderName: "empty_slot",
            IsRequired: false,
            InputPromptTitle: "empty_slot (Optional)",
            InputPromptMessage: "If an empty slot was covered, enter ONLY the covering lector's name directly (e.g., Maria) without 'K:'. Leave blank if uncovered.",
            AcceptedValuesDescription: "Covering lector's name directly without 'K:' prefix (e.g., Maria, Andi), or leave blank when uncovered. Do NOT enter 'K: Name' or placeholders like '-' or 'N/A'.",
            ScoringBehaviorDescription: "Named covering lector receives +3 Coverage Bonus and assigned lector receives -1 Empty Penalty. Blank awards no coverage bonus.",
            ExampleValue: "Maria",
            MinWidth: 16.0),
        new(
            HeaderName: "notes",
            IsRequired: false,
            InputPromptTitle: "notes (Optional)",
            InputPromptMessage: "Optional free-text coordinator remarks. Preserved verbatim and never parsed for scoring.",
            AcceptedValuesDescription: "Any free-text remarks, or leave blank.",
            ScoringBehaviorDescription: "Preserved completely unmodified in Details and Source Data; never used to infer swaps, substitutes, or coverage.",
            ExampleValue: "Regular attendance",
            MinWidth: 34.0)
    ];

    public async Task GenerateTemplateAsync(
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);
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

            BuildAttendanceSheet(workbook.Worksheets.Add(AttendanceSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            BuildInstructionsSheet(workbook.Worksheets.Add(InstructionsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            workbook.SaveAs(fullDestPath);
        }, cancellationToken);
    }

    private static void BuildAttendanceSheet(IXLWorksheet ws)
    {
        // Pre-apply date and 24-hour time formatting to columns B and C so new user rows format automatically
        ws.Column(2).Style.DateFormat.Format = "yyyy-MM-dd";
        ws.Column(2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(3).Style.DateFormat.Format = "HH:mm";
        ws.Column(3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        // 1. Formatted Header Row (Row 1) with distinct Required (cols 1-4) vs Optional (cols 5-9) styling
        for (int i = 0; i < Columns.Length; i++)
        {
            TemplateColumnSpec spec = Columns[i];
            int colNum = i + 1;
            IXLCell headerCell = ws.Cell(1, colNum);
            headerCell.Value = spec.HeaderName;
            headerCell.Style.Font.Bold = true;
            headerCell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            headerCell.Style.Alignment.Horizontal = colNum is 2 or 3 or 5
                ? XLAlignmentHorizontalValues.Center
                : XLAlignmentHorizontalValues.Left;
            headerCell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            headerCell.Style.Border.TopBorderColor = OptionalHeaderBorder;
            headerCell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
            headerCell.Style.Border.LeftBorderColor = OptionalHeaderBorder;
            headerCell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            headerCell.Style.Border.RightBorderColor = OptionalHeaderBorder;

            if (spec.IsRequired)
            {
                headerCell.Style.Fill.BackgroundColor = RequiredHeaderBackground;
                headerCell.Style.Font.FontColor = RequiredHeaderForeground;
                headerCell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                headerCell.Style.Border.BottomBorderColor = RequiredAccentBorder;
            }
            else
            {
                headerCell.Style.Fill.BackgroundColor = OptionalHeaderBackground;
                headerCell.Style.Font.FontColor = OptionalHeaderForeground;
                headerCell.Style.Font.Italic = true;
                headerCell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                headerCell.Style.Border.BottomBorderColor = OptionalHeaderBorder;
            }

            // Non-blocking input message prompt explaining Required vs Optional when clicking cells in Excel
            IXLDataValidation prompt = ws.Range(2, colNum, 500, colNum).CreateDataValidation();
            prompt.AllowedValues = XLAllowedValues.AnyValue;
            prompt.ShowInputMessage = true;
            prompt.ShowErrorMessage = false;
            prompt.InputTitle = spec.InputPromptTitle;
            prompt.InputMessage = spec.InputPromptMessage;
        }

        ws.Row(1).Height = 26;

        // 2. Five illustrative valid example rows covering all core LOM scenarios
        WriteExampleRow(
            ws,
            rowNumber: 2,
            day: "Sunday",
            date: new DateOnly(2026, 5, 3),
            time: new TimeOnly(7, 0),
            lector: "Maria",
            isPresent: "Yes",
            swapWith: null,
            substitute: null,
            emptySlot: null,
            notes: "Regular attendance (+1 to Maria)");

        WriteExampleRow(
            ws,
            rowNumber: 3,
            day: "Sunday",
            date: new DateOnly(2026, 5, 3),
            time: new TimeOnly(9, 0),
            lector: "Budi",
            isPresent: "No",
            swapWith: "Andi",
            substitute: null,
            emptySlot: null,
            notes: "Swapped schedule with Andi (+1 to Andi, 0 to Budi)");

        WriteExampleRow(
            ws,
            rowNumber: 4,
            day: "Sunday",
            date: new DateOnly(2026, 5, 3),
            time: new TimeOnly(17, 0),
            lector: "Dedi",
            isPresent: "No",
            swapWith: null,
            substitute: "Siti",
            emptySlot: null,
            notes: "Substituted by Siti (+2 to Siti, 0 to Dedi)");

        WriteExampleRow(
            ws,
            rowNumber: 5,
            day: "Sunday",
            date: new DateOnly(2026, 5, 10),
            time: new TimeOnly(7, 0),
            lector: "Andi",
            isPresent: "No",
            swapWith: null,
            substitute: null,
            emptySlot: "Maria",
            notes: "Empty slot covered by Maria (+3 to Maria, -1 to Andi)");

        WriteExampleRow(
            ws,
            rowNumber: 6,
            day: "Sunday",
            date: new DateOnly(2026, 5, 10),
            time: new TimeOnly(9, 0),
            lector: "Rina",
            isPresent: "No",
            swapWith: null,
            substitute: null,
            emptySlot: null,
            notes: "Absent with no coverage (-1 to Rina)");

        // Structural divider border between Required columns (A-D) and Optional columns (E-I)
        IXLRange dividerRange = ws.Range(1, 4, 6, 4);
        dividerRange.Style.Border.RightBorder = XLBorderStyleValues.Medium;
        dividerRange.Style.Border.RightBorderColor = RequiredAccentBorder;

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 6, Columns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            columnCount: Columns.Length,
            lastRow: 6,
            minWidths: Columns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 55.0);
    }

    private static void WriteExampleRow(
        IXLWorksheet ws,
        int rowNumber,
        string day,
        DateOnly date,
        TimeOnly time,
        string lector,
        string? isPresent,
        string? swapWith,
        string? substitute,
        string? emptySlot,
        string? notes)
    {
        ws.Cell(rowNumber, 1).Value = day;

        IXLCell dateCell = ws.Cell(rowNumber, 2);
        dateCell.Value = date.ToDateTime(TimeOnly.MinValue);
        dateCell.Style.DateFormat.Format = "yyyy-MM-dd";
        dateCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        IXLCell timeCell = ws.Cell(rowNumber, 3);
        timeCell.Value = time.ToTimeSpan();
        timeCell.Style.DateFormat.Format = "HH:mm";
        timeCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        ws.Cell(rowNumber, 4).Value = lector;
        ws.Cell(rowNumber, 5).Value = isPresent ?? string.Empty;
        ws.Cell(rowNumber, 6).Value = swapWith ?? string.Empty;
        ws.Cell(rowNumber, 7).Value = substitute ?? string.Empty;
        ws.Cell(rowNumber, 8).Value = emptySlot ?? string.Empty;
        ws.Cell(rowNumber, 9).Value = notes ?? string.Empty;

        for (int col = 1; col <= Columns.Length; col++)
        {
            IXLCell cell = ws.Cell(rowNumber, col);
            cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.BottomBorderColor = SubtleGridBorder;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }

        ws.Row(rowNumber).Height = 21;
    }

    private static void BuildInstructionsSheet(IXLWorksheet ws)
    {
        // Title Banner
        IXLRange bannerRange = ws.Range(1, 1, 1, 5);
        bannerRange.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — LOM Monthly Attendance Template Guide";
        bannerRange.Style.Fill.BackgroundColor = SectionBannerBackground;
        bannerRange.Style.Font.FontColor = SectionBannerForeground;
        bannerRange.Style.Font.Bold = true;
        bannerRange.Style.Font.FontSize = 13;
        bannerRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        // Quick-Start Workflow
        ws.Cell(3, 1).Value = "Quick-Start Workflow";
        ws.Cell(3, 1).Style.Font.Bold = true;
        ws.Cell(3, 1).Style.Font.FontSize = 11;
        ws.Cell(3, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] steps =
        [
            "1. Open the 'Attendance' worksheet (Tab 1) and review or clear the 5 illustrative example rows (Rows 2-6).",
            "2. Enter one row per scheduled lector slot. Keep the exact Row 1 column headers intact so the file imports directly.",
            "3. Required vs Optional Columns: Columns A-D (blue bold headers, left of the vertical divider) are REQUIRED on every row. Columns E-I (gray italic headers) are OPTIONAL.",
            "4. Save the completed .xlsx workbook, open LOM Calculator in Lector Tools, and click 'Import File (.xlsx / .csv)'.",
            "5. Review the validation status, Summary Ranking, and Per-Slot Calculation Details, then click 'Export Report...'."
        ];

        int row = 4;
        foreach (string step in steps)
        {
            ws.Range(row, 1, row, 5).Merge();
            ws.Cell(row, 1).Value = step;
            ws.Row(row).Height = 20;
            row++;
        }

        // Column Reference Table
        row++;
        ws.Cell(row, 1).Value = "Column Reference & Accepted Values";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] tableHeaders =
        [
            "Column Name",
            "Requirement",
            "Accepted Format & Values",
            "LOM Scoring Rule",
            "Example"
        ];

        for (int c = 0; c < tableHeaders.Length; c++)
        {
            IXLCell th = ws.Cell(row, c + 1);
            th.Value = tableHeaders[c];
            th.Style.Font.Bold = true;
            th.Style.Font.FontColor = TableHeaderForeground;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            th.Style.Border.BottomBorderColor = OptionalHeaderBorder;
            th.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        }

        ws.Row(row).Height = 24;
        row++;

        foreach (TemplateColumnSpec spec in Columns)
        {
            ws.Cell(row, 1).Value = spec.HeaderName;
            ws.Cell(row, 1).Style.Font.Bold = true;

            IXLCell reqCell = ws.Cell(row, 2);
            reqCell.Value = spec.IsRequired ? "Required" : "Optional";
            reqCell.Style.Font.Bold = spec.IsRequired;
            reqCell.Style.Font.Italic = !spec.IsRequired;
            reqCell.Style.Font.FontColor = spec.IsRequired ? RequiredHeaderForeground : OptionalHeaderForeground;
            reqCell.Style.Fill.BackgroundColor = spec.IsRequired ? RequiredBadgeFill : OptionalBadgeFill;
            reqCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 3).Value = spec.AcceptedValuesDescription;
            ws.Cell(row, 3).Style.Alignment.WrapText = true;

            ws.Cell(row, 4).Value = spec.ScoringBehaviorDescription;
            ws.Cell(row, 4).Style.Alignment.WrapText = true;

            ws.Cell(row, 5).Value = spec.ExampleValue;

            for (int c = 1; c <= 5; c++)
            {
                IXLCell cell = ws.Cell(row, c);
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = SubtleGridBorder;
            }

            ws.Row(row).Height = 32;
            row++;
        }

        // Important Input Rules Section
        row++;
        ws.Cell(row, 1).Value = "Important Input Rules";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] rules =
        [
            "• Empty Slot Coverage ('empty_slot'): Write the covering lector's name directly (e.g., 'Maria' or 'Andi') WITHOUT any 'K:' prefix.",
            "• Uncovered / Unfulfilled Slot: Leave 'empty_slot' blank when an absent lector's slot was not covered (assigned lector receives -1; no +3 bonus is awarded).",
            "• Rejected Empty Slot Values: Prefixed values (such as 'K: Andi' or 'Kosong - Maria') and non-name placeholders (such as '-', '?', 'N/A', 'None', or 'Tidak hadir') are rejected during validation.",
            "• One Outcome Per Slot: Do not combine conflicting statuses on the same row (for example, 'is_present = Yes' together with 'swap_with', 'substitute', or 'empty_slot').",
            "• Free-Text Notes ('notes'): Coordinator remarks in 'notes' are preserved verbatim in exported reports and are never parsed to infer attendance, swaps, substitutes, or coverage.",
            "• Special Group Labels: Configured group names (defaulting to EKA, KRISMA, EPJP in Settings) are excluded from individual Summary rankings by default while remaining auditable in Details."
        ];

        foreach (string rule in rules)
        {
            ws.Range(row, 1, row, 5).Merge();
            ws.Cell(row, 1).Value = rule;
            ws.Row(row).Height = 21;
            row++;
        }

        ApplyReadableColumnWidths(
            ws,
            columnCount: 5,
            lastRow: row - 1,
            minWidths: [16.0, 14.0, 48.0, 48.0, 22.0],
            maxWidth: 60.0);
    }

    private static void ApplyReadableColumnWidths(
        IXLWorksheet ws,
        int columnCount,
        int lastRow,
        double[] minWidths,
        double maxWidth)
    {
        for (int col = 1; col <= columnCount; col++)
        {
            double minWidth = col - 1 < minWidths.Length ? minWidths[col - 1] : 12.0;
            IXLColumn xlColumn = ws.Column(col);
            try
            {
                xlColumn.AdjustToContents(1, lastRow, minWidth, maxWidth);
                xlColumn.Width = Math.Clamp(xlColumn.Width + 2.0, minWidth, maxWidth);
            }
            catch
            {
                // Fallback character-based column sizing when headless Linux containers lack TrueType fonts
                int maxChars = (int)Math.Ceiling(minWidth);
                for (int r = 1; r <= lastRow; r++)
                {
                    IXLCell cell = ws.Cell(r, col);
                    if (cell.IsMerged())
                    {
                        continue;
                    }

                    string text = cell.GetFormattedString();
                    int firstLineLen = text.Split('\n')[0].Length;
                    if (firstLineLen > maxChars)
                    {
                        maxChars = firstLineLen;
                    }
                }

                xlColumn.Width = Math.Clamp(maxChars * 1.15 + 4.0, minWidth, maxWidth);
            }
        }
    }
}
