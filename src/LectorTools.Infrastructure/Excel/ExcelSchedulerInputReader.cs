using System.Globalization;
using ClosedXML.Excel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Reads normalized two-table scheduler inputs from an .xlsx workbook via ClosedXML.
/// Supports both the redesigned template ('Lectors' with general availability + 'Specific Requests')
/// and legacy templates ('Lectors' without availability columns + 'Requests').
/// </summary>
public sealed class ExcelSchedulerInputReader : ISchedulerInputReader
{
    public const string LectorsSheetName = "Lectors";
    public const string SpecificRequestsSheetName = "Specific Requests";
    public const string LegacyRequestsSheetName = "Requests";

    private static readonly string[] RequiredLectorHeaders =
    [
        "name",
        "gender",
        "attended_monthly_meeting",
        "excused_monthly_meeting"
    ];

    private static readonly string[] GeneralAvailabilityHeaders =
    [
        "harian_pagi",
        "harian_sore",
        "harian_kapan_saja",
        "mingguan_pagi",
        "mingguan_sore",
        "mingguan_kapan_saja"
    ];

    private static readonly string[] RequiredRequestHeaders =
    [
        "lector_name",
        "request_mode"
    ];

    public async Task<ScheduleInputBatch> ReadAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Scheduler input Excel workbook not found.", fullPath);
        }

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            using var workbook = new XLWorkbook(stream);

            var headerErrors = new List<string>();
            var missingHeaders = new List<string>();

            IXLWorksheet? lectorsWs = workbook.Worksheets.FirstOrDefault(
                ws => string.Equals(ws.Name, LectorsSheetName, StringComparison.OrdinalIgnoreCase));

            // Prefer redesigned 'Specific Requests' sheet; fall back to legacy 'Requests' sheet
            IXLWorksheet? requestsWs = workbook.Worksheets.FirstOrDefault(
                    ws => string.Equals(ws.Name, SpecificRequestsSheetName, StringComparison.OrdinalIgnoreCase))
                ?? workbook.Worksheets.FirstOrDefault(
                    ws => string.Equals(ws.Name, LegacyRequestsSheetName, StringComparison.OrdinalIgnoreCase));

            if (lectorsWs is null)
            {
                headerErrors.Add($"Required worksheet '{LectorsSheetName}' was not found in '{Path.GetFileName(fullPath)}'.");
            }

            if (requestsWs is null)
            {
                headerErrors.Add(
                    $"Required worksheet '{SpecificRequestsSheetName}' (or legacy '{LegacyRequestsSheetName}') was not found in '{Path.GetFileName(fullPath)}'.");
            }

            if (headerErrors.Count > 0)
            {
                return new ScheduleInputBatch
                {
                    SourceFilePath = fullPath,
                    HeaderErrors = headerErrors,
                    MissingRequiredHeaders = missingHeaders
                };
            }

            (List<RawLectorInputRow> lectorRows, bool hasAvailabilityCols, bool hasSpecificReqFlagCol) =
                ReadLectorsSheet(lectorsWs!, headerErrors, missingHeaders, cancellationToken);
            List<RawRequestInputRow> requestRows =
                ReadRequestsSheet(requestsWs!, headerErrors, missingHeaders, cancellationToken);

            return new ScheduleInputBatch
            {
                SourceFilePath = fullPath,
                LectorRows = lectorRows,
                RequestRows = requestRows,
                HeaderErrors = headerErrors,
                MissingRequiredHeaders = missingHeaders,
                HasGeneralAvailabilityColumns = hasAvailabilityCols,
                HasSpecificRequestFlagColumn = hasSpecificReqFlagCol,
                RequestsSheetDisplayName = requestsWs!.Name
            };
        }, cancellationToken);
    }

    private static (List<RawLectorInputRow> Rows, bool HasAvailabilityColumns, bool HasSpecificRequestFlagColumn)
        ReadLectorsSheet(
            IXLWorksheet ws,
            List<string> headerErrors,
            List<string> missingHeaders,
            CancellationToken cancellationToken)
    {
        IXLRange? usedRange = ws.RangeUsed();
        if (usedRange is null)
        {
            headerErrors.Add($"Worksheet '{ws.Name}' is empty. Expected header row on row 1.");
            missingHeaders.AddRange(RequiredLectorHeaders.Select(h => $"{LectorsSheetName}.{h}"));
            return ([], false, false);
        }

        int headerRowNum = usedRange.FirstRow().RowNumber();
        int lastRowNum = usedRange.LastRow().RowNumber();
        int lastColNum = usedRange.LastColumn().ColumnNumber();

        Dictionary<string, int> colMap = BuildHeaderColumnMap(ws.Row(headerRowNum), lastColNum, LectorsSheetName, headerErrors);

        foreach (string required in RequiredLectorHeaders)
        {
            if (!colMap.ContainsKey(required))
            {
                missingHeaders.Add($"{LectorsSheetName}.{required}");
            }
        }

        if (missingHeaders.Count > 0 || headerErrors.Count > 0)
        {
            return ([], false, false);
        }

        bool hasAvailabilityColumns = GeneralAvailabilityHeaders.Any(colMap.ContainsKey);
        bool hasSpecificRequestFlagColumn =
            colMap.ContainsKey("has_specific_request") || colMap.ContainsKey("has_specific_requests");

        var rows = new List<RawLectorInputRow>();
        for (int r = headerRowNum + 1; r <= lastRowNum; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IXLRow xlRow = ws.Row(r);

            string? lectorId = GetCellString(xlRow, colMap, "lector_id", CellValueKind.Standard);
            string? name = GetCellString(xlRow, colMap, "name", CellValueKind.Standard);
            string? gender = GetCellString(xlRow, colMap, "gender", CellValueKind.Standard);
            string? attended = GetCellString(xlRow, colMap, "attended_monthly_meeting", CellValueKind.Boolean);
            string? excused = GetCellString(xlRow, colMap, "excused_monthly_meeting", CellValueKind.Boolean);
            string? sedangCuti = GetCellString(xlRow, colMap, "sedang_cuti", CellValueKind.Boolean);

            string? harianPagi = GetCellString(xlRow, colMap, "harian_pagi", CellValueKind.Boolean);
            string? harianSore = GetCellString(xlRow, colMap, "harian_sore", CellValueKind.Boolean);
            string? harianKapanSaja = GetCellString(xlRow, colMap, "harian_kapan_saja", CellValueKind.Boolean);
            string? mingguanPagi = GetCellString(xlRow, colMap, "mingguan_pagi", CellValueKind.Boolean);
            string? mingguanSore = GetCellString(xlRow, colMap, "mingguan_sore", CellValueKind.Boolean);
            string? mingguanKapanSaja = GetCellString(xlRow, colMap, "mingguan_kapan_saja", CellValueKind.Boolean);
            string? hasSpecificRequest = GetCellString(xlRow, colMap, "has_specific_request", CellValueKind.Boolean)
                ?? GetCellString(xlRow, colMap, "has_specific_requests", CellValueKind.Boolean);

            // Skip unused template rows where lector_id, name, and gender are blank and all boolean columns
            // (including sedang_cuti) are blank or 'Tidak'/false (supports both blank-by-default templates
            // and legacy pre-filled rows). Blank-name rows containing non-default values (e.g., gender, 'Ya',
            // or invalid text) are still passed to validation.
            if (string.IsNullOrWhiteSpace(lectorId) &&
                string.IsNullOrWhiteSpace(name) &&
                string.IsNullOrWhiteSpace(gender) &&
                SchedulerValueParser.IsBlankOrFalse(attended) &&
                SchedulerValueParser.IsBlankOrFalse(excused) &&
                SchedulerValueParser.IsBlankOrFalse(sedangCuti) &&
                SchedulerValueParser.IsBlankOrFalse(harianPagi) &&
                SchedulerValueParser.IsBlankOrFalse(harianSore) &&
                SchedulerValueParser.IsBlankOrFalse(harianKapanSaja) &&
                SchedulerValueParser.IsBlankOrFalse(mingguanPagi) &&
                SchedulerValueParser.IsBlankOrFalse(mingguanSore) &&
                SchedulerValueParser.IsBlankOrFalse(mingguanKapanSaja) &&
                SchedulerValueParser.IsBlankOrFalse(hasSpecificRequest))
            {
                continue;
            }

            rows.Add(new RawLectorInputRow
            {
                SourceRowNumber = r,
                LectorId = lectorId,
                Name = name,
                Gender = gender,
                AttendedMonthlyMeeting = attended,
                ExcusedMonthlyMeeting = excused,
                SedangCuti = sedangCuti,
                HarianPagi = harianPagi,
                HarianSore = harianSore,
                HarianKapanSaja = harianKapanSaja,
                MingguanPagi = mingguanPagi,
                MingguanSore = mingguanSore,
                MingguanKapanSaja = mingguanKapanSaja,
                HasSpecificRequest = hasSpecificRequest
            });
        }

        return (rows, hasAvailabilityColumns, hasSpecificRequestFlagColumn);
    }

    private static List<RawRequestInputRow> ReadRequestsSheet(
        IXLWorksheet ws,
        List<string> headerErrors,
        List<string> missingHeaders,
        CancellationToken cancellationToken)
    {
        string sheetName = ws.Name;
        IXLRange? usedRange = ws.RangeUsed();
        if (usedRange is null)
        {
            headerErrors.Add($"Worksheet '{sheetName}' is empty. Expected header row on row 1.");
            missingHeaders.AddRange(RequiredRequestHeaders.Select(h => $"{sheetName}.{h}"));
            return [];
        }

        int headerRowNum = usedRange.FirstRow().RowNumber();
        int lastRowNum = usedRange.LastRow().RowNumber();
        int lastColNum = usedRange.LastColumn().ColumnNumber();

        Dictionary<string, int> colMap = BuildHeaderColumnMap(ws.Row(headerRowNum), lastColNum, sheetName, headerErrors);

        foreach (string required in RequiredRequestHeaders)
        {
            if (!colMap.ContainsKey(required))
            {
                missingHeaders.Add($"{sheetName}.{required}");
            }
        }

        if (missingHeaders.Count > 0 || headerErrors.Count > 0)
        {
            return [];
        }

        var rows = new List<RawRequestInputRow>();
        for (int r = headerRowNum + 1; r <= lastRowNum; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IXLRow xlRow = ws.Row(r);

            string? requestId = GetCellString(xlRow, colMap, "request_id", CellValueKind.Standard);
            string? lectorName = GetCellString(xlRow, colMap, "lector_name", CellValueKind.Standard);
            string? requestMode = GetCellString(xlRow, colMap, "request_mode", CellValueKind.Standard);
            string? priority = GetCellString(xlRow, colMap, "priority", CellValueKind.Standard);
            string? weekStart = GetCellString(xlRow, colMap, "week_start", CellValueKind.Standard);
            string? weekEnd = GetCellString(xlRow, colMap, "week_end", CellValueKind.Standard);
            string? dateStart = GetCellString(xlRow, colMap, "date_start", CellValueKind.Date);
            string? dateEnd = GetCellString(xlRow, colMap, "date_end", CellValueKind.Date);
            string? dayOfWeek = GetCellString(xlRow, colMap, "day_of_week", CellValueKind.Standard);
            string? time = GetCellString(xlRow, colMap, "time", CellValueKind.Time);
            string? timePeriod = GetCellString(xlRow, colMap, "time_period", CellValueKind.Standard);
            string? massType = GetCellString(xlRow, colMap, "mass_type", CellValueKind.Standard);
            string? weeklyDay = GetCellString(xlRow, colMap, "weekly_day", CellValueKind.Standard);
            string? specificDate = GetCellString(xlRow, colMap, "specific_date", CellValueKind.Date);
            string? notes = GetCellString(xlRow, colMap, "notes", CellValueKind.Standard)
                ?? GetCellString(xlRow, colMap, "catatan", CellValueKind.Standard);

            if (string.IsNullOrWhiteSpace(requestId) &&
                string.IsNullOrWhiteSpace(lectorName) &&
                string.IsNullOrWhiteSpace(requestMode) &&
                string.IsNullOrWhiteSpace(priority) &&
                string.IsNullOrWhiteSpace(weekStart) &&
                string.IsNullOrWhiteSpace(weekEnd) &&
                string.IsNullOrWhiteSpace(dateStart) &&
                string.IsNullOrWhiteSpace(dateEnd) &&
                string.IsNullOrWhiteSpace(dayOfWeek) &&
                string.IsNullOrWhiteSpace(time) &&
                string.IsNullOrWhiteSpace(timePeriod) &&
                string.IsNullOrWhiteSpace(massType) &&
                string.IsNullOrWhiteSpace(weeklyDay) &&
                string.IsNullOrWhiteSpace(specificDate) &&
                string.IsNullOrWhiteSpace(notes))
            {
                continue;
            }

            // Skip visual section divider banner row (e.g., row 201 separating primary auto-populated rows from additional rows)
            if (IsSectionDividerRow(
                lectorName,
                requestId,
                requestMode,
                priority,
                weekStart,
                weekEnd,
                dateStart,
                dateEnd,
                dayOfWeek,
                time,
                timePeriod,
                massType,
                weeklyDay,
                specificDate,
                notes))
            {
                continue;
            }

            rows.Add(new RawRequestInputRow
            {
                SourceRowNumber = r,
                RequestId = requestId,
                LectorName = lectorName,
                RequestMode = requestMode,
                Priority = priority,
                WeekStart = weekStart,
                WeekEnd = weekEnd,
                DateStart = dateStart,
                DateEnd = dateEnd,
                DayOfWeek = dayOfWeek,
                Time = time,
                TimePeriod = timePeriod,
                MassType = massType,
                WeeklyDay = weeklyDay,
                SpecificDate = specificDate,
                Notes = notes
            });
        }

        return rows;
    }

    private static Dictionary<string, int> BuildHeaderColumnMap(
        IXLRow headerRow,
        int lastColNum,
        string sheetName,
        List<string> headerErrors)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int col = 1; col <= lastColNum; col++)
        {
            string raw = headerRow.Cell(col).GetFormattedString().Trim();
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            string normalized = HeaderMapper.NormalizeHeaderKey(raw);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            if (map.ContainsKey(normalized))
            {
                headerErrors.Add($"Worksheet '{sheetName}' contains duplicate column header '{raw}'.");
            }
            else
            {
                map[normalized] = col;
            }
        }

        return map;
    }

    private static bool IsSectionDividerRow(
        string? lectorName,
        string? requestId,
        string? requestMode,
        string? priority,
        string? weekStart,
        string? weekEnd,
        string? dateStart,
        string? dateEnd,
        string? dayOfWeek,
        string? time,
        string? timePeriod,
        string? massType,
        string? weeklyDay,
        string? specificDate,
        string? notes)
    {
        if (string.IsNullOrWhiteSpace(lectorName))
        {
            return false;
        }

        string trimmed = lectorName.Trim();
        if (!trimmed.StartsWith(ExcelSchedulerTemplateGenerator.AdditionalRequestsBannerPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(requestId) &&
               string.IsNullOrWhiteSpace(requestMode) &&
               string.IsNullOrWhiteSpace(priority) &&
               string.IsNullOrWhiteSpace(weekStart) &&
               string.IsNullOrWhiteSpace(weekEnd) &&
               string.IsNullOrWhiteSpace(dateStart) &&
               string.IsNullOrWhiteSpace(dateEnd) &&
               string.IsNullOrWhiteSpace(dayOfWeek) &&
               string.IsNullOrWhiteSpace(time) &&
               string.IsNullOrWhiteSpace(timePeriod) &&
               string.IsNullOrWhiteSpace(massType) &&
               string.IsNullOrWhiteSpace(weeklyDay) &&
               string.IsNullOrWhiteSpace(specificDate) &&
               string.IsNullOrWhiteSpace(notes);
    }

    private enum CellValueKind
    {
        Standard,
        Boolean,
        Date,
        Time
    }

    private static string? GetCellString(
        IXLRow row,
        Dictionary<string, int> colMap,
        string columnKey,
        CellValueKind kind)
    {
        if (!colMap.TryGetValue(columnKey, out int colNum))
        {
            return null;
        }

        IXLCell cell = row.Cell(colNum);
        if (!cell.HasFormula && cell.IsEmpty())
        {
            return null;
        }

        XLCellValue value = ResolveCellValue(cell);
        if (value.IsBlank)
        {
            return null;
        }

        if (value.IsText && string.IsNullOrWhiteSpace(value.GetText()))
        {
            return null;
        }

        return kind switch
        {
            CellValueKind.Date => ExtractDateCell(cell, value),
            CellValueKind.Time => ExtractTimeCell(cell, value),
            CellValueKind.Boolean => ExtractBooleanOrStandardCell(cell, value),
            _ => ExtractBooleanOrStandardCell(cell, value)
        };
    }

    private static XLCellValue ResolveCellValue(IXLCell cell)
    {
        if (!cell.HasFormula)
        {
            return cell.Value;
        }

        try
        {
            return cell.Value;
        }
        catch
        {
            return cell.CachedValue;
        }
    }

    private static string ExtractDateCell(IXLCell cell, XLCellValue value)
    {
        if (value.IsDateTime)
        {
            return value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (value.IsNumber)
        {
            double serial = value.GetNumber();
            if (serial >= 1.0 && serial < 2958465.0)
            {
                return DateTime.FromOADate(serial).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }

        return value.IsText
            ? value.GetText()
            : cell.GetFormattedString();
    }

    private static string ExtractTimeCell(IXLCell cell, XLCellValue value)
    {
        if (value.IsTimeSpan)
        {
            TimeSpan ts = value.GetTimeSpan();
            if (ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1))
            {
                TimeSpan rounded = TimeSpan.FromSeconds(Math.Round(ts.TotalSeconds));
                return $"{(int)rounded.TotalHours:D2}:{rounded.Minutes:D2}";
            }

            return cell.GetFormattedString();
        }

        if (value.IsDateTime)
        {
            return value.GetDateTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (value.IsNumber)
        {
            double val = value.GetNumber();
            if (val >= 0.0 && val < 1.0)
            {
                TimeSpan rounded = TimeSpan.FromSeconds(Math.Round(val * 86400.0));
                if (rounded < TimeSpan.FromDays(1))
                {
                    return $"{rounded.Hours:D2}:{rounded.Minutes:D2}";
                }
            }
        }

        return value.IsText
            ? value.GetText()
            : cell.GetFormattedString();
    }

    private static string ExtractBooleanOrStandardCell(IXLCell cell, XLCellValue value)
    {
        if (value.IsBoolean)
        {
            return value.GetBoolean() ? "true" : "false";
        }

        return value.IsText
            ? value.GetText()
            : cell.GetFormattedString();
    }
}
