using LectorTools.Core.Models;

namespace LectorTools.Core.Liturgical;

/// <summary>
/// Deterministic Indonesian Catholic (KWI) liturgical calendar resolver.
/// Handles First Sunday of Advent liturgical year boundaries, A/B/C Sunday cycles,
/// I/II Weekday cycles, Meeus-Jones-Butcher Easter Computus, KWI movable feast rules
/// (Epiphany on Sunday Jan 2-8, Ascension on Thursday Easter+39, Corpus Christi on Sunday Easter+63),
/// fixed solemnities (including August 17 Hari Raya Kemerdekaan RI and Dec 8/9 transfer),
/// and Saturday Vigil mapping (Saturday Mingguan -> Sunday readings of date.AddDays(1)).
/// </summary>
public static class LiturgicalCalendarResolver
{
    private static readonly Dictionary<string, (string Key, bool OverridesOrdinarySunday)> DefaultFixedCelebrations =
        new(StringComparer.Ordinal)
        {
            ["01-01"] = ("solemnity-maria-bunda-allah", true),
            ["02-02"] = ("feast-yesus-dipersembahkan", true),
            ["03-19"] = ("solemnity-st-yusuf", false),
            ["03-25"] = ("solemnity-kabar-sukacita", false),
            ["06-24"] = ("solemnity-kelahiran-yohanes-pembaptis", true),
            ["06-29"] = ("solemnity-petrus-paulus", true),
            ["08-06"] = ("feast-transfigurasi", true),
            ["08-15"] = ("solemnity-maria-diangkat-ke-surga", true),
            ["08-17"] = ("solemnity-kemerdekaan-ri", true),
            ["09-14"] = ("feast-salib-suci", true),
            ["11-01"] = ("solemnity-semua-orang-kudus", true),
            ["11-02"] = ("commemoration-arwah", true),
            ["11-09"] = ("feast-pemberkatan-basilika-lateran", true),
            ["12-08"] = ("solemnity-maria-dikandung-tanpa-dosa", false),
            ["12-25"] = ("solemnity-natal", true)
        };

    /// <summary>
    /// Computes Easter Sunday for a Gregorian calendar year using the Meeus-Jones-Butcher algorithm.
    /// </summary>
    public static DateOnly GetEasterSunday(int year)
    {
        int a = year % 19;
        int b = year / 100;
        int c = year % 100;
        int d = b / 4;
        int e = b % 4;
        int f = (b + 8) / 25;
        int g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4;
        int k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31;
        int day = ((h + l - 7 * m + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>
    /// Computes the First Sunday of Advent for the given civil year (4th Sunday before Dec 25,
    /// always falling between Nov 27 and Dec 3 inclusive).
    /// </summary>
    public static DateOnly GetFirstSundayOfAdvent(int calendarYear)
    {
        var christmas = new DateOnly(calendarYear, 12, 25);
        int daysSinceSunday = (int)christmas.DayOfWeek;
        if (daysSinceSunday == 0)
        {
            return christmas.AddDays(-28);
        }

        DateOnly advent4 = christmas.AddDays(-daysSinceSunday);
        return advent4.AddDays(-21);
    }

    /// <summary>
    /// KWI rule: Epiphany (Hari Raya Penampakan Tuhan) is celebrated on the Sunday between Jan 2 and Jan 8.
    /// </summary>
    public static DateOnly GetEpiphany(int calendarYear)
    {
        for (int day = 2; day <= 8; day++)
        {
            var candidate = new DateOnly(calendarYear, 1, day);
            if (candidate.DayOfWeek == DayOfWeek.Sunday)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException($"Could not resolve Epiphany Sunday for year {calendarYear}.");
    }

    /// <summary>
    /// KWI rule: Baptism of the Lord is the Sunday after Epiphany, or Monday if Epiphany falls on Jan 7 or Jan 8.
    /// </summary>
    public static DateOnly GetBaptismOfTheLord(int calendarYear)
    {
        DateOnly epiphany = GetEpiphany(calendarYear);
        return epiphany.Day >= 7 ? epiphany.AddDays(1) : epiphany.AddDays(7);
    }

    /// <summary>
    /// Feast of the Holy Family: Sunday within the Octave of Christmas (Dec 26-31), or Dec 30 if Dec 25 is Sunday.
    /// </summary>
    public static DateOnly GetHolyFamily(int calendarYear)
    {
        for (int day = 26; day <= 31; day++)
        {
            var candidate = new DateOnly(calendarYear, 12, day);
            if (candidate.DayOfWeek == DayOfWeek.Sunday)
            {
                return candidate;
            }
        }

        return new DateOnly(calendarYear, 12, 30);
    }

    /// <summary>
    /// Determines the Liturgical Year number (e.g. Advent I 2025 starts Liturgical Year 2026).
    /// </summary>
    public static int GetLiturgicalYear(DateOnly date)
    {
        DateOnly advent1 = GetFirstSundayOfAdvent(date.Year);
        return date >= advent1 ? date.Year + 1 : date.Year;
    }

    /// <summary>
    /// Sunday cycle A/B/C derived from Liturgical Year (mod 3: 1 -> A, 2 -> B, 0 -> C).
    /// </summary>
    public static LiturgicalYearCycle GetSundayCycle(int liturgicalYear) => (liturgicalYear % 3) switch
    {
        1 => LiturgicalYearCycle.A,
        2 => LiturgicalYearCycle.B,
        _ => LiturgicalYearCycle.C
    };

    /// <summary>
    /// Weekday cycle I/II derived from Liturgical Year (odd -> I, even -> II).
    /// </summary>
    public static WeekdayCycle GetWeekdayCycle(int liturgicalYear) =>
        liturgicalYear % 2 == 1 ? WeekdayCycle.I : WeekdayCycle.II;

    /// <summary>
    /// Resolves the full liturgical calendar context for a Mass date and MassType.
    /// Saturday evening (Mingguan) resolves to the Sunday Vigil readings of date.AddDays(1).
    /// Saturday morning (Harian) resolves to the weekday/solemnity readings of date.
    /// </summary>
    public static LiturgicalDateContext ResolveContext(DateOnly massDate, MassType massType)
    {
        bool isSaturdayVigil = massDate.DayOfWeek == DayOfWeek.Saturday && massType == MassType.Mingguan;
        DateOnly effectiveDate = isSaturdayVigil ? massDate.AddDays(1) : massDate;

        int liturgicalYear = GetLiturgicalYear(effectiveDate);
        LiturgicalYearCycle sundayCycle = GetSundayCycle(liturgicalYear);
        WeekdayCycle weekdayCycle = GetWeekdayCycle(liturgicalYear);

        (string key, string season, bool usesSundayTable, string cycleKind) = ResolveBaseKey(effectiveDate);

        string lookupCycleKey = cycleKind switch
        {
            "ABC" => sundayCycle.ToString(),
            "I_II" => weekdayCycle.ToString(),
            _ => "ALL"
        };

        return new LiturgicalDateContext
        {
            RequestedDate = massDate,
            RequestedMassType = massType,
            EffectiveLiturgicalDate = effectiveDate,
            IsSaturdayVigil = isSaturdayVigil,
            LiturgicalYear = liturgicalYear,
            SundayCycle = sundayCycle,
            WeekdayCycle = weekdayCycle,
            LiturgicalSeason = season,
            LiturgicalKey = key,
            UsesSundayReadingsTable = usesSundayTable,
            LookupCycleKey = lookupCycleKey
        };
    }

    private static (string Key, string Season, bool UsesSundayTable, string CycleKind) ResolveBaseKey(DateOnly dt)
    {
        int year = dt.Year;
        DateOnly advent1 = GetFirstSundayOfAdvent(year);
        DateOnly easter = GetEasterSunday(year);
        DateOnly ashWed = easter.AddDays(-46);
        DateOnly palmSun = easter.AddDays(-7);
        DateOnly pentecost = easter.AddDays(49);
        DateOnly epiphany = GetEpiphany(year);
        DateOnly baptism = GetBaptismOfTheLord(year);
        DateOnly holyFamily = GetHolyFamily(year);

        string dow = GetDayOfWeekKey(dt.DayOfWeek);
        bool isSunday = dt.DayOfWeek == DayOfWeek.Sunday;
        string mmdd = $"{dt.Month:D2}-{dt.Day:D2}";

        // 1. Highest-rank fixed solemnities (Christmas & Mary Mother of God)
        if (mmdd == "12-25")
        {
            return ("solemnity-natal", "Masa Natal", true, "ALL");
        }

        if (mmdd == "01-01")
        {
            return ("solemnity-maria-bunda-allah", "Masa Natal", true, "ALL");
        }

        // Immaculate Conception (Dec 8, transferred to Dec 9 when Dec 8 is Sunday in Advent)
        if (mmdd == "12-08" && !isSunday)
        {
            return ("solemnity-maria-dikandung-tanpa-dosa", "Masa Adven", true, "ALL");
        }

        if (mmdd == "12-09" && new DateOnly(year, 12, 8).DayOfWeek == DayOfWeek.Sunday)
        {
            return ("solemnity-maria-dikandung-tanpa-dosa", "Masa Adven", true, "ALL");
        }

        // 2. Advent Season (Advent I .. Dec 24)
        if (dt >= advent1 && dt < new DateOnly(year, 12, 25))
        {
            int week = ((dt.DayNumber - advent1.DayNumber) / 7) + 1;
            if (isSunday)
            {
                return ($"advent-{week}-sun", "Masa Adven", true, "ABC");
            }

            if (dt.Month == 12 && dt.Day >= 17)
            {
                return ($"advent-dec-{dt.Day:D2}", "Masa Adven", false, "ALL");
            }

            return ($"advent-{week}-{dow}", "Masa Adven", false, "ALL");
        }

        // 3. Christmas Season (Dec 26 .. Dec 31)
        if (dt.Month == 12 && dt.Day >= 26)
        {
            if (dt == holyFamily)
            {
                return ("feast-keluarga-kudus", "Masa Natal", true, "ABC");
            }

            return ($"christmas-dec-{dt.Day:D2}", "Masa Natal", false, "ALL");
        }

        // 4. Christmas Season (Jan 2 .. Baptism of the Lord)
        if (dt <= baptism)
        {
            if (dt == epiphany)
            {
                return ("solemnity-penampakan-tuhan", "Masa Natal", true, "ALL");
            }

            if (dt == baptism)
            {
                return ("feast-pembaptisan-tuhan", "Masa Natal", true, "ABC");
            }

            if (dt < epiphany)
            {
                return ($"christmas-jan-{dt.Day:D2}", "Masa Natal", false, "ALL");
            }

            return ($"christmas-post-epiphany-{dow}", "Masa Natal", false, "ALL");
        }

        // 5. Holy Week & Easter Triduum
        if (dt == easter)
        {
            return ("easter-sun", "Masa Paskah", true, "ALL");
        }

        if (dt == easter.AddDays(-1))
        {
            return ("holy-saturday", "Pekan Suci", false, "ABC");
        }

        if (dt == easter.AddDays(-2))
        {
            return ("good-friday", "Pekan Suci", false, "ALL");
        }

        if (dt == easter.AddDays(-3))
        {
            return ("holy-thursday", "Pekan Suci", false, "ALL");
        }

        if (dt == palmSun)
        {
            return ("palm-sunday", "Pekan Suci", true, "ABC");
        }

        if (dt > palmSun && dt < easter.AddDays(-3))
        {
            return ($"holy-week-{dow}", "Pekan Suci", false, "ALL");
        }

        // 6. Lent (Ash Wednesday .. Saturday before Palm Sunday)
        if (dt >= ashWed && dt < palmSun)
        {
            if (mmdd == "03-19" && !isSunday)
            {
                return ("solemnity-st-yusuf", "Masa Prapaskah", true, "ALL");
            }

            if (mmdd == "03-25" && !isSunday)
            {
                return ("solemnity-kabar-sukacita", "Masa Prapaskah", true, "ALL");
            }

            int daysSinceAsh = dt.DayNumber - ashWed.DayNumber;
            if (daysSinceAsh == 0)
            {
                return ("lent-ash-wed", "Masa Prapaskah", false, "ALL");
            }

            if (daysSinceAsh < 4)
            {
                return ($"lent-ash-{dow}", "Masa Prapaskah", false, "ALL");
            }

            int lentWeek = ((dt.DayNumber - ashWed.AddDays(4).DayNumber) / 7) + 1;
            if (isSunday)
            {
                return ($"lent-{lentWeek}-sun", "Masa Prapaskah", true, "ABC");
            }

            return ($"lent-{lentWeek}-{dow}", "Masa Prapaskah", false, "ALL");
        }

        // 7. Easter Season (Easter Monday .. Pentecost)
        if (dt > easter && dt <= pentecost)
        {
            int offset = dt.DayNumber - easter.DayNumber;
            if (offset <= 6)
            {
                return ($"easter-octave-{dow}", "Masa Paskah", false, "ALL");
            }

            if (offset == 39)
            {
                return ("solemnity-kenaikan-tuhan", "Masa Paskah", true, "ABC");
            }

            if (offset == 49)
            {
                return ("solemnity-pentakosta", "Masa Paskah", true, "ALL");
            }

            int easterWeek = (offset / 7) + 1;
            if (isSunday)
            {
                return ($"easter-{easterWeek}-sun", "Masa Paskah", true, "ABC");
            }

            return ($"easter-{easterWeek}-{dow}", "Masa Paskah", false, "ALL");
        }

        // 8. Movable Solemnities in Ordinary Time after Pentecost (KWI rules)
        if (dt == easter.AddDays(56))
        {
            return ("solemnity-tritunggal-mahakudus", "Masa Biasa", true, "ABC");
        }

        if (dt == easter.AddDays(63))
        {
            return ("solemnity-tubuh-darah-kristus", "Masa Biasa", true, "ABC");
        }

        if (dt == easter.AddDays(68))
        {
            return ("solemnity-hati-yesus", "Masa Biasa", true, "ABC");
        }

        // 9. Fixed Solemnities & Feasts of the Lord in Ordinary Time (including Aug 17 Kemerdekaan RI)
        if (DefaultFixedCelebrations.TryGetValue(mmdd, out (string Key, bool OverridesOrdinarySunday) fixedRule))
        {
            if (!isSunday || fixedRule.OverridesOrdinarySunday)
            {
                string cycleKind = fixedRule.Key == "feast-transfigurasi" ? "ABC" : "ALL";
                return (fixedRule.Key, "Masa Biasa", true, cycleKind);
            }
        }

        // 10. Ordinary Time (Weeks 1-34)
        int otWeek;
        if (dt < ashWed)
        {
            DateOnly week1Sunday = baptism.DayOfWeek == DayOfWeek.Sunday
                ? baptism
                : baptism.AddDays(-1);
            otWeek = ((dt.DayNumber - week1Sunday.DayNumber) / 7) + 1;
        }
        else
        {
            int daysBeforeAdvent1 = advent1.DayNumber - dt.DayNumber;
            int weeksBeforeAdvent1 = (daysBeforeAdvent1 - 1) / 7;
            otWeek = 34 - weeksBeforeAdvent1;
        }

        if (otWeek == 34 && isSunday)
        {
            return ("solemnity-kristus-raja", "Masa Biasa", true, "ABC");
        }

        if (isSunday)
        {
            return ($"ordinary-{otWeek}-sun", "Masa Biasa", true, "ABC");
        }

        return ($"ordinary-{otWeek}-{dow}", "Masa Biasa", false, "I_II");
    }

    private static string GetDayOfWeekKey(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => "mon",
        DayOfWeek.Tuesday => "tue",
        DayOfWeek.Wednesday => "wed",
        DayOfWeek.Thursday => "thu",
        DayOfWeek.Friday => "fri",
        DayOfWeek.Saturday => "sat",
        DayOfWeek.Sunday => "sun",
        _ => throw new ArgumentOutOfRangeException(nameof(dayOfWeek), dayOfWeek, null)
    };
}
