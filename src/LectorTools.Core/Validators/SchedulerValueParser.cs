using System.Globalization;
using LectorTools.Core.Models;

namespace LectorTools.Core.Validators;

/// <summary>
/// Centralized parser for scheduler workbook tokens (booleans in Indonesian &amp; English,
/// request modes, Mass types, time periods, weekly days, weekdays, positive integers, and normalized lector keys).
/// </summary>
public static class SchedulerValueParser
{
    private static readonly HashSet<string> TrueTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "1", "yes", "y", "ya", "v", "✓", "✔"
    };

    private static readonly HashSet<string> FalseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "false", "0", "no", "n", "tidak"
    };

    private static readonly Dictionary<string, DayOfWeek> DayOfWeekLookup =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["monday"] = DayOfWeek.Monday,
            ["senin"] = DayOfWeek.Monday,
            ["tuesday"] = DayOfWeek.Tuesday,
            ["selasa"] = DayOfWeek.Tuesday,
            ["wednesday"] = DayOfWeek.Wednesday,
            ["rabu"] = DayOfWeek.Wednesday,
            ["thursday"] = DayOfWeek.Thursday,
            ["kamis"] = DayOfWeek.Thursday,
            ["friday"] = DayOfWeek.Friday,
            ["jumat"] = DayOfWeek.Friday,
            ["jum'at"] = DayOfWeek.Friday,
            ["saturday"] = DayOfWeek.Saturday,
            ["sabtu"] = DayOfWeek.Saturday,
            ["sunday"] = DayOfWeek.Sunday,
            ["minggu"] = DayOfWeek.Sunday
        };

    public static string NormalizeLectorKey(string rawName) =>
        SlotValueParser.NormalizePersonName(rawName).Trim().ToLowerInvariant();

    public static bool TryParsePositiveInt(string? raw, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    public static bool TryParsePriority(string? raw, out int priority)
    {
        priority = 1;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("low", StringComparison.OrdinalIgnoreCase))
        {
            priority = 1;
            return true;
        }

        if (trimmed.Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            priority = 1;
            return true;
        }

        if (trimmed.Equals("medium", StringComparison.OrdinalIgnoreCase))
        {
            priority = 2;
            return true;
        }

        if (trimmed.Equals("high", StringComparison.OrdinalIgnoreCase))
        {
            priority = 3;
            return true;
        }

        return TryParsePositiveInt(trimmed, out priority);
    }

    public static string FormatPriorityLabel(int priority, string? rawPriority = null)
    {
        if (!string.IsNullOrWhiteSpace(rawPriority))
        {
            string trimmed = rawPriority.Trim().ToLowerInvariant();
            if (trimmed is "low" or "normal" or "medium" or "high")
            {
                return trimmed;
            }
        }

        return priority switch
        {
            1 => "normal",
            2 => "medium",
            3 => "high",
            _ => priority.ToString(CultureInfo.InvariantCulture)
        };
    }

    public static bool TryParseBoolean(string? raw, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (TrueTokens.Contains(trimmed))
        {
            value = true;
            return true;
        }

        if (FalseTokens.Contains(trimmed))
        {
            value = false;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses an optional boolean flag where blank/whitespace defaults to false,
    /// while any non-empty unrecognized token returns false (validation error).
    /// </summary>
    public static bool TryParseOptionalBoolean(string? raw, out bool value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = false;
            return true;
        }

        return TryParseBoolean(raw, out value);
    }

    /// <summary>
    /// Returns true when the cell value is blank/whitespace or a recognized false token
    /// (e.g., Tidak, No, false, 0). Returns false for true tokens or unrecognized non-empty text.
    /// </summary>
    public static bool IsBlankOrFalse(string? raw) =>
        TryParseOptionalBoolean(raw, out bool value) && !value;

    public static bool TryParseRequestMode(string? raw, out RequestMode mode)
    {
        mode = RequestMode.Include;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("include", StringComparison.OrdinalIgnoreCase))
        {
            mode = RequestMode.Include;
            return true;
        }

        if (trimmed.Equals("exclude", StringComparison.OrdinalIgnoreCase))
        {
            mode = RequestMode.Exclude;
            return true;
        }

        return false;
    }

    public static bool TryParseDayOfWeek(string? raw, out DayOfWeek dayOfWeek)
    {
        dayOfWeek = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return DayOfWeekLookup.TryGetValue(raw.Trim(), out dayOfWeek);
    }

    public static bool TryParseMassType(string? raw, out MassType massType)
    {
        massType = MassType.Harian;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("harian", StringComparison.OrdinalIgnoreCase))
        {
            massType = MassType.Harian;
            return true;
        }

        if (trimmed.Equals("mingguan", StringComparison.OrdinalIgnoreCase))
        {
            massType = MassType.Mingguan;
            return true;
        }

        return false;
    }

    public static bool TryParseTimePeriod(string? raw, out MassTimePeriod timePeriod)
    {
        timePeriod = MassTimePeriod.Pagi;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("pagi", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("morning", StringComparison.OrdinalIgnoreCase))
        {
            timePeriod = MassTimePeriod.Pagi;
            return true;
        }

        if (trimmed.Equals("sore", StringComparison.OrdinalIgnoreCase))
        {
            timePeriod = MassTimePeriod.Sore;
            return true;
        }

        return false;
    }

    public static bool TryParseWeeklyDay(string? raw, out WeeklyMassDay weeklyDay)
    {
        weeklyDay = WeeklyMassDay.Sabtu;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("sabtu", StringComparison.OrdinalIgnoreCase))
        {
            weeklyDay = WeeklyMassDay.Sabtu;
            return true;
        }

        if (trimmed.Equals("minggu", StringComparison.OrdinalIgnoreCase))
        {
            weeklyDay = WeeklyMassDay.Minggu;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Parses required lector gender strictly from canonical Indonesian labels ("Laki-laki" or "Perempuan"),
    /// trimming whitespace and matching case-insensitively. Never infers gender from a lector's name.
    /// </summary>
    public static bool TryParseGender(string? raw, out LectorGender gender)
    {
        gender = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("Laki-laki", StringComparison.OrdinalIgnoreCase))
        {
            gender = LectorGender.LakiLaki;
            return true;
        }

        if (trimmed.Equals("Perempuan", StringComparison.OrdinalIgnoreCase))
        {
            gender = LectorGender.Perempuan;
            return true;
        }

        return false;
    }

    public static string FormatGender(LectorGender gender) => LectorProfile.FormatGender(gender);
}
