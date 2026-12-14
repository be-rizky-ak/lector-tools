using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;
using LectorTools.Core.Validators;
using Xunit;

namespace LectorTools.Core.Tests;

public sealed class SchedulerTests
{
    private readonly ScheduleInputValidator _validator = new();
    private readonly DutyScheduleGenerator _generator = new();

    private static RawLectorInputRow Lector(
        int row,
        string? name,
        string? attended,
        string? excused,
        string? id = null) => new()
    {
        SourceRowNumber = row,
        LectorId = id,
        Name = name,
        AttendedMonthlyMeeting = attended,
        ExcusedMonthlyMeeting = excused
    };

    private static RawRequestInputRow Request(
        int row,
        string? lectorName,
        string? mode,
        string? priority = null,
        string? weekStart = null,
        string? weekEnd = null,
        string? dateStart = null,
        string? dateEnd = null,
        string? dayOfWeek = null,
        string? time = null,
        string? massType = null,
        string? requestId = null) => new()
    {
        SourceRowNumber = row,
        RequestId = requestId,
        LectorName = lectorName,
        RequestMode = mode,
        Priority = priority,
        WeekStart = weekStart,
        WeekEnd = weekEnd,
        DateStart = dateStart,
        DateEnd = dateEnd,
        DayOfWeek = dayOfWeek,
        Time = time,
        MassType = massType
    };

    [Fact]
    public void MassSlotGenerator_StandardOneWeekMonToSun_Produces17DailyAnd6WeeklySlots_29TotalAssignments()
    {
        // 2026-06-01 is Monday
        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(config);

        List<MassSlot> daily = slots.Where(s => s.MassType == MassType.Harian).ToList();
        List<MassSlot> weekly = slots.Where(s => s.MassType == MassType.Mingguan).ToList();

        Assert.Equal(17, daily.Count);
        Assert.Equal(6, weekly.Count);
        Assert.Equal(29, slots.Sum(s => s.RequiredLectors));
        Assert.All(slots, s => Assert.Equal(1, s.Week));

        // Verify Saturday has 2 daily (05:30, 06:00) and 2 weekly (16:30, 18:30)
        var saturday = new DateOnly(2026, 6, 6);
        Assert.Equal(["05:30", "06:00"], daily.Where(s => s.Date == saturday).Select(s => s.Time).ToArray());
        Assert.Equal(["16:30", "18:30"], weekly.Where(s => s.Date == saturday).Select(s => s.Time).ToArray());

        // Verify Sunday has 0 daily and 4 weekly (07:00, 09:00, 16:30, 18:30)
        var sunday = new DateOnly(2026, 6, 7);
        Assert.DoesNotContain(daily, s => s.Date == sunday);
        Assert.Equal(["07:00", "09:00", "16:30", "18:30"], weekly.Where(s => s.Date == sunday).Select(s => s.Time).ToArray());
        Assert.All(weekly.Where(s => s.Date == sunday), s => Assert.Equal("Minggu", s.DayNameIndonesian));
    }

    [Fact]
    public void MassSlotGenerator_FourStandardWeeks_ProducesExactMultiples_AndDeterministicWeekIndex()
    {
        var start = new DateOnly(2026, 6, 1); // Monday
        var config = ScheduleCycleConfig.ForWeeks(start, weekCount: 4);
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(config);

        Assert.Equal(68, slots.Count(s => s.MassType == MassType.Harian));
        Assert.Equal(24, slots.Count(s => s.MassType == MassType.Mingguan));
        Assert.Equal(116, slots.Sum(s => s.RequiredLectors));

        foreach (MassSlot slot in slots)
        {
            int expectedWeek = ((slot.Date.DayNumber - start.DayNumber) / 7) + 1;
            Assert.Equal(expectedWeek, slot.Week);
            Assert.InRange(slot.Week, 1, 4);
        }
    }

    [Fact]
    public void MassSlotGenerator_CalendarMonth_GeneratesAllDatesInMonth()
    {
        // June 2026: 30 days (starts Monday 2026-06-01, ends Tuesday 2026-06-30)
        var config = ScheduleCycleConfig.ForCalendarMonth(2026, 6);
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(config);

        Assert.Equal(new DateOnly(2026, 6, 1), slots.First().Date);
        Assert.Equal(new DateOnly(2026, 6, 30), slots.Last().Date);
        // 4 full weeks (68 daily, 24 weekly) + Mon Jun 29 (3 daily) + Tue Jun 30 (3 daily) = 74 daily, 24 weekly
        Assert.Equal(74, slots.Count(s => s.MassType == MassType.Harian));
        Assert.Equal(24, slots.Count(s => s.MassType == MassType.Mingguan));
        Assert.Equal(5, slots.Last().Week);
    }

    [Fact]
    public void Validator_RejectsInvalidAttendanceCombination_BothTrue()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Maria", "true", "true")
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.SheetName == "Lectors" &&
            e.SourceRowNumber == 2 &&
            e.Message.Contains("cannot both be true", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_NameToIdResolution_CaseInsensitiveTrimmed_AndRejectsMissingDuplicateBlankNames()
    {
        // 1. Valid case-insensitive & trimmed resolution
        var validBatch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "  Maria   Santoso ", "true", "false"),
                Lector(3, "Andi", "false", "true")
            ],
            RequestRows =
            [
                Request(2, "  maria santoso  ", "include", "3", dayOfWeek: "Minggu", time: "07:00", massType: "mingguan")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid);
        Assert.Equal(1, valid.NameToIdMap["maria santoso"]);
        Assert.Equal(2, valid.NameToIdMap["andi"]);
        Assert.Single(valid.Requests);
        Assert.Equal(1, valid.Requests[0].LectorId);
        Assert.Equal("Maria Santoso", valid.Requests[0].LectorName);

        // 2. Blank name, duplicate normalized name, and unknown request lector_name
        var invalidBatch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Maria", "true", "false"),
                Lector(3, "  MARIA ", "false", "true"),
                Lector(4, "   ", "true", "false")
            ],
            RequestRows =
            [
                Request(2, "Unknown Lector", "exclude")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Contains(invalid.Errors, e => e.SheetName == "Lectors" && e.SourceRowNumber == 3 && e.Message.Contains("Duplicate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(invalid.Errors, e => e.SheetName == "Lectors" && e.SourceRowNumber == 4 && e.Message.Contains("Missing required 'name'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(invalid.Errors, e => e.SheetName == "Requests" && e.SourceRowNumber == 2 && e.Message.Contains("Unknown lector", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_RejectsMalformedRequestFilters()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "maybe"),
                Request(3, "Maria", "include", priority: "0"),
                Request(4, "Maria", "include", weekStart: "3", weekEnd: "1"),
                Request(5, "Maria", "include", dateStart: "2026-06-15", dateEnd: "2026-06-10"),
                Request(6, "Maria", "include", dayOfWeek: "Funday"),
                Request(7, "Maria", "include", time: "25:99"),
                Request(8, "Maria", "include", massType: "special")
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);

        Assert.False(result.IsValid);
        Assert.Equal(7, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 2 && e.FieldName == "request_mode");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "priority");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 4 && e.FieldName == "week_start");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 5 && e.FieldName == "date_start");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 6 && e.FieldName == "day_of_week");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 7 && e.FieldName == "time");
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 8 && e.FieldName == "mass_type");
    }

    [Fact]
    public void ConjunctionMatching_MatchesSlot_EvaluatesAllNonNullFiltersAndTreatsNullsAsWildcards()
    {
        var slot = new MassSlot
        {
            SlotId = 10,
            Date = new DateOnly(2026, 6, 14), // Sunday, Week 2 from 2026-06-01
            DayOfWeek = DayOfWeek.Sunday,
            DayNameIndonesian = "Minggu",
            Time = "09:00",
            MassType = MassType.Mingguan,
            Week = 2,
            RequiredLectors = 2
        };

        var wildcardAll = new LectorRequest
        {
            SourceRowNumber = 2,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1
        };
        Assert.True(wildcardAll.MatchesSlot(slot));

        var exactMatch = new LectorRequest
        {
            SourceRowNumber = 3,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 2,
            WeekStart = 1,
            WeekEnd = 2,
            DateStart = new DateOnly(2026, 6, 10),
            DateEnd = new DateOnly(2026, 6, 20),
            DayOfWeek = DayOfWeek.Sunday,
            Time = "09:00",
            MassType = MassType.Mingguan
        };
        Assert.True(exactMatch.MatchesSlot(slot));

        var mismatchTime = new LectorRequest
        {
            SourceRowNumber = 4,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 2,
            DayOfWeek = DayOfWeek.Sunday,
            Time = "07:00",
            MassType = MassType.Mingguan
        };
        Assert.False(mismatchTime.MatchesSlot(slot));

        var mismatchWeek = new LectorRequest
        {
            SourceRowNumber = 5,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Exclude,
            Priority = 1,
            WeekStart = 3,
            WeekEnd = 4
        };
        Assert.False(mismatchWeek.MatchesSlot(slot));
    }

    [Fact]
    public void DutyScheduleGenerator_EnforcesEligibilityQuotas_AndDistinctWeeklyLectors()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Maria", "true", "false"),
                Lector(3, "Andi", "true", "false"),
                Lector(4, "Budi", "true", "false"),
                Lector(5, "Rina", "true", "false"),
                Lector(6, "Siti", "false", "true"),   // Excused: max 1 daily, 0 weekly
                Lector(7, "Dedi", "false", "false")   // Unexcused: 0 duties
            ]
        };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);

        // Attended lectors get >= 1 daily and >= 1 weekly
        foreach (string attendedName in new[] { "Maria", "Andi", "Budi", "Rina" })
        {
            LectorDutySummary summary = result.LectorSummaries.Single(s => s.LectorName == attendedName);
            Assert.True(summary.DailyDuties >= 1);
            Assert.True(summary.WeeklyDuties >= 1);
            Assert.True(summary.MeetsMinimumQuotas);
        }

        // Excused lector gets <= 1 daily and 0 weekly
        LectorDutySummary siti = result.LectorSummaries.Single(s => s.LectorName == "Siti");
        Assert.InRange(siti.DailyDuties, 0, 1);
        Assert.Equal(0, siti.WeeklyDuties);

        // Unexcused lector gets 0 duties
        LectorDutySummary dedi = result.LectorSummaries.Single(s => s.LectorName == "Dedi");
        Assert.Equal(0, dedi.DailyDuties);
        Assert.Equal(0, dedi.WeeklyDuties);

        // Every Weekly Mass slot must have 2 distinct lectors
        Assert.All(result.WeeklyAssignments, w =>
        {
            Assert.NotNull(w.Lector1Name);
            Assert.NotNull(w.Lector2Name);
            Assert.NotEqual(w.Lector1Id, w.Lector2Id);
            Assert.NotEqual(w.Lector1Name, w.Lector2Name);
        });
    }

    [Fact]
    public void DutyScheduleGenerator_HonorsHardExclusions_AndSumsMultipleIncludePriorities()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Maria", "true", "false"),
                Lector(3, "Andi", "true", "false"),
                Lector(4, "Budi", "true", "false")
            ],
            RequestRows =
            [
                // Maria excludes all 05:30 slots (hard constraint) AND tries to include Monday 05:30 (exclude must still win)
                Request(2, "Maria", "exclude", time: "05:30"),
                Request(3, "Maria", "include", priority: "10", dayOfWeek: "Senin", time: "05:30"),
                // Maria has two overlapping include requests for Sunday 07:00 (priority 2 + 3 = 5)
                Request(4, "Maria", "include", priority: "2", dayOfWeek: "Minggu", massType: "mingguan"),
                Request(5, "Maria", "include", priority: "3", dayOfWeek: "Sunday", time: "07:00"),
                // Andi has a single lower include for Sunday 07:00 (priority 1)
                Request(6, "Andi", "include", priority: "1", dayOfWeek: "Minggu", time: "07:00")
            ]
        };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);

        // Hard exclusion: Maria is NEVER assigned to any 05:30 slot
        Assert.DoesNotContain(result.DailyAssignments, a => a.Slot.Time == "05:30" && a.LectorName == "Maria");

        // Summed include priority: Maria is assigned to Sunday 07:00 with summed score = 5
        WeeklyScheduleAssignment sun07 = result.WeeklyAssignments.Single(w => w.Slot.DayOfWeek == DayOfWeek.Sunday && w.Slot.Time == "07:00");
        bool mariaAssigned = sun07.Lector1Name == "Maria" || sun07.Lector2Name == "Maria";
        Assert.True(mariaAssigned);
        int mariaScore = sun07.Lector1Name == "Maria" ? sun07.Lector1PreferenceScore : sun07.Lector2PreferenceScore;
        Assert.Equal(5, mariaScore);
    }

    [Fact]
    public void DutyScheduleGenerator_Phase1AugmentingPath_DoesNotStarveTightlyConstrainedLector()
    {
        // Maria can ONLY serve Sunday 07:00 for Weekly Mass (all other weekly times excluded).
        // Andi prefers Sunday 07:00 strongly, but can also serve all other weekly slots.
        // Phase 1 min-cost max-flow must still satisfy BOTH Maria and Andi's min_mingguan = 1.
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Andi", "true", "false"),
                Lector(3, "Maria", "true", "false"),
                Lector(4, "Budi", "true", "false")
            ],
            RequestRows =
            [
                Request(2, "Maria", "exclude", massType: "mingguan", time: "09:00"),
                Request(3, "Maria", "exclude", massType: "mingguan", time: "16:30"),
                Request(4, "Maria", "exclude", massType: "mingguan", time: "18:30"),
                Request(5, "Andi", "include", priority: "10", dayOfWeek: "Minggu", time: "07:00"),
                Request(6, "Budi", "include", priority: "10", dayOfWeek: "Minggu", time: "07:00")
            ]
        };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);

        LectorDutySummary maria = result.LectorSummaries.Single(s => s.LectorName == "Maria");
        Assert.True(maria.MeetsMinimumQuotas);
        Assert.Equal(1, maria.WeeklyDuties);

        WeeklyScheduleAssignment sun07 = result.WeeklyAssignments.Single(w => w.Slot.DayOfWeek == DayOfWeek.Sunday && w.Slot.Time == "07:00");
        Assert.True(sun07.Lector1Name == "Maria" || sun07.Lector2Name == "Maria");
    }

    [Fact]
    public void DutyScheduleGenerator_ConflictingConstraintsAndInfeasibleQuotas_EmitWarningsAndNeverViolateExclusions()
    {
        // Only 1 attended lector who excludes ALL Weekly Masses -> infeasible min_mingguan = 1 and all Weekly slots unfilled
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Maria", "true", "false")
            ],
            RequestRows =
            [
                Request(2, "Maria", "exclude", massType: "mingguan")
            ]
        };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Category == ScheduleWarningCategory.InfeasibleQuota);
        Assert.Contains(result.Warnings, w => w.Category == ScheduleWarningCategory.UnfilledSlot);

        // Hard exclusion must NEVER be violated
        Assert.All(result.WeeklyAssignments, w =>
        {
            Assert.Null(w.Lector1Name);
            Assert.Null(w.Lector2Name);
        });
    }

    [Fact]
    public void HeaderMapper_MapsChecklistExportHeadersDirectlyForModuleA()
    {
        string[] checklistHeaders = ["day", "date", "time", "lector", "present", "swap", "substituted", "empty", "notes"];
        HeaderMappingPlan plan = HeaderMapper.BuildPlan(checklistHeaders);

        Assert.Empty(plan.HeaderErrors);
        Assert.Empty(plan.MissingRequiredHeaders);
        Assert.Empty(plan.ExtraColumns);
        Assert.Equal(0, plan.FieldColumnIndices[CanonicalSlotField.Day]);
        Assert.Equal(1, plan.FieldColumnIndices[CanonicalSlotField.Date]);
        Assert.Equal(2, plan.FieldColumnIndices[CanonicalSlotField.Time]);
        Assert.Equal(3, plan.FieldColumnIndices[CanonicalSlotField.Lector]);
        Assert.Equal(4, plan.FieldColumnIndices[CanonicalSlotField.IsPresent]);
        Assert.Equal(5, plan.FieldColumnIndices[CanonicalSlotField.SwapWith]);
        Assert.Equal(6, plan.FieldColumnIndices[CanonicalSlotField.Substitute]);
        Assert.Equal(7, plan.FieldColumnIndices[CanonicalSlotField.EmptySlot]);
        Assert.Equal(8, plan.FieldColumnIndices[CanonicalSlotField.Notes]);
    }
}
