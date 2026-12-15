using ClosedXML.Excel;
using LectorTools.Core.Interfaces;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Generates a standardized downloadable Automated Duty Scheduler input template (.xlsx)
/// containing clean, directly importable 'Lectors' and 'Requests' sheets plus separated
/// 'Examples' and 'Instructions' tabs.
/// </summary>
public sealed class ExcelSchedulerTemplateGenerator : ISchedulerTemplateGenerator
{
    public const string LectorsSheetName = "Lectors";
    public const string RequestsSheetName = "Requests";
    public const string ExamplesSheetName = "Examples";
    public const string InstructionsSheetName = "Instructions";
    public const string LectorNamesDefinedName = "LectorNames";
    public const int ValidationLastRow = 1000;
    public const string LectorNamesFormula = "OFFSET(Lectors!$A$2,0,0,MAX(1,COUNTA(Lectors!$A$2:$A$1000)),1)";
    public static readonly DateTime MinValidSpecificDate = new(2000, 1, 1);
    public static readonly DateTime MaxValidSpecificDate = new(2100, 12, 31);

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

    private sealed record ColumnSpec(
        string SheetName,
        string HeaderName,
        bool IsRequired,
        string PromptTitle,
        string PromptMessage,
        string AcceptedValues,
        string RuleDescription,
        string ExampleValue,
        double MinWidth,
        string? DropdownListFormula = null,
        string? DropdownErrorTitle = null,
        string? DropdownErrorMessage = null,
        bool IsDateValidated = false,
        string? DateErrorTitle = null,
        string? DateErrorMessage = null);

    private static readonly ColumnSpec[] LectorColumns =
    [
        new(
            LectorsSheetName,
            "name",
            true,
            "name (Required)",
            "Enter the lector's unique name (case-insensitive). Blank or duplicate names are rejected.",
            "Unique non-empty lector name (e.g., Maria, Andi, Budi).",
            "Auto-assigned a 1-based lector_id in memory on import. Referenced by Requests.lector_name.",
            "Maria",
            22.0),
        new(
            LectorsSheetName,
            "attended_monthly_meeting",
            true,
            "attended_monthly_meeting (Required)",
            "Enter true or false. Cannot be true at the same time as excused_monthly_meeting.",
            "true or false (also accepts Yes/No, 1/0).",
            "true (with excused=false) guarantees at least 1 Daily Mass and 1 Weekly Mass duty.",
            "true",
            26.0),
        new(
            LectorsSheetName,
            "excused_monthly_meeting",
            true,
            "excused_monthly_meeting (Required)",
            "Enter true or false. Cannot be true at the same time as attended_monthly_meeting.",
            "true or false (also accepts Yes/No, 1/0).",
            "true (with attended=false) allows at most 1 Daily Mass duty and 0 Weekly Mass duties. Both false = 0 duties.",
            "false",
            26.0)
    ];

    private static readonly ColumnSpec[] RequestColumns =
    [
        new(
            RequestsSheetName,
            "request_id",
            false,
            "request_id (Optional)",
            "Optional identifier (e.g., REQ-01) for tracing requests and warnings.",
            "Any short text label, or leave blank.",
            "Optional tracing ID for coordinator reference.",
            "REQ-01",
            14.0),
        new(
            RequestsSheetName,
            "lector_name",
            true,
            "lector_name (Required)",
            "Select a lector from the dropdown (automatically populated from 'Lectors.name'). Case-insensitive & trimmed on import.",
            "Dropdown linked dynamically to Lectors.name (supports up to row 1000).",
            "Resolved to system-generated lector_id during import; unknown names cause a validation error.",
            "Maria",
            20.0,
            DropdownListFormula: $"={LectorNamesDefinedName}",
            DropdownErrorTitle: "Lector Name Not in List",
            DropdownErrorMessage: "Please select a lector from the 'Lectors' sheet dropdown, or add the lector to 'Lectors.name' first."),
        new(
            RequestsSheetName,
            "request_mode",
            true,
            "request_mode (Required)",
            "Select 'include' (preference) or 'exclude' (hard unavailability) from the dropdown.",
            "Dropdown: include or exclude (case-insensitive).",
            "'exclude' is a hard constraint (never violated). 'include' adds weighted preference priority.",
            "include",
            16.0,
            DropdownListFormula: "\"include,exclude\"",
            DropdownErrorTitle: "Invalid Request Mode",
            DropdownErrorMessage: "Please select 'include' or 'exclude'."),
        new(
            RequestsSheetName,
            "priority",
            false,
            "priority (Optional)",
            "Positive integer preference weight (defaults to 1 if blank). Higher = stronger preference.",
            "Positive integer >= 1, or leave blank (defaults to 1).",
            "Summed across all matching 'include' requests for each (lector, slot) pair.",
            "3",
            12.0),
        new(
            RequestsSheetName,
            "week_start",
            false,
            "week_start (Optional)",
            "Optional inclusive 1-based start week index in the scheduling cycle (e.g., 1, 2, 3, 4).",
            "Positive integer >= 1, or leave blank (wildcard).",
            "Matches slots with week >= week_start. Must be <= week_end if both are set.",
            "1",
            13.0),
        new(
            RequestsSheetName,
            "week_end",
            false,
            "week_end (Optional)",
            "Optional inclusive 1-based end week index in the scheduling cycle.",
            "Positive integer >= 1, or leave blank (wildcard).",
            "Matches slots with week <= week_end. Must be >= week_start if both are set.",
            "2",
            13.0),
        new(
            RequestsSheetName,
            "date_start",
            false,
            "date_start (Optional)",
            "Optional inclusive start date in YYYY-MM-DD format (or Excel date cell).",
            "YYYY-MM-DD date or blank (wildcard).",
            "Matches slots on or after date_start. Must be <= date_end if both are set.",
            "2026-06-01",
            14.0),
        new(
            RequestsSheetName,
            "date_end",
            false,
            "date_end (Optional)",
            "Optional inclusive end date in YYYY-MM-DD format (or Excel date cell).",
            "YYYY-MM-DD date or blank (wildcard).",
            "Matches slots on or before date_end. Must be >= date_start if both are set.",
            "2026-06-07",
            14.0),
        new(
            RequestsSheetName,
            "day_of_week",
            false,
            "day_of_week (Optional)",
            "Optional day filter in Indonesian (Senin-Minggu) or English (Monday-Sunday).",
            "Senin..Minggu or Monday..Sunday, or blank (wildcard).",
            "Matches slots occurring on the specified day of the week.",
            "Minggu",
            15.0),
        new(
            RequestsSheetName,
            "time",
            false,
            "time (Optional)",
            "Optional exact 24-hour Mass start time in HH:mm format (e.g., 05:30, 07:00, 18:30). Leave blank if using 'time_period' instead.",
            "HH:mm 24-hour time or blank (wildcard). Can be left empty when 'time_period' is set.",
            "Matches slots starting at the exact normalized HH:mm time. Must be consistent if combined with 'time_period'.",
            "07:00",
            12.0),
        new(
            RequestsSheetName,
            "mass_type",
            false,
            "mass_type (Optional)",
            "Optional Mass type filter: select 'harian' (Daily Mass) or 'mingguan' (Weekly Mass) from the dropdown.",
            "Dropdown: harian or mingguan (case-insensitive), or blank (wildcard).",
            "Restricts the request to Daily Mass ('harian') or Weekly Mass ('mingguan') slots.",
            "mingguan",
            14.0,
            DropdownListFormula: "\"harian,mingguan\"",
            DropdownErrorTitle: "Invalid Mass Type",
            DropdownErrorMessage: "Please select 'harian' or 'mingguan', or leave blank."),
        new(
            RequestsSheetName,
            "time_period",
            false,
            "time_period (Optional)",
            "Optional period filter: select 'pagi' or 'sore' (also accepts 'morning' as alias for 'pagi'). Leave 'time' blank to match all Masses in this period.",
            "Dropdown: pagi or sore (also accepts 'morning' for 'pagi'), or blank (wildcard).",
            "Daily (harian): pagi = 05:30, 06:00; sore = 17:30. Weekly (mingguan): pagi = 07:00, 09:00; sore = 16:30, 18:30.",
            "pagi",
            14.0,
            DropdownListFormula: "\"pagi,sore\"",
            DropdownErrorTitle: "Invalid Time Period",
            DropdownErrorMessage: "Please select 'pagi' or 'sore' (or leave blank)."),
        new(
            RequestsSheetName,
            "weekly_day",
            false,
            "weekly_day (Optional)",
            "Optional Weekly Mass day preference: select 'Sabtu' or 'Minggu' from the dropdown. Only for Weekly Mass ('mingguan'); leave blank for no preference.",
            "Dropdown: Sabtu or Minggu (case-insensitive), or blank (both Saturday and Sunday eligible).",
            "Applies only to Weekly Mass ('mingguan'). Cannot be used when mass_type = 'harian'.",
            "Minggu",
            14.0,
            DropdownListFormula: "\"Sabtu,Minggu\"",
            DropdownErrorTitle: "Invalid Weekly Day",
            DropdownErrorMessage: "Please select 'Sabtu' or 'Minggu', or leave blank."),
        new(
            RequestsSheetName,
            "specific_date",
            false,
            "specific_date (Optional)",
            "Optional exact calendar date in YYYY-MM-DD format (Excel date-picker compatible). Applies to both Daily and Weekly Masses; leave blank for no exact-date restriction.",
            "Valid calendar date formatted YYYY-MM-DD (2000-01-01 to 2100-12-31), or blank (wildcard).",
            "Matches only Mass slots on this exact date. If combined with date_start/date_end, must fall within that range.",
            "2026-06-14",
            15.0,
            IsDateValidated: true,
            DateErrorTitle: "Invalid Specific Date",
            DateErrorMessage: "Please enter a valid date in YYYY-MM-DD format (between 2000-01-01 and 2100-12-31), or leave blank.")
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

            BuildLectorsSheet(workbook.Worksheets.Add(LectorsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            // Register dynamic workbook-scoped named range pointing to Lectors.name (A2:A1000)
            // so newly added lectors automatically appear in the Requests.lector_name dropdown.
            workbook.DefinedNames.Add(LectorNamesDefinedName, LectorNamesFormula);

            BuildRequestsSheet(workbook.Worksheets.Add(RequestsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            BuildExamplesSheet(workbook.Worksheets.Add(ExamplesSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            BuildInstructionsSheet(workbook.Worksheets.Add(InstructionsSheetName));
            cancellationToken.ThrowIfCancellationRequested();

            workbook.SaveAs(fullDestPath);
        }, cancellationToken);
    }

    private static void BuildLectorsSheet(IXLWorksheet ws)
    {
        ws.Column(2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        WriteTemplateHeaders(ws, LectorColumns);

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, LectorColumns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            LectorColumns.Length,
            lastRow: 1,
            LectorColumns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 40.0);
    }

    private static void BuildRequestsSheet(IXLWorksheet ws)
    {
        ws.Column(4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(6).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(7).Style.DateFormat.Format = "yyyy-MM-dd";
        ws.Column(7).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(8).Style.DateFormat.Format = "yyyy-MM-dd";
        ws.Column(8).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(10).Style.DateFormat.Format = "HH:mm";
        ws.Column(10).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(11).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(12).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(13).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Column(14).Style.DateFormat.Format = "yyyy-MM-dd";
        ws.Column(14).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        WriteTemplateHeaders(ws, RequestColumns);

        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, 1, RequestColumns.Length).SetAutoFilter();

        ApplyReadableColumnWidths(
            ws,
            RequestColumns.Length,
            lastRow: 1,
            RequestColumns.Select(c => c.MinWidth).ToArray(),
            maxWidth: 36.0);
    }

    private static void WriteTemplateHeaders(IXLWorksheet ws, ColumnSpec[] specs)
    {
        for (int i = 0; i < specs.Length; i++)
        {
            ColumnSpec spec = specs[i];
            int col = i + 1;
            IXLCell cell = ws.Cell(1, col);
            cell.Value = spec.HeaderName;
            cell.Style.Font.Bold = true;
            cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            cell.Style.Border.TopBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.TopBorderColor = OptionalHeaderBorder;
            cell.Style.Border.LeftBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.LeftBorderColor = OptionalHeaderBorder;
            cell.Style.Border.RightBorder = XLBorderStyleValues.Thin;
            cell.Style.Border.RightBorderColor = OptionalHeaderBorder;

            if (spec.IsRequired)
            {
                cell.Style.Fill.BackgroundColor = RequiredHeaderBackground;
                cell.Style.Font.FontColor = RequiredHeaderForeground;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
                cell.Style.Border.BottomBorderColor = RequiredAccentBorder;
            }
            else
            {
                cell.Style.Fill.BackgroundColor = OptionalHeaderBackground;
                cell.Style.Font.FontColor = OptionalHeaderForeground;
                cell.Style.Font.Italic = true;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = OptionalHeaderBorder;
            }

            IXLDataValidation validation = ws.Range(2, col, ValidationLastRow, col).CreateDataValidation();
            validation.IgnoreBlanks = true;
            validation.ShowInputMessage = true;
            validation.InputTitle = spec.PromptTitle;
            validation.InputMessage = spec.PromptMessage;

            if (!string.IsNullOrWhiteSpace(spec.DropdownListFormula))
            {
                validation.List(spec.DropdownListFormula, inCellDropdown: true);
                validation.ShowErrorMessage = true;
                validation.ErrorStyle = XLErrorStyle.Warning;
                validation.ErrorTitle = spec.DropdownErrorTitle ?? "Invalid Selection";
                validation.ErrorMessage = spec.DropdownErrorMessage ?? "Please select a value from the dropdown list.";
            }
            else if (spec.IsDateValidated)
            {
                validation.Date.Between(MinValidSpecificDate, MaxValidSpecificDate);
                validation.ShowErrorMessage = true;
                validation.ErrorStyle = XLErrorStyle.Warning;
                validation.ErrorTitle = spec.DateErrorTitle ?? "Invalid Date";
                validation.ErrorMessage = spec.DateErrorMessage ?? "Please enter a valid date (YYYY-MM-DD).";
            }
            else
            {
                validation.AllowedValues = XLAllowedValues.AnyValue;
                validation.ShowErrorMessage = false;
            }
        }

        ws.Row(1).Height = 26;
    }

    private static void BuildExamplesSheet(IXLWorksheet ws)
    {
        IXLRange banner = ws.Range(1, 1, 1, 14);
        banner.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — Automated Duty Scheduler Examples (Reference Only)";
        banner.Style.Fill.BackgroundColor = SectionBannerBackground;
        banner.Style.Font.FontColor = SectionBannerForeground;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        ws.Range(2, 1, 2, 14).Merge();
        ws.Cell(2, 1).Value = "Copy or adapt these patterns into the clean 'Lectors' and 'Requests' sheets. This 'Examples' sheet is ignored during import.";
        ws.Cell(2, 1).Style.Font.Italic = true;
        ws.Row(2).Height = 20;

        // Example Lectors table
        ws.Cell(4, 1).Value = "Example 'Lectors' Table";
        ws.Cell(4, 1).Style.Font.Bold = true;
        ws.Cell(4, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] lectorHeaders = ["name", "attended_monthly_meeting", "excused_monthly_meeting", "Expected Quota"];
        for (int c = 0; c < lectorHeaders.Length; c++)
        {
            IXLCell th = ws.Cell(5, c + 1);
            th.Value = lectorHeaders[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
        }

        (string Name, bool Attended, bool Excused, string Note)[] sampleLectors =
        [
            ("Maria", true, false, "Attended: min 1 Daily + min 1 Weekly (no upper limit)"),
            ("Andi", true, false, "Attended: min 1 Daily + min 1 Weekly (no upper limit)"),
            ("Budi", true, false, "Attended: min 1 Daily + min 1 Weekly (no upper limit)"),
            ("Siti", false, true, "Excused: max 1 Daily, 0 Weekly"),
            ("Dedi", false, false, "Unexcused: 0 duties (excluded)")
        ];

        int row = 6;
        foreach (var item in sampleLectors)
        {
            ws.Cell(row, 1).Value = item.Name;
            ws.Cell(row, 2).Value = item.Attended;
            ws.Cell(row, 3).Value = item.Excused;
            ws.Cell(row, 4).Value = item.Note;
            row++;
        }

        // Example Requests table
        row += 2;
        ws.Cell(row, 1).Value = "Example 'Requests' Table";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] reqHeaders =
        [
            "request_id", "lector_name", "request_mode", "priority",
            "week_start", "week_end", "date_start", "date_end",
            "day_of_week", "time", "mass_type", "time_period",
            "weekly_day", "specific_date"
        ];
        for (int c = 0; c < reqHeaders.Length; c++)
        {
            IXLCell th = ws.Cell(row, c + 1);
            th.Value = reqHeaders[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
        }

        row++;
        object?[][] sampleRequests =
        [
            ["REQ-01", "Maria", "include", 3, null, null, null, null, null, null, "mingguan", "pagi", "Minggu", null],
            ["REQ-02", "Maria", "exclude", 1, null, null, "2026-06-15", "2026-06-19", null, null, null, null, null, null],
            ["REQ-03", "Andi", "include", 2, 1, 2, null, null, null, "16:30", "mingguan", null, "Sabtu", null],
            ["REQ-04", "Budi", "exclude", 1, null, null, null, null, null, null, "harian", "pagi", null, null],
            ["REQ-05", "Siti", "include", 2, null, null, null, null, null, null, "harian", "sore", null, "2026-06-10"],
            ["REQ-06", "Andi", "exclude", 1, null, null, null, null, null, null, "mingguan", null, "Minggu", "2026-06-14"]
        ];

        foreach (object?[] req in sampleRequests)
        {
            for (int c = 0; c < req.Length; c++)
            {
                if (req[c] is int intVal)
                {
                    ws.Cell(row, c + 1).Value = intVal;
                }
                else if (req[c] is string strVal)
                {
                    ws.Cell(row, c + 1).Value = strVal;
                }
            }

            row++;
        }

        ApplyReadableColumnWidths(
            ws,
            columnCount: 14,
            lastRow: row - 1,
            minWidths: [14.0, 20.0, 16.0, 14.0, 12.0, 12.0, 14.0, 14.0, 14.0, 11.0, 14.0, 14.0, 14.0, 15.0],
            maxWidth: 48.0);
    }

    private static void BuildInstructionsSheet(IXLWorksheet ws)
    {
        IXLRange banner = ws.Range(1, 1, 1, 6);
        banner.Merge();
        ws.Cell(1, 1).Value = "Lector Tools — Automated Duty Scheduler Input Guide";
        banner.Style.Fill.BackgroundColor = SectionBannerBackground;
        banner.Style.Font.FontColor = SectionBannerForeground;
        banner.Style.Font.Bold = true;
        banner.Style.Font.FontSize = 13;
        banner.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Row(1).Height = 30;

        ws.Cell(3, 1).Value = "Quick-Start Workflow";
        ws.Cell(3, 1).Style.Font.Bold = true;
        ws.Cell(3, 1).Style.Font.FontSize = 11;
        ws.Cell(3, 1).Style.Font.FontColor = RequiredHeaderForeground;

        string[] steps =
        [
            "1. Fill the 'Lectors' sheet (one row per lector) with name, attended_monthly_meeting, and excused_monthly_meeting. Every name added to 'Lectors.name' automatically appears in the 'Requests.lector_name' dropdown.",
            "2. Optionally add preference ('include') or unavailability ('exclude') rows to the 'Requests' sheet using the dropdowns for lector_name, request_mode, mass_type, time_period, and weekly_day, or pick an exact date in specific_date (YYYY-MM-DD). Blank optional fields mean no preference (wildcard).",
            "3. Keep Row 1 headers intact on 'Lectors' and 'Requests'. You do not need to delete the 'Examples' or 'Instructions' tabs before importing.",
            "4. Save the .xlsx file, open Schedule Generator in Lector Tools, click 'Import Input Workbook (.xlsx)', choose the scheduling cycle, and click 'Generate Schedule'.",
            "5. Preview the Daily Schedule, Weekly Schedule, Duty Summary, Requests, and Validation/Warnings tabs, then click 'Export Schedule (.xlsx)'."
        ];

        int row = 4;
        foreach (string step in steps)
        {
            ws.Range(row, 1, row, 6).Merge();
            ws.Cell(row, 1).Value = step;
            ws.Row(row).Height = 20;
            row++;
        }

        row++;
        ws.Cell(row, 1).Value = "Column Reference ('Lectors' & 'Requests')";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] headers = ["Sheet", "Column Name", "Requirement", "Accepted Values", "Scheduling Behavior", "Example"];
        for (int c = 0; c < headers.Length; c++)
        {
            IXLCell th = ws.Cell(row, c + 1);
            th.Value = headers[c];
            th.Style.Font.Bold = true;
            th.Style.Fill.BackgroundColor = TableHeaderBackground;
            th.Style.Font.FontColor = TableHeaderForeground;
            th.Style.Border.BottomBorder = XLBorderStyleValues.Medium;
            th.Style.Border.BottomBorderColor = OptionalHeaderBorder;
        }

        ws.Row(row).Height = 24;
        row++;

        foreach (ColumnSpec spec in LectorColumns.Concat(RequestColumns))
        {
            ws.Cell(row, 1).Value = spec.SheetName;
            ws.Cell(row, 2).Value = spec.HeaderName;
            ws.Cell(row, 2).Style.Font.Bold = true;

            IXLCell reqCell = ws.Cell(row, 3);
            reqCell.Value = spec.IsRequired ? "Required" : "Optional";
            reqCell.Style.Font.Bold = spec.IsRequired;
            reqCell.Style.Font.Italic = !spec.IsRequired;
            reqCell.Style.Font.FontColor = spec.IsRequired ? RequiredHeaderForeground : OptionalHeaderForeground;
            reqCell.Style.Fill.BackgroundColor = spec.IsRequired ? RequiredBadgeFill : OptionalBadgeFill;
            reqCell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            ws.Cell(row, 4).Value = spec.AcceptedValues;
            ws.Cell(row, 4).Style.Alignment.WrapText = true;
            ws.Cell(row, 5).Value = spec.RuleDescription;
            ws.Cell(row, 5).Style.Alignment.WrapText = true;
            ws.Cell(row, 6).Value = spec.ExampleValue;

            for (int c = 1; c <= 6; c++)
            {
                IXLCell cell = ws.Cell(row, c);
                cell.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                cell.Style.Border.BottomBorder = XLBorderStyleValues.Thin;
                cell.Style.Border.BottomBorderColor = SubtleGridBorder;
            }

            ws.Row(row).Height = 30;
            row++;
        }

        row++;
        ws.Cell(row, 1).Value = "Scheduling Rules & Conventions";
        ws.Cell(row, 1).Style.Font.Bold = true;
        ws.Cell(row, 1).Style.Font.FontSize = 11;
        ws.Cell(row, 1).Style.Font.FontColor = RequiredHeaderForeground;
        row++;

        string[] rules =
        [
            "• Attendance Eligibility: Attended (true, false) => min 1 Daily + min 1 Weekly (no cap). Excused (false, true) => max 1 Daily, 0 Weekly. Unexcused (false, false) => 0 duties. Both true => rejected as a validation error.",
            "• Weekly Mass Slot Structure: Daily Mass ('harian', 1 lector/slot) = Mon-Fri 05:30, 06:00, 17:30 + Sat 05:30, 06:00 (17 slots/week). Weekly Mass ('mingguan', 2 distinct lectors/slot) = Sat 16:30, 18:30 + Sun 07:00, 09:00, 16:30, 18:30 (6 slots = 12 assignments/week).",
            "• Week Indexing: Deterministic 1-based week index from cycle start date: week = ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1.",
            "• Conjunction Matching: A request matches a Mass slot only when EVERY populated filter column matches; blank filter columns mean no preference (wildcard).",
            "• Weekly Day Preference ('weekly_day'): Optional dropdown ('Sabtu' / 'Minggu') applicable ONLY to Weekly Mass ('mingguan'). Leave blank if both Saturday and Sunday are eligible. Using 'weekly_day' with mass_type = 'harian' causes a validation error.",
            "• Exact Date ('specific_date'): Optional YYYY-MM-DD date cell targeting one exact calendar date; applies to both Daily ('harian') and Weekly ('mingguan') Masses. If combined with date_start/date_end, specific_date must fall within that range.",
            "• Time Periods ('pagi' / 'sore'): Leave 'time' blank and set 'time_period' to match all Masses in that period — Daily ('harian'): pagi = 05:30, 06:00 | sore = 17:30; Weekly ('mingguan'): pagi = 07:00, 09:00 | sore = 16:30, 18:30. 'morning' is also accepted as an alias for 'pagi'. If both 'time' and 'time_period' are filled, they must be consistent.",
            "• Hard Exclusions vs. Weighted Inclusions: 'exclude' requests are never violated (even if an 'include' also matches). Matching 'include' priorities are summed per (lector, slot)."
        ];

        foreach (string rule in rules)
        {
            ws.Range(row, 1, row, 6).Merge();
            ws.Cell(row, 1).Value = rule;
            ws.Row(row).Height = 22;
            row++;
        }

        ApplyReadableColumnWidths(
            ws,
            columnCount: 6,
            lastRow: row - 1,
            minWidths: [12.0, 26.0, 13.0, 40.0, 48.0, 16.0],
            maxWidth: 58.0);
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
