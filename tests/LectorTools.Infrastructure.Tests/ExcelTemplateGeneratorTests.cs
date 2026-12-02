using ClosedXML.Excel;
using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using LectorTools.Infrastructure.Excel;
using Xunit;

namespace LectorTools.Infrastructure.Tests;

public sealed class ExcelTemplateGeneratorTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ExcelTemplateGenerator _generator = new();
    private readonly ExcelAttendanceReader _reader = new();
    private readonly LomCalculator _calculator = new();

    public ExcelTemplateGeneratorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lector-tools-template-tests-{Guid.NewGuid():N}");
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
    public async Task GeneratedTemplate_ContainsExpectedColumnsFormattingInstructions_AndImportsDirectlyWithZeroValidationErrors()
    {
        string templatePath = Path.Combine(_tempDir, "LOM_Attendance_Template.xlsx");

        await _generator.GenerateTemplateAsync(templatePath);

        Assert.True(File.Exists(templatePath));

        // 1. Inspect workbook structure, headers, Required vs Optional styling, formatting, and Instructions sheet
        using (var wb = new XLWorkbook(templatePath))
        {
            Assert.Equal(
                [ExcelTemplateGenerator.AttendanceSheetName, ExcelTemplateGenerator.InstructionsSheetName],
                wb.Worksheets.Select(ws => ws.Name).ToArray());

            IXLWorksheet attendanceWs = wb.Worksheet(ExcelTemplateGenerator.AttendanceSheetName);
            string[] actualHeaders = Enumerable.Range(1, 9)
                .Select(col => attendanceWs.Cell(1, col).GetString())
                .ToArray();

            Assert.Equal(
                ["day", "date", "time", "lector", "is_present", "swap_with", "substitute", "empty_slot", "notes"],
                actualHeaders);

            // Verify Required columns (1-4) vs Optional columns (5-9) are visually & structurally distinct
            XLColor requiredFill = attendanceWs.Cell(1, 1).Style.Fill.BackgroundColor;
            XLColor optionalFill = attendanceWs.Cell(1, 5).Style.Fill.BackgroundColor;
            Assert.NotEqual(requiredFill, optionalFill);

            for (int reqCol = 1; reqCol <= 4; reqCol++)
            {
                Assert.Equal(requiredFill, attendanceWs.Cell(1, reqCol).Style.Fill.BackgroundColor);
                Assert.True(attendanceWs.Cell(1, reqCol).Style.Font.Bold);
                Assert.False(attendanceWs.Cell(1, reqCol).Style.Font.Italic);
            }

            for (int optCol = 5; optCol <= 9; optCol++)
            {
                Assert.Equal(optionalFill, attendanceWs.Cell(1, optCol).Style.Fill.BackgroundColor);
                Assert.True(attendanceWs.Cell(1, optCol).Style.Font.Italic);
            }

            Assert.Equal(XLBorderStyleValues.Medium, attendanceWs.Cell(1, 4).Style.Border.RightBorder);

            // Verify date and time formats and readable column widths
            Assert.Equal("yyyy-MM-dd", attendanceWs.Cell(2, 2).Style.DateFormat.Format);
            Assert.Equal("HH:mm", attendanceWs.Cell(2, 3).Style.DateFormat.Format);
            Assert.All(Enumerable.Range(1, 9), col => Assert.True(attendanceWs.Column(col).Width >= 11.0));

            // Verify empty_slot example uses simplified direct lector name (no 'K:' prefix)
            Assert.Equal("Maria", attendanceWs.Cell(5, 8).GetString());
            Assert.Equal(string.Empty, attendanceWs.Cell(6, 8).GetString());

            // Verify Instructions worksheet explains every canonical column, Required vs Optional, and empty_slot rules
            IXLWorksheet instructionsWs = wb.Worksheet(ExcelTemplateGenerator.InstructionsSheetName);
            string allInstructionsText = string.Join(
                "\n",
                instructionsWs.CellsUsed().Select(c => c.GetFormattedString()));

            foreach (string colName in actualHeaders)
            {
                Assert.Contains(colName, allInstructionsText, StringComparison.Ordinal);
            }

            Assert.Contains("Required", allInstructionsText, StringComparison.Ordinal);
            Assert.Contains("Optional", allInstructionsText, StringComparison.Ordinal);
            Assert.Contains("WITHOUT any 'K:' prefix", allInstructionsText, StringComparison.Ordinal);

            // Domain rule check: never include 'Wilayah' anywhere in template sheets
            string allAttendanceText = string.Join(
                "\n",
                attendanceWs.CellsUsed().Select(c => c.GetFormattedString()));
            Assert.DoesNotContain("Wilayah", allAttendanceText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Wilayah", allInstructionsText, StringComparison.OrdinalIgnoreCase);
        }

        // 2. Round-trip direct import without modification (no worksheetName override needed)
        SlotImportBatch batch = await _reader.ReadAsync(templatePath);

        Assert.Equal(ExcelTemplateGenerator.AttendanceSheetName, batch.WorksheetName);
        Assert.Empty(batch.MissingRequiredHeaders);
        Assert.Empty(batch.HeaderErrors);
        Assert.Empty(batch.ExtraColumnHeaders);
        Assert.Equal(5, batch.Rows.Count);

        LomCalculationResult calcResult = _calculator.Calculate(batch);

        Assert.True(calcResult.IsValid);
        Assert.Empty(calcResult.ValidationErrors);
        Assert.Equal(5, calcResult.TotalRecordCount);

        // Verify all 5 illustrative scenarios produced expected outcomes
        Assert.Collection(
            calcResult.Details,
            d => Assert.Equal(SlotOutcomeType.Present, d.OutcomeType),
            d => Assert.Equal(SlotOutcomeType.Swap, d.OutcomeType),
            d => Assert.Equal(SlotOutcomeType.Substitute, d.OutcomeType),
            d =>
            {
                Assert.Equal(SlotOutcomeType.EmptyCovered, d.OutcomeType);
                Assert.Equal("Andi", d.AssignedLector);
                Assert.Equal(-1, d.AssignedPoints);
                Assert.Equal("Maria", d.SecondaryLector);
                Assert.Equal(3, d.SecondaryPoints);
            },
            d =>
            {
                Assert.Equal(SlotOutcomeType.NoAttendance, d.OutcomeType);
                Assert.Equal("Rina", d.AssignedLector);
                Assert.Equal(-1, d.AssignedPoints);
                Assert.Null(d.SecondaryLector);
                Assert.Equal(0, d.SecondaryPoints);
            });

        // Verify aggregated scores:
        // Maria: +1 Present +3 Coverage = 4
        // Siti: +2 Substitute = 2
        // Andi: +1 Swap -1 EmptyPenalty = 0
        // Budi: 0 (swapped out)
        // Dedi: 0 (substituted out)
        // Rina: -1 (unfulfilled absent with blank empty_slot, 0 coverage bonus)
        LectorSummaryRow maria = Assert.Single(calcResult.Summaries, s => s.Lector == "Maria");
        Assert.Equal(1, maria.PresentPoints);
        Assert.Equal(3, maria.CoverageBonus);
        Assert.Equal(4, maria.TotalPoints);

        LectorSummaryRow siti = Assert.Single(calcResult.Summaries, s => s.Lector == "Siti");
        Assert.Equal(2, siti.SubstitutePoints);
        Assert.Equal(2, siti.TotalPoints);

        LectorSummaryRow andi = Assert.Single(calcResult.Summaries, s => s.Lector == "Andi");
        Assert.Equal(1, andi.SwapPoints);
        Assert.Equal(-1, andi.EmptyPenalty);
        Assert.Equal(0, andi.TotalPoints);

        LectorSummaryRow rina = Assert.Single(calcResult.Summaries, s => s.Lector == "Rina");
        Assert.Equal(-1, rina.EmptyPenalty);
        Assert.Equal(0, rina.CoverageBonus);
        Assert.Equal(-1, rina.TotalPoints);
    }
}
