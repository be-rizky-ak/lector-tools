using ClosedXML.Excel;
using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using Xunit;

namespace LectorTools.Infrastructure.Tests;

public sealed class SchedulerExcelTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ExcelSchedulerTemplateGenerator _templateGenerator = new();
    private readonly ExcelSchedulerInputReader _inputReader = new();
    private readonly DutyScheduleGenerator _scheduleGenerator = new();
    private readonly ExcelScheduleExporter _scheduleExporter = new();
    private readonly ExcelAttendanceReader _attendanceReader = new();
    private readonly LomCalculator _lomCalculator = new();

    public SchedulerExcelTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lector-tools-scheduler-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task SchedulerTemplate_HasCleanDirectlyImportableSheets_NoWilayah_AndRoundTripsAfterPopulation()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Input_Template.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        Assert.True(File.Exists(templatePath));

        using (var wb = new XLWorkbook(templatePath))
        {
            Assert.Equal(
                [
                    ExcelSchedulerTemplateGenerator.LectorsSheetName,
                    ExcelSchedulerTemplateGenerator.RequestsSheetName,
                    ExcelSchedulerTemplateGenerator.ExamplesSheetName,
                    ExcelSchedulerTemplateGenerator.InstructionsSheetName
                ],
                wb.Worksheets.Select(ws => ws.Name).ToArray());

            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.Equal(
                ["name", "attended_monthly_meeting", "excused_monthly_meeting"],
                Enumerable.Range(1, 3).Select(c => lectorsWs.Cell(1, c).GetString()).ToArray());
            // Clean template has no dummy rows on Lectors or Requests
            Assert.Equal(1, lectorsWs.RangeUsed()!.LastRow().RowNumber());

            IXLWorksheet requestsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.RequestsSheetName);
            Assert.Equal(
                [
                    "request_id", "lector_name", "request_mode", "priority",
                    "week_start", "week_end", "date_start", "date_end",
                    "day_of_week", "time", "mass_type"
                ],
                Enumerable.Range(1, 11).Select(c => requestsWs.Cell(1, c).GetString()).ToArray());
            Assert.Equal(1, requestsWs.RangeUsed()!.LastRow().RowNumber());

            // Domain rule: Never include 'Wilayah' anywhere in template
            foreach (IXLWorksheet ws in wb.Worksheets)
            {
                string allText = string.Join("\n", ws.CellsUsed().Select(c => c.GetFormattedString()));
                Assert.DoesNotContain("Wilayah", allText, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Empty template imports with zero header errors
        ScheduleInputBatch emptyBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(emptyBatch.HeaderErrors);
        Assert.Empty(emptyBatch.MissingRequiredHeaders);
        Assert.Empty(emptyBatch.LectorRows);
        Assert.Empty(emptyBatch.RequestRows);

        // Populate Lectors and Requests directly without renaming headers
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = true;
            lectorsWs.Cell(2, 3).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = true;
            lectorsWs.Cell(3, 3).Value = false;

            lectorsWs.Cell(4, 1).Value = "Budi";
            lectorsWs.Cell(4, 2).Value = true;
            lectorsWs.Cell(4, 3).Value = false;

            lectorsWs.Cell(5, 1).Value = "Siti";
            lectorsWs.Cell(5, 2).Value = false;
            lectorsWs.Cell(5, 3).Value = true;

            lectorsWs.Cell(6, 1).Value = "Dedi";
            lectorsWs.Cell(6, 2).Value = false;
            lectorsWs.Cell(6, 3).Value = false;

            IXLWorksheet requestsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.RequestsSheetName);
            requestsWs.Cell(2, 1).Value = "REQ-01";
            requestsWs.Cell(2, 2).Value = "Maria";
            requestsWs.Cell(2, 3).Value = "include";
            requestsWs.Cell(2, 4).Value = 5;
            requestsWs.Cell(2, 9).Value = "Minggu";
            requestsWs.Cell(2, 10).Value = new TimeSpan(7, 0, 0);
            requestsWs.Cell(2, 11).Value = "mingguan";

            requestsWs.Cell(3, 1).Value = "REQ-02";
            requestsWs.Cell(3, 2).Value = "Andi";
            requestsWs.Cell(3, 3).Value = "exclude";
            requestsWs.Cell(3, 7).Value = new DateTime(2026, 6, 1);
            requestsWs.Cell(3, 8).Value = new DateTime(2026, 6, 2);

            wb.Save();
        }

        // Re-import and generate schedule
        ScheduleInputBatch populatedBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(populatedBatch.HeaderErrors);
        Assert.Equal(5, populatedBatch.LectorRows.Count);
        Assert.Equal(2, populatedBatch.RequestRows.Count);
        Assert.Equal("07:00", populatedBatch.RequestRows[0].Time);
        Assert.Equal("2026-06-01", populatedBatch.RequestRows[1].DateStart);
        Assert.Equal("2026-06-02", populatedBatch.RequestRows[1].DateEnd);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            populatedBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
        Assert.DoesNotContain(result.DailyAssignments, a => a.Slot.Date <= new DateOnly(2026, 6, 2) && a.LectorName == "Andi");
    }

    [Fact]
    public async Task ExportedScheduleWorkbook_ContainsFourExactSheets_ProtectsSource_AndImportsDirectlyIntoModuleA()
    {
        string inputPath = Path.Combine(_tempDir, "scheduler_input.xlsx");
        string exportPath = Path.Combine(_tempDir, "generated_schedule.xlsx");

        await _templateGenerator.GenerateTemplateAsync(inputPath);
        using (var wb = new XLWorkbook(inputPath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet("Lectors");
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = true;
            lectorsWs.Cell(2, 3).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = true;
            lectorsWs.Cell(3, 3).Value = false;

            lectorsWs.Cell(4, 1).Value = "Budi";
            lectorsWs.Cell(4, 2).Value = true;
            lectorsWs.Cell(4, 3).Value = false;
            wb.Save();
        }

        ScheduleInputBatch inputBatch = await _inputReader.ReadAsync(inputPath);
        ScheduleGenerationResult scheduleResult = _scheduleGenerator.Generate(
            inputBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(scheduleResult.IsValid);

        // Source file overwrite protection must reject overwriting inputPath
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _scheduleExporter.ExportAsync(scheduleResult, inputPath));

        await _scheduleExporter.ExportAsync(scheduleResult, exportPath);
        Assert.True(File.Exists(exportPath));

        // Verify all 4 sheets and exact column headers
        using (var wb = new XLWorkbook(exportPath))
        {
            Assert.Equal(
                [
                    ExcelScheduleExporter.ScheduleHarianSheetName,
                    ExcelScheduleExporter.ScheduleMingguanSheetName,
                    ExcelScheduleExporter.ChecklistHarianSheetName,
                    ExcelScheduleExporter.ChecklistMingguanSheetName
                ],
                wb.Worksheets.Select(ws => ws.Name).ToArray());

            IXLWorksheet schedHarian = wb.Worksheet("schedule_harian");
            Assert.Equal(
                ["day", "date", "time", "lector", "reading_title"],
                Enumerable.Range(1, 5).Select(c => schedHarian.Cell(1, c).GetString()).ToArray());
            Assert.Equal(18, schedHarian.RangeUsed()!.LastRow().RowNumber()); // 1 header + 17 daily rows

            IXLWorksheet schedMingguan = wb.Worksheet("schedule_mingguan");
            Assert.Equal(
                ["day", "date", "time", "lector_1", "lector_2"],
                Enumerable.Range(1, 5).Select(c => schedMingguan.Cell(1, c).GetString()).ToArray());
            Assert.Equal(7, schedMingguan.RangeUsed()!.LastRow().RowNumber()); // 1 header + 6 weekly rows

            IXLWorksheet checkHarian = wb.Worksheet("checklist_harian");
            Assert.Equal(
                ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"],
                Enumerable.Range(1, 9).Select(c => checkHarian.Cell(1, c).GetString()).ToArray());
            Assert.Equal(18, checkHarian.RangeUsed()!.LastRow().RowNumber()); // 1 header + 17 daily rows

            IXLWorksheet checkMingguan = wb.Worksheet("checklist_mingguan");
            Assert.Equal(
                ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"],
                Enumerable.Range(1, 9).Select(c => checkMingguan.Cell(1, c).GetString()).ToArray());
            Assert.Equal(13, checkMingguan.RangeUsed()!.LastRow().RowNumber()); // 1 header + 12 expanded rows (2 per weekly slot)

            // Simulate post-Mass coordinator recording on checklist_harian and checklist_mingguan
            // Row 2 of checklist_harian: Present (+1)
            checkHarian.Cell(2, 5).Value = "Yes";
            // Row 3 of checklist_harian: Substituted by Maria (+2 to Maria, 0 to assigned)
            checkHarian.Cell(3, 7).Value = "Maria";
            // All remaining rows of checklist_harian: Present (+1)
            for (int r = 4; r <= 18; r++)
            {
                checkHarian.Cell(r, 5).Value = "Yes";
            }

            // Row 2 of checklist_mingguan: Swapped with Andi (+1 to Andi, 0 to assigned)
            checkMingguan.Cell(2, 6).Value = "Andi";
            // Row 3 of checklist_mingguan: Empty covered by Budi (-1 to assigned, +3 to Budi)
            checkMingguan.Cell(3, 8).Value = "Budi";
            // All remaining rows of checklist_mingguan: Present (+1)
            for (int r = 4; r <= 13; r++)
            {
                checkMingguan.Cell(r, 5).Value = "Yes";
            }

            wb.Save();
        }

        // End-to-end Module A round-trip: import checklist_harian directly without renaming headers
        SlotImportBatch harianAttendance = await _attendanceReader.ReadAsync(exportPath, "checklist_harian");
        Assert.Empty(harianAttendance.HeaderErrors);
        Assert.Empty(harianAttendance.MissingRequiredHeaders);
        Assert.Equal(17, harianAttendance.Rows.Count);

        LomCalculationResult harianLom = _lomCalculator.Calculate(harianAttendance);
        Assert.True(harianLom.IsValid);
        Assert.Empty(harianLom.ValidationErrors);
        Assert.Equal(17, harianLom.TotalRecordCount);
        Assert.Contains(harianLom.Details, d => d.OutcomeType == SlotOutcomeType.Substitute && d.SecondaryLector == "Maria" && d.SecondaryPoints == 2);

        // End-to-end Module A round-trip: import checklist_mingguan directly without renaming headers
        SlotImportBatch mingguanAttendance = await _attendanceReader.ReadAsync(exportPath, "checklist_mingguan");
        Assert.Empty(mingguanAttendance.HeaderErrors);
        Assert.Empty(mingguanAttendance.MissingRequiredHeaders);
        Assert.Equal(12, mingguanAttendance.Rows.Count);

        LomCalculationResult mingguanLom = _lomCalculator.Calculate(mingguanAttendance);
        Assert.True(mingguanLom.IsValid);
        Assert.Empty(mingguanLom.ValidationErrors);
        Assert.Equal(12, mingguanLom.TotalRecordCount);
        Assert.Contains(mingguanLom.Details, d => d.OutcomeType == SlotOutcomeType.Swap && d.SecondaryLector == "Andi" && d.SecondaryPoints == 1);
        Assert.Contains(mingguanLom.Details, d => d.OutcomeType == SlotOutcomeType.EmptyCovered && d.SecondaryLector == "Budi" && d.SecondaryPoints == 3);
    }
}
