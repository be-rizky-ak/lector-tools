using System.Text;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;

namespace LectorTools.Infrastructure.Csv;

/// <summary>
/// RFC 4180 compliant UTF-8 CSV reader and formatter using native .NET APIs.
/// Handles quoted fields, embedded commas, escaped quotes (""), and multiline cells cleanly.
/// </summary>
public static class CsvSerializer
{
    public static List<(int RowNumber, List<string> Fields)> ParseRecords(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);

        string content = reader.ReadToEnd();
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        char delimiter = DetectDelimiter(content);
        var records = new List<(int RowNumber, List<string> Fields)>();
        var currentRow = new List<string>();
        var currentField = new StringBuilder();

        bool inQuotes = false;
        int currentLine = 1;
        int recordStartLine = 1;
        bool atFieldStart = true;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '\r')
                    {
                        if (i + 1 < content.Length && content[i + 1] == '\n')
                        {
                            currentField.Append("\r\n");
                            i++;
                        }
                        else
                        {
                            currentField.Append('\n');
                        }

                        currentLine++;
                    }
                    else if (c == '\n')
                    {
                        currentField.Append('\n');
                        currentLine++;
                    }
                    else
                    {
                        currentField.Append(c);
                    }
                }
            }
            else
            {
                if (atFieldStart && c == '"')
                {
                    inQuotes = true;
                    atFieldStart = false;
                }
                else if (c == delimiter)
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    atFieldStart = true;
                }
                else if (c is '\r' or '\n')
                {
                    if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                    {
                        i++;
                    }

                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    records.Add((recordStartLine, currentRow));
                    currentRow = [];
                    atFieldStart = true;

                    currentLine++;
                    recordStartLine = currentLine;
                }
                else
                {
                    currentField.Append(c);
                    atFieldStart = false;
                }
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            records.Add((recordStartLine, currentRow));
        }

        return records;
    }

    public static string FormatLine(IEnumerable<string?> fields)
    {
        var sb = new StringBuilder();
        bool first = true;

        foreach (string? field in fields)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            sb.Append(EscapeField(field));
        }

        return sb.ToString();
    }

    public static string EscapeField(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool mustQuote = value.IndexOfAny([',', '"', '\r', '\n']) >= 0 ||
                         char.IsWhiteSpace(value[0]) ||
                         char.IsWhiteSpace(value[^1]);

        if (!mustQuote)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static char DetectDelimiter(string content)
    {
        int commas = 0;
        int semicolons = 0;
        bool inQuotes = false;

        foreach (char c in content)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes)
            {
                if (c is '\r' or '\n')
                {
                    break;
                }

                if (c == ',') commas++;
                else if (c == ';') semicolons++;
            }
        }

        return commas == 0 && semicolons >= 3 ? ';' : ',';
    }
}

/// <summary>
/// Reads LOM attendance slots from UTF-8 .csv files.
/// </summary>
public sealed class CsvAttendanceReader : IAttendanceReader
{
    public async Task<SlotImportBatch> ReadAsync(
        string filePath,
        string? worksheetName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string fullPath = Path.GetFullPath(filePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("CSV file not found.", fullPath);
        }

        return await Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite);
            using var reader = new StreamReader(
                stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);

            List<(int RowNumber, List<string> Fields)> parsed = CsvSerializer.ParseRecords(reader);
            if (parsed.Count == 0)
            {
                return new SlotImportBatch
                {
                    SourceFilePath = fullPath,
                    MissingRequiredHeaders = ["day", "date", "time", "lector"],
                    HeaderErrors = ["The CSV file is empty."]
                };
            }

            List<string?> headerCells = parsed[0].Fields.Select(f => (string?)f).ToList();
            HeaderMappingPlan plan = HeaderMapper.BuildPlan(headerCells);

            var rows = new List<RawSlotImportRow>();
            for (int i = 1; i < parsed.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                (int rowNum, List<string> fields) = parsed[i];
                List<string?> nullableFields = fields.Select(f => (string?)f).ToList();
                if (HeaderMapper.IsCompletelyBlankRow(nullableFields))
                {
                    continue;
                }

                rows.Add(HeaderMapper.CreateRow(plan, rowNum, nullableFields));
            }

            return new SlotImportBatch
            {
                SourceFilePath = fullPath,
                Rows = rows,
                ExtraColumnHeaders = plan.ExtraColumnHeaders,
                MissingRequiredHeaders = plan.MissingRequiredHeaders,
                HeaderErrors = plan.HeaderErrors,
                HasCoveredByColumn = plan.HasCoveredByColumn
            };
        }, cancellationToken);
    }
}
