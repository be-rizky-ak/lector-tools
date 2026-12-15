using System.Globalization;
using ClosedXML.Excel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Reads normalized two-table scheduler inputs ('Lectors' and 'Requests') from an .xlsx workbook via ClosedXML.
/// </summary>
public sealed class ExcelSchedulerInputReader : ISchedulerInputReader
{
    public const string LectorsSheetName = "Lectors";
    public const string RequestsSheetName = "Requests";

    private static readonly string[] RequiredLectorHeaders =
    [
        "name",
        "attended_monthly_meeting",
        "excused_monthly_meeting"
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
            IXLWorksheet? requestsWs = workbook.Worksheets.FirstOrDefault(
                ws => string.Equals(ws.Name, RequestsSheetName, StringComparison.OrdinalIgnoreCase));

            if (lectorsWs is null)
            {
                headerErrors.Add($"Required worksheet '{LectorsSheetName}' was not found in '{Path.GetFileName(fullPath)}'.");
            }

            if (requestsWs is null)
            {
                headerErrors.Add($"Required worksheet '{RequestsSheetName}' was not found in '{Path.GetFileName(fullPath)}'.");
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

            List<RawLectorInputRow> lectorRows = ReadLectorsSheet(lectorsWs!, headerErrors, missingHeaders, cancellationToken);
            List<RawRequestInputRow> requestRows = ReadRequestsSheet(requestsWs!, headerErrors, missingHeaders, cancellationToken);

            return new ScheduleInputBatch
            {
                SourceFilePath = fullPath,
                LectorRows = lectorRows,
                RequestRows = requestRows,
                HeaderErrors = headerErrors,
                MissingRequiredHeaders = missingHeaders
            };
        }, cancellationToken);
    }

    private static List<RawLectorInputRow> ReadLectorsSheet(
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
            return [];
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
            return [];
        }

        var rows = new List<RawLectorInputRow>();
        for (int r = headerRowNum + 1; r <= lastRowNum; r++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IXLRow xlRow = ws.Row(r);

            string? lectorId = GetCellString(xlRow, colMap, "lector_id", CellValueKind.Standard);
            string? name = GetCellString(xlRow, colMap, "name", CellValueKind.Standard);
            string? attended = GetCellString(xlRow, colMap, "attended_monthly_meeting", CellValueKind.Boolean);
            string? excused = GetCellString(xlRow, colMap, "excused_monthly_meeting", CellValueKind.Boolean);

            if (string.IsNullOrWhiteSpace(lectorId) &&
                string.IsNullOrWhiteSpace(name) &&
                string.IsNullOrWhiteSpace(attended) &&
                string.IsNullOrWhiteSpace(excused))
            {
                continue;
            }

            rows.Add(new RawLectorInputRow
            {
                SourceRowNumber = r,
                LectorId = lectorId,
                Name = name,
                AttendedMonthlyMeeting = attended,
                ExcusedMonthlyMeeting = excused
            });
        }

        return rows;
    }

    private static List<RawRequestInputRow> ReadRequestsSheet(
        IXLWorksheet ws,
        List<string> headerErrors,
        List<string> missingHeaders,
        CancellationToken cancellationToken)
    {
        IXLRange? usedRange = ws.RangeUsed();
        if (usedRange is null)
        {
            headerErrors.Add($"Worksheet '{ws.Name}' is empty. Expected header row on row 1.");
            missingHeaders.AddRange(RequiredRequestHeaders.Select(h => $"{RequestsSheetName}.{h}"));
            return [];
        }

        int headerRowNum = usedRange.FirstRow().RowNumber();
        int lastRowNum = usedRange.LastRow().RowNumber();
        int lastColNum = usedRange.LastColumn().ColumnNumber();

        Dictionary<string, int> colMap = BuildHeaderColumnMap(ws.Row(headerRowNum), lastColNum, RequestsSheetName, headerErrors);

        foreach (string required in RequiredRequestHeaders)
        {
            if (!colMap.ContainsKey(required))
            {
                missingHeaders.Add($"{RequestsSheetName}.{required}");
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
                string.IsNullOrWhiteSpace(specificDate))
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
                SpecificDate = specificDate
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
        if (cell.IsEmpty())
        {
            return null;
        }

        return kind switch
        {
            CellValueKind.Date => ExtractDateCell(cell),
            CellValueKind.Time => ExtractTimeCell(cell),
            CellValueKind.Boolean => ExtractBooleanOrStandardCell(cell),
            _ => ExtractBooleanOrStandardCell(cell)
        };
    }

    private static string ExtractDateCell(IXLCell cell)
    {
        if (cell.DataType == XLDataType.DateTime)
        {
            return cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (cell.DataType == XLDataType.Number)
        {
            double serial = cell.GetDouble();
            if (serial >= 1.0 && serial < 2958465.0)
            {
                return DateTime.FromOADate(serial).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }

        return cell.DataType == XLDataType.Text
            ? cell.GetString()
            : cell.GetFormattedString();
    }

    private static string ExtractTimeCell(IXLCell cell)
    {
        if (cell.DataType == XLDataType.TimeSpan)
        {
            TimeSpan ts = cell.GetTimeSpan();
            if (ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1))
            {
                TimeSpan rounded = TimeSpan.FromSeconds(Math.Round(ts.TotalSeconds));
                return $"{(int)rounded.TotalHours:D2}:{rounded.Minutes:D2}";
            }

            return cell.GetFormattedString();
        }

        if (cell.DataType == XLDataType.DateTime)
        {
            return cell.GetDateTime().ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (cell.DataType == XLDataType.Number)
        {
            double val = cell.GetDouble();
            if (val >= 0.0 && val < 1.0)
            {
                TimeSpan rounded = TimeSpan.FromSeconds(Math.Round(val * 86400.0));
                if (rounded < TimeSpan.FromDays(1))
                {
                    return $"{rounded.Hours:D2}:{rounded.Minutes:D2}";
                }
            }
        }

        return cell.DataType == XLDataType.Text
            ? cell.GetString()
            : cell.GetFormattedString();
    }

    private static string ExtractBooleanOrStandardCell(IXLCell cell)
    {
        if (cell.DataType == XLDataType.Boolean)
        {
            return cell.GetBoolean() ? "true" : "false";
        }

        return cell.DataType == XLDataType.Text
            ? cell.GetString()
            : cell.GetFormattedString();
    }
}
