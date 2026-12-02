using System.Globalization;
using ClosedXML.Excel;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Infrastructure.Excel;

/// <summary>
/// Reads LOM attendance slots and worksheet metadata from .xlsx files using ClosedXML.
/// </summary>
public sealed class ExcelAttendanceReader : IWorkbookAttendanceReader
{
    public async Task<IReadOnlyList<string>> GetWorksheetNamesAsync(
        string filePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Excel workbook not found.", fullPath);
        }

        return await Task.Run<IReadOnlyList<string>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            using var workbook = new XLWorkbook(stream);
            return workbook.Worksheets.Select(ws => ws.Name).ToList();
        }, cancellationToken);
    }

    public async Task<SlotImportBatch> ReadAsync(
        string filePath,
        string? worksheetName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Excel workbook not found.", fullPath);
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

            if (workbook.Worksheets.Count == 0)
            {
                return new SlotImportBatch
                {
                    SourceFilePath = fullPath,
                    MissingRequiredHeaders = ["day", "date", "time", "lector"],
                    HeaderErrors = ["The Excel workbook does not contain any worksheets."]
                };
            }

            IXLWorksheet worksheet;
            if (string.IsNullOrWhiteSpace(worksheetName))
            {
                worksheet = workbook.Worksheets.First();
            }
            else
            {
                IXLWorksheet? matched = workbook.Worksheets.FirstOrDefault(
                    ws => string.Equals(ws.Name, worksheetName, StringComparison.OrdinalIgnoreCase));

                if (matched is null)
                {
                    throw new ArgumentException(
                        $"Worksheet '{worksheetName}' was not found in '{Path.GetFileName(fullPath)}'.",
                        nameof(worksheetName));
                }

                worksheet = matched;
            }

            IXLRange? usedRange = worksheet.RangeUsed();
            if (usedRange is null)
            {
                return new SlotImportBatch
                {
                    SourceFilePath = fullPath,
                    WorksheetName = worksheet.Name,
                    MissingRequiredHeaders = ["day", "date", "time", "lector"],
                    HeaderErrors = [$"Worksheet '{worksheet.Name}' is empty."]
                };
            }

            int headerRowNumber = usedRange.FirstRow().RowNumber();
            int lastRowNumber = usedRange.LastRow().RowNumber();
            int lastColumnNumber = usedRange.LastColumn().ColumnNumber();

            var rawHeaders = new List<string?>(lastColumnNumber);
            IXLRow headerRow = worksheet.Row(headerRowNumber);
            for (int col = 1; col <= lastColumnNumber; col++)
            {
                rawHeaders.Add(headerRow.Cell(col).GetFormattedString());
            }

            HeaderMappingPlan plan = HeaderMapper.BuildPlan(rawHeaders);

            int? dateColIndex = plan.FieldColumnIndices.TryGetValue(CanonicalSlotField.Date, out int dIdx)
                ? dIdx
                : null;
            int? timeColIndex = plan.FieldColumnIndices.TryGetValue(CanonicalSlotField.Time, out int tIdx)
                ? tIdx
                : null;
            int? notesColIndex = plan.FieldColumnIndices.TryGetValue(CanonicalSlotField.Notes, out int nIdx)
                ? nIdx
                : null;
            HashSet<int> extraColIndices = plan.ExtraColumns.Select(e => e.ColumnIndex).ToHashSet();

            var rows = new List<RawSlotImportRow>();
            for (int rowNum = headerRowNumber + 1; rowNum <= lastRowNumber; rowNum++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                IXLRow xlRow = worksheet.Row(rowNum);
                var cellValues = new List<string?>(lastColumnNumber);

                for (int col = 1; col <= lastColumnNumber; col++)
                {
                    int zeroBasedIdx = col - 1;
                    IXLCell cell = xlRow.Cell(col);

                    if (zeroBasedIdx == dateColIndex)
                    {
                        cellValues.Add(ExtractDateCell(cell));
                    }
                    else if (zeroBasedIdx == timeColIndex)
                    {
                        cellValues.Add(ExtractTimeCell(cell));
                    }
                    else if (zeroBasedIdx == notesColIndex || extraColIndices.Contains(zeroBasedIdx))
                    {
                        cellValues.Add(ExtractPreservedTextCell(cell));
                    }
                    else
                    {
                        cellValues.Add(ExtractStandardCell(cell));
                    }
                }

                if (HeaderMapper.IsCompletelyBlankRow(cellValues))
                {
                    continue;
                }

                rows.Add(HeaderMapper.CreateRow(plan, rowNum, cellValues));
            }

            return new SlotImportBatch
            {
                SourceFilePath = fullPath,
                WorksheetName = worksheet.Name,
                Rows = rows,
                ExtraColumnHeaders = plan.ExtraColumnHeaders,
                MissingRequiredHeaders = plan.MissingRequiredHeaders,
                HeaderErrors = plan.HeaderErrors,
                HasCoveredByColumn = plan.HasCoveredByColumn
            };
        }, cancellationToken);
    }

    private static string ExtractDateCell(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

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
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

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

    private static string ExtractPreservedTextCell(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

        return cell.DataType == XLDataType.Text
            ? cell.GetString()
            : cell.GetFormattedString();
    }

    private static string ExtractStandardCell(IXLCell cell)
    {
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

        if (cell.DataType == XLDataType.Boolean)
        {
            return cell.GetBoolean() ? "true" : "false";
        }

        return cell.DataType == XLDataType.Text
            ? cell.GetString()
            : cell.GetFormattedString();
    }
}
