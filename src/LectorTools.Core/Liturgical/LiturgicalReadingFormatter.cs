using LectorTools.Core.Models;

namespace LectorTools.Core.Liturgical;

/// <summary>
/// Formats verified Indonesian Catholic liturgical readings into readable multiline
/// <c>reading_title</c> strings tailored to Mass type:
/// <list type="bullet">
///   <item><description><see cref="MassType.Harian"/>: Bacaan I, Mazmur Tanggapan, Injil</description></item>
///   <item><description><see cref="MassType.Mingguan"/>: Bacaan I, Bacaan II, Injil (omits Mazmur Tanggapan)</description></item>
/// </list>
/// Never invents or substitutes missing components; returns <c>null</c> when no required reading components exist.
/// </summary>
public static class LiturgicalReadingFormatter
{
    /// <summary>
    /// Formats a <see cref="LiturgicalReadingEntry"/> into a multiline <c>reading_title</c> for the given <paramref name="massType"/>.
    /// Returns <c>null</c> if none of the required reading components for that Mass type are available.
    /// </summary>
    public static string? FormatReadingTitle(LiturgicalReadingEntry entry, MassType massType)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return FormatReadingTitle(
            massType,
            entry.CelebrationTitle,
            entry.BacaanPertama,
            entry.BacaanPertamaTitle,
            entry.MazmurTanggapan,
            entry.MazmurTanggapanTitle,
            entry.BacaanKedua,
            entry.BacaanKeduaTitle,
            entry.BacaanInjil,
            entry.BacaanInjilTitle);
    }

    /// <summary>
    /// Formats a <see cref="LiturgicalReadingResolution"/> into a multiline <c>reading_title</c>.
    /// Returns <c>null</c> if the resolution is unavailable or lacks all required reading components.
    /// </summary>
    public static string? FormatReadingTitle(LiturgicalReadingResolution resolution, MassType? massTypeOverride = null)
    {
        ArgumentNullException.ThrowIfNull(resolution);

        if (!resolution.IsAvailable)
        {
            return null;
        }

        MassType massType = massTypeOverride ?? resolution.Context.RequestedMassType;
        return FormatReadingTitle(
            massType,
            resolution.CelebrationTitle,
            resolution.BacaanPertama,
            resolution.BacaanPertamaTitle,
            resolution.MazmurTanggapan,
            resolution.MazmurTanggapanTitle,
            resolution.BacaanKedua,
            resolution.BacaanKeduaTitle,
            resolution.BacaanInjil,
            resolution.BacaanInjilTitle);
    }

    private static string? FormatReadingTitle(
        MassType massType,
        string? celebrationTitle,
        string? bacaanPertama,
        string? bacaanPertamaTitle,
        string? mazmurTanggapan,
        string? mazmurTanggapanTitle,
        string? bacaanKedua,
        string? bacaanKeduaTitle,
        string? bacaanInjil,
        string? bacaanInjilTitle)
    {
        var readingLines = new List<string>(3);

        string? firstReading = FormatComponent(bacaanPertama, bacaanPertamaTitle);
        if (firstReading is not null)
        {
            readingLines.Add($"Bacaan I: {firstReading}");
        }

        if (massType == MassType.Harian)
        {
            string? psalm = FormatComponent(mazmurTanggapan, mazmurTanggapanTitle);
            if (psalm is not null)
            {
                readingLines.Add($"Mazmur Tanggapan: {psalm}");
            }
        }
        else
        {
            // Weekly Mass (Mingguan) includes Bacaan II and intentionally omits Mazmur Tanggapan
            // because the Responsorial Psalm is handled by other singers.
            string? secondReading = FormatComponent(bacaanKedua, bacaanKeduaTitle);
            if (secondReading is not null)
            {
                readingLines.Add($"Bacaan II: {secondReading}");
            }
        }

        string? gospel = FormatComponent(bacaanInjil, bacaanInjilTitle);
        if (gospel is not null)
        {
            readingLines.Add($"Injil: {gospel}");
        }

        if (readingLines.Count == 0)
        {
            return null;
        }

        string? trimmedCelebration = string.IsNullOrWhiteSpace(celebrationTitle)
            ? null
            : celebrationTitle.Trim();

        if (trimmedCelebration is not null)
        {
            var allLines = new List<string>(readingLines.Count + 1) { trimmedCelebration };
            allLines.AddRange(readingLines);
            return string.Join("\n", allLines);
        }

        return string.Join("\n", readingLines);
    }

    private static string? FormatComponent(string? scriptureReference, string? indonesianTitle)
    {
        string? reference = string.IsNullOrWhiteSpace(scriptureReference) ? null : scriptureReference.Trim();
        string? title = string.IsNullOrWhiteSpace(indonesianTitle) ? null : indonesianTitle.Trim();

        if (reference is not null && title is not null)
        {
            return $"{reference} — {title}";
        }

        return reference ?? title;
    }
}
