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

        // Advent I 2026 -> Year B (2026-11-29)
        LiturgicalReadingResolution yearB = service.ResolveReading(new DateOnly(2026, 11, 29), MassType.Mingguan);
        Assert.True(yearB.IsAvailable);
        Assert.Equal(LiturgicalYearCycle.B, yearB.Context.SundayCycle);
        Assert.Contains("Yes. 63:16b-17", yearB.BacaanPertama, StringComparison.Ordinal);
        Assert.Equal("1Kor. 1:3-9", yearB.BacaanKedua);
        Assert.Equal("Mrk. 13:33-37", yearB.BacaanInjil);

        // Advent I 2024 -> Year C (2024-12-01)
        LiturgicalReadingResolution yearC = service.ResolveReading(new DateOnly(2024, 12, 1), MassType.Mingguan);
        Assert.True(yearC.IsAvailable);
        Assert.Equal(LiturgicalYearCycle.C, yearC.Context.SundayCycle);
        Assert.Equal("Yer. 33:14-16", yearC.BacaanPertama);
        Assert.Equal("1Tes. 3:12-4:2", yearC.BacaanKedua);
        Assert.Equal("Luk. 21:25-28,34-36", yearC.BacaanInjil);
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

        LiturgicalReadingResolution cycleII = service.ResolveReading(new DateOnly(2026, 11, 28), MassType.Harian);
        Assert.True(cycleII.IsAvailable);
        Assert.Equal(WeekdayCycle.II, cycleII.Context.WeekdayCycle);
        Assert.Equal("Why. 22:1-7", cycleII.BacaanPertama);
        Assert.Null(cycleII.BacaanKedua);
        Assert.Equal("Luk. 21:34-36", cycleII.BacaanInjil);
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
                new RawLectorInputRow { SourceRowNumber = 2, Name = "Andi", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "Budi", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" },
                new RawLectorInputRow { SourceRowNumber = 4, Name = "Citra", AttendedMonthlyMeeting = "TRUE", ExcusedMonthlyMeeting = "FALSE" }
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
        const string customTitle = "Misa Syukur HUT RI ke-81 (Mat. 22:15-21)";
        firstSlot.ApplyManualReadingTitle(customTitle);
        Assert.Equal(ReadingTitleStatus.Edited, firstSlot.ReadingStatus);

        string tempPath = Path.Combine(Path.GetTempPath(), $"lector_liturgical_export_{Guid.NewGuid():N}.xlsx");
        try
        {
            var exporter = new ExcelScheduleExporter();
            await exporter.ExportAsync(result, tempPath);

            using var workbook = new XLWorkbook(tempPath);
            IXLWorksheet harianSheet = workbook.Worksheet(ExcelScheduleExporter.ScheduleHarianSheetName);

            // Verify exact 5-column header schema is preserved
            Assert.Equal("day", harianSheet.Cell(1, 1).GetString());
            Assert.Equal("date", harianSheet.Cell(1, 2).GetString());
            Assert.Equal("time", harianSheet.Cell(1, 3).GetString());
            Assert.Equal("lector", harianSheet.Cell(1, 4).GetString());
            Assert.Equal("reading_title", harianSheet.Cell(1, 5).GetString());

            // Row 2 has the coordinator's manual edit
            Assert.Equal(customTitle, harianSheet.Cell(2, 5).GetString());

            // Row 3 (same date 06:00) still has the verified auto-populated KWI title
            Assert.Contains("Kemerdekaan Republik Indonesia", harianSheet.Cell(3, 5).GetString(), StringComparison.OrdinalIgnoreCase);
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
