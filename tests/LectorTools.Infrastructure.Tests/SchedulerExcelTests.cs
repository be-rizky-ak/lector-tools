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
    public async Task SchedulerTemplate_HasRedesignedSheets_HiddenLookup_NoWilayah_AndRoundTripsAfterPopulation()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Input_Template.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        Assert.True(File.Exists(templatePath));

        using (var wb = new XLWorkbook(templatePath))
        {
            // Visible user-facing tabs: Lectors | Specific Requests | Examples | Instructions; hidden _Lookup at the end
            Assert.Equal(
                [
                    ExcelSchedulerTemplateGenerator.LectorsSheetName,
                    ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName,
                    ExcelSchedulerTemplateGenerator.ExamplesSheetName,
                    ExcelSchedulerTemplateGenerator.InstructionsSheetName,
                    ExcelSchedulerTemplateGenerator.LookupSheetName
                ],
                wb.Worksheets.Select(ws => ws.Name).ToArray());

            Assert.Equal(
                XLWorksheetVisibility.Hidden,
                wb.Worksheet(ExcelSchedulerTemplateGenerator.LookupSheetName).Visibility);

            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.Equal(
                [
                    "name", "attended_monthly_meeting", "excused_monthly_meeting",
                    "harian_pagi", "harian_sore", "harian_kapan_saja",
                    "mingguan_pagi", "mingguan_sore", "mingguan_kapan_saja",
                    "has_specific_request"
                ],
                Enumerable.Range(1, 10).Select(c => lectorsWs.Cell(1, c).GetString()).ToArray());
            // Clean template has no dummy rows on Lectors or Specific Requests
            Assert.Equal(1, lectorsWs.RangeUsed()!.LastRow().RowNumber());

            IXLWorksheet specificReqsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            Assert.Equal(
                [
                    "lector_name", "request_mode", "mass_type", "time_period",
                    "weekly_day", "specific_date", "date_start", "date_end",
                    "week_start", "week_end", "priority", "notes"
                ],
                Enumerable.Range(1, 12).Select(c => specificReqsWs.Cell(1, c).GetString()).ToArray());
            Assert.Equal(1, specificReqsWs.RangeUsed()!.LastRow().RowNumber());

            // Technical ID columns (request_id / lector_id) are omitted from user-facing headers
            Assert.DoesNotContain("request_id", Enumerable.Range(1, 12).Select(c => specificReqsWs.Cell(1, c).GetString()));
            Assert.DoesNotContain("lector_id", Enumerable.Range(1, 10).Select(c => lectorsWs.Cell(1, c).GetString()));

            // Domain rule: Never include 'Wilayah' anywhere in template
            foreach (IXLWorksheet ws in wb.Worksheets)
            {
                string allText = string.Join("\n", ws.CellsUsed().Select(c => c.GetFormattedString()));
                Assert.DoesNotContain("Wilayah", allText, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Empty template imports with zero header errors and detects redesigned columns
        ScheduleInputBatch emptyBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(emptyBatch.HeaderErrors);
        Assert.Empty(emptyBatch.MissingRequiredHeaders);
        Assert.True(emptyBatch.HasGeneralAvailabilityColumns);
        Assert.True(emptyBatch.HasSpecificRequestFlagColumn);
        Assert.Equal(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName, emptyBatch.RequestsSheetDisplayName);
        Assert.Empty(emptyBatch.LectorRows);
        Assert.Empty(emptyBatch.RequestRows);

        // Populate Lectors (using Indonesian Ya/Tidak) and Specific Requests directly without renaming headers
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            // Maria: Attended, Harian Pagi, Mingguan Pagi, has_specific_request = Ya
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", harianPagi: "Ya", mingguanPagi: "Ya", hasSpecific: "Ya");
            // Andi: Attended, Kapan Saja both, has_specific_request = Ya
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            // Budi: Attended, Harian Sore, Mingguan Sore, has_specific_request = Tidak
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", harianSore: "Ya", mingguanSore: "Ya", hasSpecific: "Tidak");
            // Siti: Excused, Harian Pagi only (blank Mingguan is valid), has_specific_request = Tidak
            SetLectorRow(lectorsWs, 5, "Siti", "Tidak", "Ya", harianPagi: "Ya", hasSpecific: "Tidak");
            // Dedi: Unexcused (all blank availability is valid)
            SetLectorRow(lectorsWs, 6, "Dedi", "Tidak", "Tidak", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Maria prefers Minggu Pagi
            reqWs.Cell(2, 1).Value = "Maria";
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 4).Value = "pagi";
            reqWs.Cell(2, 5).Value = "Minggu";
            reqWs.Cell(2, 11).Value = 5;
            reqWs.Cell(2, 12).Value = "Lebih nyaman Minggu pagi";

            // Andi excluded 2026-06-01 to 2026-06-02
            reqWs.Cell(3, 1).Value = "Andi";
            reqWs.Cell(3, 2).Value = "exclude";
            reqWs.Cell(3, 7).Value = new DateTime(2026, 6, 1);
            reqWs.Cell(3, 8).Value = new DateTime(2026, 6, 2);
            reqWs.Cell(3, 12).Value = "Dinas ke luar kota";

            wb.Save();
        }

        // Re-import and generate schedule
        ScheduleInputBatch populatedBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(populatedBatch.HeaderErrors);
        Assert.Equal(5, populatedBatch.LectorRows.Count);
        Assert.Equal(2, populatedBatch.RequestRows.Count);
        Assert.Equal("2026-06-01", populatedBatch.RequestRows[1].DateStart);
        Assert.Equal("2026-06-02", populatedBatch.RequestRows[1].DateEnd);
        Assert.Equal("Lebih nyaman Minggu pagi", populatedBatch.RequestRows[0].Notes);
        Assert.Equal("Dinas ke luar kota", populatedBatch.RequestRows[1].Notes);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            populatedBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
        Assert.DoesNotContain(result.DailyAssignments, a => a.Slot.Date <= new DateOnly(2026, 6, 2) && a.LectorName == "Andi");
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.Time == "17:30");
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Budi" && a.Slot.Time is "05:30" or "06:00");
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
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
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
            Assert.Equal(18, schedHarian.RangeUsed()!.LastRow().RowNumber());

            IXLWorksheet schedMingguan = wb.Worksheet("schedule_mingguan");
            Assert.Equal(
                ["day", "date", "time", "lector_1", "lector_2"],
                Enumerable.Range(1, 5).Select(c => schedMingguan.Cell(1, c).GetString()).ToArray());
            Assert.Equal(7, schedMingguan.RangeUsed()!.LastRow().RowNumber());

            IXLWorksheet checkHarian = wb.Worksheet("checklist_harian");
            Assert.Equal(
                ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"],
                Enumerable.Range(1, 9).Select(c => checkHarian.Cell(1, c).GetString()).ToArray());
            Assert.Equal(18, checkHarian.RangeUsed()!.LastRow().RowNumber());

            IXLWorksheet checkMingguan = wb.Worksheet("checklist_mingguan");
            Assert.Equal(
                ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"],
                Enumerable.Range(1, 9).Select(c => checkMingguan.Cell(1, c).GetString()).ToArray());
            Assert.Equal(13, checkMingguan.RangeUsed()!.LastRow().RowNumber());

            checkHarian.Cell(2, 5).Value = "Yes";
            checkHarian.Cell(3, 7).Value = "Maria";
            for (int r = 4; r <= 18; r++)
            {
                checkHarian.Cell(r, 5).Value = "Yes";
            }

            checkMingguan.Cell(2, 6).Value = "Andi";
            checkMingguan.Cell(3, 8).Value = "Budi";
            for (int r = 4; r <= 13; r++)
            {
                checkMingguan.Cell(r, 5).Value = "Yes";
            }

            wb.Save();
        }

        SlotImportBatch harianAttendance = await _attendanceReader.ReadAsync(exportPath, "checklist_harian");
        Assert.Empty(harianAttendance.HeaderErrors);
        Assert.Empty(harianAttendance.MissingRequiredHeaders);
        Assert.Equal(17, harianAttendance.Rows.Count);

        LomCalculationResult harianLom = _lomCalculator.Calculate(harianAttendance);
        Assert.True(harianLom.IsValid);
        Assert.Contains(harianLom.Details, d => d.OutcomeType == SlotOutcomeType.Substitute && d.SecondaryLector == "Maria" && d.SecondaryPoints == 2);

        SlotImportBatch mingguanAttendance = await _attendanceReader.ReadAsync(exportPath, "checklist_mingguan");
        Assert.Empty(mingguanAttendance.HeaderErrors);
        Assert.Empty(mingguanAttendance.MissingRequiredHeaders);
        Assert.Equal(12, mingguanAttendance.Rows.Count);

        LomCalculationResult mingguanLom = _lomCalculator.Calculate(mingguanAttendance);
        Assert.True(mingguanLom.IsValid);
        Assert.Contains(mingguanLom.Details, d => d.OutcomeType == SlotOutcomeType.Swap && d.SecondaryLector == "Andi" && d.SecondaryPoints == 1);
        Assert.Contains(mingguanLom.Details, d => d.OutcomeType == SlotOutcomeType.EmptyCovered && d.SecondaryLector == "Budi" && d.SecondaryPoints == 3);
    }

    [Fact]
    public async Task SchedulerTemplate_ConfiguresSpecificRequestLectorsDynamicDropdown_LookupFormulas_AndValidOoxml()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Template_Dropdowns.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            // Verify workbook-scoped dynamic named range SpecificRequestLectors
            IXLDefinedName? definedName = wb.DefinedNames.FirstOrDefault(
                n => string.Equals(n.Name, ExcelSchedulerTemplateGenerator.SpecificRequestLectorsDefinedName, StringComparison.Ordinal));
            Assert.NotNull(definedName);
            Assert.Equal(ExcelSchedulerTemplateGenerator.SpecificRequestLectorsFormula, definedName.RefersTo);

            // Verify classic Excel-compatible _Lookup formulas (no dynamic-array FILTER)
            IXLWorksheet lookupWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LookupSheetName);
            Assert.Equal(XLWorksheetVisibility.Hidden, lookupWs.Visibility);
            string a2Formula = lookupWs.Cell(2, 1).FormulaA1;
            string a3Formula = lookupWs.Cell(3, 1).FormulaA1;
            string b2Formula = lookupWs.Cell(2, 2).FormulaA1;
            Assert.Contains("Lectors!J2", a2Formula, StringComparison.Ordinal);
            Assert.Contains("COUNT($A$2:A2)+1", a3Formula, StringComparison.Ordinal);
            Assert.Contains("INDEX(Lectors!$A$2:$A$1000,MATCH(ROW()-1,$A$2:$A$1000,0))", b2Formula, StringComparison.Ordinal);
            Assert.DoesNotContain("FILTER(", b2Formula, StringComparison.OrdinalIgnoreCase);

            // Verify Lectors dropdowns (cols 2..10 = Ya,Tidak)
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            for (int col = 2; col <= 10; col++)
            {
                IXLDataValidation dv = lectorsWs.Cell(2, col).GetDataValidation();
                Assert.Equal(XLAllowedValues.List, dv.AllowedValues);
                Assert.True(dv.InCellDropdown);
                Assert.Equal("\"Ya,Tidak\"", dv.MinValue);
            }

            // Verify Specific Requests dropdowns and date validations
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);

            IXLDataValidation lectorDv = reqWs.Cell(2, 1).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, lectorDv.AllowedValues);
            Assert.True(lectorDv.InCellDropdown);
            Assert.Equal($"={ExcelSchedulerTemplateGenerator.SpecificRequestLectorsDefinedName}", lectorDv.MinValue);

            IXLDataValidation modeDv = reqWs.Cell(2, 2).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, modeDv.AllowedValues);
            Assert.Equal("\"include,exclude\"", modeDv.MinValue);

            IXLDataValidation massTypeDv = reqWs.Cell(2, 3).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, massTypeDv.AllowedValues);
            Assert.Equal("\"harian,mingguan\"", massTypeDv.MinValue);

            IXLDataValidation periodDv = reqWs.Cell(2, 4).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, periodDv.AllowedValues);
            Assert.Equal("\"pagi,sore\"", periodDv.MinValue);

            IXLDataValidation weeklyDayDv = reqWs.Cell(2, 5).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, weeklyDayDv.AllowedValues);
            Assert.Equal("\"Sabtu,Minggu\"", weeklyDayDv.MinValue);

            // Date-validated columns: specific_date (6), date_start (7), date_end (8)
            for (int dateCol = 6; dateCol <= 8; dateCol++)
            {
                IXLDataValidation dateDv = reqWs.Cell(2, dateCol).GetDataValidation();
                Assert.Equal(XLAllowedValues.Date, dateDv.AllowedValues);
                Assert.Equal(XLOperator.Between, dateDv.Operator);
                Assert.True(dateDv.IgnoreBlanks);
                Assert.Equal("yyyy-MM-dd", reqWs.Column(dateCol).Style.DateFormat.Format);
            }
        }

        // Verify raw OOXML inside the .xlsx archive
        using ZipArchive zip = ZipFile.OpenRead(templatePath);
        XDocument wbDoc;
        using (Stream wbStream = zip.GetEntry("xl/workbook.xml")!.Open())
        {
            wbDoc = XDocument.Load(wbStream);
        }

        XElement? definedNameXml = wbDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "definedName" &&
                                 e.Attribute("name")?.Value == ExcelSchedulerTemplateGenerator.SpecificRequestLectorsDefinedName);
        Assert.NotNull(definedNameXml);
        Assert.Contains("OFFSET(_Lookup!$B$2", definedNameXml.Value, StringComparison.Ordinal);
        Assert.Contains("COUNT(_Lookup!$A$2:$A$1000)", definedNameXml.Value, StringComparison.Ordinal);

        // Resolve Specific Requests worksheet XML path via workbook.xml + workbook.xml.rels
        XDocument relsDoc;
        using (Stream relsStream = zip.GetEntry("xl/_rels/workbook.xml.rels")!.Open())
        {
            relsDoc = XDocument.Load(relsStream);
        }

        XElement? specificReqSheetElem = wbDoc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "sheet" &&
                                 e.Attribute("name")?.Value == ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
        Assert.NotNull(specificReqSheetElem);
        string? relId = specificReqSheetElem.Attributes().First(a => a.Name.LocalName == "id").Value;
        string? target = relsDoc.Descendants()
            .First(e => e.Name.LocalName == "Relationship" && e.Attribute("Id")?.Value == relId)
            .Attribute("Target")?.Value;
        Assert.NotNull(target);
        string entryPath = target.StartsWith('/') ? target.TrimStart('/') : $"xl/{target.TrimStart('/')}";

        XDocument reqSheetDoc;
        using (Stream sStream = zip.GetEntry(entryPath)!.Open())
        {
            reqSheetDoc = XDocument.Load(sStream);
        }

        List<XElement> dataValidations = reqSheetDoc.Descendants()
            .Where(e => e.Name.LocalName == "dataValidation")
            .ToList();

        Assert.Equal(12, dataValidations.Count);
        Assert.Equal(12, dataValidations.Select(e => e.Attribute("sqref")?.Value).Distinct().Count());

        XElement lectorXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "A2:A1000");
        Assert.Equal("list", lectorXmlDv.Attribute("type")?.Value);
        Assert.Equal("=SpecificRequestLectors", lectorXmlDv.Elements().First(c => c.Name.LocalName == "formula1").Value);

        XElement specificDateXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "F2:F1000");
        Assert.Equal("date", specificDateXmlDv.Attribute("type")?.Value);
        Assert.Equal("1", specificDateXmlDv.Attribute("allowBlank")?.Value);
    }

    [Fact]
    public async Task SchedulerTemplate_HasSpecificRequestFlaggedWithoutEntries_EmitsIncompleteWarningEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Incomplete_Specific_Request.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.True(result.HasSpecificRequestFlagColumn);
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.IncompleteSpecificRequest &&
            w.Message.Contains("Maria"));
    }

    [Fact]
    public async Task SchedulerTemplate_WeeklyDaySpecificDateAndTimePeriod_RoundTripAndScheduleEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_WeeklyDay_SpecificDate.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Row 2: Maria excludes Saturday Weekly Mass
            reqWs.Cell(2, 1).Value = "Maria";
            reqWs.Cell(2, 2).Value = "exclude";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 5).Value = "Sabtu";
            reqWs.Cell(2, 12).Value = "Tidak bisa Sabtu";

            // Row 3: Maria prefers exact Sunday 2026-06-07 morning
            reqWs.Cell(3, 1).Value = "Maria";
            reqWs.Cell(3, 2).Value = "include";
            reqWs.Cell(3, 3).Value = "mingguan";
            reqWs.Cell(3, 4).Value = "morning";
            reqWs.Cell(3, 5).Value = "Minggu";
            reqWs.Cell(3, 6).Value = new DateTime(2026, 6, 7);
            reqWs.Cell(3, 11).Value = 10;
            reqWs.Cell(3, 12).Value = "Prioritas Minggu pagi 7 Juni";

            // Row 4: Andi excluded from exact Wednesday 2026-06-03 Daily Mass
            reqWs.Cell(4, 1).Value = "  andi ";
            reqWs.Cell(4, 2).Value = "exclude";
            reqWs.Cell(4, 3).Value = "harian";
            reqWs.Cell(4, 6).Value = new DateTime(2026, 6, 3);

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(3, batch.RequestRows.Count);
        Assert.Equal("Sabtu", batch.RequestRows[0].WeeklyDay);
        Assert.Equal("2026-06-07", batch.RequestRows[1].SpecificDate);
        Assert.Equal("morning", batch.RequestRows[1].TimePeriod);
        Assert.Equal("2026-06-03", batch.RequestRows[2].SpecificDate);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.Equal(MassTimePeriod.Pagi, result.ValidatedRequests[1].TimePeriod);
        Assert.Equal("morning", result.ValidatedRequests[1].RawTimePeriod);
        Assert.Equal(WeeklyMassDay.Minggu, result.ValidatedRequests[1].WeeklyDay);
        Assert.Equal(new DateOnly(2026, 6, 7), result.ValidatedRequests[1].SpecificDate);
        Assert.Equal("Prioritas Minggu pagi 7 Juni", result.ValidatedRequests[1].Notes);

        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.Date == new DateOnly(2026, 6, 7) && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.Slot.Date == new DateOnly(2026, 6, 3) && a.LectorName == "Andi");
    }

    [Fact]
    public async Task SchedulerInputReader_LegacyWorkbookWithoutAvailabilityColumnsAndWithRequestsSheet_RemainsFullyBackwardCompatible()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_Scheduler_Input.xlsx");

        // Build a legacy workbook containing 3-column Lectors (no availability) + 11-column Requests sheet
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
        Assert.False(batch.HasGeneralAvailabilityColumns);
        Assert.False(batch.HasSpecificRequestFlagColumn);
        Assert.Equal("Requests", batch.RequestsSheetDisplayName);
        Assert.Equal(2, batch.LectorRows.Count);
        Assert.Single(batch.RequestRows);
        Assert.Equal("07:00", batch.RequestRows[0].Time);
        Assert.Null(batch.RequestRows[0].TimePeriod);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.All(result.ValidatedLectors, l => Assert.False(l.GeneralAvailability.HasAvailabilityData));
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
    }

    [Fact]
    public async Task SchedulerInputReader_Legacy12ColumnRequestsWorkbook_RemainsFullyBackwardCompatible()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_12Col_Scheduler_Input.xlsx");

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
        Assert.False(batch.HasGeneralAvailabilityColumns);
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

    private static void SetLectorRow(
        IXLWorksheet ws,
        int row,
        string name,
        string attended,
        string excused,
        string? harianPagi = null,
        string? harianSore = null,
        string? harianKapanSaja = null,
        string? mingguanPagi = null,
        string? mingguanSore = null,
        string? mingguanKapanSaja = null,
        string? hasSpecific = null)
    {
        ws.Cell(row, 1).Value = name;
        ws.Cell(row, 2).Value = attended;
        ws.Cell(row, 3).Value = excused;
        if (harianPagi is not null) ws.Cell(row, 4).Value = harianPagi;
        if (harianSore is not null) ws.Cell(row, 5).Value = harianSore;
        if (harianKapanSaja is not null) ws.Cell(row, 6).Value = harianKapanSaja;
        if (mingguanPagi is not null) ws.Cell(row, 7).Value = mingguanPagi;
        if (mingguanSore is not null) ws.Cell(row, 8).Value = mingguanSore;
        if (mingguanKapanSaja is not null) ws.Cell(row, 9).Value = mingguanKapanSaja;
        if (hasSpecific is not null) ws.Cell(row, 10).Value = hasSpecific;
    }
}
