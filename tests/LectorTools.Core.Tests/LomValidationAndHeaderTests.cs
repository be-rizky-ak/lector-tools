using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using LectorTools.Core.Validators;
using Xunit;

namespace LectorTools.Core.Tests;

public sealed class LomValidationAndHeaderTests
{
    private readonly LomRecordValidator _validator = new();
    private readonly LomCalculator _calculator = new();

    private static SlotImportBatch CreateBatch(params RawSlotImportRow[] rows) => new()
    {
        Rows = rows
    };

    [Fact]
    public void ContradictoryIndicators_ReportExactSourceRowNumbers_AndPreventSilentCalculation()
    {
        SlotImportBatch batch = CreateBatch(
            new RawSlotImportRow
            {
                SourceRowNumber = 2,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "07:00",
                Lector = "Andi",
                IsPresent = "Yes"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 5,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "09:00",
                Lector = "Budi",
                IsPresent = "Yes",
                Substitute = "Siti"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 8,
                Day = "Sunday",
                Date = "2026-05-10",
                Time = "17:00",
                Lector = "Dedi",
                SwapWith = "Andi",
                EmptySlot = "K"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 11,
                Day = "Sunday",
                Date = "2026-05-17",
                Time = "07:00",
                Lector = "Rina",
                Substitute = "Maria",
                EmptySlot = "Kosong"
            });

        LomCalculationResult calcResult = _calculator.Calculate(batch);

        Assert.False(calcResult.IsValid);
        Assert.Empty(calcResult.Summaries);
        Assert.Empty(calcResult.Details);
        Assert.Equal(3, calcResult.ValidationErrors.Count);

        Assert.Contains(
            calcResult.ValidationErrors,
            e => e.SourceRowNumber == 5 &&
                 e.FormattedMessage == "Row 5: Conflicting status indicators — a slot cannot be both Present and Substitute.");
        Assert.Contains(
            calcResult.ValidationErrors,
            e => e.SourceRowNumber == 8 &&
                 e.FormattedMessage == "Row 8: Conflicting status indicators — a slot cannot be both Swap and Empty.");
        Assert.Contains(
            calcResult.ValidationErrors,
            e => e.SourceRowNumber == 11 &&
                 e.FormattedMessage == "Row 11: Conflicting status indicators — a slot cannot be both Substitute and Empty.");
    }

    [Theory]
    [InlineData("T", null, null, "swap_with")]
    [InlineData("Tukar", null, null, "swap_with")]
    [InlineData("T:", null, null, "swap_with")]
    [InlineData("Budi / Andi", null, null, "swap_with")]
    [InlineData("Budi atau Andi", null, null, "swap_with")]
    [InlineData(null, "G", null, "substitute")]
    [InlineData(null, "Ganti", null, "substitute")]
    [InlineData(null, "Siti, Rina", null, "substitute")]
    [InlineData(null, null, "K:", "empty_slot")]
    [InlineData(null, null, "Maria & Yosef", "empty_slot")]
    public void MissingOrAmbiguousIncomingLector_ProducesRowNumberedValidationError(
        string? swapWith,
        string? substitute,
        string? emptySlot,
        string expectedField)
    {
        SlotImportBatch batch = CreateBatch(new RawSlotImportRow
        {
            SourceRowNumber = 14,
            Day = "Saturday",
            Date = "2026-05-09",
            Time = "17:30",
            Lector = "Andi",
            SwapWith = swapWith,
            Substitute = substitute,
            EmptySlot = emptySlot
        });

        SlotValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        ValidationError error = Assert.Single(result.Errors);
        Assert.Equal(14, error.SourceRowNumber);
        Assert.Equal(expectedField, error.FieldName);
        Assert.StartsWith("Row 14:", error.FormattedMessage);
    }

    [Fact]
    public void StatusCodesInAttendanceColumn_WithoutTargetLector_ProduceValidationErrors()
    {
        SlotImportBatch batch = CreateBatch(
            new RawSlotImportRow
            {
                SourceRowNumber = 3,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "07:00",
                Lector = "Andi",
                IsPresent = "T"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 4,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "09:00",
                Lector = "Budi",
                IsPresent = "G"
            });

        SlotValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "swap_with");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 4 && e.FieldName == "substitute");
    }

    [Fact]
    public void MissingRequiredFieldsAndInvalidDateOrTime_ReportAccurateRowNumbers()
    {
        SlotImportBatch batch = CreateBatch(
            new RawSlotImportRow
            {
                SourceRowNumber = 6,
                Day = "",
                Date = "2026-02-30", // Invalid calendar date
                Time = "25:00",      // Invalid hour
                Lector = ""
            });

        SlotValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        Assert.Equal(4, result.Errors.Count);
        Assert.All(result.Errors, e => Assert.Equal(6, e.SourceRowNumber));
        Assert.Contains(result.Errors, e => e.FieldName == "day");
        Assert.Contains(result.Errors, e => e.FieldName == "date");
        Assert.Contains(result.Errors, e => e.FieldName == "time");
        Assert.Contains(result.Errors, e => e.FieldName == "lector");
    }

    [Fact]
    public void FlexibleIndonesianAndEnglishHeaders_MapCleanlyAndPreserveExtraColumns()
    {
        string?[] headers =
        [
            "Lingkungan",
            "Catatan",
            "Kosong",
            "Pengganti",
            "Tukar",
            "Hadir",
            "Nama Lektor",
            "Jam",
            "Tanggal",
            "Hari",
            "Bacaan"
        ];

        HeaderMappingPlan plan = HeaderMapper.BuildPlan(headers);

        Assert.Empty(plan.MissingRequiredHeaders);
        Assert.Empty(plan.HeaderErrors);
        Assert.Equal(["Lingkungan", "Bacaan"], plan.ExtraColumnHeaders);

        RawSlotImportRow row = HeaderMapper.CreateRow(
            plan,
            sourceRowNumber: 2,
            cellValues:
            [
                "St. Yosef",
                "Catatan khusus misa pagi",
                "",
                "",
                "",
                "Hadir",
                "Yohanes Pratama",
                "7.30 WIB",
                "03 Mei 2026",
                "Minggu",
                "Bacaan I"
            ]);

        SlotValidationResult validation = _validator.Validate(CreateBatch(row));

        Assert.True(validation.IsValid);
        NormalizedSlotRecord normalized = Assert.Single(validation.ValidRecords);
        Assert.Equal("Minggu", normalized.Day);
        Assert.Equal(new DateOnly(2026, 5, 3), normalized.Date);
        Assert.Equal("07:30", normalized.Time);
        Assert.Equal("Yohanes Pratama", normalized.Lector);
        Assert.True(normalized.IsPresent);
        Assert.Equal("Catatan khusus misa pagi", normalized.Notes);
        Assert.Equal("St. Yosef", normalized.ExtraColumns["Lingkungan"]);
        Assert.Equal("Bacaan I", normalized.ExtraColumns["Bacaan"]);
    }

    [Fact]
    public void PresentWithSwapOrEmpty_AndConflictingCoverColumns_ProduceRowNumberedErrors()
    {
        SlotImportBatch batch = CreateBatch(
            new RawSlotImportRow
            {
                SourceRowNumber = 3,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "07:00",
                Lector = "Andi",
                IsPresent = "1",
                SwapWith = "Budi"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 7,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "09:00",
                Lector = "Dedi",
                IsPresent = "Yes",
                EmptySlot = "Kosong"
            },
            new RawSlotImportRow
            {
                SourceRowNumber = 9,
                Day = "Sunday",
                Date = "2026-05-03",
                Time = "17:00",
                Lector = "Rina",
                EmptySlot = "Maria",
                CoveredBy = "Siti"
            });

        SlotValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
        Assert.Contains(
            result.Errors,
            e => e.FormattedMessage == "Row 3: Conflicting status indicators — a slot cannot be both Present and Swap.");
        Assert.Contains(
            result.Errors,
            e => e.FormattedMessage == "Row 7: Conflicting status indicators — a slot cannot be both Present and Empty.");
        Assert.Contains(
            result.Errors,
            e => e.SourceRowNumber == 9 && e.FieldName == "covered_by");
    }

    [Theory]
    [InlineData("K: Andi")]
    [InlineData("K: Budi")]
    [InlineData("k: maria")]
    [InlineData("K - Andi")]
    [InlineData("Kosong: Maria")]
    [InlineData("Kosong - Maria")]
    [InlineData("Empty: Andi")]
    [InlineData("Covered by: Maria")]
    [InlineData("Cover: Siti")]
    [InlineData("Penutup: Budi")]
    [InlineData("-")]
    [InlineData("--")]
    [InlineData("?")]
    [InlineData("N/A")]
    [InlineData("None")]
    [InlineData("TBD")]
    [InlineData("Tidak ada")]
    [InlineData("Tidak hadir")]
    [InlineData("Absent")]
    [InlineData("123")]
    [InlineData("Andi (sakit)")]
    public void PrefixedOrArbitraryNonNameEmptySlotValues_AreRejectedDuringValidation(string invalidEmptySlotValue)
    {
        SlotImportBatch batch = CreateBatch(new RawSlotImportRow
        {
            SourceRowNumber = 4,
            Day = "Sunday",
            Date = "2026-05-10",
            Time = "07:00",
            Lector = "Rina",
            IsPresent = "No",
            EmptySlot = invalidEmptySlotValue
        });

        LomCalculationResult calcResult = _calculator.Calculate(batch);

        Assert.False(calcResult.IsValid);
        Assert.Empty(calcResult.Summaries);
        Assert.Empty(calcResult.Details);
        ValidationError error = Assert.Single(calcResult.ValidationErrors);
        Assert.Equal(4, error.SourceRowNumber);
        Assert.Equal("empty_slot", error.FieldName);
    }

    [Fact]
    public void CoreAssembly_HasZeroThirdPartyOrUiReferences()
    {
        string[] referencedNames = typeof(LomCalculator).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(referencedNames, n => n.Contains("ClosedXML", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, n => n.Contains("Windows.Forms", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, n => n.Contains("Infrastructure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, n => n.Contains("LectorTools.UI", StringComparison.OrdinalIgnoreCase));
    }
}
