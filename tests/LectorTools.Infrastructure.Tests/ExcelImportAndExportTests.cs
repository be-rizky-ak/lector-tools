using ClosedXML.Excel;
using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using LectorTools.Infrastructure.Excel;
using LectorTools.Infrastructure.Export;
using Xunit;

namespace LectorTools.Infrastructure.Tests;

public sealed class ExcelImportAndExportTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ExcelAttendanceReader _reader = new();
    private readonly ExcelReportExporter _exporter = new();
    private readonly LomCalculator _calculator = new();

    public ExcelImportAndExportTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lector-tools-xlsx-tests-{Guid.NewGuid():N}");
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
    public async Task ExcelReaderAndExporter_SupportMultiSheetImportExtraColumnsAndFormattedThreeSheetExport()
    {
        string sourceWorkbookPath = Path.Combine(_tempDir, "jadwal_lektor_mei.xlsx");

        using (var wb = new XLWorkbook())
        {
            IXLWorksheet introSheet = wb.Worksheets.Add("Instructions");
            introSheet.Cell(1, 1).Value = "Read me first";

            IXLWorksheet dataSheet = wb.Worksheets.Add("Mei 2026");
            string[] headers =
            [
                "Hari", "Tanggal", "Waktu", "Lektor", "Hadir",
                "Tukar", "Pengganti", "Kosong", "Catatan", "Lingkungan"
            ];
            for (int c = 0; c < headers.Length; c++)
            {
                dataSheet.Cell(1, c + 1).Value = headers[c];
            }

            // Row 2: Native DateTime + TimeSpan + Boolean true
            dataSheet.Cell(2, 1).Value = "Minggu";
            dataSheet.Cell(2, 2).Value = new DateTime(2026, 5, 3);
            dataSheet.Cell(2, 3).Value = new TimeSpan(7, 0, 0);
            dataSheet.Cell(2, 4).Value = "Maria";
            dataSheet.Cell(2, 5).Value = true;
            dataSheet.Cell(2, 9).Value = "Bacaan 1 tepat waktu";
            dataSheet.Cell(2, 10).Value = "St. Petrus";

            // Row 3: Covered empty slot (Andi -1, Maria +3)
            dataSheet.Cell(3, 1).Value = "Minggu";
            dataSheet.Cell(3, 2).Value = new DateTime(2026, 5, 3);
            dataSheet.Cell(3, 3).Value = "17.00";
            dataSheet.Cell(3, 4).Value = "Andi";
            dataSheet.Cell(3, 8).Value = "K: Maria";
            dataSheet.Cell(3, 9).Value = "Mendadak sakit";
            dataSheet.Cell(3, 10).Value = "St. Paulus";

            // Row 4: Special group EKA (ignored in Summary, preserved in Details & Source Data)
            dataSheet.Cell(4, 1).Value = "Minggu";
            dataSheet.Cell(4, 2).Value = "2026-05-10";
            dataSheet.Cell(4, 3).Value = "09:00";
            dataSheet.Cell(4, 4).Value = "EKA";
            dataSheet.Cell(4, 5).Value = "Hadir";
            dataSheet.Cell(4, 9).Value = "Tugas kelompok EKA";
            dataSheet.Cell(4, 10).Value = "Paroki";

            wb.SaveAs(sourceWorkbookPath);
        }

        // 1. Multi-worksheet listing
        IReadOnlyList<string> sheetNames = await _reader.GetWorksheetNamesAsync(sourceWorkbookPath);
        Assert.Equal(["Instructions", "Mei 2026"], sheetNames);

        // 2. Import targeted worksheet
        SlotImportBatch batch = await _reader.ReadAsync(sourceWorkbookPath, "Mei 2026");
        Assert.Equal("Mei 2026", batch.WorksheetName);
        Assert.Equal(["Lingkungan"], batch.ExtraColumnHeaders);
        Assert.Equal(3, batch.Rows.Count);

        LomCalculationResult calcResult = _calculator.Calculate(batch);
        Assert.True(calcResult.IsValid);
        Assert.Equal(2, calcResult.ActiveUniqueLectorCount);

        // 3. Block overwriting source file
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _exporter.ExportAsync(calcResult, sourceWorkbookPath));

        // 4. Export formatted 3-sheet .xlsx workbook
        string reportPath = Path.Combine(_tempDir, "LOM_Report_2026-05.xlsx");
        await _exporter.ExportAsync(calcResult, reportPath);
        Assert.True(File.Exists(reportPath));

        using var exportedWb = new XLWorkbook(reportPath);
        Assert.Equal(["Summary", "Details", "Source Data"], exportedWb.Worksheets.Select(w => w.Name).ToArray());

        // Verify Summary formatting and values
        IXLWorksheet summaryWs = exportedWb.Worksheet("Summary");
        Assert.True(summaryWs.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(1, summaryWs.SheetView.SplitRow);
        Assert.True(summaryWs.AutoFilter.IsEnabled);

        Assert.Equal("Maria", summaryWs.Cell(2, 2).GetString());
        Assert.Equal(4, summaryWs.Cell(2, 8).GetValue<int>()); // +1 Present +3 Coverage Bonus

        Assert.Equal("Andi", summaryWs.Cell(3, 2).GetString());
        Assert.Equal(-1, summaryWs.Cell(3, 8).GetValue<int>());
        // Verify negative total score cell has red highlight fill applied
        Assert.Equal(XLColor.FromHtml("#FCE8E6"), summaryWs.Cell(3, 8).Style.Fill.BackgroundColor);

        // Verify Details formatting
        IXLWorksheet detailsWs = exportedWb.Worksheet("Details");
        Assert.Equal(1, detailsWs.SheetView.SplitRow);
        Assert.True(detailsWs.AutoFilter.IsEnabled);
        Assert.Equal("yyyy-MM-dd", detailsWs.Cell(2, 3).Style.DateFormat.Format);
        Assert.Equal("HH:mm", detailsWs.Cell(2, 4).Style.DateFormat.Format);
        Assert.Equal(-1, detailsWs.Cell(3, 7).GetValue<int>());
        Assert.Equal(XLColor.FromHtml("#FCE8E6"), detailsWs.Cell(3, 7).Style.Fill.BackgroundColor);
        Assert.Equal("EKA", detailsWs.Cell(4, 5).GetString());

        // Verify Source Data preserves notes and extra columns
        IXLWorksheet sourceWs = exportedWb.Worksheet("Source Data");
        Assert.Equal(1, sourceWs.SheetView.SplitRow);
        Assert.True(sourceWs.AutoFilter.IsEnabled);
        Assert.Equal("Lingkungan", sourceWs.Cell(1, 11).GetString());
        Assert.Equal("Bacaan 1 tepat waktu", sourceWs.Cell(2, 10).GetString());
        Assert.Equal("St. Petrus", sourceWs.Cell(2, 11).GetString());
        Assert.Equal("St. Paulus", sourceWs.Cell(3, 11).GetString());
    }

    [Fact]
    public async Task ExcelReader_HandlesSerialDatesFractionalTimesAndDedicatedCoveredByColumn()
    {
        string workbookPath = Path.Combine(_tempDir, "serial_and_penutup.xlsx");
        var targetDate = new DateTime(2026, 5, 24);

        using (var wb = new XLWorkbook())
        {
            IXLWorksheet ws = wb.Worksheets.Add("Sheet1");
            ws.Cell(1, 1).Value = "Day";
            ws.Cell(1, 2).Value = "Date";
            ws.Cell(1, 3).Value = "Time";
            ws.Cell(1, 4).Value = "Lector";
            ws.Cell(1, 5).Value = "Empty Slot";
            ws.Cell(1, 6).Value = "Penutup";

            ws.Cell(2, 1).Value = "Sunday";
            ws.Cell(2, 2).Value = targetDate.ToOADate(); // Raw numeric Excel serial date
            ws.Cell(2, 3).Value = 17.5 / 24.0;           // Raw fractional day for 17:30
            ws.Cell(2, 4).Value = "Andi";
            ws.Cell(2, 5).Value = "K";
            ws.Cell(2, 6).Value = "Maria";

            wb.SaveAs(workbookPath);
        }

        SlotImportBatch batch = await _reader.ReadAsync(workbookPath);
        Assert.True(batch.HasCoveredByColumn);

        LomCalculationResult calc = _calculator.Calculate(batch);
        Assert.True(calc.IsValid);
        SlotCalculationDetail detail = Assert.Single(calc.Details);
        Assert.Equal(new DateOnly(2026, 5, 24), detail.Date);
        Assert.Equal("17:30", detail.Time);
        Assert.Equal(-1, detail.AssignedPoints);
        Assert.Equal("Maria", detail.SecondaryLector);
        Assert.Equal(3, detail.SecondaryPoints);

        string exportPath = Path.Combine(_tempDir, "covered_export.xlsx");
        await _exporter.ExportAsync(calc, exportPath);
        using var exportedWb = new XLWorkbook(exportPath);
        IXLWorksheet sourceWs = exportedWb.Worksheet("Source Data");
        Assert.Equal("Covered By", sourceWs.Cell(1, 10).GetString());
        Assert.Equal("Maria", sourceWs.Cell(2, 10).GetString());
    }
}
