using LectorTools.Core.Interfaces;
using LectorTools.Core.Liturgical;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using Xunit;

namespace LectorTools.Core.Tests;

public sealed class LiturgicalCalendarTests
{
    [Theory]
    [InlineData(2024, 12, 1)]
    [InlineData(2025, 11, 30)]
    [InlineData(2026, 11, 29)]
    [InlineData(2027, 11, 28)]
    public void FirstSundayOfAdvent_MatchesVerifiedCalendarDates(int year, int month, int day)
    {
        DateOnly advent1 = LiturgicalCalendarResolver.GetFirstSundayOfAdvent(year);
        Assert.Equal(new DateOnly(year, month, day), advent1);
        Assert.Equal(DayOfWeek.Sunday, advent1.DayOfWeek);
    }

    [Fact]
    public void LiturgicalYearTransition_AtAdventBoundary_SwitchesCyclesCorrectly()
    {
        // 2025-11-29 (Saturday before Advent I 2025): still Liturgical Year 2025 (Sunday C, Weekday I)
        LiturgicalDateContext satBefore2025Advent = LiturgicalCalendarResolver.ResolveContext(
            new DateOnly(2025, 11, 29),
            MassType.Harian);
        Assert.Equal(2025, satBefore2025Advent.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.C, satBefore2025Advent.SundayCycle);
        Assert.Equal(WeekdayCycle.I, satBefore2025Advent.WeekdayCycle);
        Assert.Equal("ordinary-34-sat", satBefore2025Advent.LiturgicalKey);
        Assert.False(satBefore2025Advent.IsSaturdayVigil);

        // 2025-11-30 (Advent I 2025): starts Liturgical Year 2026 (Sunday A, Weekday II)
        LiturgicalDateContext advent1_2025 = LiturgicalCalendarResolver.ResolveContext(
            new DateOnly(2025, 11, 30),
            MassType.Mingguan);
        Assert.Equal(2026, advent1_2025.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.A, advent1_2025.SundayCycle);
        Assert.Equal(WeekdayCycle.II, advent1_2025.WeekdayCycle);
        Assert.Equal("advent-1-sun", advent1_2025.LiturgicalKey);
        Assert.Equal("Masa Adven", advent1_2025.LiturgicalSeason);

        // 2026-11-28 (Saturday before Advent I 2026): still Liturgical Year 2026 (Sunday A, Weekday II)
        LiturgicalDateContext satBefore2026Advent = LiturgicalCalendarResolver.ResolveContext(
            new DateOnly(2026, 11, 28),
            MassType.Harian);
        Assert.Equal(2026, satBefore2026Advent.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.A, satBefore2026Advent.SundayCycle);
        Assert.Equal(WeekdayCycle.II, satBefore2026Advent.WeekdayCycle);
        Assert.Equal("ordinary-34-sat", satBefore2026Advent.LiturgicalKey);

        // 2026-11-29 (Advent I 2026): starts Liturgical Year 2027 (Sunday B, Weekday I)
        LiturgicalDateContext advent1_2026 = LiturgicalCalendarResolver.ResolveContext(
            new DateOnly(2026, 11, 29),
            MassType.Mingguan);
        Assert.Equal(2027, advent1_2026.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.B, advent1_2026.SundayCycle);
        Assert.Equal(WeekdayCycle.I, advent1_2026.WeekdayCycle);
        Assert.Equal("advent-1-sun", advent1_2026.LiturgicalKey);

        // 2027-11-28 (Advent I 2027): starts Liturgical Year 2028 (Sunday C, Weekday II)
        LiturgicalDateContext advent1_2027 = LiturgicalCalendarResolver.ResolveContext(
            new DateOnly(2027, 11, 28),
            MassType.Mingguan);
        Assert.Equal(2028, advent1_2027.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.C, advent1_2027.SundayCycle);
        Assert.Equal(WeekdayCycle.II, advent1_2027.WeekdayCycle);
        Assert.Equal("advent-1-sun", advent1_2027.LiturgicalKey);
    }

    [Fact]
    public void SaturdayMorningHarian_Vs_SaturdayEveningMingguanVigil_ResolvesDifferentLiturgicalDays()
    {
        var saturday = new DateOnly(2025, 11, 29);

        // Saturday morning (Harian) -> Saturday Week 34 Ordinary Time (Year 2025, Cycle C / I)
        LiturgicalDateContext morning = LiturgicalCalendarResolver.ResolveContext(saturday, MassType.Harian);
        Assert.False(morning.IsSaturdayVigil);
        Assert.Equal(saturday, morning.EffectiveLiturgicalDate);
        Assert.Equal("ordinary-34-sat", morning.LiturgicalKey);
        Assert.False(morning.UsesSundayReadingsTable);
        Assert.Equal("I", morning.LookupCycleKey);

        // Saturday evening (Mingguan) -> Vigil of Advent I 2025 (2025-11-30, Liturgical Year 2026, Cycle A / II)
        LiturgicalDateContext eveningVigil = LiturgicalCalendarResolver.ResolveContext(saturday, MassType.Mingguan);
        Assert.True(eveningVigil.IsSaturdayVigil);
        Assert.Equal(new DateOnly(2025, 11, 30), eveningVigil.EffectiveLiturgicalDate);
        Assert.Equal(2026, eveningVigil.LiturgicalYear);
        Assert.Equal(LiturgicalYearCycle.A, eveningVigil.SundayCycle);
        Assert.Equal("advent-1-sun", eveningVigil.LiturgicalKey);
        Assert.True(eveningVigil.UsesSundayReadingsTable);
        Assert.Equal("A", eveningVigil.LookupCycleKey);
    }

    [Fact]
    public void SpecialCelebrations_Dec8_Dec25_Aug17_And_Dec8Transfer_ResolveCorrectCanonicalKeys()
    {
        // Dec 8 on Monday (2025-12-08) -> Immaculate Conception
        LiturgicalDateContext dec8_2025 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2025, 12, 8), MassType.Harian);
        Assert.Equal("solemnity-maria-dikandung-tanpa-dosa", dec8_2025.LiturgicalKey);
        Assert.True(dec8_2025.UsesSundayReadingsTable);

        // Dec 8 on Sunday (2024-12-08) -> Advent II Sunday; Immaculate Conception transferred to Monday 2024-12-09
        LiturgicalDateContext dec8_2024 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2024, 12, 8), MassType.Mingguan);
        Assert.Equal("advent-2-sun", dec8_2024.LiturgicalKey);

        LiturgicalDateContext dec9_2024 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2024, 12, 9), MassType.Harian);
        Assert.Equal("solemnity-maria-dikandung-tanpa-dosa", dec9_2024.LiturgicalKey);

        // Dec 25 -> Nativity
        LiturgicalDateContext christmas2026 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2026, 12, 25), MassType.Harian);
        Assert.Equal("solemnity-natal", christmas2026.LiturgicalKey);
        Assert.Equal("Masa Natal", christmas2026.LiturgicalSeason);

        // Aug 17 (KWI Hari Raya Kemerdekaan RI) overrides both Sunday (2025) and Weekday (2026)
        LiturgicalDateContext aug17_2025 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2025, 8, 17), MassType.Mingguan);
        Assert.Equal("solemnity-kemerdekaan-ri", aug17_2025.LiturgicalKey);

        LiturgicalDateContext aug17_2026 = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2026, 8, 17), MassType.Harian);
        Assert.Equal("solemnity-kemerdekaan-ri", aug17_2026.LiturgicalKey);
    }

    [Fact]
    public void MissingDatabaseEntry_ReturnsExplicitUnavailable_AndKeepsScheduleReadingTitleBlank()
    {
        var emptyRepo = new InMemoryLiturgicalRepository(new LiturgicalDatabase());
        var service = new LiturgicalReadingService(emptyRepo);

        LiturgicalReadingResolution resolution = service.ResolveReading(new DateOnly(2026, 8, 17), MassType.Harian);
        Assert.False(resolution.IsAvailable);
        Assert.Null(resolution.ReadingTitle);
        Assert.False(string.IsNullOrWhiteSpace(resolution.UnavailableReason));

        // Verify DutyScheduleGenerator leaves ReadingTitle null/blank (never writes "Unavailable")
        var generator = new DutyScheduleGenerator(liturgicalReadingService: service);
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                new RawLectorInputRow { SourceRowNumber = 2, Name = "Andi", Gender = "Laki-laki", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "Budi", Gender = "Perempuan", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" }
            ]
        };

        ScheduleGenerationResult result = generator.Generate(batch, ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 8, 17), 1));
        Assert.True(result.IsValid);
        Assert.NotEmpty(result.DailyAssignments);
        Assert.All(result.DailyAssignments, a =>
        {
            Assert.Null(a.ReadingTitle);
            Assert.Equal(ReadingTitleStatus.Unavailable, a.ReadingStatus);
            Assert.NotNull(a.LiturgicalReading);
            Assert.False(a.LiturgicalReading!.IsAvailable);
        });
    }

    [Fact]
    public void ManualReadingTitleEdit_UpdatesStatusBetweenAutoEditedAndUnavailable()
    {
        var slot = new MassSlot
        {
            SlotId = 1,
            Date = new DateOnly(2026, 8, 17),
            DayOfWeek = DayOfWeek.Monday,
            DayNameIndonesian = "Senin",
            Time = "05:30",
            MassType = MassType.Harian,
            Week = 1,
            RequiredLectors = 1
        };

        LiturgicalDateContext ctx = LiturgicalCalendarResolver.ResolveContext(slot.Date, MassType.Harian);
        var entry = new LiturgicalReadingEntry
        {
            LiturgicalKey = "solemnity-kemerdekaan-ri",
            LiturgicalYear = "ALL",
            LiturgicalSeason = "Masa Biasa",
            CelebrationTitle = "Hari Raya Kemerdekaan Republik Indonesia",
            BacaanPertama = "Sir. 10:1-8",
            MazmurTanggapan = "Mzm. 101:1a,2ac, 3a,6-7",
            BacaanKedua = "1Ptr. 2:13-17",
            BacaanInjil = "Mat. 22:15-21",
            ReadingTitle = "Hari Raya Kemerdekaan Republik Indonesia (Mat. 22:15-21)",
            Source = "Iman Katolik (http://www.imankatolik.or.id/) — KWI Penanggalan Liturgi"
        };

        LiturgicalReadingResolution resolution = LiturgicalReadingResolution.Available(ctx, entry);
        var assignment = new DailyScheduleAssignment
        {
            Slot = slot,
            LectorId = 1,
            LectorName = "Andi",
            ReadingTitle = resolution.ReadingTitle,
            ReadingStatus = ReadingTitleStatus.Auto,
            LiturgicalReading = resolution
        };

        assignment.ApplyManualReadingTitle("  Misa Syukur HUT RI Paroki  ");
        Assert.Equal("Misa Syukur HUT RI Paroki", assignment.ReadingTitle);
        Assert.Equal(ReadingTitleStatus.Edited, assignment.ReadingStatus);

        // Reverting back to the exact auto title (even with Windows CRLF line endings) restores Auto status
        assignment.ApplyManualReadingTitle(resolution.ReadingTitle!.Replace("\n", "\r\n", StringComparison.Ordinal));
        Assert.Equal(ReadingTitleStatus.Auto, assignment.ReadingStatus);
        Assert.Equal(resolution.ReadingTitle, assignment.ReadingTitle);
    }

    [Fact]
    public void DailyMassReadingTitle_IncludesBacaanI_MazmurTanggapan_And_Injil_WithOptionalTitles()
    {
        LiturgicalDateContext ctx = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2025, 12, 1), MassType.Harian);
        var entry = new LiturgicalReadingEntry
        {
            LiturgicalKey = "advent-1-mon",
            WeekdayCycle = "ALL",
            LiturgicalSeason = "Masa Adven",
            CelebrationTitle = "Hari Biasa Pekan I Adven",
            BacaanPertama = "Yes. 2:1-5",
            BacaanPertamaTitle = "Sion sebagai Pusat Damai",
            MazmurTanggapan = "Mzm. 122:1-2,8-9",
            MazmurTanggapanTitle = "Mari kita pergi ke rumah Tuhan",
            BacaanKedua = "Rm. 13:11-14a",
            BacaanInjil = "Mat. 8:5-11",
            BacaanInjilTitle = "Iman Perwira di Kapernaum",
            ReadingTitle = "Hari Biasa Pekan I Adven (Mat. 8:5-11)",
            Source = "Test"
        };

        string? formatted = LiturgicalReadingFormatter.FormatReadingTitle(entry, MassType.Harian);
        Assert.NotNull(formatted);
        Assert.Equal(
            "Hari Biasa Pekan I Adven\n" +
            "Bacaan I: Yes. 2:1-5 — Sion sebagai Pusat Damai\n" +
            "Mazmur Tanggapan: Mzm. 122:1-2,8-9 — Mari kita pergi ke rumah Tuhan\n" +
            "Injil: Mat. 8:5-11 — Iman Perwira di Kapernaum",
            formatted);
        Assert.DoesNotContain("Bacaan II", formatted, StringComparison.Ordinal);

        LiturgicalReadingResolution res = LiturgicalReadingResolution.Available(ctx, entry);
        Assert.Equal(formatted, res.ReadingTitle);
    }

    [Fact]
    public void WeeklyMassReadingTitle_IncludesBacaanI_BacaanII_Injil_AndExcludesMazmurTanggapan()
    {
        LiturgicalDateContext ctx = LiturgicalCalendarResolver.ResolveContext(new DateOnly(2025, 11, 29), MassType.Mingguan);
        var entry = new LiturgicalReadingEntry
        {
            LiturgicalKey = "advent-1-sun",
            LiturgicalYear = "A",
            LiturgicalSeason = "Masa Adven",
            CelebrationTitle = "Hari Minggu Adven I",
            BacaanPertama = "Yes. 2:1-5",
            MazmurTanggapan = "Mzm. 122:1-2,4-5,6-7,8-9",
            BacaanKedua = "Rm. 13:11-14a",
            BacaanInjil = "Mat. 24:37-44",
            ReadingTitle = "Hari Minggu Adven I (Mat. 24:37-44)",
            Source = "Test"
        };

        LiturgicalReadingResolution res = LiturgicalReadingResolution.Available(ctx, entry);
        Assert.True(res.IsAvailable);
        Assert.Equal(
            "Hari Minggu Adven I\n" +
            "Bacaan I: Yes. 2:1-5\n" +
            "Bacaan II: Rm. 13:11-14a\n" +
            "Injil: Mat. 24:37-44",
            res.ReadingTitle);
        Assert.DoesNotContain("Mazmur", res.ReadingTitle, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Mzm.", res.ReadingTitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PartialOrEmptyReadingEntry_HandlesMissingComponentsGracefullyWithoutInventingData()
    {
        // Weekly entry missing BacaanKedua -> omits Bacaan II cleanly without inventing data or including Mazmur
        var missingSecond = new LiturgicalReadingEntry
        {
            LiturgicalKey = "ordinary-21-sun",
            LiturgicalYear = "C",
            LiturgicalSeason = "Masa Biasa",
            CelebrationTitle = "Hari Minggu Biasa XXI",
            BacaanPertama = "Yes. 66:18-21",
            MazmurTanggapan = "Mzm. 117:1,2",
            BacaanKedua = null,
            BacaanInjil = "Luk. 13:22-30",
            ReadingTitle = "Hari Minggu Biasa XXI (Luk. 13:22-30)",
            Source = "Test"
        };

        string? weeklyPartial = LiturgicalReadingFormatter.FormatReadingTitle(missingSecond, MassType.Mingguan);
        Assert.Equal(
            "Hari Minggu Biasa XXI\n" +
            "Bacaan I: Yes. 66:18-21\n" +
            "Injil: Luk. 13:22-30",
            weeklyPartial);
        Assert.DoesNotContain("Bacaan II", weeklyPartial, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur", weeklyPartial, StringComparison.OrdinalIgnoreCase);

        // Daily entry missing MazmurTanggapan -> omits Mazmur cleanly
        var missingPsalm = new LiturgicalReadingEntry
        {
            LiturgicalKey = "ordinary-1-mon",
            WeekdayCycle = "I",
            LiturgicalSeason = "Masa Biasa",
            CelebrationTitle = "Hari Biasa",
            BacaanPertama = "Ibr. 1:1-6",
            MazmurTanggapan = "",
            BacaanInjil = "Mrk. 1:14-20",
            ReadingTitle = "Hari Biasa (Mrk. 1:14-20)",
            Source = "Test"
        };

        string? dailyPartial = LiturgicalReadingFormatter.FormatReadingTitle(missingPsalm, MassType.Harian);
        Assert.Equal(
            "Hari Biasa\n" +
            "Bacaan I: Ibr. 1:1-6\n" +
            "Injil: Mrk. 1:14-20",
            dailyPartial);
        Assert.DoesNotContain("Mazmur", dailyPartial, StringComparison.OrdinalIgnoreCase);

        // Entry with no reading components at all -> LiturgicalReadingService returns Unavailable
        var emptyEntry = new LiturgicalReadingEntry
        {
            LiturgicalKey = "ordinary-1-mon",
            WeekdayCycle = "I",
            LiturgicalSeason = "Masa Biasa",
            CelebrationTitle = "Hari Biasa",
            BacaanPertama = "",
            MazmurTanggapan = "",
            BacaanKedua = null,
            BacaanInjil = "",
            ReadingTitle = "",
            Source = "Test"
        };
        var db = new LiturgicalDatabase
        {
            WeekdayReadings = new Dictionary<(string Key, string Cycle), LiturgicalReadingEntry>
            {
                [("ordinary-1-mon", "I")] = emptyEntry
            }
        };
        var service = new LiturgicalReadingService(new InMemoryLiturgicalRepository(db));
        LiturgicalReadingResolution res = service.ResolveReading(new DateOnly(2025, 1, 13), MassType.Harian);
        Assert.False(res.IsAvailable);
        Assert.Null(res.ReadingTitle);
    }

    [Fact]
    public void WeeklyScheduleAssignment_ManualReadingTitleEdit_UpdatesStatusAndNormalizesLineEndings()
    {
        var slot = new MassSlot
        {
            SlotId = 10,
            Date = new DateOnly(2025, 11, 29),
            DayOfWeek = DayOfWeek.Saturday,
            DayNameIndonesian = "Sabtu",
            Time = "16:30",
            MassType = MassType.Mingguan,
            Week = 1,
            RequiredLectors = 2
        };

        LiturgicalDateContext ctx = LiturgicalCalendarResolver.ResolveContext(slot.Date, MassType.Mingguan);
        var entry = new LiturgicalReadingEntry
        {
            LiturgicalKey = "advent-1-sun",
            LiturgicalYear = "A",
            LiturgicalSeason = "Masa Adven",
            CelebrationTitle = "Hari Minggu Adven I",
            BacaanPertama = "Yes. 2:1-5",
            MazmurTanggapan = "Mzm. 122:1-2,4-5,6-7,8-9",
            BacaanKedua = "Rm. 13:11-14a",
            BacaanInjil = "Mat. 24:37-44",
            ReadingTitle = "Hari Minggu Adven I (Mat. 24:37-44)",
            Source = "Test"
        };

        LiturgicalReadingResolution resolution = LiturgicalReadingResolution.Available(ctx, entry);
        var weekly = new WeeklyScheduleAssignment
        {
            Slot = slot,
            Lector1Id = 1,
            Lector1Name = "Andi",
            Lector2Id = 2,
            Lector2Name = "Budi",
            ReadingTitle = resolution.ReadingTitle,
            ReadingStatus = ReadingTitleStatus.Auto,
            LiturgicalReading = resolution
        };

        weekly.ApplyManualReadingTitle("Bacaan I: Yes. 2:1-5\r\nBacaan II: Rm. 13:11-14a\r\nInjil: Mat. 24:37-44");
        Assert.Equal("Bacaan I: Yes. 2:1-5\nBacaan II: Rm. 13:11-14a\nInjil: Mat. 24:37-44", weekly.ReadingTitle);
        Assert.Equal(ReadingTitleStatus.Edited, weekly.ReadingStatus);

        weekly.ApplyManualReadingTitle(resolution.ReadingTitle);
        Assert.Equal(ReadingTitleStatus.Auto, weekly.ReadingStatus);
    }

    private sealed class InMemoryLiturgicalRepository(LiturgicalDatabase db) : ILiturgicalReadingRepository
    {
        public LiturgicalDatabase LoadDatabase() => db;
    }
}
