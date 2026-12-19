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
                    "name", "gender", "attended_monthly_meeting", "excused_monthly_meeting", "sedang_cuti",
                    "harian_pagi", "harian_sore", "harian_kapan_saja",
                    "mingguan_pagi", "mingguan_sore", "mingguan_kapan_saja",
                    "has_specific_request"
                ],
                Enumerable.Range(1, 12).Select(c => lectorsWs.Cell(1, c).GetString()).ToArray());
            // Template keeps all Lectors data rows blank by default (including gender, attended, excused, and sedang_cuti)
            Assert.Equal(1, lectorsWs.RangeUsed()!.LastRow().RowNumber());
            Assert.True(lectorsWs.Cell(2, 1).IsEmpty());
            Assert.True(lectorsWs.Cell(2, 2).IsEmpty());
            Assert.True(lectorsWs.Cell(2, 3).IsEmpty());
            Assert.True(lectorsWs.Cell(2, 4).IsEmpty());
            Assert.True(lectorsWs.Cell(2, 5).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow, 2).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow, 3).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow, 4).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow, 5).IsEmpty());

            IXLWorksheet specificReqsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            Assert.Equal(
                [
                    "lector_name", "request_mode", "mass_type", "day_of_week", "time_period",
                    "time", "specific_date", "date_start", "date_end",
                    "week_start", "week_end", "priority", "notes"
                ],
                Enumerable.Range(1, 13).Select(c => specificReqsWs.Cell(1, c).GetString()).ToArray());
            // Primary rows 2..200 have auto-population formulas; row 201 is the visual divider banner
            Assert.True(specificReqsWs.Cell(2, 1).HasFormula);
            Assert.True(specificReqsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow, 1).HasFormula);
            Assert.StartsWith(
                ExcelSchedulerTemplateGenerator.AdditionalRequestsBannerPrefix,
                specificReqsWs.Cell(ExcelSchedulerTemplateGenerator.AdditionalRequestsDividerRow, 1).GetString());

            // Technical ID columns (request_id / lector_id) are omitted from user-facing headers
            Assert.DoesNotContain("request_id", Enumerable.Range(1, 13).Select(c => specificReqsWs.Cell(1, c).GetString()));
            Assert.DoesNotContain("lector_id", Enumerable.Range(1, 12).Select(c => lectorsWs.Cell(1, c).GetString()));

            // Domain rule: Never include 'Wilayah' anywhere in template
            foreach (IXLWorksheet ws in wb.Worksheets)
            {
                string allText = string.Join("\n", ws.CellsUsed().Select(c => c.HasFormula ? c.FormulaA1 : c.GetFormattedString()));
                Assert.DoesNotContain("Wilayah", allText, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Empty template imports with zero header errors and detects redesigned columns (divider row & empty formulas skipped)
        ScheduleInputBatch emptyBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(emptyBatch.HeaderErrors);
        Assert.Empty(emptyBatch.MissingRequiredHeaders);
        Assert.True(emptyBatch.HasGeneralAvailabilityColumns);
        Assert.True(emptyBatch.HasSpecificRequestFlagColumn);
        Assert.Equal(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName, emptyBatch.RequestsSheetDisplayName);
        Assert.Empty(emptyBatch.LectorRows);
        Assert.Empty(emptyBatch.RequestRows);

        // Populate Lectors (using Indonesian Ya/Tidak) and Specific Requests directly without touching Column A formulas
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            // Maria (row 2): Perempuan, Attended, Harian Pagi, Mingguan Pagi, has_specific_request = Ya
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", gender: "Perempuan", harianPagi: "Ya", mingguanPagi: "Ya", hasSpecific: "Ya");
            // Andi (row 3): Laki-laki, Attended, Kapan Saja both, has_specific_request = Ya
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            // Budi (row 4): Laki-laki, Attended, Harian Sore, Mingguan Sore, has_specific_request = Tidak
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", gender: "Laki-laki", harianSore: "Ya", mingguanSore: "Ya", hasSpecific: "Tidak");
            // Rina (row 5): Perempuan, Attended, Kapan Saja both, has_specific_request = Tidak (balances 2M+2F pool)
            SetLectorRow(lectorsWs, 5, "Rina", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            // Siti (row 6): Perempuan, Excused, Harian Pagi only (blank Mingguan is valid), has_specific_request = Tidak
            SetLectorRow(lectorsWs, 6, "Siti", "Tidak", "Ya", gender: "Perempuan", harianPagi: "Ya", hasSpecific: "Tidak");
            // Dedi (row 7): Laki-laki, Unexcused (all blank availability is valid)
            SetLectorRow(lectorsWs, 7, "Dedi", "Tidak", "Tidak", gender: "Laki-laki", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Row 2: Maria is auto-populated in Column A; fill only detail columns B..M
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 4).Value = "Minggu";
            reqWs.Cell(2, 5).Value = "pagi";
            reqWs.Cell(2, 12).Value = "high";
            reqWs.Cell(2, 13).Value = "Lebih nyaman Minggu pagi";

            // Row 3: Andi is auto-populated in Column A; fill only detail columns B..M
            reqWs.Cell(3, 2).Value = "exclude";
            reqWs.Cell(3, 8).Value = new DateTime(2026, 6, 1);
            reqWs.Cell(3, 9).Value = new DateTime(2026, 6, 2);
            reqWs.Cell(3, 13).Value = "Dinas ke luar kota";

            wb.Save();
        }

        // Re-import and generate schedule
        ScheduleInputBatch populatedBatch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(populatedBatch.HeaderErrors);
        Assert.Equal(6, populatedBatch.LectorRows.Count);
        Assert.Equal(2, populatedBatch.RequestRows.Count);
        Assert.Equal("2026-06-01", populatedBatch.RequestRows[1].DateStart);
        Assert.Equal("2026-06-02", populatedBatch.RequestRows[1].DateEnd);
        Assert.Equal("Lebih nyaman Minggu pagi", populatedBatch.RequestRows[0].Notes);
        Assert.Equal("Dinas ke luar kota", populatedBatch.RequestRows[1].Notes);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            populatedBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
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
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            for (int i = 4; i <= 12; i++)
            {
                string g = i % 2 == 0 ? "Perempuan" : "Laki-laki";
                SetLectorRow(lectorsWs, i + 1, $"Lektor{i:D2}", "Ya", "Tidak", gender: g, harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            }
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
                ["day", "date", "time", "lector_1", "lector_2", "reading_title"],
                Enumerable.Range(1, 6).Select(c => schedMingguan.Cell(1, c).GetString()).ToArray());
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
            Assert.Contains("Lectors!L2", a2Formula, StringComparison.Ordinal);
            Assert.Contains("COUNT($A$2:A2)+1", a3Formula, StringComparison.Ordinal);
            Assert.Contains("INDEX(Lectors!$A$2:$A$1000,MATCH(ROW()-1,$A$2:$A$1000,0))", b2Formula, StringComparison.Ordinal);
            Assert.DoesNotContain("FILTER(", b2Formula, StringComparison.OrdinalIgnoreCase);

            // Verify Lectors dropdowns: col 2 = Laki-laki,Perempuan; cols 3..12 = Ya,Tidak (including sedang_cuti at col 5)
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            IXLDataValidation genderDv = lectorsWs.Cell(2, 2).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, genderDv.AllowedValues);
            Assert.True(genderDv.InCellDropdown);
            Assert.Equal("\"Laki-laki,Perempuan\"", genderDv.MinValue);

            for (int col = 3; col <= 12; col++)
            {
                IXLDataValidation dv = lectorsWs.Cell(2, col).GetDataValidation();
                Assert.Equal(XLAllowedValues.List, dv.AllowedValues);
                Assert.True(dv.InCellDropdown);
                Assert.Equal("\"Ya,Tidak\"", dv.MinValue);
            }

            // Verify Specific Requests primary auto-population formulas, dropdowns, time & date formatting
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);

            // Row 2..200 Col A: row-safe auto-population formula + informational prompt
            string reqA2Formula = reqWs.Cell(2, 1).FormulaA1;
            Assert.Contains("Lectors!A2", reqA2Formula, StringComparison.Ordinal);
            Assert.Contains("Lectors!L2", reqA2Formula, StringComparison.Ordinal);
            Assert.Contains("COUNTA(B2:M2)>0", reqA2Formula, StringComparison.Ordinal);
            IXLDataValidation primaryLectorDv = reqWs.Cell(2, 1).GetDataValidation();
            Assert.Equal(XLAllowedValues.AnyValue, primaryLectorDv.AllowedValues);
            Assert.True(primaryLectorDv.ShowInputMessage);

            // Row 202..1000 Col A: =SpecificRequestLectors dropdown for additional requests
            IXLDataValidation additionalLectorDv = reqWs.Cell(ExcelSchedulerTemplateGenerator.AdditionalRequestsStartRow, 1).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, additionalLectorDv.AllowedValues);
            Assert.True(additionalLectorDv.InCellDropdown);
            Assert.Equal($"={ExcelSchedulerTemplateGenerator.SpecificRequestLectorsDefinedName}", additionalLectorDv.MinValue);

            IXLDataValidation modeDv = reqWs.Cell(2, 2).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, modeDv.AllowedValues);
            Assert.Equal("\"include,exclude\"", modeDv.MinValue);

            IXLDataValidation massTypeDv = reqWs.Cell(2, 3).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, massTypeDv.AllowedValues);
            Assert.Equal("\"harian,mingguan\"", massTypeDv.MinValue);

            IXLDataValidation dayOfWeekDv = reqWs.Cell(2, 4).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, dayOfWeekDv.AllowedValues);
            Assert.Equal("\"Senin,Selasa,Rabu,Kamis,Jumat,Sabtu,Minggu\"", dayOfWeekDv.MinValue);

            IXLDataValidation periodDv = reqWs.Cell(2, 5).GetDataValidation();
            Assert.Equal(XLAllowedValues.List, periodDv.AllowedValues);
            Assert.Equal("\"pagi,sore\"", periodDv.MinValue);

            // Exact time column (6): HH:mm formatting
            Assert.Equal("HH:mm", reqWs.Column(6).Style.NumberFormat.Format);

            // Date-validated columns: specific_date (7), date_start (8), date_end (9)
            for (int dateCol = 7; dateCol <= 9; dateCol++)
            {
                IXLDataValidation dateDv = reqWs.Cell(2, dateCol).GetDataValidation();
                Assert.Equal(XLAllowedValues.Date, dateDv.AllowedValues);
                Assert.Equal(XLOperator.Between, dateDv.Operator);
                Assert.True(dateDv.IgnoreBlanks);
                Assert.Equal("yyyy-MM-dd", reqWs.Column(dateCol).Style.DateFormat.Format);
            }

            // Week start/end (10-11) and priority (12) dropdowns
            Assert.Equal("\"1,2,3,4,5\"", reqWs.Cell(2, 10).GetDataValidation().MinValue);
            Assert.Equal("\"1,2,3,4,5\"", reqWs.Cell(2, 11).GetDataValidation().MinValue);
            Assert.Equal("\"low,normal,medium,high\"", reqWs.Cell(2, 12).GetDataValidation().MinValue);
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

        // 2 blocks for Col A (A2:A200 prompt + A202:A1000 list) + 12 consolidated blocks for Cols B..M (e.g. "G2:G200 G202:G1000") = 14
        Assert.Equal(14, dataValidations.Count);
        Assert.Equal(14, dataValidations.Select(e => e.Attribute("sqref")?.Value).Distinct().Count());

        XElement additionalLectorXmlDv = Assert.Single(dataValidations, e => e.Attribute("sqref")?.Value == "A202:A1000");
        Assert.Equal("list", additionalLectorXmlDv.Attribute("type")?.Value);
        Assert.Equal("=SpecificRequestLectors", additionalLectorXmlDv.Elements().First(c => c.Name.LocalName == "formula1").Value);

        XElement specificDateXmlDv = Assert.Single(dataValidations, e =>
            e.Attribute("sqref")?.Value?.Contains("G2:G200", StringComparison.Ordinal) == true &&
            e.Attribute("sqref")?.Value?.Contains("G202:G1000", StringComparison.Ordinal) == true);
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
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 5, "Siti", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Row 2 (Maria primary auto-row): Maria excludes Saturday Weekly Mass
            reqWs.Cell(2, 2).Value = "exclude";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 4).Value = "Sabtu";
            reqWs.Cell(2, 13).Value = "Tidak bisa Sabtu";

            // Row 202 (Additional row): Maria prefers exact Sunday 2026-06-07 morning
            reqWs.Cell(202, 1).Value = "Maria";
            reqWs.Cell(202, 2).Value = "include";
            reqWs.Cell(202, 3).Value = "mingguan";
            reqWs.Cell(202, 4).Value = "Minggu";
            reqWs.Cell(202, 5).Value = "morning";
            reqWs.Cell(202, 7).Value = new DateTime(2026, 6, 7);
            reqWs.Cell(202, 12).Value = "high";
            reqWs.Cell(202, 13).Value = "Prioritas Minggu pagi 7 Juni";

            // Row 3 (Andi primary auto-row): Andi excluded from exact Wednesday 2026-06-03 Daily Mass
            reqWs.Cell(3, 2).Value = "exclude";
            reqWs.Cell(3, 3).Value = "harian";
            reqWs.Cell(3, 7).Value = new DateTime(2026, 6, 3);

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(3, batch.RequestRows.Count);
        Assert.Equal("Sabtu", batch.RequestRows[0].DayOfWeek);
        Assert.Equal("2026-06-03", batch.RequestRows[1].SpecificDate);
        Assert.Equal("2026-06-07", batch.RequestRows[2].SpecificDate);
        Assert.Equal("morning", batch.RequestRows[2].TimePeriod);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.Equal(MassTimePeriod.Pagi, result.ValidatedRequests[2].TimePeriod);
        Assert.Equal("morning", result.ValidatedRequests[2].RawTimePeriod);
        Assert.Equal(DayOfWeek.Sunday, result.ValidatedRequests[2].DayOfWeek);
        Assert.Equal(new DateOnly(2026, 6, 7), result.ValidatedRequests[2].SpecificDate);
        Assert.Equal("Prioritas Minggu pagi 7 Juni", result.ValidatedRequests[2].Notes);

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

        // Build a legacy workbook containing minimal Lectors (with required gender, no availability) + 11-column Requests sheet
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "gender";
            lectorsWs.Cell(1, 3).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 4).Value = "excused_monthly_meeting";

            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Perempuan";
            lectorsWs.Cell(2, 3).Value = true;
            lectorsWs.Cell(2, 4).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = "Laki-laki";
            lectorsWs.Cell(3, 3).Value = true;
            lectorsWs.Cell(3, 4).Value = false;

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
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
        Assert.All(result.ValidatedLectors, l => Assert.False(l.GeneralAvailability.HasAvailabilityData));
        Assert.Equal(2, result.FilledWeeklyPositions);
        Assert.True(result.FilledDailySlots > 0);
    }

    [Fact]
    public async Task SchedulerInputReader_Legacy12ColumnRequestsWorkbook_RemainsFullyBackwardCompatible()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_12Col_Scheduler_Input.xlsx");

        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "gender";
            lectorsWs.Cell(1, 3).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 4).Value = "excused_monthly_meeting";

            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Perempuan";
            lectorsWs.Cell(2, 3).Value = true;
            lectorsWs.Cell(2, 4).Value = false;

            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = "Laki-laki";
            lectorsWs.Cell(3, 3).Value = true;
            lectorsWs.Cell(3, 4).Value = false;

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
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
        Assert.Equal(2, result.FilledWeeklyPositions);
        Assert.True(result.FilledDailySlots > 0);
    }

    [Fact]
    public async Task SchedulerTemplate_AutoPopulatesLectorNameInClosedXml_AndHandlesYaToTidakSafelyWithoutRowShiftOrDataLoss()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_AutoPopulate_And_SafeToggle.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        // Step 1: Mark Maria (row 2), Andi (row 3), and Budi (row 4) with has_specific_request = Ya
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");

            // Verify ClosedXML live formula evaluation populates Column A immediately even with empty B..M
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            Assert.True(reqWs.Cell(2, 1).HasFormula);
            Assert.Equal("Maria", reqWs.Cell(2, 1).Value.GetText());
            Assert.Equal("Andi", reqWs.Cell(3, 1).Value.GetText());
            Assert.Equal("Budi", reqWs.Cell(4, 1).Value.GetText());
            Assert.Equal(string.Empty, reqWs.Cell(5, 1).Value.GetText());

            // Fill details for Maria (row 2) and Budi (row 4), leave Andi (row 3) empty
            reqWs.Cell(2, 2).Value = "exclude";
            reqWs.Cell(2, 7).Value = new DateTime(2026, 6, 1);
            reqWs.Cell(2, 13).Value = "Maria izin 1 Juni";

            reqWs.Cell(4, 2).Value = "include";
            reqWs.Cell(4, 3).Value = "harian";
            reqWs.Cell(4, 6).Value = TimeSpan.FromHours(6); // Exact 06:00 as Excel TimeSpan
            reqWs.Cell(4, 12).Value = 5;
            reqWs.Cell(4, 13).Value = "Budi pilih 06:00";

            // Step 2: Change Maria (row 2, WITH details) and Andi (row 3, WITHOUT details) from Ya -> Tidak (Col L = 12)
            lectorsWs.Cell(2, 12).Value = "Tidak";
            lectorsWs.Cell(3, 12).Value = "Tidak";

            // Verify row-safe behavior:
            // - Row 2 (Maria): details exist in B2:M2 => Column A PRESERVES "Maria" (no data loss)
            // - Row 3 (Andi): details empty => Column A cleanly becomes ""
            // - Row 4 (Budi): ZERO row shift! Budi remains on row 4 aligned with Budi's details!
            Assert.Equal("Maria", reqWs.Cell(2, 1).Value.GetText());
            Assert.Equal(string.Empty, reqWs.Cell(3, 1).Value.GetText());
            Assert.Equal("Budi", reqWs.Cell(4, 1).Value.GetText());
            Assert.Equal("Budi pilih 06:00", reqWs.Cell(4, 13).GetString());

            wb.Save();
        }

        // Step 3: Import and generate schedule — verify Maria's details preserved with mismatch warning, Budi's 06:00 honored
        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(2, batch.RequestRows.Count);
        Assert.Equal("Maria", batch.RequestRows[0].LectorName);
        Assert.Equal("Budi", batch.RequestRows[1].LectorName);
        Assert.Equal("06:00", batch.RequestRows[1].Time);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.SpecificRequestFlagMismatch &&
            w.Message.Contains("Maria"));
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.Date == new DateOnly(2026, 6, 1));
    }

    [Fact]
    public async Task SchedulerTemplate_MultipleRequestsAndExactTimeRequests_RoundTripAcrossPrimaryAndAdditionalRows()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_MultiRequests_ExactTime.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 5, "Siti", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Primary auto-populated row 2: Maria prefers exact Daily Mass 06:00
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "harian";
            reqWs.Cell(2, 6).Value = "06:00";
            reqWs.Cell(2, 12).Value = 8;
            reqWs.Cell(2, 13).Value = "Permintaan #1: Harian 06:00";

            // Additional row 202: Maria excludes Weekly Mass 18:30
            reqWs.Cell(202, 1).Value = "Maria";
            reqWs.Cell(202, 2).Value = "exclude";
            reqWs.Cell(202, 3).Value = "mingguan";
            reqWs.Cell(202, 6).Value = "18:30";
            reqWs.Cell(202, 13).Value = "Permintaan #2: Tidak bisa Mingguan 18:30";

            // Additional row 203: Maria prefers Weekly Mass 16:30
            reqWs.Cell(203, 1).Value = "Maria";
            reqWs.Cell(203, 2).Value = "include";
            reqWs.Cell(203, 3).Value = "mingguan";
            reqWs.Cell(203, 5).Value = "sore";
            reqWs.Cell(203, 6).Value = "16:30";
            reqWs.Cell(203, 12).Value = 6;
            reqWs.Cell(203, 13).Value = "Permintaan #3: Pilih Mingguan 16:30";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(3, batch.RequestRows.Count);
        Assert.Equal("06:00", batch.RequestRows[0].Time);
        Assert.Equal("18:30", batch.RequestRows[1].Time);
        Assert.Equal("16:30", batch.RequestRows[2].Time);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.Time == "18:30" && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.Time == "06:00");
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.Time == "16:30" && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
    }

    [Fact]
    public async Task SchedulerTemplate_SevenDayDailyAndWeeklyRequests_RoundTripAndScheduleEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_SevenDay_DayOfWeek.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet examplesWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.ExamplesSheetName);
            string examplesText = string.Join("\n", examplesWs.CellsUsed().Select(c => c.GetFormattedString()));
            Assert.Contains("Senin", examplesText, StringComparison.Ordinal);
            Assert.Contains("Kamis", examplesText, StringComparison.Ordinal);
            Assert.Contains("Sabtu", examplesText, StringComparison.Ordinal);
            Assert.Contains("Minggu", examplesText, StringComparison.Ordinal);
            Assert.DoesNotContain("Wilayah", examplesText, StringComparison.OrdinalIgnoreCase);

            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            SetLectorRow(lectorsWs, 4, "Budi", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            SetLectorRow(lectorsWs, 5, "Siti", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");

            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            // Primary row 2: Maria excludes Monday Daily Mass
            reqWs.Cell(2, 2).Value = "exclude";
            reqWs.Cell(2, 3).Value = "harian";
            reqWs.Cell(2, 4).Value = "Senin";
            reqWs.Cell(2, 12).Value = "normal";

            // Additional row 202: Maria excludes Thursday Daily Mass
            reqWs.Cell(202, 1).Value = "Maria";
            reqWs.Cell(202, 2).Value = "exclude";
            reqWs.Cell(202, 3).Value = "harian";
            reqWs.Cell(202, 4).Value = "Kamis";

            // Primary row 3: Andi excludes Saturday Weekly Mass
            reqWs.Cell(3, 2).Value = "exclude";
            reqWs.Cell(3, 3).Value = "mingguan";
            reqWs.Cell(3, 4).Value = "Sabtu";

            // Additional row 203: Andi prefers Sunday Weekly Mass
            reqWs.Cell(203, 1).Value = "Andi";
            reqWs.Cell(203, 2).Value = "include";
            reqWs.Cell(203, 3).Value = "mingguan";
            reqWs.Cell(203, 4).Value = "Minggu";
            reqWs.Cell(203, 12).Value = "high";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(4, batch.RequestRows.Count);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.DayOfWeek == DayOfWeek.Monday);
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.DayOfWeek == DayOfWeek.Thursday);
        Assert.DoesNotContain(result.WeeklyAssignments, a => a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
        Assert.Contains(result.WeeklyAssignments, a => a.Slot.DayOfWeek == DayOfWeek.Sunday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
    }

    [Fact]
    public async Task SchedulerInputReader_LegacyWeeklyDayWorkbook_MapsToDayOfWeekAndRejectsConflicts()
    {
        string legacyPath = Path.Combine(_tempDir, "Legacy_WeeklyDay_Workbook.xlsx");
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "gender";
            lectorsWs.Cell(1, 3).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 4).Value = "excused_monthly_meeting";
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Perempuan";
            lectorsWs.Cell(2, 3).Value = "Ya";
            lectorsWs.Cell(2, 4).Value = "Tidak";
            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = "Laki-laki";
            lectorsWs.Cell(3, 3).Value = "Ya";
            lectorsWs.Cell(3, 4).Value = "Tidak";
            lectorsWs.Cell(4, 1).Value = "Budi";
            lectorsWs.Cell(4, 2).Value = "Laki-laki";
            lectorsWs.Cell(4, 3).Value = "Ya";
            lectorsWs.Cell(4, 4).Value = "Tidak";

            IXLWorksheet reqWs = wb.Worksheets.Add("Specific Requests");
            reqWs.Cell(1, 1).Value = "lector_name";
            reqWs.Cell(1, 2).Value = "request_mode";
            reqWs.Cell(1, 3).Value = "mass_type";
            reqWs.Cell(1, 4).Value = "weekly_day";

            reqWs.Cell(2, 1).Value = "Maria";
            reqWs.Cell(2, 2).Value = "exclude";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 4).Value = "Sabtu";

            reqWs.Cell(3, 1).Value = "Maria";
            reqWs.Cell(3, 2).Value = "include";
            reqWs.Cell(3, 3).Value = "mingguan";
            reqWs.Cell(3, 4).Value = "Minggu";

            wb.SaveAs(legacyPath);
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(legacyPath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(2, batch.RequestRows.Count);
        Assert.Equal("Sabtu", batch.RequestRows[0].WeeklyDay);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Equal(DayOfWeek.Saturday, result.ValidatedRequests[0].DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, result.ValidatedRequests[1].DayOfWeek);
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));

        // Now add a conflicting day_of_week column alongside weekly_day
        string conflictPath = Path.Combine(_tempDir, "Conflict_DayOfWeek_WeeklyDay.xlsx");
        using (var wb = new XLWorkbook(legacyPath))
        {
            IXLWorksheet reqWs = wb.Worksheet("Specific Requests");
            reqWs.Cell(1, 5).Value = "day_of_week";
            reqWs.Cell(2, 5).Value = "Minggu"; // conflicts with weekly_day = Sabtu
            reqWs.Cell(3, 5).Value = "Minggu"; // agrees with weekly_day = Minggu
            wb.SaveAs(conflictPath);
        }

        ScheduleInputBatch conflictBatch = await _inputReader.ReadAsync(conflictPath);
        ScheduleValidationResult conflictValidation = new LectorTools.Core.Validators.ScheduleInputValidator().Validate(conflictBatch);
        Assert.False(conflictValidation.IsValid);
        ScheduleValidationError err = Assert.Single(conflictValidation.Errors);
        Assert.Equal(2, err.SourceRowNumber);
        Assert.Equal("day_of_week", err.FieldName);
    }

    [Fact]
    public async Task SchedulerTemplate_LeavesMonthlyMeetingFieldsBlankByDefault_KeepsDropdowns_AndTreatsBlankAsTidakOnImport()
    {
        string templatePath = Path.Combine(_tempDir, "BlankDefaults_Template.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        // 1. Verify attended_monthly_meeting & excused_monthly_meeting are EMPTY by default (rows 2..200)
        //    with optional metadata and editable Ya/Tidak dropdowns in OOXML
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.Equal(1, lectorsWs.RangeUsed()!.LastRow().RowNumber());
            for (int r = 2; r <= ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow; r++)
            {
                Assert.True(lectorsWs.Cell(r, 1).IsEmpty(), $"Expected blank name on template row {r}.");
                Assert.True(lectorsWs.Cell(r, 2).IsEmpty(), $"Expected blank gender on template row {r}.");
                Assert.True(lectorsWs.Cell(r, 3).IsEmpty(), $"Expected blank attended_monthly_meeting on template row {r}.");
                Assert.True(lectorsWs.Cell(r, 4).IsEmpty(), $"Expected blank excused_monthly_meeting on template row {r}.");
            }

            // Row 201+ also remains blank
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow + 1, 2).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow + 1, 3).IsEmpty());
            Assert.True(lectorsWs.Cell(ExcelSchedulerTemplateGenerator.PrimaryAutoLastRow + 1, 4).IsEmpty());

            // Verify Instructions sheet documents optional blank = Tidak behavior
            IXLWorksheet instructionsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.InstructionsSheetName);
            string instructionsText = string.Join("\n", instructionsWs.CellsUsed().Select(c => c.GetFormattedString()));
            Assert.Contains("Opsional (kosong = Tidak)", instructionsText);
            Assert.DoesNotContain("Wilayah", instructionsText, StringComparison.OrdinalIgnoreCase);
        }

        using (ZipArchive zip = ZipFile.OpenRead(templatePath))
        {
            XDocument lectorsXml = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            XNamespace ns = lectorsXml.Root!.Name.Namespace;
            List<XElement> dataValidations = lectorsXml.Descendants(ns + "dataValidation").ToList();

            XElement genderDv = Assert.Single(dataValidations, dv => (string?)dv.Attribute("sqref") == "B2:B1000");
            Assert.Equal("list", (string?)genderDv.Attribute("type"));
            Assert.Equal("\"Laki-laki,Perempuan\"", genderDv.Element(ns + "formula1")?.Value);
            Assert.Equal("1", (string?)genderDv.Attribute("allowBlank"));

            XElement attendedDv = Assert.Single(dataValidations, dv => (string?)dv.Attribute("sqref") == "C2:C1000");
            Assert.Equal("list", (string?)attendedDv.Attribute("type"));
            Assert.Equal("\"Ya,Tidak\"", attendedDv.Element(ns + "formula1")?.Value);
            Assert.Equal("1", (string?)attendedDv.Attribute("allowBlank"));

            XElement excusedDv = Assert.Single(dataValidations, dv => (string?)dv.Attribute("sqref") == "D2:D1000");
            Assert.Equal("list", (string?)excusedDv.Attribute("type"));
            Assert.Equal("\"Ya,Tidak\"", excusedDv.Element(ns + "formula1")?.Value);
            Assert.Equal("1", (string?)excusedDv.Attribute("allowBlank"));
        }

        // 2. Populate 6 lectors using blank defaults, explicit Ya/Tidak, English Yes/No, and Excel booleans
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            // Row 2: Maria — set only gender & attended to Ya, leave excused & sedang_cuti blank (treated as Tidak)
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Perempuan";
            lectorsWs.Cell(2, 3).Value = "Ya";
            lectorsWs.Cell(2, 8).Value = "Ya"; // harian_kapan_saja
            lectorsWs.Cell(2, 11).Value = "Ya"; // mingguan_kapan_saja

            // Row 3: Andi — Excel native boolean true for attended, blank for excused & sedang_cuti
            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = "Laki-laki";
            lectorsWs.Cell(3, 3).Value = true;
            lectorsWs.Cell(3, 8).Value = "Ya";
            lectorsWs.Cell(3, 11).Value = "Ya";

            // Row 4: Siti — leave attended & sedang_cuti blank (treated as Tidak), set mixed-case English Yes on excused
            lectorsWs.Cell(4, 1).Value = "Siti";
            lectorsWs.Cell(4, 2).Value = "Perempuan";
            lectorsWs.Cell(4, 4).Value = "  yEs ";
            lectorsWs.Cell(4, 6).Value = "Ya"; // harian_pagi

            // Row 5: Dedi — only enter name & gender, leave both attended and excused blank (treated as Tidak / Tidak)
            lectorsWs.Cell(5, 1).Value = "Dedi";
            lectorsWs.Cell(5, 2).Value = "Laki-laki";

            // Row 6: Eka — explicit Tidak / Tidak (Indonesian)
            lectorsWs.Cell(6, 1).Value = "Eka";
            lectorsWs.Cell(6, 2).Value = "Perempuan";
            lectorsWs.Cell(6, 3).Value = "Tidak";
            lectorsWs.Cell(6, 4).Value = "Tidak";

            // Row 7: Budi — explicit English No / native boolean false
            lectorsWs.Cell(7, 1).Value = "Budi";
            lectorsWs.Cell(7, 2).Value = "Laki-laki";
            lectorsWs.Cell(7, 3).Value = "No";
            lectorsWs.Cell(7, 4).Value = false;

            wb.Save();
        }

        byte[] fileBytesBeforeImport = await File.ReadAllBytesAsync(templatePath);

        // Importing template must treat blank cells as Tidak (false), skip unused blank rows, and NOT modify the input file
        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Empty(batch.MissingRequiredHeaders);
        Assert.Equal(6, batch.LectorRows.Count);

        byte[] fileBytesAfterImport = await File.ReadAllBytesAsync(templatePath);
        Assert.Equal(fileBytesBeforeImport, fileBytesAfterImport);

        // Verify blank cells remain blank on disk after import
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.True(lectorsWs.Cell(2, 4).IsEmpty());
            Assert.True(lectorsWs.Cell(4, 3).IsEmpty());
            Assert.True(lectorsWs.Cell(5, 3).IsEmpty());
            Assert.True(lectorsWs.Cell(5, 4).IsEmpty());
        }

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Equal(LectorAttendanceEligibility.Attended, result.LectorSummaries.Single(s => s.LectorName == "Maria").Eligibility);
        Assert.Equal(LectorAttendanceEligibility.Attended, result.LectorSummaries.Single(s => s.LectorName == "Andi").Eligibility);

        LectorDutySummary siti = result.LectorSummaries.Single(s => s.LectorName == "Siti");
        Assert.Equal(LectorAttendanceEligibility.Excused, siti.Eligibility);
        Assert.InRange(siti.DailyDuties, 0, 1);
        Assert.Equal(0, siti.WeeklyDuties);

        foreach (string unexcusedName in new[] { "Dedi", "Eka", "Budi" })
        {
            LectorDutySummary summary = result.LectorSummaries.Single(s => s.LectorName == unexcusedName);
            Assert.Equal(LectorAttendanceEligibility.Unexcused, summary.Eligibility);
            Assert.Equal(0, summary.TotalDuties);
        }

        // 3. Blank-name rows containing non-default values (e.g., 'Ya' or invalid text) must still trigger validation errors
        string invalidBlankNamePath = Path.Combine(_tempDir, "BlankName_NonDefault.xlsx");
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            // Row 10: blank name, but attended set to Ya
            lectorsWs.Cell(10, 3).Value = "Ya";
            // Row 11: blank name, invalid value in excused
            lectorsWs.Cell(11, 4).Value = "maybe";
            wb.SaveAs(invalidBlankNamePath);
        }

        ScheduleInputBatch invalidBatch = await _inputReader.ReadAsync(invalidBlankNamePath);
        Assert.Equal(8, invalidBatch.LectorRows.Count); // 6 valid + rows 10 & 11
        ScheduleValidationResult validation = new LectorTools.Core.Validators.ScheduleInputValidator().Validate(invalidBatch);
        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 10 && e.FieldName == "name");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 11 && e.FieldName == "name");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 11 && e.FieldName == "excused_monthly_meeting");
    }

    [Fact]
    public async Task SchedulerTemplate_AllSixAvailabilityColumnsBlank_RoundTripsAsKapanSajaAndEnforcesSpacingAndFairness()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_BlankAvailability_Defaults.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        // Verify Instructions document blank-group = Kapan Saja and spacing/fairness rules, and zero Wilayah
        using (var wb = new XLWorkbook(templatePath))
        {
            string instructionsText = string.Join(
                "\n",
                wb.Worksheet(ExcelSchedulerTemplateGenerator.InstructionsSheetName)
                    .CellsUsed()
                    .Select(c => c.GetString()));

            Assert.Contains("Opsional (kosong semua = Kapan Saja)", instructionsText);
            Assert.Contains("maksimal 1 tugas Misa Mingguan per minggu", instructionsText);
            Assert.Contains("hari berturut-turut", instructionsText);
            Assert.DoesNotContain("Wilayah", instructionsText, StringComparison.OrdinalIgnoreCase);

            // Populate 12 attended lectors (6 Laki-laki + 6 Perempuan) leaving ALL 6 availability columns completely blank
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            for (int i = 1; i <= 12; i++)
            {
                lectorsWs.Cell(i + 1, 1).Value = $"LektorBlank{i:D2}";
                lectorsWs.Cell(i + 1, 2).Value = i % 2 == 0 ? "Perempuan" : "Laki-laki";
                lectorsWs.Cell(i + 1, 3).Value = "Ya";
                // Cols 4..11 left intentionally empty
            }

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.True(batch.HasGeneralAvailabilityColumns);
        Assert.Equal(12, batch.LectorRows.Count);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);
        Assert.Equal(34, result.FilledDailySlots);
        Assert.Equal(24, result.FilledWeeklyPositions);
        Assert.All(result.ValidatedLectors, l =>
        {
            Assert.True(l.GeneralAvailability.HarianKapanSaja);
            Assert.True(l.GeneralAvailability.HarianDefaultedToKapanSaja);
            Assert.True(l.GeneralAvailability.MingguanKapanSaja);
            Assert.True(l.GeneralAvailability.MingguanDefaultedToKapanSaja);
        });
        Assert.True(result.WorkloadMetrics.DailySpread <= 1);
        Assert.Equal(0, result.WorkloadMetrics.WeeklySpread);
    }

    [Fact]
    public async Task SchedulerTemplate_SedangCutiColumn_IsBlankWithDropdown_SyncsFormulas_EnforcesHardLeave_AndSupportsLegacyWorkbooks()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_SedangCuti.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        // 1. Verify sedang_cuti column is blank by default with Ya/Tidak dropdown (E2:E1000) and zero Wilayah
        using (ZipArchive zip = ZipFile.OpenRead(templatePath))
        {
            XDocument lectorsXml = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            XNamespace ns = lectorsXml.Root!.Name.Namespace;
            List<XElement> dataValidations = lectorsXml.Descendants(ns + "dataValidation").ToList();

            XElement cutiDv = Assert.Single(dataValidations, dv => (string?)dv.Attribute("sqref") == "E2:E1000");
            Assert.Equal("list", (string?)cutiDv.Attribute("type"));
            Assert.Equal("\"Ya,Tidak\"", cutiDv.Element(ns + "formula1")?.Value);
            Assert.Equal("1", (string?)cutiDv.Attribute("allowBlank"));
        }

        // 2. Populate lectors including attended + sedang_cuti = Ya, excused + sedang_cuti = Ya,
        //    attended + has_specific_request = Ya (col L), and verify live formula evaluation in Specific Requests & _Lookup
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.Equal("sedang_cuti", lectorsWs.Cell(1, 5).GetString());
            Assert.True(lectorsWs.Cell(2, 5).IsEmpty());

            // Maria: Perempuan, attended, not on leave, has_specific_request = Ya (Col L)
            SetLectorRow(lectorsWs, 2, "Maria", "Ya", "", gender: "Perempuan", sedangCuti: "", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            // Andi: Laki-laki, attended, sedang_cuti = Ya (must receive 0 duties & Tidak Eligible, even with availability & include request)
            SetLectorRow(lectorsWs, 3, "Andi", "Ya", "", gender: "Laki-laki", sedangCuti: "Ya", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya");
            // Siti: Perempuan, excused, sedang_cuti = true (Excel boolean -> 0 duties & Tidak Eligible)
            SetLectorRow(lectorsWs, 4, "Siti", "", "Ya", gender: "Perempuan", sedangCuti: null, harianPagi: "Ya", hasSpecific: "Tidak");
            lectorsWs.Cell(4, 5).Value = true;
            // Budi: Laki-laki, attended, sedang_cuti = "  No " (normalized false -> normal eligibility)
            SetLectorRow(lectorsWs, 5, "Budi", "Ya", "", gender: "Laki-laki", sedangCuti: "  No ", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Tidak");
            // Dedi: Laki-laki, unexcused, blank sedang_cuti (0 duties & Tidak Eligible)
            SetLectorRow(lectorsWs, 6, "Dedi", "", "", gender: "Laki-laki", sedangCuti: "", hasSpecific: "Tidak");

            // Verify Specific Requests!A{r} auto-population and _Lookup SpecificRequestLectors formulas evaluate accurately with Col L
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            Assert.Equal("Maria", reqWs.Cell(2, 1).Value.GetText());
            Assert.Equal("Andi", reqWs.Cell(3, 1).Value.GetText());
            Assert.Equal(string.Empty, reqWs.Cell(4, 1).Value.GetText());
            Assert.Equal(string.Empty, reqWs.Cell(5, 1).Value.GetText());

            IXLWorksheet lookupWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LookupSheetName);
            Assert.Equal(1, lookupWs.Cell(2, 1).Value.GetNumber());
            Assert.Equal(2, lookupWs.Cell(3, 1).Value.GetNumber());
            Assert.Equal("Maria", lookupWs.Cell(2, 2).Value.GetText());
            Assert.Equal("Andi", lookupWs.Cell(3, 2).Value.GetText());
            Assert.Equal(string.Empty, lookupWs.Cell(4, 2).Value.GetText());

            // Fill high-priority include request for Maria and Andi (Andi is on leave so must STILL get 0 duties)
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 12).Value = "high";

            reqWs.Cell(3, 2).Value = "include";
            reqWs.Cell(3, 3).Value = "harian";
            reqWs.Cell(3, 12).Value = "high";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(5, batch.LectorRows.Count);
        Assert.Equal(2, batch.RequestRows.Count);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Equal(2, result.AttendedLectorCount); // Maria, Budi
        Assert.Equal(0, result.ExcusedLectorCount);
        Assert.Equal(2, result.OnLeaveLectorCount);  // Andi, Siti
        Assert.Equal(1, result.UnexcusedLectorCount); // Dedi

        LectorDutySummary andiSummary = result.LectorSummaries.Single(s => s.LectorName == "Andi");
        Assert.Equal(LectorAttendanceEligibility.OnLeave, andiSummary.Eligibility);
        Assert.True(andiSummary.SedangCuti);
        Assert.Equal(0, andiSummary.TotalDuties);

        LectorDutySummary sitiSummary = result.LectorSummaries.Single(s => s.LectorName == "Siti");
        Assert.Equal(LectorAttendanceEligibility.OnLeave, sitiSummary.Eligibility);
        Assert.Equal(0, sitiSummary.TotalDuties);

        LectorProfile andiProfile = result.ValidatedLectors.Single(l => l.Name == "Andi");
        Assert.Equal("Tidak Eligible", andiProfile.FormatHarianAvailabilityDisplay());
        Assert.Equal("Tidak Eligible", andiProfile.FormatMingguanAvailabilityDisplay());
        Assert.Equal("On Leave (Sedang Cuti)", andiProfile.FormatEligibilityDisplay());

        LectorProfile dediProfile = result.ValidatedLectors.Single(l => l.Name == "Dedi");
        Assert.Equal("Tidak Eligible", dediProfile.FormatHarianAvailabilityDisplay());
        Assert.Equal("Tidak Eligible", dediProfile.FormatMingguanAvailabilityDisplay());

        // 3. Blank-name row with sedang_cuti = Ya or invalid value must NOT be skipped and must trigger validation errors
        string invalidBlankPath = Path.Combine(_tempDir, "BlankName_SedangCuti.xlsx");
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            lectorsWs.Cell(10, 5).Value = "Ya";
            lectorsWs.Cell(11, 5).Value = "CutiPanjang";
            wb.SaveAs(invalidBlankPath);
        }

        ScheduleInputBatch invalidBatch = await _inputReader.ReadAsync(invalidBlankPath);
        Assert.Equal(7, invalidBatch.LectorRows.Count);
        ScheduleValidationResult validation = new LectorTools.Core.Validators.ScheduleInputValidator().Validate(invalidBatch);
        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 10 && e.FieldName == "name");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 11 && e.FieldName == "name");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 11 && e.FieldName == "sedang_cuti");

        // 4. Legacy workbook WITHOUT sedang_cuti column (with required gender) remains 100% backward compatible (defaults to false / Tidak)
        string legacyPath = Path.Combine(_tempDir, "Legacy_Without_SedangCuti.xlsx");
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "gender";
            lectorsWs.Cell(1, 3).Value = "attended_monthly_meeting";
            lectorsWs.Cell(1, 4).Value = "excused_monthly_meeting";
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Perempuan";
            lectorsWs.Cell(2, 3).Value = "Ya";
            lectorsWs.Cell(2, 4).Value = "Tidak";
            lectorsWs.Cell(3, 1).Value = "Andi";
            lectorsWs.Cell(3, 2).Value = "Laki-laki";
            lectorsWs.Cell(3, 3).Value = "Ya";
            lectorsWs.Cell(3, 4).Value = "Tidak";

            IXLWorksheet reqWs = wb.Worksheets.Add("Requests");
            reqWs.Cell(1, 1).Value = "lector_name";
            reqWs.Cell(1, 2).Value = "request_mode";
            wb.SaveAs(legacyPath);
        }

        byte[] legacyBytesBefore = await File.ReadAllBytesAsync(legacyPath);
        ScheduleInputBatch legacyBatch = await _inputReader.ReadAsync(legacyPath);
        byte[] legacyBytesAfter = await File.ReadAllBytesAsync(legacyPath);
        Assert.Equal(legacyBytesBefore, legacyBytesAfter);
        Assert.Empty(legacyBatch.HeaderErrors);
        Assert.All(legacyBatch.LectorRows, r => Assert.Null(r.SedangCuti));

        ScheduleGenerationResult legacyResult = _scheduleGenerator.Generate(
            legacyBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));
        Assert.True(legacyResult.IsValid);
        Assert.Equal(2, legacyResult.AttendedLectorCount);
        Assert.Equal(0, legacyResult.OnLeaveLectorCount);
        Assert.All(legacyResult.ValidatedLectors, l => Assert.False(l.SedangCuti));
    }

    [Fact]
    public async Task SchedulerTemplate_GenderColumn_HasDropdown_SyncsColLFormulas_ValidatesMissingGender_AndEnforcesWeeklyPairingEndToEnd()
    {
        string templatePath = Path.Combine(_tempDir, "Scheduler_Gender_Pairing.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        // 1. Verify gender column is at Col B with Laki-laki,Perempuan dropdown and Instructions document pairing rule (zero Wilayah)
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            Assert.Equal("gender", lectorsWs.Cell(1, 2).GetString());
            Assert.Equal("has_specific_request", lectorsWs.Cell(1, 12).GetString());
            Assert.True(lectorsWs.Cell(2, 2).IsEmpty());

            IXLWorksheet instructionsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.InstructionsSheetName);
            string instructionsText = string.Join("\n", instructionsWs.CellsUsed().Select(c => c.GetString()));
            Assert.Contains("Laki-laki", instructionsText, StringComparison.Ordinal);
            Assert.Contains("Perempuan", instructionsText, StringComparison.Ordinal);
            Assert.Contains("Perempuan + Perempuan", instructionsText, StringComparison.Ordinal);
            Assert.Contains("Laki-laki + Laki-laki", instructionsText, StringComparison.Ordinal);
            Assert.DoesNotContain("Wilayah", instructionsText, StringComparison.OrdinalIgnoreCase);

            // Populate 2 Laki-laki + 10 Perempuan (mixed-case gender strings to test trimming/normalization,
            // and verifying both Laki-laki + Perempuan and Perempuan + Perempuan fill all 6 slots cleanly)
            for (int i = 1; i <= 2; i++)
            {
                SetLectorRow(lectorsWs, i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "  laki-laki ", hasSpecific: i == 1 ? "Ya" : "Tidak");
            }
            for (int i = 1; i <= 10; i++)
            {
                SetLectorRow(lectorsWs, i + 3, $"Wanita{i:D2}", "Ya", "Tidak", gender: " PEREMPUAN ", hasSpecific: i == 1 ? "Ya" : "Tidak");
            }

            // Live ClosedXML formula evaluation confirms Specific Requests!A{r} and _Lookup work with Lectors!L{r}
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);
            Assert.Equal("Pria01", reqWs.Cell(2, 1).Value.GetText());
            Assert.Equal("Wanita01", reqWs.Cell(4, 1).Value.GetText());
            Assert.Equal(string.Empty, reqWs.Cell(3, 1).Value.GetText());

            IXLWorksheet lookupWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LookupSheetName);
            Assert.Equal("Pria01", lookupWs.Cell(2, 2).Value.GetText());
            Assert.Equal("Wanita01", lookupWs.Cell(3, 2).Value.GetText());
            Assert.Equal(string.Empty, lookupWs.Cell(4, 2).Value.GetText());

            // Fill requests for Pria01 and Wanita01 so there are no IncompleteSpecificRequest warnings
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "mingguan";
            reqWs.Cell(2, 4).Value = "Minggu";
            reqWs.Cell(2, 5).Value = "pagi";

            reqWs.Cell(4, 2).Value = "include";
            reqWs.Cell(4, 3).Value = "mingguan";
            reqWs.Cell(4, 4).Value = "Minggu";
            reqWs.Cell(4, 5).Value = "pagi";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Equal(12, batch.LectorRows.Count);

        ScheduleGenerationResult result = _scheduleGenerator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);
        Assert.Equal(12, result.FilledWeeklyPositions);
        Assert.All(result.WeeklyAssignments, a =>
        {
            Assert.True(a.IsFullyFilled);
            Assert.False(a.Lector1Gender == LectorGender.LakiLaki && a.Lector2Gender == LectorGender.LakiLaki);
            Assert.True(a.Lector1Gender == LectorGender.Perempuan || a.Lector2Gender == LectorGender.Perempuan);
        });
        Assert.Equal(2, result.WeeklyAssignments.Count(a => a.Lector1Gender != a.Lector2Gender));
        Assert.Equal(4, result.WeeklyAssignments.Count(a => a.Lector1Gender == LectorGender.Perempuan && a.Lector2Gender == LectorGender.Perempuan));

        // 2. Workbook missing required 'gender' header must report MissingRequiredHeaders cleanly
        string missingGenderHeaderPath = Path.Combine(_tempDir, "Missing_Gender_Header.xlsx");
        using (var wb = new XLWorkbook())
        {
            IXLWorksheet lectorsWs = wb.Worksheets.Add("Lectors");
            lectorsWs.Cell(1, 1).Value = "name";
            lectorsWs.Cell(1, 2).Value = "attended_monthly_meeting";
            lectorsWs.Cell(2, 1).Value = "Maria";
            lectorsWs.Cell(2, 2).Value = "Ya";

            IXLWorksheet reqWs = wb.Worksheets.Add("Specific Requests");
            reqWs.Cell(1, 1).Value = "lector_name";
            reqWs.Cell(1, 2).Value = "request_mode";
            wb.SaveAs(missingGenderHeaderPath);
        }

        ScheduleInputBatch missingHeaderBatch = await _inputReader.ReadAsync(missingGenderHeaderPath);
        Assert.Contains("Lectors.gender", missingHeaderBatch.MissingRequiredHeaders);
        ScheduleValidationResult missingHeaderValidation = new LectorTools.Core.Validators.ScheduleInputValidator().Validate(missingHeaderBatch);
        Assert.False(missingHeaderValidation.IsValid);
        Assert.Contains(missingHeaderValidation.Errors, e => e.Message.Contains("gender", StringComparison.OrdinalIgnoreCase));

        // 3. Workbook with blank or invalid gender cell must fail row-level validation
        string invalidGenderCellPath = Path.Combine(_tempDir, "Invalid_Gender_Cell.xlsx");
        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            lectorsWs.Cell(2, 2).Clear();
            lectorsWs.Cell(3, 2).Value = "Unknown";
            wb.SaveAs(invalidGenderCellPath);
        }

        ScheduleInputBatch invalidGenderBatch = await _inputReader.ReadAsync(invalidGenderCellPath);
        ScheduleValidationResult invalidValidation = new LectorTools.Core.Validators.ScheduleInputValidator().Validate(invalidGenderBatch);
        Assert.False(invalidValidation.IsValid);
        Assert.Contains(invalidValidation.Errors, e => e.SourceRowNumber == 2 && e.FieldName == "gender");
        Assert.Contains(invalidValidation.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "gender");
    }

    [Fact]
    public async Task ExcelRoundTrip_ControlledRandomization_SeedReproducibilityAndMultiSeedVariety()
    {
        string templatePath = Path.Combine(_tempDir, "RandomSeed_Input.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            int row = 2;
            for (int i = 1; i <= 7; i++)
            {
                SetLectorRow(lectorsWs, row++, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki");
            }
            for (int i = 1; i <= 9; i++)
            {
                SetLectorRow(lectorsWs, row++, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan");
            }

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);

        // Same seed -> 100% identical schedule
        ScheduleGenerationResult seedA1 = _scheduleGenerator.Generate(
            batch, ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: 4242));
        ScheduleGenerationResult seedA2 = _scheduleGenerator.Generate(
            batch, ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: 4242));
        // Different seed -> varied valid schedule
        ScheduleGenerationResult seedB = _scheduleGenerator.Generate(
            batch, ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: 9898));

        Assert.True(seedA1.IsValid);
        Assert.True(seedA2.IsValid);
        Assert.True(seedB.IsValid);
        Assert.Equal(4242, seedA1.RandomSeed);
        Assert.Equal(4242, seedA2.RandomSeed);
        Assert.Equal(9898, seedB.RandomSeed);

        Assert.Equal(
            seedA1.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)),
            seedA2.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)));
        Assert.Equal(
            seedA1.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)),
            seedA2.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)));

        Assert.NotEqual(
            seedA1.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)),
            seedB.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)));
        Assert.NotEqual(
            seedA1.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)),
            seedB.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)));

        // Both seeds preserve hard gender pairing (zero Laki-laki + Laki-laki, zero partial) & workload spread <= 1
        foreach (ScheduleGenerationResult res in new[] { seedA1, seedB })
        {
            Assert.Equal(res.DailyAssignments.Count, res.FilledDailySlots);
            Assert.Equal(res.TotalWeeklyPositions, res.FilledWeeklyPositions);
            Assert.True(res.WorkloadMetrics.DailySpread <= 1);
            Assert.True(res.WorkloadMetrics.WeeklySpread <= 1);
            Assert.All(res.WeeklyAssignments, w =>
            {
                Assert.True(w.IsFullyFilled);
                Assert.False(w.Lector1Gender == LectorGender.LakiLaki && w.Lector2Gender == LectorGender.LakiLaki);
            });
        }
    }

    [Fact]
    public async Task ExcelEndToEnd_HighPriorityLuciReproduction_WithExcelDateAndTimeCells_FulfillsAndReportsAccurately()
    {
        string templatePath = Path.Combine(_tempDir, "luci_repro_template.xlsx");
        await _templateGenerator.GenerateTemplateAsync(templatePath);

        using (var wb = new XLWorkbook(templatePath))
        {
            IXLWorksheet lectorsWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.LectorsSheetName);
            IXLWorksheet reqWs = wb.Worksheet(ExcelSchedulerTemplateGenerator.SpecificRequestsSheetName);

            // Row 2: Luci (Excused, max_harian = 1) with high-priority Daily request on 2027-01-07 05:30
            SetLectorRow(lectorsWs, 2, "Luci", attended: "Tidak", excused: "Ya", gender: "Perempuan", hasSpecific: "Ya");
            // Row 3: Maura (Attended) competing with medium priority on the exact same slot
            SetLectorRow(lectorsWs, 3, "Maura", attended: "Ya", excused: "Tidak", gender: "Perempuan", hasSpecific: "Ya");
            // Row 4: CutiLector (OnLeave) with high priority request -> must NOT be fulfilled
            SetLectorRow(lectorsWs, 4, "CutiLector", attended: "Ya", excused: "Tidak", gender: "Perempuan", sedangCuti: "Ya", hasSpecific: "Ya");

            for (int i = 1; i <= 12; i++)
            {
                SetLectorRow(
                    lectorsWs,
                    4 + i,
                    $"PoolLector{i:D2}",
                    attended: "Ya",
                    excused: "Tidak",
                    gender: i % 2 == 0 ? "Laki-laki" : "Perempuan");
            }

            // Fill Specific Requests using native Excel TimeSpan (05:30) and DateTime (2027-01-07) cell types
            // Row 2 (aligned with Luci): include | harian | pagi | 05:30 | 2027-01-07 | high
            reqWs.Cell(2, 2).Value = "include";
            reqWs.Cell(2, 3).Value = "harian";
            reqWs.Cell(2, 5).Value = "pagi";
            reqWs.Cell(2, 6).Value = new TimeSpan(5, 30, 0);
            reqWs.Cell(2, 7).Value = new DateTime(2027, 1, 7);
            reqWs.Cell(2, 12).Value = "high";

            // Row 3 (aligned with Maura): competing medium priority on the exact same slot
            reqWs.Cell(3, 2).Value = "include";
            reqWs.Cell(3, 3).Value = "harian";
            reqWs.Cell(3, 5).Value = "pagi";
            reqWs.Cell(3, 6).Value = "05:30";
            reqWs.Cell(3, 7).Value = new DateTime(2027, 1, 7);
            reqWs.Cell(3, 12).Value = "medium";

            // Row 4 (aligned with CutiLector): high priority while on leave
            reqWs.Cell(4, 2).Value = "include";
            reqWs.Cell(4, 3).Value = "harian";
            reqWs.Cell(4, 5).Value = "pagi";
            reqWs.Cell(4, 6).Value = new TimeSpan(6, 0, 0);
            reqWs.Cell(4, 7).Value = new DateTime(2027, 1, 7);
            reqWs.Cell(4, 12).Value = "high";

            wb.Save();
        }

        ScheduleInputBatch batch = await _inputReader.ReadAsync(templatePath);
        Assert.Empty(batch.HeaderErrors);
        Assert.Empty(batch.MissingRequiredHeaders);

        for (int seed = 1; seed <= 10; seed++)
        {
            ScheduleGenerationResult result = _scheduleGenerator.Generate(
                batch,
                ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: seed));

            Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));

            DailyScheduleAssignment jan7Slot = result.DailyAssignments.Single(a =>
                a.Slot.Date == new DateOnly(2027, 1, 7) && a.Slot.Time == "05:30");
            Assert.Equal("Luci", jan7Slot.LectorName);

            RequestFulfillmentReport luciReport = result.RequestFulfillments.Single(r => r.LectorName == "Luci");
            Assert.Equal(RequestFulfillmentStatus.Fulfilled, luciReport.Status);
            Assert.Equal("high", luciReport.PriorityLabel);
            Assert.Equal(new DateOnly(2027, 1, 7), luciReport.RequestedDate);
            Assert.Equal("05:30", luciReport.RequestedTime);

            RequestFulfillmentReport mauraReport = result.RequestFulfillments.Single(r => r.LectorName == "Maura");
            Assert.False(mauraReport.IsFulfilled);
            Assert.Equal("medium", mauraReport.PriorityLabel);

            RequestFulfillmentReport cutiReport = result.RequestFulfillments.Single(r => r.LectorName == "CutiLector");
            Assert.Equal(RequestFulfillmentStatus.NotFulfilledHardEligibility, cutiReport.Status);
            Assert.Equal(0, result.LectorSummaries.Single(s => s.LectorName == "CutiLector").TotalDuties);
        }
    }

    private static void SetLectorRow(
        IXLWorksheet ws,
        int row,
        string name,
        string attended,
        string excused,
        string? gender = null,
        string? sedangCuti = null,
        string? harianPagi = null,
        string? harianSore = null,
        string? harianKapanSaja = null,
        string? mingguanPagi = null,
        string? mingguanSore = null,
        string? mingguanKapanSaja = null,
        string? hasSpecific = null)
    {
        ws.Cell(row, 1).Value = name;
        ws.Cell(row, 2).Value = gender ?? (row % 2 == 0 ? "Perempuan" : "Laki-laki");
        ws.Cell(row, 3).Value = attended;
        ws.Cell(row, 4).Value = excused;
        if (sedangCuti is not null) ws.Cell(row, 5).Value = sedangCuti;
        if (harianPagi is not null) ws.Cell(row, 6).Value = harianPagi;
        if (harianSore is not null) ws.Cell(row, 7).Value = harianSore;
        if (harianKapanSaja is not null) ws.Cell(row, 8).Value = harianKapanSaja;
        if (mingguanPagi is not null) ws.Cell(row, 9).Value = mingguanPagi;
        if (mingguanSore is not null) ws.Cell(row, 10).Value = mingguanSore;
        if (mingguanKapanSaja is not null) ws.Cell(row, 11).Value = mingguanKapanSaja;
        if (hasSpecific is not null) ws.Cell(row, 12).Value = hasSpecific;
    }
}
