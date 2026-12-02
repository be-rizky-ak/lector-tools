using System.Text;
using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using LectorTools.Infrastructure.Configuration;
using LectorTools.Infrastructure.Csv;
using LectorTools.Infrastructure.Export;
using Xunit;

namespace LectorTools.Infrastructure.Tests;

public sealed class CsvAndSettingsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly CsvAttendanceReader _csvReader = new();
    private readonly CsvReportExporter _csvExporter = new();
    private readonly LomCalculator _calculator = new();

    public CsvAndSettingsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"lector-tools-csv-tests-{Guid.NewGuid():N}");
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
    public async Task CsvReaderAndExporter_HandleQuotedCommasEscapedQuotesMultilineNotesAndUtf8()
    {
        string sourceCsv = Path.Combine(_tempDir, "attendance_utf8.csv");
        string csvContent =
            "day,date,time,lector,is_present,swap_with,substitute,empty_slot,notes,parish_zone\r\n" +
            "Sunday,2026-05-03,07:00,\"Fransiskus Xaverius\",✓,,,,\"Hadir tepat waktu, suara \"\"jelas\"\"\nBaris kedua catatan\",\"Wilayah 1, Utara\"\r\n" +
            ",,,,,,,,,\r\n" +
            "Sunday,2026-05-03,17:00,Budi Santoso,,,Siti Rahayu,,\"Digantikan mendadak\",Wilayah 2\r\n";

        await File.WriteAllTextAsync(sourceCsv, csvContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        SlotImportBatch batch = await _csvReader.ReadAsync(sourceCsv);

        Assert.Equal(2, batch.Rows.Count);
        Assert.Equal(2, batch.Rows[0].SourceRowNumber);
        // Row 2 spanned physical lines 2-3 due to multiline notes; blank line was line 4; Budi is on line 5!
        Assert.Equal(5, batch.Rows[1].SourceRowNumber);
        Assert.Equal("Hadir tepat waktu, suara \"jelas\"\nBaris kedua catatan", batch.Rows[0].Notes);
        Assert.Equal("Wilayah 1, Utara", batch.Rows[0].ExtraColumns["parish_zone"]);

        LomCalculationResult result = _calculator.Calculate(batch);
        Assert.True(result.IsValid);

        // Source-file overwrite must be blocked
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _csvExporter.ExportSummaryAsync(result, sourceCsv));

        string summaryCsv = Path.Combine(_tempDir, "summary_out.csv");
        string detailsCsv = Path.Combine(_tempDir, "details_out.csv");

        await _csvExporter.ExportSummaryAsync(result, summaryCsv);
        await _csvExporter.ExportDetailsAsync(result, detailsCsv);

        string summaryText = await File.ReadAllTextAsync(summaryCsv, Encoding.UTF8);
        Assert.Contains("Rank,Lector,Present Points,Swap Points,Substitute Points,Empty Penalty,Coverage Bonus,Total Points", summaryText);
        Assert.Contains("1,Siti Rahayu,0,0,2,0,0,2", summaryText);
        Assert.Contains("2,Fransiskus Xaverius,1,0,0,0,0,1", summaryText);
        Assert.Contains("3,Budi Santoso,0,0,0,0,0,0", summaryText);

        using var detailsReader = new StringReader(await File.ReadAllTextAsync(detailsCsv, Encoding.UTF8));
        var parsedDetails = CsvSerializer.ParseRecords(detailsReader);
        Assert.Equal(3, parsedDetails.Count); // Header + 2 detail rows
        Assert.Equal("Hadir tepat waktu, suara \"jelas\"\nBaris kedua catatan", parsedDetails[1].Fields[9]);
    }

    [Fact]
    public async Task JsonSettingsService_LoadsDefaults_PersistsCustomValues_AndRecoversFromMalformedJson()
    {
        string settingsPath = Path.Combine(_tempDir, "config", "settings.json");
        var service = new JsonSettingsService(settingsPath);

        // 1. Missing file returns defaults
        AppSettings initial = await service.LoadAsync();
        Assert.Equal(["EKA", "KRISMA", "EPJP"], initial.SpecialGroupLabels);
        Assert.True(initial.IgnoreSpecialGroupLabels);
        Assert.Equal(LomSortOrder.TotalPointsDescending, initial.DefaultSortOrder);

        // 2. Save custom settings and reload
        var custom = new AppSettings
        {
            SpecialGroupLabels = ["EKA", "OMK", "ekA"], // duplicate case-insensitively deduplicated
            IgnoreSpecialGroupLabels = false,
            DefaultSortOrder = LomSortOrder.LectorAlphabetical,
            DefaultExportFormat = ExportFormatPreference.Csv,
            HighlightExtremeScores = false
        };
        await service.SaveAsync(custom);

        AppSettings reloaded = await service.LoadAsync();
        Assert.Equal(["EKA", "OMK"], reloaded.SpecialGroupLabels);
        Assert.False(reloaded.IgnoreSpecialGroupLabels);
        Assert.Equal(LomSortOrder.LectorAlphabetical, reloaded.DefaultSortOrder);
        Assert.Equal(ExportFormatPreference.Csv, reloaded.DefaultExportFormat);
        Assert.False(reloaded.HighlightExtremeScores);

        // 3. Corrupted JSON gracefully falls back to clean defaults
        await File.WriteAllTextAsync(settingsPath, "{ invalid json ", Encoding.UTF8);
        AppSettings fallback = await service.LoadAsync();
        Assert.Equal(["EKA", "KRISMA", "EPJP"], fallback.SpecialGroupLabels);
        Assert.True(fallback.IgnoreSpecialGroupLabels);
    }
}
