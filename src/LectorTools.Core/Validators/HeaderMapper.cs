using System.Text;
using LectorTools.Core.Models;

namespace LectorTools.Core.Validators;

/// <summary>
/// Maps flexible English and Indonesian column headers to canonical LOM fields
/// while preserving unrecognized columns in their original order.
/// </summary>
public sealed class HeaderMappingPlan
{
    public required IReadOnlyDictionary<CanonicalSlotField, int> FieldColumnIndices { get; init; }
    public required IReadOnlyList<(int ColumnIndex, string HeaderName)> ExtraColumns { get; init; }
    public required IReadOnlyList<string> MissingRequiredHeaders { get; init; }
    public required IReadOnlyList<string> HeaderErrors { get; init; }

    public IReadOnlyList<string> ExtraColumnHeaders =>
        ExtraColumns.Select(c => c.HeaderName).ToList();

    public bool HasCoveredByColumn =>
        FieldColumnIndices.ContainsKey(CanonicalSlotField.CoveredBy);
}

public static class HeaderMapper
{
    private static readonly CanonicalSlotField[] RequiredFields =
    [
        CanonicalSlotField.Day,
        CanonicalSlotField.Date,
        CanonicalSlotField.Time,
        CanonicalSlotField.Lector
    ];

    private static readonly Dictionary<string, CanonicalSlotField> AliasLookup =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Day
            ["day"] = CanonicalSlotField.Day,
            ["hari"] = CanonicalSlotField.Day,
            ["day_of_week"] = CanonicalSlotField.Day,
            ["nama_hari"] = CanonicalSlotField.Day,
            ["weekday"] = CanonicalSlotField.Day,

            // Date
            ["date"] = CanonicalSlotField.Date,
            ["tanggal"] = CanonicalSlotField.Date,
            ["tgl"] = CanonicalSlotField.Date,
            ["service_date"] = CanonicalSlotField.Date,
            ["mass_date"] = CanonicalSlotField.Date,

            // Time
            ["time"] = CanonicalSlotField.Time,
            ["waktu"] = CanonicalSlotField.Time,
            ["jam"] = CanonicalSlotField.Time,
            ["pukul"] = CanonicalSlotField.Time,
            ["service_time"] = CanonicalSlotField.Time,
            ["mass_time"] = CanonicalSlotField.Time,
            ["schedule_time"] = CanonicalSlotField.Time,

            // Lector
            ["lector"] = CanonicalSlotField.Lector,
            ["lektor"] = CanonicalSlotField.Lector,
            ["nama"] = CanonicalSlotField.Lector,
            ["name"] = CanonicalSlotField.Lector,
            ["assigned_lector"] = CanonicalSlotField.Lector,
            ["nama_lektor"] = CanonicalSlotField.Lector,
            ["petugas"] = CanonicalSlotField.Lector,

            // IsPresent
            ["is_present"] = CanonicalSlotField.IsPresent,
            ["present"] = CanonicalSlotField.IsPresent,
            ["hadir"] = CanonicalSlotField.IsPresent,
            ["kehadiran"] = CanonicalSlotField.IsPresent,
            ["attendance"] = CanonicalSlotField.IsPresent,
            ["status"] = CanonicalSlotField.IsPresent,
            ["status_kehadiran"] = CanonicalSlotField.IsPresent,

            // SwapWith
            ["swap_with"] = CanonicalSlotField.SwapWith,
            ["swap"] = CanonicalSlotField.SwapWith,
            ["tukar"] = CanonicalSlotField.SwapWith,
            ["tukar_dengan"] = CanonicalSlotField.SwapWith,
            ["swapped_with"] = CanonicalSlotField.SwapWith,
            ["tukar_jadwal"] = CanonicalSlotField.SwapWith,

            // Substitute
            ["substitute"] = CanonicalSlotField.Substitute,
            ["sub"] = CanonicalSlotField.Substitute,
            ["ganti"] = CanonicalSlotField.Substitute,
            ["pengganti"] = CanonicalSlotField.Substitute,
            ["digantikan"] = CanonicalSlotField.Substitute,
            ["digantikan_oleh"] = CanonicalSlotField.Substitute,
            ["substituted"] = CanonicalSlotField.Substitute,
            ["substituted_by"] = CanonicalSlotField.Substitute,

            // EmptySlot
            ["empty_slot"] = CanonicalSlotField.EmptySlot,
            ["empty"] = CanonicalSlotField.EmptySlot,
            ["kosong"] = CanonicalSlotField.EmptySlot,
            ["unfilled"] = CanonicalSlotField.EmptySlot,
            ["absen"] = CanonicalSlotField.EmptySlot,
            ["alpa"] = CanonicalSlotField.EmptySlot,
            ["slot_kosong"] = CanonicalSlotField.EmptySlot,

            // CoveredBy (optional helper column)
            ["covered_by"] = CanonicalSlotField.CoveredBy,
            ["penutup"] = CanonicalSlotField.CoveredBy,
            ["cover"] = CanonicalSlotField.CoveredBy,
            ["dicover_oleh"] = CanonicalSlotField.CoveredBy,
            ["ditutup_oleh"] = CanonicalSlotField.CoveredBy,
            ["covering_lector"] = CanonicalSlotField.CoveredBy,
            ["pengisi_kosong"] = CanonicalSlotField.CoveredBy,

            // Notes
            ["notes"] = CanonicalSlotField.Notes,
            ["note"] = CanonicalSlotField.Notes,
            ["catatan"] = CanonicalSlotField.Notes,
            ["keterangan"] = CanonicalSlotField.Notes,
            ["remarks"] = CanonicalSlotField.Notes,
            ["komentar"] = CanonicalSlotField.Notes
        };

    public static string NormalizeHeaderKey(string? rawHeader)
    {
        if (string.IsNullOrWhiteSpace(rawHeader))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(rawHeader.Length);
        bool prevUnderscore = false;

        foreach (char c in rawHeader.Trim())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
                prevUnderscore = false;
            }
            else if (c is ' ' or '_' or '-' or '/' or '.')
            {
                if (!prevUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
        }

        if (sb.Length > 0 && sb[^1] == '_')
        {
            sb.Length--;
        }

        string normalized = sb.ToString();
        foreach (string suffix in new[] { "_required", "_optional", "_wajib", "_opsional" })
        {
            if (normalized.Length > suffix.Length &&
                normalized.EndsWith(suffix, StringComparison.Ordinal))
            {
                return normalized[..^suffix.Length];
            }
        }

        return normalized;
    }

    public static string GetCanonicalFieldName(CanonicalSlotField field) => field switch
    {
        CanonicalSlotField.Day => "day",
        CanonicalSlotField.Date => "date",
        CanonicalSlotField.Time => "time",
        CanonicalSlotField.Lector => "lector",
        CanonicalSlotField.IsPresent => "is_present",
        CanonicalSlotField.SwapWith => "swap_with",
        CanonicalSlotField.Substitute => "substitute",
        CanonicalSlotField.EmptySlot => "empty_slot",
        CanonicalSlotField.CoveredBy => "covered_by",
        CanonicalSlotField.Notes => "notes",
        _ => field.ToString().ToLowerInvariant()
    };

    public static HeaderMappingPlan BuildPlan(IReadOnlyList<string?> rawHeaders)
    {
        var fieldIndices = new Dictionary<CanonicalSlotField, int>();
        var firstRawNameByField = new Dictionary<CanonicalSlotField, string>();
        var extraColumns = new List<(int ColumnIndex, string HeaderName)>();
        var usedExtraNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var headerErrors = new List<string>();

        if (rawHeaders.Count == 0 || rawHeaders.All(string.IsNullOrWhiteSpace))
        {
            headerErrors.Add("Missing header row. Expected column headers on row 1.");
            return new HeaderMappingPlan
            {
                FieldColumnIndices = fieldIndices,
                ExtraColumns = extraColumns,
                MissingRequiredHeaders = RequiredFields.Select(GetCanonicalFieldName).ToList(),
                HeaderErrors = headerErrors
            };
        }

        for (int i = 0; i < rawHeaders.Count; i++)
        {
            string raw = rawHeaders[i]?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(raw))
            {
                continue;
            }

            string normalized = NormalizeHeaderKey(raw);
            if (AliasLookup.TryGetValue(normalized, out CanonicalSlotField canonicalField))
            {
                if (fieldIndices.ContainsKey(canonicalField))
                {
                    string existingRaw = firstRawNameByField[canonicalField];
                    string canonicalName = GetCanonicalFieldName(canonicalField);
                    headerErrors.Add(
                        $"Duplicate columns mapped to '{canonicalName}' ('{existingRaw}' and '{raw}').");
                }
                else
                {
                    fieldIndices[canonicalField] = i;
                    firstRawNameByField[canonicalField] = raw;
                }
            }
            else
            {
                string extraName = raw;
                int suffix = 2;
                while (!usedExtraNames.Add(extraName))
                {
                    extraName = $"{raw} ({suffix++})";
                }

                extraColumns.Add((i, extraName));
            }
        }

        var missingRequired = new List<string>();
        foreach (CanonicalSlotField required in RequiredFields)
        {
            if (!fieldIndices.ContainsKey(required))
            {
                missingRequired.Add(GetCanonicalFieldName(required));
            }
        }

        return new HeaderMappingPlan
        {
            FieldColumnIndices = fieldIndices,
            ExtraColumns = extraColumns,
            MissingRequiredHeaders = missingRequired,
            HeaderErrors = headerErrors
        };
    }

    public static RawSlotImportRow CreateRow(
        HeaderMappingPlan plan,
        int sourceRowNumber,
        IReadOnlyList<string?> cellValues)
    {
        string? GetField(CanonicalSlotField field)
        {
            if (plan.FieldColumnIndices.TryGetValue(field, out int idx) && idx < cellValues.Count)
            {
                return cellValues[idx];
            }

            return null;
        }

        var extras = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((int colIdx, string headerName) in plan.ExtraColumns)
        {
            string val = colIdx < cellValues.Count ? (cellValues[colIdx] ?? string.Empty) : string.Empty;
            extras[headerName] = val;
        }

        return new RawSlotImportRow
        {
            SourceRowNumber = sourceRowNumber,
            Day = GetField(CanonicalSlotField.Day),
            Date = GetField(CanonicalSlotField.Date),
            Time = GetField(CanonicalSlotField.Time),
            Lector = GetField(CanonicalSlotField.Lector),
            IsPresent = GetField(CanonicalSlotField.IsPresent),
            SwapWith = GetField(CanonicalSlotField.SwapWith),
            Substitute = GetField(CanonicalSlotField.Substitute),
            EmptySlot = GetField(CanonicalSlotField.EmptySlot),
            CoveredBy = GetField(CanonicalSlotField.CoveredBy),
            Notes = GetField(CanonicalSlotField.Notes),
            ExtraColumns = extras
        };
    }

    public static bool IsCompletelyBlankRow(IReadOnlyList<string?> cellValues) =>
        cellValues.Count == 0 || cellValues.All(string.IsNullOrWhiteSpace);
}
