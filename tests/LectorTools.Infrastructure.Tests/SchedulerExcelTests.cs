using System.IO.Compression;
using System.Xml.Linq;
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
                    "day_of_week", "time", "mass_type", "time_period",
                    "weekly_day", "specific_date"
                ],
                Enumerable.Range(1, 14).Select(c => requestsWs.Cell(1, c).GetString()).ToArray());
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

    [Fact]
    public async Task SchedulerTemplate_ConfiguresDynamicLectorDropdownAndRequestDropdowns_WithValidOoxml()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Template_Dropdowns.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            // Verify workbook-scoped dynamic named range LectorNames
            IXLDefinedName? definedName = wb.DefinedNames.FirstOrDefault(
                n => string.Equals(n.Name, ExcelSchedulerTemplateGenerator.LectorNamesDefinedName, StringComparison.Ordinal));
            Assert.NotNull(definedName);
            Assert.Equal(ExcelSchedulerTemplateGenerator.LectorNamesFormula, definedName.RefersTo);

            // Verify ClosedXML data validation rules on Requests sheet
            IXLWorksheet requestsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.RequestsSheetName);

            IXLDataValidation lectorDv = requestsWs.Cell(2, 2).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, lectorDv.AllowedValues);
            Assert.True(lectorDv.InCellDropdown);
            Assert.Equal($"={ExcelSchedulerTemplateGenerator.LectorNamesDefinedName}", lectorDv.MinValue);

            IXLDataValidation modeDv = requestsWs.Cell(2, 3).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, modeDv.AllowedValues);
            Assert.True(modeDv.InCellDropdown);
            Assert.Equal("\"include,exclude\"", modeDv.MinValue);

            IXLDataValidation massTypeDv = requestsWs.Cell(2, 11).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, massTypeDv.AllowedValues);
            Assert.True(massTypeDv.InCellDropdown);
            Assert.Equal("\"harian,mingguan\"", massTypeDv.MinValue);

            IXLDataValidation periodDv = requestsWs.Cell(2, 12).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, periodDv.AllowedValues);
            Assert.True(periodDv.InCellDropdown);
            Assert.Equal("\"pagi,sore\"", periodDv.MinValue);

            IXLDataValidation weeklyDayDv = requestsWs.Cell(2, 13).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, weeklyDayDv.AllowedValues);
            Assert.True(weeklyDayDv.InCellDropdown);
            Assert.Equal("\"Sabtu,Minggu\"", weeklyDayDv.MinValue);

            IXLDataValidation specificDateDv = requestsWs.Cell(2, 14).GetDataValidation();
            Assert.Equal(XLAllowedValues.Date, specificDateDv.AllowedValues);
            Assert.Equal(XLOperator.Between, specificDateDv.Operator);
            Assert.True(specificDateDv.IgnoreBlanks);
            Assert.Equal("yyyy-MM-dd", requestsWs.Column(14).Style.DateFormat.Format);

            // Confirm validation covers rows 2..1000
            IXLDataValidation lastRowLectorDv = requestsWs.Cell(ExcelSchedulerTemplateGenerator.ValidationLastRow, 2).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, lastRowLectorDv.AllowedValues);
            Assert.Equal($"={ExcelSchedulerTemplateGenerator.LectorNamesDefinedName}", lastRowLectorDv.MinValue);

            IXLDataValidation lastRowWeeklyDayDv = requestsWs.Cell(ExcelSchedulerTemplateGenerator.ValidationLastRow, 13).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, lastRowWeeklyDayDv.AllowedValues);
            Assert.Equal("\"Sabtu,Minggu\"", lastRowWeeklyDayDv.MinValue);

            IXLDataValidation lastRowSpecificDateDv = requestsWs.Cell(ExcelSchedulerTemplateGenerator.ValidationLastRow, 14).GetDataValidation();
            Assert.Equal(XLAllowedValues.Date, lastRowSpecificDateDv.AllowedValues);
        }

        // Verify raw OOXML inside the .xlsx archive has valid <definedName> and non-overlapping <dataValidation> entries
        using ZipArchive zip = ZipFile.OpenRead(templatePath);
        XDocument wbDoc;
        using (Stream wbStream = zip.GetEntry("xl/workbook.xml")!.Open())
        {
            wbDoc = XDocument.Load(wbStream);
        }

        XElement? lectorNamesXml = wbDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "definedName" &&
                                 e.Attribute("name")?.Value == ExcelSchedulerTemplateGenerator.LectorNamesDefinedName);
        Assert.NotNull(lectorNamesXml);
        Assert.Contains("OFFSET(Lectors!$A$2", lectorNamesXml.Value, StringComparison.Ordinal);
        Assert.Contains("COUNTA(Lectors!$A$2:$A$1000)", lectorNamesXml.Value, StringComparison.Ordinal);

        XDocument reqSheetDoc;
        using (Stream s2Stream = zip.GetEntry("xl/worksheets/sheet2.xml")!.Open())
        {
            reqSheetDoc = XDocument.Load(s2Stream);
        }

        List<XElement> dataValidations = reqSheetDoc.Descendants()
            .Where(e => e.Name.LocalName == "dataValidation")
            .ToList();

        // Exactly 14 columns (A..N), no duplicate or overlapping sqref entries
        Assert.Equal(14, dataValidations.Count);
        Assert.Equal(14, dataValidations.Select(e => e.Attribute("sqref")?.Value).Distinct().Count());

        XElement lectorXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "B2:B1000");
        Assert.Equal("list", lectorXmlDv.Attribute("type")?.Value);
        Assert.Equal("=LectorNames", lectorXmlDv.Elements().First(c => c.Name.LocalName == "formula1").Value);

        XElement periodXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "L2:L1000");
        Assert.Equal("list", periodXmlDv.Attribute("type")?.Value);
        Assert.Equal("\"pagi,sore\"", periodXmlDv.Elements().First(c => c.Name.LocalName == "formula1").Value);

        XElement weeklyDayXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "M2:M1000");
        Assert.Equal("list", weeklyDayXmlDv.Attribute("type")?.Value);
        Assert.Equal("\"Sabtu,Minggu\"", weeklyDayXmlDv.Elements().First(c => c.Name.LocalName == "formula1").Value);

        XElement specificDateXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "N2:N1000");
        Assert.Equal("date", specificDateXmlDv.Attribute("type")?.Value);
        Assert.Equal("1", specificDateXmlDv.Attribute("allowBlank")?.Value);
    }

    [Fact]
    public async Task SchedulerTemplate_NewlyAddedLectorAndTimePeriodRequests_ResolveAndScheduleEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_New_Lector_Period.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = true;
            lectorsWs.Cell(2, 3).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = true;
            lectorsWs.Cell(3, 3).Value = false;

            // Newly added lector in row 4 — automatically covered by LectorNames (A2:A1000)
            lectorsWs.Cell(4, 1).Value = "Clara Novita";
            lectorsWs.Cell(4, 2).Value = true;
            lectorsWs.Cell(4, 3).Value = false;

            IXLWorksheet requestsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.RequestsSheetName);
            // Reference newly added lector with case-insensitive whitespace + time_period (leaving time blank)
            requestsWs.Cell(2, 1).Value = "REQ-NEW-1";
            requestsWs.Cell(2, 2).Value = "  clara novita ";
            requestsWs.Cell(2, 3).Value = "exclude";
            requestsWs.Cell(2, 12).Value = "pagi";

            requestsWs.Cell(3, 1).Value = "REQ-NEW-2";
            requestsWs.Cell(3, 2).Value = "Clara Novita";
            requestsWs.Cell(3, 3).Value = "include";
            requestsWs.Cell(3, 4).Value = 8;
            requestsWs.Cell(3, 11).Value = "harian";
            requestsWs.Cell(3, 12).Value = "sore";

            // Also test 'morning' alias from Excel
            requestsWs.Cell(4, 1).Value = "REQ-NEW-3";
            requestsWs.Cell(4, 2).Value = "Maria";
            requestsWs.Cell(4, 3).Value = "include";
            requestsWs.Cell(4, 4).Value = 5;
            requestsWs.Cell(4, 11).Value = "mingguan";
            requestsWs.Cell(4, 12).Value = "morning";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(3, batch.LectorRows.Count);
        Assert.Equal(3, batch.RequestRows.Count);
        Assert.Equal("pagi", batch.RequestRows[0].TimePeriod);
        Assert.Null(batch.RequestRows[0].Time);
        Assert.Equal("sore", batch.RequestRows[1].TimePeriod);
        Assert.Equal("morning", batch.RequestRows[2].TimePeriod);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.Equal("Clara Novita", result.ValidatedRequests[0].LectorName);
        Assert.Equal(MassTimePeriod.Pagi, result.ValidatedRequests[2].TimePeriod);
        Assert.Equal("morning", result.ValidatedRequests[2].RawTimePeriod);

        // Clara Novita excluded from all pagi Masses (05:30, 06:00, 07:00, 09:00)
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Clara Novita" && (a.Slot.Time == "05:30" || a.Slot.Time == "06:00"));
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Clara Novita" || a.Lector2Name == "Clara Novita") &&
            (a.Slot.Time == "07:00" || a.Slot.Time == "09:00"));

        // Clara Novita included on harian sore (17:30)
        Assert.Contains(result.DailyAssignments, a => a.LectorName == "Clara Novita" && a.Slot.Time == "17:30");
    }

    [Fact]
    public async Task SchedulerInputReader_LegacyWorkbookWithoutTimePeriodColumn_RemainsFullyBackwardCompatible()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_Scheduler_Input.xlsx");

        // Build a legacy workbook containing only the original 11 Requests columns (no time_period)
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 3).Value = "excused_monthly_meeting";

            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = true;
            lectorsWs.Cell(2, 3).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = true;
            lectorsWs.Cell(3, 3).Value = false;

            IXLWorksheet requestsWs = wb.Worksheets.Add("Requests");
            string[] legacyHeaders =
            [
                "request_id", "lector_name", "request_mode", "priority",
                "week_start", "week_end", "date_start", "date_end",
                "day_of_week", "time", "mass_type"
            ];
            for (int c = 0; c < legacyHeaders.Length; c++)
            {
                requestsWs.Cell(1, c + 1).Value = legacyHeaders[c];
            }

            requestsWs.Cell(2, 1).Value = "LEGACY-1";
            requestsWs.Cell(2, 2).Value = "Maria";
            requestsWs.Cell(2, 3).Value = "include";
            requestsWs.Cell(2, 4).Value = 5;
            requestsWs.Cell(2, 9).Value = "Minggu";
            requestsWs.Cell(2, 10).Value = "07:00";
            requestsWs.Cell(2, 11).Value = "mingguan";

            wb.SaveAs(legacyPath);
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(legacyPath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Empty(batch.MissingRequiredHeaders);
        Assert.Equal(2, batch.LectorRows.Count);
        Assert.Single(batch.RequestRows);
        Assert.Equal("07:00", batch.RequestRows[0].Time);
        Assert.Null(batch.RequestRows[0].TimePeriod);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
    }

    [Fact]
    public async Task SchedulerTemplate_WeeklyDayAndSpecificDate_RoundTripAndScheduleEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_WeeklyDay_SpecificDate.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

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

            IXLWorksheet requestsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.RequestsSheetName);
            // Row 2: Maria excludes Saturday Weekly Mass
            requestsWs.Cell(2, 1).Value = "REQ-WD-1";
            requestsWs.Cell(2, 2).Value = "Maria";
            requestsWs.Cell(2, 3).Value = "exclude";
            requestsWs.Cell(2, 11).Value = "mingguan";
            requestsWs.Cell(2, 13).Value = "Sabtu";

            // Row 3: Maria prefers exact Sunday 2026-06-07 (stored as Excel DateTime)
            requestsWs.Cell(3, 1).Value = "REQ-SD-1";
            requestsWs.Cell(3, 2).Value = "Maria";
            requestsWs.Cell(3, 3).Value = "include";
            requestsWs.Cell(3, 4).Value = 10;
            requestsWs.Cell(3, 11).Value = "mingguan";
            requestsWs.Cell(3, 13).Value = "Minggu";
            requestsWs.Cell(3, 14).Value = new DateTime(2026, 6, 7);

            // Row 4: Andi excluded from exact Wednesday 2026-06-03 Daily Mass
            requestsWs.Cell(4, 1).Value = "REQ-SD-2";
            requestsWs.Cell(4, 2).Value = "Andi";
            requestsWs.Cell(4, 3).Value = "exclude";
            requestsWs.Cell(4, 11).Value = "harian";
            requestsWs.Cell(4, 14).Value = new DateTime(2026, 6, 3);

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(3, batch.RequestRows.Count);
        Assert.Equal("Sabtu", batch.RequestRows[0].WeeklyDay);
        Assert.Null(batch.RequestRows[0].SpecificDate);
        Assert.Equal("Minggu", batch.RequestRows[1].WeeklyDay);
        Assert.Equal("2026-06-07", batch.RequestRows[1].SpecificDate);
        Assert.Null(batch.RequestRows[2].WeeklyDay);
        Assert.Equal("2026-06-03", batch.RequestRows[2].SpecificDate);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.Equal(WeeklyMassDay.Sabtu, result.ValidatedRequests[0].WeeklyDay);
        Assert.Equal(new DateOnly(2026, 6, 7), result.ValidatedRequests[1].SpecificDate);

        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.Date == new DateOnly(2026, 6, 7) && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.Slot.Date == new DateOnly(2026, 6, 3) && a.LectorName == "Andi");
    }

    [Fact]
    public async Task SchedulerInputReader_Legacy12ColumnWorkbookWithoutWeeklyDayAndSpecificDate_RemainsFullyBackwardCompatible()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_12Col_Scheduler_Input.xlsx");

        // Build a 12-column workbook (with time_period, without weekly_day or specific_date)
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 3).Value = "excused_monthly_meeting";

            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = true;
            lectorsWs.Cell(2, 3).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = true;
            lectorsWs.Cell(3, 3).Value = false;

            IXLWorksheet requestsWs = wb.Worksheets.Add("Requests");
            string[] headers12 =
            [
                "request_id", "lector_name", "request_mode", "priority",
                "week_start", "week_end", "date_start", "date_end",
                "day_of_week", "time", "mass_type", "time_period"
            ];
            for (int c = 0; c < headers12.Length; c++)
            {
                requestsWs.Cell(1, c + 1).Value = headers12[c];
            }

            requestsWs.Cell(2, 1).Value = "LEGACY-12";
            requestsWs.Cell(2, 2).Value = "Maria";
            requestsWs.Cell(2, 3).Value = "include";
            requestsWs.Cell(2, 4).Value = 5;
            requestsWs.Cell(2, 11).Value = "mingguan";
            requestsWs.Cell(2, 12).Value = "pagi";

            wb.SaveAs(legacyPath);
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(legacyPath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Empty(batch.MissingRequiredHeaders);
        Assert.Single(batch.RequestRows);
        Assert.Equal("pagi", batch.RequestRows[0].TimePeriod);
        Assert.Null(batch.RequestRows[0].WeeklyDay);
        Assert.Null(batch.RequestRows[0].SpecificDate);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
    }
}
