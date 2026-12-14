using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Infrastructure.Liturgical;

/// <summary>
/// Loads the normalized offline Indonesian Catholic liturgical reading database
/// from JSON files in Data/Liturgical/ relative to <see cref="AppContext.BaseDirectory"/>
/// (or an explicit custom directory for testing). Uses System.Text.Json with zero extra dependencies.
/// </summary>
public sealed class JsonLiturgicalReadingRepository : ILiturgicalReadingRepository
{
    public const string DefaultRelativeDirectory = "Data/Liturgical";
    public const string CalendarFileName = "liturgical-calendar.json";
    public const string SundayReadingsFileName = "sunday-readings.json";
    public const string WeekdayReadingsFileName = "weekday-readings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly string _dataDirectory;
    private readonly Lazy<LiturgicalDatabase> _cachedDatabase;

    public string DataDirectory => _dataDirectory;

    public JsonLiturgicalReadingRepository(string? dataDirectory = null)
    {
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(AppContext.BaseDirectory, "Data", "Liturgical")
            : Path.GetFullPath(dataDirectory);

        _cachedDatabase = new Lazy<LiturgicalDatabase>(
            LoadDatabaseCore,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public LiturgicalDatabase LoadDatabase() => _cachedDatabase.Value;

    private LiturgicalDatabase LoadDatabaseCore()
    {
        string calendarPath = Path.Combine(_dataDirectory, CalendarFileName);
        string sundayPath = Path.Combine(_dataDirectory, SundayReadingsFileName);
        string weekdayPath = Path.Combine(_dataDirectory, WeekdayReadingsFileName);

        string schemaVersion = "1.0.0";
        string? verifiedRange = null;
        var fixedCelebrations = new List<FixedCelebrationRule>();
        var dateOverrides = new Dictionary<DateOnly, LiturgicalDateOverride>();
        var sundayReadings = new Dictionary<(string Key, string Cycle), LiturgicalReadingEntry>();
        var weekdayReadings = new Dictionary<(string Key, string Cycle), LiturgicalReadingEntry>();

        if (File.Exists(calendarPath))
        {
            CalendarFileDto? calendarDto = DeserializeFile<CalendarFileDto>(calendarPath);
            if (calendarDto is not null)
            {
                if (!string.IsNullOrWhiteSpace(calendarDto.SchemaVersion))
                {
                    schemaVersion = calendarDto.SchemaVersion;
                }

                verifiedRange = calendarDto.Metadata?.VerifiedYearRange;

                if (calendarDto.FixedCelebrations is not null)
                {
                    foreach (FixedCelebrationDto item in calendarDto.FixedCelebrations)
                    {
                        if (string.IsNullOrWhiteSpace(item.MonthDay) || string.IsNullOrWhiteSpace(item.LiturgicalKey))
                        {
                            continue;
                        }

                        fixedCelebrations.Add(new FixedCelebrationRule
                        {
                            MonthDay = item.MonthDay.Trim(),
                            LiturgicalKey = item.LiturgicalKey.Trim(),
                            Rank = item.Rank?.Trim() ?? "Feast",
                            OverridesOrdinarySunday = item.OverridesOrdinarySunday,
                            TransferIfSunday = item.TransferIfSunday?.Trim(),
                            TitleIndonesian = item.TitleId?.Trim() ?? item.LiturgicalKey.Trim()
                        });
                    }
                }

                if (calendarDto.DateOverrides is not null)
                {
                    foreach (DateOverrideDto item in calendarDto.DateOverrides)
                    {
                        if (string.IsNullOrWhiteSpace(item.Date) ||
                            !DateOnly.TryParseExact(item.Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedDate) ||
                            string.IsNullOrWhiteSpace(item.ReadingTitle))
                        {
                            continue;
                        }

                        dateOverrides[parsedDate] = new LiturgicalDateOverride
                        {
                            Date = parsedDate,
                            LiturgicalKey = item.LiturgicalKey?.Trim() ?? string.Empty,
                            LiturgicalYear = item.LiturgicalYear?.Trim(),
                            WeekdayCycle = item.WeekdayCycle?.Trim(),
                            LiturgicalSeason = item.LiturgicalSeason?.Trim() ?? string.Empty,
                            CelebrationTitle = item.CelebrationTitle?.Trim() ?? string.Empty,
                            BacaanPertama = item.BacaanPertama?.Trim() ?? string.Empty,
                            MazmurTanggapan = item.MazmurTanggapan?.Trim() ?? string.Empty,
                            BacaanKedua = string.IsNullOrWhiteSpace(item.BacaanKedua) ? null : item.BacaanKedua.Trim(),
                            BacaanInjil = item.BacaanInjil?.Trim() ?? string.Empty,
                            ReadingTitle = item.ReadingTitle.Trim(),
                            Source = item.Source?.Trim() ?? string.Empty
                        };
                    }
                }
            }
        }

        if (File.Exists(sundayPath))
        {
            ReadingFileDto? sundayDto = DeserializeFile<ReadingFileDto>(sundayPath);
            if (sundayDto?.Entries is not null)
            {
                foreach (ReadingEntryDto item in sundayDto.Entries)
                {
                    if (string.IsNullOrWhiteSpace(item.LiturgicalKey) || string.IsNullOrWhiteSpace(item.ReadingTitle))
                    {
                        continue;
                    }

                    string key = item.LiturgicalKey.Trim();
                    string cycle = string.IsNullOrWhiteSpace(item.LiturgicalYear) ? "ALL" : item.LiturgicalYear.Trim();
                    sundayReadings[(key, cycle)] = MapReadingEntry(item, key);
                }
            }
        }

        if (File.Exists(weekdayPath))
        {
            ReadingFileDto? weekdayDto = DeserializeFile<ReadingFileDto>(weekdayPath);
            if (weekdayDto?.Entries is not null)
            {
                foreach (ReadingEntryDto item in weekdayDto.Entries)
                {
                    if (string.IsNullOrWhiteSpace(item.LiturgicalKey) || string.IsNullOrWhiteSpace(item.ReadingTitle))
                    {
                        continue;
                    }

                    string key = item.LiturgicalKey.Trim();
                    string cycle = string.IsNullOrWhiteSpace(item.WeekdayCycle) ? "ALL" : item.WeekdayCycle.Trim();
                    weekdayReadings[(key, cycle)] = MapReadingEntry(item, key);
                }
            }
        }

        return new LiturgicalDatabase
        {
            SchemaVersion = schemaVersion,
            VerifiedYearRange = verifiedRange,
            FixedCelebrations = fixedCelebrations,
            DateOverrides = dateOverrides,
            SundayReadings = sundayReadings,
            WeekdayReadings = weekdayReadings
        };
    }

    private static T? DeserializeFile<T>(string filePath)
    {
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return JsonSerializer.Deserialize<T>(stream, JsonOptions);
    }

    private static LiturgicalReadingEntry MapReadingEntry(ReadingEntryDto item, string key) => new()
    {
        LiturgicalKey = key,
        LiturgicalYear = string.IsNullOrWhiteSpace(item.LiturgicalYear) ? null : item.LiturgicalYear.Trim(),
        WeekdayCycle = string.IsNullOrWhiteSpace(item.WeekdayCycle) ? null : item.WeekdayCycle.Trim(),
        LiturgicalSeason = item.LiturgicalSeason?.Trim() ?? string.Empty,
        CelebrationTitle = item.CelebrationTitle?.Trim() ?? string.Empty,
        BacaanPertama = item.BacaanPertama?.Trim() ?? string.Empty,
        MazmurTanggapan = item.MazmurTanggapan?.Trim() ?? string.Empty,
        BacaanKedua = string.IsNullOrWhiteSpace(item.BacaanKedua) ? null : item.BacaanKedua.Trim(),
        BacaanInjil = item.BacaanInjil?.Trim() ?? string.Empty,
        ReadingTitle = item.ReadingTitle?.Trim() ?? string.Empty,
        Source = item.Source?.Trim() ?? string.Empty
    };

    private sealed class CalendarFileDto
    {
        [JsonPropertyName("schema_version")]
        public string? SchemaVersion { get; set; }

        [JsonPropertyName("metadata")]
        public CalendarMetadataDto? Metadata { get; set; }

        [JsonPropertyName("fixed_celebrations")]
        public List<FixedCelebrationDto>? FixedCelebrations { get; set; }

        [JsonPropertyName("date_overrides")]
        public List<DateOverrideDto>? DateOverrides { get; set; }
    }

    private sealed class CalendarMetadataDto
    {
        [JsonPropertyName("verified_year_range")]
        public string? VerifiedYearRange { get; set; }
    }

    private sealed class FixedCelebrationDto
    {
        [JsonPropertyName("month_day")]
        public string? MonthDay { get; set; }

        [JsonPropertyName("liturgical_key")]
        public string? LiturgicalKey { get; set; }

        [JsonPropertyName("rank")]
        public string? Rank { get; set; }

        [JsonPropertyName("overrides_ordinary_sunday")]
        public bool OverridesOrdinarySunday { get; set; }

        [JsonPropertyName("transfer_if_sunday")]
        public string? TransferIfSunday { get; set; }

        [JsonPropertyName("title_id")]
        public string? TitleId { get; set; }
    }

    private sealed class DateOverrideDto
    {
        [JsonPropertyName("date")]
        public string? Date { get; set; }

        [JsonPropertyName("liturgical_key")]
        public string? LiturgicalKey { get; set; }

        [JsonPropertyName("liturgical_year")]
        public string? LiturgicalYear { get; set; }

        [JsonPropertyName("weekday_cycle")]
        public string? WeekdayCycle { get; set; }

        [JsonPropertyName("liturgical_season")]
        public string? LiturgicalSeason { get; set; }

        [JsonPropertyName("celebration_title")]
        public string? CelebrationTitle { get; set; }

        [JsonPropertyName("bacaan_pertama")]
        public string? BacaanPertama { get; set; }

        [JsonPropertyName("mazmur_tanggapan")]
        public string? MazmurTanggapan { get; set; }

        [JsonPropertyName("bacaan_kedua")]
        public string? BacaanKedua { get; set; }

        [JsonPropertyName("bacaan_injil")]
        public string? BacaanInjil { get; set; }

        [JsonPropertyName("reading_title")]
        public string? ReadingTitle { get; set; }

        [JsonPropertyName("source")]
        public string? Source { get; set; }
    }

    private sealed class ReadingFileDto
    {
        [JsonPropertyName("entries")]
        public List<ReadingEntryDto>? Entries { get; set; }
    }

    private sealed class ReadingEntryDto
    {
        [JsonPropertyName("liturgical_key")]
        public string? LiturgicalKey { get; set; }

        [JsonPropertyName("liturgical_year")]
        public string? LiturgicalYear { get; set; }

        [JsonPropertyName("weekday_cycle")]
        public string? WeekdayCycle { get; set; }

        [JsonPropertyName("liturgical_season")]
        public string? LiturgicalSeason { get; set; }

        [JsonPropertyName("celebration_title")]
        public string? CelebrationTitle { get; set; }

        [JsonPropertyName("bacaan_pertama")]
        public string? BacaanPertama { get; set; }

        [JsonPropertyName("mazmur_tanggapan")]
        public string? MazmurTanggapan { get; set; }

        [JsonPropertyName("bacaan_kedua")]
        public string? BacaanKedua { get; set; }

        [JsonPropertyName("bacaan_injil")]
        public string? BacaanInjil { get; set; }

        [JsonPropertyName("reading_title")]
        public string? ReadingTitle { get; set; }

        [JsonPropertyName("source")]
        public string? Source { get; set; }
    }
}
