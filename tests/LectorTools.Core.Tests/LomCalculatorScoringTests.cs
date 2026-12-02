using LectorTools.Core.Calculators;
using LectorTools.Core.Models;
using Xunit;

namespace LectorTools.Core.Tests;

public sealed class LomCalculatorScoringTests
{
    private readonly LomCalculator _calculator = new();

    private static SlotImportBatch CreateBatch(params RawSlotImportRow[] rows) => new()
    {
        SourceFilePath = "/tmp/sample.xlsx",
        WorksheetName = "May 2026",
        Rows = rows
    };

    private static RawSlotImportRow Row(
        int rowNumber,
        string? day = "Sunday",
        string? date = "2026-05-03",
        string? time = "07:00",
        string? lector = "Andi",
        string? isPresent = null,
        string? swapWith = null,
        string? substitute = null,
        string? emptySlot = null,
        string? coveredBy = null,
        string? notes = null) => new()
    {
        SourceRowNumber = rowNumber,
        Day = day,
        Date = date,
        Time = time,
        Lector = lector,
        IsPresent = isPresent,
        SwapWith = swapWith,
        Substitute = substitute,
        EmptySlot = emptySlot,
        CoveredBy = coveredBy,
        Notes = notes
    };

    [Theory]
    [InlineData("true")]
    [InlineData("TRUE")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData("Y")]
    [InlineData("v")]
    [InlineData("✓")]
    [InlineData("Hadir")]
    public void RegularAttendance_AwardsPlusOnePresentPoint(string presentMarker)
    {
        SlotImportBatch batch = CreateBatch(Row(2, lector: "Andi", isPresent: presentMarker));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow summary = Assert.Single(result.Summaries);
        Assert.Equal("Andi", summary.Lector);
        Assert.Equal(1, summary.PresentPoints);
        Assert.Equal(0, summary.SwapPoints);
        Assert.Equal(0, summary.SubstitutePoints);
        Assert.Equal(0, summary.EmptyPenalty);
        Assert.Equal(0, summary.CoverageBonus);
        Assert.Equal(1, summary.TotalPoints);
        Assert.Equal(1, summary.Rank);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.Present, detail.OutcomeType);
        Assert.Equal(1, detail.AssignedPoints);
        Assert.Null(detail.SecondaryLector);
        Assert.Equal(0, detail.SecondaryPoints);
    }

    [Theory]
    [InlineData(null, "Budi")]
    [InlineData("false", "Budi")]
    [InlineData("T", "Budi")]
    [InlineData(null, "T: Budi")]
    [InlineData(null, "Tukar - Budi")]
    public void Swap_AwardsZeroToAssignedAndPlusOneToIncoming(string? presentMarker, string swapCell)
    {
        SlotImportBatch batch = CreateBatch(Row(2, lector: "Andi", isPresent: presentMarker, swapWith: swapCell));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.ActiveUniqueLectorCount);

        LectorSummaryRow budi = Assert.Single(result.Summaries, s => s.Lector == "Budi");
        Assert.Equal(1, budi.SwapPoints);
        Assert.Equal(1, budi.TotalPoints);
        Assert.Equal(1, budi.Rank);

        LectorSummaryRow andi = Assert.Single(result.Summaries, s => s.Lector == "Andi");
        Assert.Equal(0, andi.SwapPoints);
        Assert.Equal(0, andi.TotalPoints);
        Assert.Equal(2, andi.Rank);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.Swap, detail.OutcomeType);
        Assert.Equal(0, detail.AssignedPoints);
        Assert.Equal("Budi", detail.SecondaryLector);
        Assert.Equal(1, detail.SecondaryPoints);
    }

    [Theory]
    [InlineData(null, "Siti")]
    [InlineData("No", "Siti")]
    [InlineData("G", "Siti")]
    [InlineData(null, "G: Siti")]
    [InlineData(null, "Ganti: Siti")]
    public void Substitute_AwardsZeroToAssignedAndPlusTwoToIncoming(string? presentMarker, string subCell)
    {
        SlotImportBatch batch = CreateBatch(Row(2, lector: "Andi", isPresent: presentMarker, substitute: subCell));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow siti = Assert.Single(result.Summaries, s => s.Lector == "Siti");
        Assert.Equal(2, siti.SubstitutePoints);
        Assert.Equal(2, siti.TotalPoints);

        LectorSummaryRow andi = Assert.Single(result.Summaries, s => s.Lector == "Andi");
        Assert.Equal(0, andi.TotalPoints);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.Substitute, detail.OutcomeType);
        Assert.Equal(0, detail.AssignedPoints);
        Assert.Equal("Siti", detail.SecondaryLector);
        Assert.Equal(2, detail.SecondaryPoints);
    }

    [Theory]
    [InlineData(null, "K")]
    [InlineData(null, "Kosong")]
    [InlineData(null, "Yes")]
    [InlineData(null, "True")]
    [InlineData(null, "1")]
    [InlineData(null, "Y")]
    [InlineData(null, "Empty")]
    [InlineData("K", null)]
    public void EmptySlotWithoutCover_PenalizesAssignedMinusOne(string? presentMarker, string? emptyCell)
    {
        SlotImportBatch batch = CreateBatch(Row(2, lector: "Andi", isPresent: presentMarker, emptySlot: emptyCell));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow andi = Assert.Single(result.Summaries);
        Assert.Equal(-1, andi.EmptyPenalty);
        Assert.Equal(-1, andi.TotalPoints);
        Assert.True(andi.HasNegativeScore);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.EmptyUnfilled, detail.OutcomeType);
        Assert.Equal(-1, detail.AssignedPoints);
        Assert.Null(detail.SecondaryLector);
        Assert.Equal(0, detail.SecondaryPoints);
    }

    [Theory]
    [InlineData(null, "Maria", null)]
    [InlineData("false", "Andi", null)]
    [InlineData("No", "Budi", null)]
    [InlineData("K", "Maria", null)]
    [InlineData("false", "K", "Maria")]
    [InlineData("false", null, "Maria")]
    public void EmptySlotWithCover_PenalizesAssignedMinusOneAndAwardsCoverPlusThree(
        string? presentMarker,
        string? emptyCell,
        string? coveredByCell)
    {
        string expectedCover = emptyCell is not null && emptyCell != "K"
            ? emptyCell
            : coveredByCell!;

        SlotImportBatch batch = CreateBatch(Row(
            2,
            lector: "Rina",
            isPresent: presentMarker,
            emptySlot: emptyCell,
            coveredBy: coveredByCell));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow coverSummary = Assert.Single(result.Summaries, s => s.Lector == expectedCover);
        Assert.Equal(3, coverSummary.CoverageBonus);
        Assert.Equal(3, coverSummary.TotalPoints);
        Assert.True(coverSummary.IsHighestScore);

        LectorSummaryRow assignedSummary = Assert.Single(result.Summaries, s => s.Lector == "Rina");
        Assert.Equal(-1, assignedSummary.EmptyPenalty);
        Assert.Equal(0, assignedSummary.CoverageBonus);
        Assert.Equal(-1, assignedSummary.TotalPoints);
        Assert.True(assignedSummary.IsLowestScore);
        Assert.True(assignedSummary.HasNegativeScore);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.EmptyCovered, detail.OutcomeType);
        Assert.Equal(-1, detail.AssignedPoints);
        Assert.Equal(expectedCover, detail.SecondaryLector);
        Assert.Equal(3, detail.SecondaryPoints);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("No", "")]
    [InlineData("false", "   ")]
    public void BlankEmptySlot_AwardsNoCoverageBonus_AndPenalizesAbsentAssignedLectorMinusOne(
        string? presentMarker,
        string? emptySlotValue)
    {
        SlotImportBatch batch = CreateBatch(Row(
            2,
            lector: "Andi",
            isPresent: presentMarker,
            emptySlot: emptySlotValue));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow andi = Assert.Single(result.Summaries);
        Assert.Equal("Andi", andi.Lector);
        Assert.Equal(-1, andi.EmptyPenalty);
        Assert.Equal(0, andi.CoverageBonus);
        Assert.Equal(-1, andi.TotalPoints);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Null(detail.SecondaryLector);
        Assert.Equal(0, detail.SecondaryPoints);
        Assert.Equal(-1, detail.AssignedPoints);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("false")]
    [InlineData("0")]
    [InlineData("No")]
    [InlineData("Tidak")]
    public void NoAttendanceOrBlankStatus_PenalizesAssignedMinusOne(string? presentMarker)
    {
        SlotImportBatch batch = CreateBatch(Row(2, lector: "Andi", isPresent: presentMarker));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        LectorSummaryRow andi = Assert.Single(result.Summaries);
        Assert.Equal(-1, andi.EmptyPenalty);
        Assert.Equal(-1, andi.TotalPoints);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.NoAttendance, detail.OutcomeType);
        Assert.Equal(-1, detail.AssignedPoints);
    }

    [Fact]
    public void MultipleRecordsAndMultipleServicesSameDay_CalculatesBreakdownsRanksTiesAndSorting()
    {
        SlotImportBatch batch = CreateBatch(
            // Sunday 2026-05-03 has 3 services (06:00, 08:30, 17:00)
            Row(2, date: "2026-05-03", time: "06:00", lector: "Maria", isPresent: "Yes"),       // Maria +1 (Present)
            Row(3, date: "2026-05-03", time: "08:30", lector: "Maria", isPresent: "Yes"),       // Maria +1 (Present, same day!)
            Row(4, date: "2026-05-03", time: "17:00", lector: "Andi", emptySlot: "Maria"),      // Andi -1, Maria +3 (Cover) -> Maria = 5
            // Next Sunday 2026-05-10
            Row(5, date: "2026-05-10", time: "07:00", lector: "Budi", substitute: "Siti"),      // Budi 0, Siti +2
            Row(6, date: "2026-05-10", time: "09:00", lector: "Siti", isPresent: "Yes"),        // Siti +1
            Row(7, date: "2026-05-10", time: "17:00", lector: "Dedi", substitute: "Siti"),      // Dedi 0, Siti +2 -> Siti = 5 (tie with Maria!)
            // Next Sunday 2026-05-17
            Row(8, date: "2026-05-17", time: "07:00", lector: "Andi", isPresent: null),         // Andi -1 -> Andi = -2
            Row(9, date: "2026-05-17", time: "17:00", lector: "Dedi", swapWith: "Budi"));       // Dedi 0, Budi +1 -> Budi = 1, Dedi = 0

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        Assert.Equal(8, result.TotalRecordCount);
        Assert.Equal(5, result.ActiveUniqueLectorCount);

        // Maria: Present=2, Cover=3 -> Total=5, Rank=1, Highest=true
        LectorSummaryRow maria = result.Summaries[0];
        Assert.Equal("Maria", maria.Lector);
        Assert.Equal(2, maria.PresentPoints);
        Assert.Equal(3, maria.CoverageBonus);
        Assert.Equal(5, maria.TotalPoints);
        Assert.Equal(1, maria.Rank);
        Assert.True(maria.IsHighestScore);

        // Siti: Present=1, Substitute=4 -> Total=5, Rank=1 (tied!), Highest=true
        LectorSummaryRow siti = result.Summaries[1];
        Assert.Equal("Siti", siti.Lector);
        Assert.Equal(1, siti.PresentPoints);
        Assert.Equal(4, siti.SubstitutePoints);
        Assert.Equal(5, siti.TotalPoints);
        Assert.Equal(1, siti.Rank);
        Assert.True(siti.IsHighestScore);

        // Budi: Swap=1 -> Total=1, Rank=3 (competition ranking after two #1s)
        LectorSummaryRow budi = result.Summaries[2];
        Assert.Equal("Budi", budi.Lector);
        Assert.Equal(1, budi.SwapPoints);
        Assert.Equal(1, budi.TotalPoints);
        Assert.Equal(3, budi.Rank);

        // Dedi: Total=0, Rank=4
        LectorSummaryRow dedi = result.Summaries[3];
        Assert.Equal("Dedi", dedi.Lector);
        Assert.Equal(0, dedi.TotalPoints);
        Assert.Equal(4, dedi.Rank);

        // Andi: EmptyPenalty=-2 -> Total=-2, Rank=5, Lowest=true, Negative=true
        LectorSummaryRow andi = result.Summaries[4];
        Assert.Equal("Andi", andi.Lector);
        Assert.Equal(-2, andi.EmptyPenalty);
        Assert.Equal(-2, andi.TotalPoints);
        Assert.Equal(5, andi.Rank);
        Assert.True(andi.IsLowestScore);
        Assert.True(andi.HasNegativeScore);

        // Verify sorting alphabetically preserves true score Rank
        IReadOnlyList<LectorSummaryRow> alphabetical = _calculator.SortSummaries(
            result.Summaries,
            LomSortOrder.LectorAlphabetical);
        Assert.Equal(["Andi", "Budi", "Dedi", "Maria", "Siti"], alphabetical.Select(s => s.Lector).ToArray());
        Assert.Equal(5, alphabetical[0].Rank); // Andi remains Rank 5
        Assert.Equal(1, alphabetical[3].Rank); // Maria remains Rank 1
    }

    [Fact]
    public void SpecialGroupLabels_IgnoredByDefault_AndIncludedWhenOverrideDisabled()
    {
        SlotImportBatch batch = CreateBatch(
            Row(2, lector: "EKA", isPresent: "Yes"),
            Row(3, lector: "krisma", isPresent: null),
            Row(4, lector: "EPJP", substitute: "Siti"), // Individual lector Siti still earns +2!
            Row(5, lector: "Andi", isPresent: "Yes"));

        // Default settings: IgnoreSpecialGroupLabels = true
        LomCalculationResult defaultResult = _calculator.Calculate(batch, new AppSettings());

        Assert.True(defaultResult.IsValid);
        Assert.Equal(4, defaultResult.Details.Count);
        Assert.Equal(2, defaultResult.ActiveUniqueLectorCount);
        Assert.DoesNotContain(defaultResult.Summaries, s => s.Lector.Equals("EKA", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(defaultResult.Summaries, s => s.Lector.Equals("KRISMA", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(defaultResult.Summaries, s => s.Lector.Equals("EPJP", StringComparison.OrdinalIgnoreCase));

        LectorSummaryRow siti = Assert.Single(defaultResult.Summaries, s => s.Lector == "Siti");
        Assert.Equal(2, siti.TotalPoints);

        Assert.Equal(0, defaultResult.Details[0].AssignedPoints);
        Assert.True(defaultResult.Details[0].IsAssignedSpecialGroupIgnored);
        Assert.Equal(0, defaultResult.Details[1].AssignedPoints);

        // Override settings: IgnoreSpecialGroupLabels = false
        var includeGroupsSettings = new AppSettings { IgnoreSpecialGroupLabels = false };
        LomCalculationResult overrideResult = _calculator.Calculate(batch, includeGroupsSettings);

        Assert.Equal(5, overrideResult.ActiveUniqueLectorCount);
        Assert.Equal(1, Assert.Single(overrideResult.Summaries, s => s.Lector == "EKA").TotalPoints);
        Assert.Equal(-1, Assert.Single(overrideResult.Summaries, s => s.Lector == "krisma").TotalPoints);
        Assert.Equal(0, Assert.Single(overrideResult.Summaries, s => s.Lector == "EPJP").TotalPoints);
    }

    [Fact]
    public void FreeTextNotes_PreservedUnmodified_AndNeverUsedToInferSwapOrSubstitute()
    {
        const string trickyNote = "  Tukar dengan Budi; digantikan oleh Siti (Kosong ditutup Maria)  ";
        SlotImportBatch batch = CreateBatch(Row(
            2,
            lector: "Andi",
            isPresent: null,
            swapWith: null,
            substitute: null,
            emptySlot: null,
            notes: trickyNote));

        LomCalculationResult result = _calculator.Calculate(batch);

        Assert.True(result.IsValid);
        // Only Andi appears, with -1 NoAttendance penalty — Budi/Siti/Maria must NOT be inferred from notes
        LectorSummaryRow soleLector = Assert.Single(result.Summaries);
        Assert.Equal("Andi", soleLector.Lector);
        Assert.Equal(-1, soleLector.TotalPoints);

        SlotCalculationDetail detail = Assert.Single(result.Details);
        Assert.Equal(SlotOutcomeType.NoAttendance, detail.OutcomeType);
        Assert.Equal(trickyNote, detail.Notes);
        Assert.Equal(trickyNote, Assert.Single(result.NormalizedSourceRecords).Notes);
    }
}
