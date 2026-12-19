using LectorTools.Core.Liturgical;

namespace LectorTools.Core.Models;

/// <summary>
/// Three-year Sunday lectionary cycle (Ordo Lectionum Missae: Tahun A, B, C).
/// </summary>
public enum LiturgicalYearCycle
{
    A = 0,
    B = 1,
    C = 2
}

/// <summary>
/// Two-year Weekday lectionary cycle for Ordinary Time (Tahun I = odd liturgical year, Tahun II = even).
/// </summary>
public enum WeekdayCycle
{
    I = 1,
    II = 2
}

/// <summary>
/// Status of the reading title on a Daily Mass schedule assignment.
/// </summary>
public enum ReadingTitleStatus
{
    Unavailable = 0,
    Auto = 1,
    Edited = 2
}

/// <summary>
/// Normalized liturgical reading record loaded from the offline JSON database
/// (Scripture references and Indonesian celebration/reading titles only — never full Bible passages).
/// </summary>
public sealed class LiturgicalReadingEntry
{
    public required string LiturgicalKey { get; init; }
    public string? LiturgicalYear { get; init; }
    public string? WeekdayCycle { get; init; }
    public required string LiturgicalSeason { get; init; }
    public required string CelebrationTitle { get; init; }
    public required string BacaanPertama { get; init; }
    public string? BacaanPertamaTitle { get; init; }
    public required string MazmurTanggapan { get; init; }
    public string? MazmurTanggapanTitle { get; init; }
    public string? BacaanKedua { get; init; }
    public string? BacaanKeduaTitle { get; init; }
    public required string BacaanInjil { get; init; }
    public string? BacaanInjilTitle { get; init; }
    public required string ReadingTitle { get; init; }
    public required string Source { get; init; }
}

/// <summary>
/// Verified date-specific liturgical reading override (e.g., transferred solemnity or KWI feast/memorial with proper readings).
/// </summary>
public sealed class LiturgicalDateOverride
{
    public required DateOnly Date { get; init; }
    public required string LiturgicalKey { get; init; }
    public string? LiturgicalYear { get; init; }
    public string? WeekdayCycle { get; init; }
    public required string LiturgicalSeason { get; init; }
    public required string CelebrationTitle { get; init; }
    public required string BacaanPertama { get; init; }
    public string? BacaanPertamaTitle { get; init; }
    public required string MazmurTanggapan { get; init; }
    public string? MazmurTanggapanTitle { get; init; }
    public string? BacaanKedua { get; init; }
    public string? BacaanKeduaTitle { get; init; }
    public required string BacaanInjil { get; init; }
    public string? BacaanInjilTitle { get; init; }
    public required string ReadingTitle { get; init; }
    public required string Source { get; init; }

    public LiturgicalReadingEntry ToReadingEntry() => new()
    {
        LiturgicalKey = LiturgicalKey,
        LiturgicalYear = LiturgicalYear,
        WeekdayCycle = WeekdayCycle,
        LiturgicalSeason = LiturgicalSeason,
        CelebrationTitle = CelebrationTitle,
        BacaanPertama = BacaanPertama,
        BacaanPertamaTitle = BacaanPertamaTitle,
        MazmurTanggapan = MazmurTanggapan,
        MazmurTanggapanTitle = MazmurTanggapanTitle,
        BacaanKedua = BacaanKedua,
        BacaanKeduaTitle = BacaanKeduaTitle,
        BacaanInjil = BacaanInjil,
        BacaanInjilTitle = BacaanInjilTitle,
        ReadingTitle = ReadingTitle,
        Source = Source
    };
}

/// <summary>
/// Fixed calendar celebration definition from liturgical-calendar.json.
/// </summary>
public sealed class FixedCelebrationRule
{
    public required string MonthDay { get; init; }
    public required string LiturgicalKey { get; init; }
    public required string Rank { get; init; }
    public bool OverridesOrdinarySunday { get; init; }
    public string? TransferIfSunday { get; init; }
    public required string TitleIndonesian { get; init; }
}

/// <summary>
/// In-memory representation of the normalized offline liturgical database.
/// </summary>
public sealed class LiturgicalDatabase
{
    public string SchemaVersion { get; init; } = "1.0.0";
    public string? VerifiedYearRange { get; init; }
    public IReadOnlyList<FixedCelebrationRule> FixedCelebrations { get; init; } = [];
    public IReadOnlyDictionary<DateOnly, LiturgicalDateOverride> DateOverrides { get; init; } =
        new Dictionary<DateOnly, LiturgicalDateOverride>();
    public IReadOnlyDictionary<(string Key, string Cycle), LiturgicalReadingEntry> SundayReadings { get; init; } =
        new Dictionary<(string Key, string Cycle), LiturgicalReadingEntry>();
    public IReadOnlyDictionary<(string Key, string Cycle), LiturgicalReadingEntry> WeekdayReadings { get; init; } =
        new Dictionary<(string Key, string Cycle), LiturgicalReadingEntry>();
}

/// <summary>
/// Computed liturgical calendar context for a specific Mass date and MassType.
/// </summary>
public sealed class LiturgicalDateContext
{
    public required DateOnly RequestedDate { get; init; }
    public required MassType RequestedMassType { get; init; }
    public required DateOnly EffectiveLiturgicalDate { get; init; }
    public required bool IsSaturdayVigil { get; init; }
    public required int LiturgicalYear { get; init; }
    public required LiturgicalYearCycle SundayCycle { get; init; }
    public required WeekdayCycle WeekdayCycle { get; init; }
    public required string LiturgicalSeason { get; init; }
    public required string LiturgicalKey { get; init; }
    public required bool UsesSundayReadingsTable { get; init; }
    public required string LookupCycleKey { get; init; }
}

/// <summary>
/// Result of resolving liturgical readings for a Mass date and MassType.
/// Explicitly distinguishes verified available readings from unavailable ones (never fabricates readings).
/// </summary>
public sealed class LiturgicalReadingResolution
{
    public required bool IsAvailable { get; init; }
    public required LiturgicalDateContext Context { get; init; }
    public bool IsDateOverride { get; init; }
    public string? LiturgicalSeason { get; init; }
    public string? CelebrationTitle { get; init; }
    public string? BacaanPertama { get; init; }
    public string? BacaanPertamaTitle { get; init; }
    public string? MazmurTanggapan { get; init; }
    public string? MazmurTanggapanTitle { get; init; }
    public string? BacaanKedua { get; init; }
    public string? BacaanKeduaTitle { get; init; }
    public string? BacaanInjil { get; init; }
    public string? BacaanInjilTitle { get; init; }
    public string? ReadingTitle { get; init; }
    public string? Source { get; init; }
    public string? UnavailableReason { get; init; }

    public static LiturgicalReadingResolution Available(
        LiturgicalDateContext context,
        LiturgicalReadingEntry entry,
        bool isDateOverride = false,
        string? formattedReadingTitle = null) => new()
    {
        IsAvailable = true,
        Context = context,
        IsDateOverride = isDateOverride,
        LiturgicalSeason = entry.LiturgicalSeason,
        CelebrationTitle = entry.CelebrationTitle,
        BacaanPertama = entry.BacaanPertama,
        BacaanPertamaTitle = entry.BacaanPertamaTitle,
        MazmurTanggapan = entry.MazmurTanggapan,
        MazmurTanggapanTitle = entry.MazmurTanggapanTitle,
        BacaanKedua = entry.BacaanKedua,
        BacaanKeduaTitle = entry.BacaanKeduaTitle,
        BacaanInjil = entry.BacaanInjil,
        BacaanInjilTitle = entry.BacaanInjilTitle,
        ReadingTitle = formattedReadingTitle ?? LiturgicalReadingFormatter.FormatReadingTitle(entry, context.RequestedMassType) ?? entry.ReadingTitle,
        Source = entry.Source
    };

    public static LiturgicalReadingResolution Unavailable(
        LiturgicalDateContext context,
        string reason) => new()
    {
        IsAvailable = false,
        Context = context,
        LiturgicalSeason = context.LiturgicalSeason,
        UnavailableReason = reason
    };
}
