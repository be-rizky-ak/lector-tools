using ClosedXML.Excel;
using LectorTools.Core.Liturgical;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using LectorTools.Infrastructure.Export;
using LectorTools.Infrastructure.Liturgical;
using Xunit;

namespace LectorTools.Infrastructure.Tests;

public sealed class LiturgicalReadingIntegrationTests
{
    private static LiturgicalReadingService CreateOfflineService()
    {
        var repository = new JsonLiturgicalReadingRepository();
        return new LiturgicalReadingService(repository);
    }

    [Fact]
    public void OfflineJsonDatabase_LoadsFromOutputDirectory_AndResolvesAll1461DaysIn2024To2027()
    {
        var repository = new JsonLiturgicalReadingRepository();
        LiturgicalDatabase db = repository.LoadDatabase();

        Assert.NotEmpty(db.SundayReadings);
        Assert.NotEmpty(db.WeekdayReadings);
        Assert.NotEmpty(db.FixedCelebrations);
        Assert.Equal("2024-2027", db.VerifiedYearRange);

        var service = new LiturgicalReadingService(repository);
        var current = new DateOnly(2024, 1, 1);
        var end = new DateOnly(2027, 12, 31);
        int count = 0;

        while (current <= end)
        {
            MassType massType = current.DayOfWeek == DayOfWeek.Sunday ? MassType.Mingguan : MassType.Harian;
            LiturgicalReadingResolution res = service.ResolveReading(current, massType);
            Assert.True(res.IsAvailable, $"Expected verified reading for {current:yyyy-MM-dd} ({massType}): {res.UnavailableReason}");
            Assert.False(string.IsNullOrWhiteSpace(res.ReadingTitle));
            Assert.False(string.IsNullOrWhiteSpace(res.BacaanPertama));
            Assert.False(string.IsNullOrWhiteSpace(res.MazmurTanggapan));
            Assert.False(string.IsNullOrWhiteSpace(res.BacaanInjil));
            Assert.False(string.IsNullOrWhiteSpace(res.Source));

            current = current.AddDays(1);
            count++;
        }

        Assert.Equal(1461, count);
    }

    [Fact]
    public void SundayCycles_A_B_C_ReturnVerifiedIndonesianReadingsForAdventI()
    {
        LiturgicalReadingService service = CreateOfflineService();

        // Advent I 2025 -> Year A (2025-11-30)
        LiturgicalReadingResolution yearA = service.ResolveReading(new DateOnly(2025, 11, 30), MassType.Mingguan);
        Assert.True(yearA.IsAvailable);
        Assert.Equal(LiturgicalYearCycle.A, yearA.Context.SundayCycle);
        Assert.Equal("Yes. 2:1-5", yearA.BacaanPertama);
        Assert.Equal("Rm. 13:11-14a", yearA.BacaanKedua);
        Assert.Equal("Mat. 24:37-44", yearA.BacaanInjil);
        Assert.Contains("Adven I", yearA.ReadingTitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Bacaan I: Yes. 2:1-5", yearA.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Bacaan II: Rm. 13:11-14a", yearA.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Mat. 24:37-44", yearA.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur Tanggapan", yearA.ReadingTitle, StringComparison.OrdinalIgnoreCase);

        // Advent I 2026 -> Year B (2026-11-29)
        LiturgicalReadingResolution yearB = service.ResolveReading(new DateOnly(2026, 11, 29), MassType.Mingguan);
        Assert.True(yearB.IsAvailable);
        Assert.Equal(LiturgicalYearCycle.B, yearB.Context.SundayCycle);
        Assert.Contains("Yes. 63:16b-17", yearB.BacaanPertama, StringComparison.Ordinal);
        Assert.Equal("1Kor. 1:3-9", yearB.BacaanKedua);
        Assert.Equal("Mrk. 13:33-37", yearB.BacaanInjil);
        Assert.Contains("Bacaan I: Yes. 63:16b-17", yearB.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Bacaan II: 1Kor. 1:3-9", yearB.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Mrk. 13:33-37", yearB.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur Tanggapan", yearB.ReadingTitle, StringComparison.OrdinalIgnoreCase);

        // Advent I 2024 -> Year C (2024-12-01)
        LiturgicalReadingResolution yearC = service.ResolveReading(new DateOnly(2024, 12, 1), MassType.Mingguan);
        Assert.True(yearC.IsAvailable);
        Assert.Equal(LiturgicalYearCycle.C, yearC.Context.SundayCycle);
        Assert.Equal("Yer. 33:14-16", yearC.BacaanPertama);
        Assert.Equal("1Tes. 3:12-4:2", yearC.BacaanKedua);
        Assert.Equal("Luk. 21:25-28,34-36", yearC.BacaanInjil);
        Assert.Contains("Bacaan I: Yer. 33:14-16", yearC.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Bacaan II: 1Tes. 3:12-4:2", yearC.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Luk. 21:25-28,34-36", yearC.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur Tanggapan", yearC.ReadingTitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WeekdayCycles_I_And_II_ReturnDistinctVerifiedFirstReadings()
    {
        LiturgicalReadingService service = CreateOfflineService();

        // Saturday Week 34 Ordinary Time in 2025 (Weekday Cycle I) vs 2026 (Weekday Cycle II)
        LiturgicalReadingResolution cycleI = service.ResolveReading(new DateOnly(2025, 11, 29), MassType.Harian);
        Assert.True(cycleI.IsAvailable);
        Assert.Equal(WeekdayCycle.I, cycleI.Context.WeekdayCycle);
        Assert.Equal("Dan. 7:15-27", cycleI.BacaanPertama);
        Assert.Null(cycleI.BacaanKedua);
        Assert.Equal("Luk. 21:34-36", cycleI.BacaanInjil);
        Assert.Contains("Bacaan I: Dan. 7:15-27", cycleI.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Mazmur Tanggapan:", cycleI.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Luk. 21:34-36", cycleI.ReadingTitle, StringComparison.Ordinal);

        LiturgicalReadingResolution cycleII = service.ResolveReading(new DateOnly(2026, 11, 28), MassType.Harian);
        Assert.True(cycleII.IsAvailable);
        Assert.Equal(WeekdayCycle.II, cycleII.Context.WeekdayCycle);
        Assert.Equal("Why. 22:1-7", cycleII.BacaanPertama);
        Assert.Null(cycleII.BacaanKedua);
        Assert.Equal("Luk. 21:34-36", cycleII.BacaanInjil);
        Assert.Contains("Bacaan I: Why. 22:1-7", cycleII.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Mazmur Tanggapan:", cycleII.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Luk. 21:34-36", cycleII.ReadingTitle, StringComparison.Ordinal);
    }

    [Fact]
    public void SaturdayMorningHarian_Vs_SaturdayEveningMingguanVigil_ReturnsDistinctVerifiedReadings()
    {
        LiturgicalReadingService service = CreateOfflineService();
        var sat = new DateOnly(2025, 11, 29);

        LiturgicalReadingResolution morning = service.ResolveReading(sat, MassType.Harian);
        LiturgicalReadingResolution vigil = service.ResolveReading(sat, MassType.Mingguan);

        Assert.True(morning.IsAvailable);
        Assert.True(vigil.IsAvailable);
        Assert.Equal("Dan. 7:15-27", morning.BacaanPertama);
        Assert.Equal("Yes. 2:1-5", vigil.BacaanPertama);
        Assert.Equal("Mat. 24:37-44", vigil.BacaanInjil);
        Assert.True(vigil.Context.IsSaturdayVigil);

        // Saturday morning Daily Mass: Bacaan I + Mazmur Tanggapan + Injil (weekday readings)
        Assert.Contains("Bacaan I: Dan. 7:15-27", morning.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Mazmur Tanggapan:", morning.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Luk. 21:34-36", morning.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Bacaan II:", morning.ReadingTitle, StringComparison.Ordinal);

        // Saturday evening Weekly Mass: Bacaan I + Bacaan II + Injil (Sunday Advent I Vigil; NO Mazmur Tanggapan)
        Assert.Contains("Bacaan I: Yes. 2:1-5", vigil.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Bacaan II: Rm. 13:11-14a", vigil.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil: Mat. 24:37-44", vigil.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur Tanggapan", vigil.ReadingTitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SpecialCelebrations_Dec8_Dec25_Aug17_ReturnVerifiedKwiReadings()
    {
        LiturgicalReadingService service = CreateOfflineService();

        // Aug 17 Hari Raya Kemerdekaan Republik Indonesia (2026-08-17 Monday)
        LiturgicalReadingResolution aug17 = service.ResolveReading(new DateOnly(2026, 8, 17), MassType.Harian);
        Assert.True(aug17.IsAvailable);
        Assert.Contains("Kemerdekaan Republik Indonesia", aug17.CelebrationTitle, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Sir. 10:1-8", aug17.BacaanPertama);
        Assert.Equal("1Ptr. 2:13-17", aug17.BacaanKedua);
        Assert.Equal("Mat. 22:15-21", aug17.BacaanInjil);

        // Dec 8 Immaculate Conception (2025-12-08)
        LiturgicalReadingResolution dec8 = service.ResolveReading(new DateOnly(2025, 12, 8), MassType.Harian);
        Assert.True(dec8.IsAvailable);
        Assert.Contains("Dikandung Tanpa Dosa", dec8.CelebrationTitle, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Kej", dec8.BacaanPertama, StringComparison.Ordinal);
        Assert.Contains("Luk", dec8.BacaanInjil, StringComparison.Ordinal);

        // Dec 25 Natal (2025-12-25)
        LiturgicalReadingResolution dec25 = service.ResolveReading(new DateOnly(2025, 12, 25), MassType.Harian);
        Assert.True(dec25.IsAvailable);
        Assert.Contains("Natal", dec25.CelebrationTitle, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Yes. 52:7-10", dec25.BacaanPertama);
        Assert.Equal("Ibr. 1:1-6", dec25.BacaanKedua);
    }

    [Fact]
    public async Task ManualReadingTitleEdit_SurvivesExcelExport_AndPreservesSchema()
    {
        LiturgicalReadingService service = CreateOfflineService();
        var generator = new DutyScheduleGenerator(liturgicalReadingService: service);

        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                new RawLectorInputRow { SourceRowNumber = 2, Name = "Andi", Gender = "Laki-laki", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "Budi", Gender = "Laki-laki", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" },
                new RawLectorInputRow { SourceRowNumber = 4, Name = "Citra", Gender = "Perempuan", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" }
            ]
        };

        // Week starting Monday 2026-08-17 (includes Aug 17 Hari Raya Kemerdekaan RI!)
        ScheduleGenerationResult result = generator.Generate(batch, ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 8, 17), 1));
        Assert.True(result.IsValid);

        DailyScheduleAssignment firstSlot = result.DailyAssignments[0];
        Assert.Equal(new DateOnly(2026, 8, 17), firstSlot.Slot.Date);
        Assert.Equal(ReadingTitleStatus.Auto, firstSlot.ReadingStatus);
        Assert.Contains("Kemerdekaan Republik Indonesia", firstSlot.ReadingTitle, StringComparison.OrdinalIgnoreCase);

        // Coordinator manually edits row 1 (05:30) while keeping row 2 (06:00) auto-populated
        const string customTitle = "Misa Syukur HUT RI ke-81\nBacaan I: Sir. 10:1-8\nMazmur Tanggapan: Mzm. 101:1a,2ac\nInjil: Mat. 22:15-21";
        firstSlot.ApplyManualReadingTitle(customTitle);
        Assert.Equal(ReadingTitleStatus.Edited, firstSlot.ReadingStatus);

        // Verify Weekly Mass auto-populated reading title (Saturday Vigil 2026-08-22 -> Sunday 2026-08-23)
        WeeklyScheduleAssignment firstWeekly = result.WeeklyAssignments[0];
        Assert.Equal(new DateOnly(2026, 8, 22), firstWeekly.Slot.Date);
        Assert.Equal(ReadingTitleStatus.Auto, firstWeekly.ReadingStatus);
        Assert.Contains("Bacaan I:", firstWeekly.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Bacaan II:", firstWeekly.ReadingTitle, StringComparison.Ordinal);
        Assert.Contains("Injil:", firstWeekly.ReadingTitle, StringComparison.Ordinal);
        Assert.DoesNotContain("Mazmur Tanggapan", firstWeekly.ReadingTitle, StringComparison.OrdinalIgnoreCase);

        // Coordinator manually edits the second Weekly slot while keeping the first Weekly slot auto-populated
        WeeklyScheduleAssignment secondWeekly = result.WeeklyAssignments[1];
        const string customWeeklyTitle = "Misa Vigili Khusus\nBacaan I: Yes. 22:19-23\nBacaan II: Rm. 11:33-36\nInjil: Mat. 16:13-20";
        secondWeekly.ApplyManualReadingTitle(customWeeklyTitle);
        Assert.Equal(ReadingTitleStatus.Edited, secondWeekly.ReadingStatus);

        string tempPath = Path.Combine(Path.GetTempPath(), $"lector_liturgical_export_{Guid.NewGuid():N}.xlsx");
        try
        {
            var exporter = new ExcelScheduleExporter();
            await exporter.ExportAsync(result, tempPath);

            using var workbook = new XLWorkbook(tempPath);
            IXLWorksheet harianSheet = workbook.Worksheet(ExcelScheduleExporter.ScheduleHarianSheetName);

            // Verify exact 5-column header schema is preserved on schedule_harian
            Assert.Equal("day", harianSheet.Cell(1, 1).GetString());
            Assert.Equal("date", harianSheet.Cell(1, 2).GetString());
            Assert.Equal("time", harianSheet.Cell(1, 3).GetString());
            Assert.Equal("lector", harianSheet.Cell(1, 4).GetString());
            Assert.Equal("reading_title", harianSheet.Cell(1, 5).GetString());

            // Row 2 has the coordinator's manual edit with WrapText & multiline height
            Assert.Equal(customTitle, harianSheet.Cell(2, 5).GetString());
            Assert.True(harianSheet.Cell(2, 5).Style.Alignment.WrapText);
            Assert.True(harianSheet.Column(5).Width >= 48.0);
            Assert.True(harianSheet.Row(2).Height > 40.0);

            // Row 3 (same date 06:00) still has the verified auto-populated KWI multiline title
            string autoDailyExport = harianSheet.Cell(3, 5).GetString();
            Assert.Contains("Kemerdekaan Republik Indonesia", autoDailyExport, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Bacaan I: Sir. 10:1-8", autoDailyExport, StringComparison.Ordinal);
            Assert.Contains("Mazmur Tanggapan:", autoDailyExport, StringComparison.Ordinal);
            Assert.Contains("Injil: Mat. 22:15-21", autoDailyExport, StringComparison.Ordinal);
            Assert.True(harianSheet.Cell(3, 5).Style.Alignment.WrapText);

            // Verify 6-column header schema on schedule_mingguan including reading_title
            IXLWorksheet mingguanSheet = workbook.Worksheet(ExcelScheduleExporter.ScheduleMingguanSheetName);
            Assert.Equal(
                ["day", "date", "time", "lector_1", "lector_2", "reading_title"],
                Enumerable.Range(1, 6).Select(c => mingguanSheet.Cell(1, c).GetString()).ToArray());

            string autoWeeklyExport = mingguanSheet.Cell(2, 6).GetString();
            Assert.Contains("Bacaan I:", autoWeeklyExport, StringComparison.Ordinal);
            Assert.Contains("Bacaan II:", autoWeeklyExport, StringComparison.Ordinal);
            Assert.Contains("Injil:", autoWeeklyExport, StringComparison.Ordinal);
            Assert.DoesNotContain("Mazmur Tanggapan", autoWeeklyExport, StringComparison.OrdinalIgnoreCase);
            Assert.True(mingguanSheet.Cell(2, 6).Style.Alignment.WrapText);
            Assert.True(mingguanSheet.Column(6).Width >= 48.0);
            Assert.True(mingguanSheet.Row(2).Height > 40.0);

            // Row 3 on schedule_mingguan has the coordinator's manual Weekly edit
            Assert.Equal(customWeeklyTitle, mingguanSheet.Cell(3, 6).GetString());

            // Verify checklist_harian and checklist_mingguan schemas remain 100% compatible with Module A
            string[] expectedChecklistHeaders = ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"];
            IXLWorksheet checkHarian = workbook.Worksheet(ExcelScheduleExporter.ChecklistHarianSheetName);
            IXLWorksheet checkMingguan = workbook.Worksheet(ExcelScheduleExporter.ChecklistMingguanSheetName);
            Assert.Equal(expectedChecklistHeaders, Enumerable.Range(1, 9).Select(c => checkHarian.Cell(1, c).GetString()).ToArray());
            Assert.Equal(expectedChecklistHeaders, Enumerable.Range(1, 9).Select(c => checkMingguan.Cell(1, c).GetString()).ToArray());
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }
}
