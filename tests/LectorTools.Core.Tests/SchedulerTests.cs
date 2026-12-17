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
        string? requestId = null,
        string? timePeriod = null,
        string? weeklyDay = null,
        string? specificDate = null) => new()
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
        TimePeriod = timePeriod,
        MassType = massType,
        WeeklyDay = weeklyDay,
        SpecificDate = specificDate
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

    [Fact]
    public void MassTimePeriodMapping_DefaultMappingMatchesParishSchedule_AndSupportsCustomConfiguration()
    {
        MassTimePeriodMapping mapping = MassTimePeriodMapping.Default;

        Assert.Equal(["05:30", "06:00"], mapping.GetTimes(MassType.Harian, MassTimePeriod.Pagi));
        Assert.Equal(["17:30"], mapping.GetTimes(MassType.Harian, MassTimePeriod.Sore));
        Assert.Equal(["07:00", "09:00"], mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Pagi));
        Assert.Equal(["16:30", "18:30"], mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Sore));

        // Verify isolated configurability (e.g., if Daily Mass evening time is later changed to 18:00)
        var customMapping = new MassTimePeriodMapping(
            new Dictionary<(MassType, MassTimePeriod), IReadOnlyList<string>>
            {
                [(MassType.Harian, MassTimePeriod.Pagi)] = ["05:30", "06:00"],
                [(MassType.Harian, MassTimePeriod.Sore)] = ["18:00"],
                [(MassType.Mingguan, MassTimePeriod.Pagi)] = ["07:00", "09:00"],
                [(MassType.Mingguan, MassTimePeriod.Sore)] = ["16:30", "18:30"]
            });

        Assert.True(customMapping.Matches(MassType.Harian, MassTimePeriod.Sore, "18:00"));
        Assert.False(customMapping.Matches(MassType.Harian, MassTimePeriod.Sore, "17:30"));
    }

    [Fact]
    public void TimePeriodMatching_HarianAndMingguanPagiSore_MatchesExpectedSlotsOnly()
    {
        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(config);

        var harianPagi = new LectorRequest
        {
            SourceRowNumber = 2,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Harian,
            TimePeriod = MassTimePeriod.Pagi
        };
        List<MassSlot> matchedHarianPagi = slots.Where(s => harianPagi.MatchesSlot(s)).ToList();
        Assert.Equal(12, matchedHarianPagi.Count); // Mon-Sat x (05:30, 06:00)
        Assert.All(matchedHarianPagi, s =>
        {
            Assert.Equal(MassType.Harian, s.MassType);
            Assert.Contains(s.Time, new[] { "05:30", "06:00" });
        });

        var harianSore = new LectorRequest
        {
            SourceRowNumber = 3,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Harian,
            TimePeriod = MassTimePeriod.Sore
        };
        List<MassSlot> matchedHarianSore = slots.Where(s => harianSore.MatchesSlot(s)).ToList();
        Assert.Equal(5, matchedHarianSore.Count); // Mon-Fri x 17:30
        Assert.All(matchedHarianSore, s =>
        {
            Assert.Equal(MassType.Harian, s.MassType);
            Assert.Equal("17:30", s.Time);
        });

        var mingguanPagi = new LectorRequest
        {
            SourceRowNumber = 4,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Mingguan,
            TimePeriod = MassTimePeriod.Pagi
        };
        List<MassSlot> matchedMingguanPagi = slots.Where(s => mingguanPagi.MatchesSlot(s)).ToList();
        Assert.Equal(2, matchedMingguanPagi.Count); // Sun 07:00, 09:00
        Assert.All(matchedMingguanPagi, s =>
        {
            Assert.Equal(MassType.Mingguan, s.MassType);
            Assert.Contains(s.Time, new[] { "07:00", "09:00" });
        });

        var mingguanSore = new LectorRequest
        {
            SourceRowNumber = 5,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Mingguan,
            TimePeriod = MassTimePeriod.Sore
        };
        List<MassSlot> matchedMingguanSore = slots.Where(s => mingguanSore.MatchesSlot(s)).ToList();
        Assert.Equal(4, matchedMingguanSore.Count); // Sat 16:30, 18:30 + Sun 16:30, 18:30
        Assert.All(matchedMingguanSore, s =>
        {
            Assert.Equal(MassType.Mingguan, s.MassType);
            Assert.Contains(s.Time, new[] { "16:30", "18:30" });
        });

        // Wildcard mass_type with pagi matches both Harian pagi (12) and Mingguan pagi (2) = 14 slots
        var anyPagi = new LectorRequest
        {
            SourceRowNumber = 6,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            TimePeriod = MassTimePeriod.Pagi
        };
        Assert.Equal(14, slots.Count(s => anyPagi.MatchesSlot(s)));
    }

    [Fact]
    public void Validator_TimePeriod_AcceptsCaseInsensitiveWhitespaceAndMorningAlias_AndRejectsUnknownValues()
    {
        var validBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "include", timePeriod: "  Pagi  "),
                Request(3, "Maria", "include", timePeriod: " MORNING "),
                Request(4, "Maria", "exclude", timePeriod: " SORE ")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid);
        Assert.Equal(3, valid.Requests.Count);
        Assert.Equal(MassTimePeriod.Pagi, valid.Requests[0].TimePeriod);
        Assert.Equal("Pagi", valid.Requests[0].RawTimePeriod);
        Assert.Equal(MassTimePeriod.Pagi, valid.Requests[1].TimePeriod);
        Assert.Equal("MORNING", valid.Requests[1].RawTimePeriod);
        Assert.Equal(MassTimePeriod.Sore, valid.Requests[2].TimePeriod);
        Assert.Equal("SORE", valid.Requests[2].RawTimePeriod);

        // Unrecognized values must fail validation instead of being silently ignored
        var invalidBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "include", timePeriod: "malam"),
                Request(3, "Maria", "exclude", timePeriod: "evening")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Equal(2, invalid.Errors.Count);
        Assert.All(invalid.Errors, e =>
        {
            Assert.Equal("Requests", e.SheetName);
            Assert.Equal("time_period", e.FieldName);
            Assert.Contains("pagi", e.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("sore", e.Message, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Validator_CombinedTimeAndTimePeriod_ValidatesConsistencyWithAndWithoutMassType()
    {
        var consistentBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                // Consistent with mass_type
                Request(2, "Maria", "include", time: "05:30", massType: "harian", timePeriod: "pagi"),
                Request(3, "Maria", "include", time: "17:30", massType: "harian", timePeriod: "sore"),
                Request(4, "Maria", "include", time: "09:00", massType: "mingguan", timePeriod: "morning"),
                Request(5, "Maria", "include", time: "18:30", massType: "mingguan", timePeriod: "sore"),
                // Consistent with wildcard mass_type (matches at least one MassType)
                Request(6, "Maria", "include", time: "07:00", timePeriod: "pagi"),
                Request(7, "Maria", "include", time: "17:30", timePeriod: "sore")
            ]
        };

        ScheduleValidationResult consistent = _validator.Validate(consistentBatch);
        Assert.True(consistent.IsValid);
        Assert.Equal(6, consistent.Requests.Count);

        // Conflicting combinations must produce clear validation errors
        var conflictingBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                // 17:30 is sore, not pagi
                Request(2, "Maria", "include", time: "17:30", massType: "harian", timePeriod: "pagi"),
                // 07:00 is mingguan pagi, not harian pagi
                Request(3, "Maria", "include", time: "07:00", massType: "harian", timePeriod: "pagi"),
                // 17:30 is harian sore, not mingguan sore
                Request(4, "Maria", "include", time: "17:30", massType: "mingguan", timePeriod: "sore"),
                // 18:30 is sore for mingguan, not pagi for any MassType
                Request(5, "Maria", "exclude", time: "18:30", timePeriod: "pagi")
            ]
        };

        ScheduleValidationResult conflicting = _validator.Validate(conflictingBatch);
        Assert.False(conflicting.IsValid);
        Assert.Equal(4, conflicting.Errors.Count);
        Assert.All(conflicting.Errors, e =>
        {
            Assert.Equal("Requests", e.SheetName);
            Assert.Equal("time_period", e.FieldName);
            Assert.Contains("Conflicting", e.Message, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Scheduler_TimePeriodIncludeAndExcludeRequests_EnforceExclusionsAndPreferMatchingPeriod()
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
                // Maria cannot serve any pagi Masses (neither Daily 05:30/06:00 nor Weekly 07:00/09:00)
                Request(2, "Maria", "exclude", timePeriod: "pagi", requestId: "REQ-EXCL-PAGI"),
                // Maria strongly prefers Daily sore (17:30)
                Request(3, "Maria", "include", priority: "10", massType: "harian", timePeriod: "sore", requestId: "REQ-INCL-SORE"),
                // Andi prefers Sunday morning (mingguan + morning alias)
                Request(4, "Andi", "include", priority: "10", dayOfWeek: "Minggu", massType: "mingguan", timePeriod: "morning", requestId: "REQ-ANDI-PAGI"),
                // Budi prefers exact time 05:30 (backward compatibility alongside time_period requests)
                Request(5, "Budi", "include", priority: "10", time: "05:30", massType: "harian", requestId: "REQ-BUDI-EXACT")
            ]
        };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(4, result.ValidatedRequests.Count);

        // Hard exclude on pagi: Maria must NEVER be assigned to 05:30, 06:00, 07:00, or 09:00
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Maria" && (a.Slot.Time == "05:30" || a.Slot.Time == "06:00"));
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Maria" || a.Lector2Name == "Maria") && (a.Slot.Time == "07:00" || a.Slot.Time == "09:00"));

        // Maria's high-priority harian sore include should assign her to 17:30 slots
        Assert.Contains(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.Time == "17:30");

        // Andi's mingguan morning alias include should assign him to Sunday 07:00 or 09:00
        Assert.Contains(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Andi" || a.Lector2Name == "Andi") &&
            a.Slot.DayOfWeek == DayOfWeek.Sunday &&
            (a.Slot.Time == "07:00" || a.Slot.Time == "09:00"));

        // Budi's exact-time 05:30 include continues to work
        Assert.Contains(result.DailyAssignments, a => a.LectorName == "Budi" && a.Slot.Time == "05:30");
    }

    [Fact]
    public void MatchesSlot_WeeklyDay_MatchesOnlyMingguanSaturdayOrSunday_AndBlankAllowsBoth()
    {
        // 2026-06-01 (Mon) to 2026-06-07 (Sun): 17 Daily + 6 Weekly (2 Sat + 4 Sun)
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        var sabtuMingguan = new LectorRequest
        {
            SourceRowNumber = 2,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Mingguan,
            WeeklyDay = WeeklyMassDay.Sabtu
        };
        List<MassSlot> matchedSabtu = slots.Where(s => sabtuMingguan.MatchesSlot(s)).ToList();
        Assert.Equal(2, matchedSabtu.Count);
        Assert.All(matchedSabtu, s =>
        {
            Assert.Equal(MassType.Mingguan, s.MassType);
            Assert.Equal(DayOfWeek.Saturday, s.DayOfWeek);
        });

        var mingguMingguan = new LectorRequest
        {
            SourceRowNumber = 3,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Mingguan,
            WeeklyDay = WeeklyMassDay.Minggu
        };
        List<MassSlot> matchedMinggu = slots.Where(s => mingguMingguan.MatchesSlot(s)).ToList();
        Assert.Equal(4, matchedMinggu.Count);
        Assert.All(matchedMinggu, s =>
        {
            Assert.Equal(MassType.Mingguan, s.MassType);
            Assert.Equal(DayOfWeek.Sunday, s.DayOfWeek);
        });

        // Empty weekly_day with mass_type = mingguan allows both Saturday and Sunday
        var anyWeeklyDay = new LectorRequest
        {
            SourceRowNumber = 4,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = MassType.Mingguan,
            WeeklyDay = null
        };
        List<MassSlot> matchedAnyWeekly = slots.Where(s => anyWeeklyDay.MatchesSlot(s)).ToList();
        Assert.Equal(6, matchedAnyWeekly.Count);
        Assert.Contains(matchedAnyWeekly, s => s.DayOfWeek == DayOfWeek.Saturday);
        Assert.Contains(matchedAnyWeekly, s => s.DayOfWeek == DayOfWeek.Sunday);

        // Even when mass_type is blank, weekly_day still only matches Weekly Mass (never Sat morning Daily Mass)
        var sabtuBlankMassType = new LectorRequest
        {
            SourceRowNumber = 5,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            MassType = null,
            WeeklyDay = WeeklyMassDay.Sabtu
        };
        List<MassSlot> matchedSabtuBlank = slots.Where(s => sabtuBlankMassType.MatchesSlot(s)).ToList();
        Assert.Equal(2, matchedSabtuBlank.Count);
        Assert.All(matchedSabtuBlank, s =>
        {
            Assert.Equal(MassType.Mingguan, s.MassType);
            Assert.Equal(DayOfWeek.Saturday, s.DayOfWeek);
        });
    }

    [Fact]
    public void Validator_WeeklyDay_AcceptsCaseInsensitiveWhitespace_RejectsUnsupportedValuesAndHarianConflict()
    {
        var validBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "include", massType: "mingguan", weeklyDay: "  Sabtu  "),
                Request(3, "Maria", "exclude", weeklyDay: " MINGGU ")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid);
        Assert.Equal(2, valid.Requests.Count);
        Assert.Equal(WeeklyMassDay.Sabtu, valid.Requests[0].WeeklyDay);
        Assert.Equal("Sabtu", valid.Requests[0].RawWeeklyDay);
        Assert.Equal(WeeklyMassDay.Minggu, valid.Requests[1].WeeklyDay);
        Assert.Equal("MINGGU", valid.Requests[1].RawWeeklyDay);

        // Unsupported values and weekly_day combined with mass_type = harian must be rejected
        var invalidBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "include", weeklyDay: "Senin"),
                Request(3, "Maria", "exclude", weeklyDay: "Friday"),
                Request(4, "Maria", "include", weeklyDay: "invalid"),
                Request(5, "Maria", "include", massType: "harian", weeklyDay: "Sabtu")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Equal(4, invalid.Errors.Count);
        Assert.All(invalid.Errors, e =>
        {
            Assert.Equal("Requests", e.SheetName);
            Assert.Equal("weekly_day", e.FieldName);
        });
        Assert.Contains("harian", invalid.Errors[3].Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Scheduler_WeeklyDayIncludeAndExcludeRequests_RespectSaturdayAndSundayPreferences()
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
                // Maria excludes Saturday Weekly Mass and prefers Sunday Weekly Mass
                Request(2, "Maria", "exclude", massType: "mingguan", weeklyDay: "Sabtu", requestId: "REQ-M-NO-SAT"),
                Request(3, "Maria", "include", priority: "10", massType: "mingguan", weeklyDay: "Minggu", requestId: "REQ-M-SUN"),
                // Andi excludes Sunday Weekly Mass and prefers Saturday Weekly Mass
                Request(4, "Andi", "exclude", massType: "mingguan", weeklyDay: "Minggu", requestId: "REQ-A-NO-SUN"),
                Request(5, "Andi", "include", priority: "10", massType: "mingguan", weeklyDay: "Sabtu", requestId: "REQ-A-SAT")
                // Budi has no weekly_day restriction (eligible for both Saturday and Sunday)
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);

        // Maria never on Saturday Weekly Mass, and assigned on Sunday Weekly Mass
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Sunday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));

        // Andi never on Sunday Weekly Mass, and assigned on Saturday Weekly Mass
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Sunday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
    }

    [Fact]
    public void MatchesSlot_AndScheduler_SpecificDate_IncludeAndExcludeForDailyAndWeeklyMasses()
    {
        var wednesday = new DateOnly(2026, 6, 3);
        var saturday = new DateOnly(2026, 6, 6);
        var sunday = new DateOnly(2026, 6, 7);

        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        // Exact date on Wednesday matches only Wednesday Daily Mass slots (3)
        var wedReq = new LectorRequest
        {
            SourceRowNumber = 2,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            SpecificDate = wednesday
        };
        List<MassSlot> wedMatches = slots.Where(s => wedReq.MatchesSlot(s)).ToList();
        Assert.Equal(3, wedMatches.Count);
        Assert.All(wedMatches, s =>
        {
            Assert.Equal(wednesday, s.Date);
            Assert.Equal(MassType.Harian, s.MassType);
        });

        // Exact date on Saturday with blank mass_type matches both Sat Daily (2) and Sat Weekly (2) = 4 slots
        var satReq = new LectorRequest
        {
            SourceRowNumber = 3,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            SpecificDate = saturday
        };
        Assert.Equal(4, slots.Count(s => satReq.MatchesSlot(s)));

        // End-to-end scheduling: specific_date include & exclude for both Daily and Weekly Masses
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
                // Maria excluded from all slots on Wednesday 2026-06-03 (Daily)
                Request(2, "Maria", "exclude", specificDate: "2026-06-03"),
                // Maria strongly prefers Sunday 2026-06-07 (Weekly)
                Request(3, "Maria", "include", priority: "10", massType: "mingguan", specificDate: "2026-06-07"),
                // Andi excluded from Sunday 2026-06-07 (Weekly)
                Request(4, "Andi", "exclude", massType: "mingguan", specificDate: "2026-06-07"),
                // Andi strongly prefers Wednesday 2026-06-03 Daily Mass
                Request(5, "Andi", "include", priority: "10", massType: "harian", specificDate: "2026-06-03")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);

        Assert.DoesNotContain(result.DailyAssignments, a => a.Slot.Date == wednesday && a.LectorName == "Maria");
        Assert.Contains(result.WeeklyAssignments, a => a.Slot.Date == sunday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.DoesNotContain(result.WeeklyAssignments, a => a.Slot.Date == sunday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
        Assert.Contains(result.DailyAssignments, a => a.Slot.Date == wednesday && a.LectorName == "Andi");
    }

    [Fact]
    public void Validator_SpecificDate_ValidatesFormatAndDateRangeConsistency()
    {
        var validBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                // Inside [date_start, date_end]
                Request(2, "Maria", "include", dateStart: "2026-06-01", dateEnd: "2026-06-15", specificDate: "2026-06-07"),
                // Equal to boundary date_start
                Request(3, "Maria", "include", dateStart: "2026-06-01", dateEnd: "2026-06-15", specificDate: "2026-06-01"),
                // Equal to boundary date_end
                Request(4, "Maria", "include", dateStart: "2026-06-01", dateEnd: "2026-06-15", specificDate: "2026-06-15"),
                // With date_start only
                Request(5, "Maria", "include", dateStart: "2026-06-05", specificDate: "2026-06-10"),
                // With date_end only
                Request(6, "Maria", "include", dateEnd: "2026-06-10", specificDate: "2026-06-05")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid);
        Assert.Equal(5, valid.Requests.Count);
        Assert.Equal(new DateOnly(2026, 6, 7), valid.Requests[0].SpecificDate);

        // Malformed dates and out-of-range combinations must fail validation
        var invalidBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "include", specificDate: "not-a-date"),
                Request(3, "Maria", "exclude", specificDate: "2026-02-30"),
                Request(4, "Maria", "include", dateStart: "2026-06-05", dateEnd: "2026-06-15", specificDate: "2026-06-04"),
                Request(5, "Maria", "include", dateStart: "2026-06-05", dateEnd: "2026-06-15", specificDate: "2026-06-16"),
                Request(6, "Maria", "include", dateStart: "2026-06-10", specificDate: "2026-06-09"),
                Request(7, "Maria", "include", dateEnd: "2026-06-10", specificDate: "2026-06-11")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Equal(6, invalid.Errors.Count);
        Assert.All(invalid.Errors, e =>
        {
            Assert.Equal("Requests", e.SheetName);
            Assert.Equal("specific_date", e.FieldName);
        });
    }

    [Fact]
    public void MatchesSlot_CombinedSpecificDateAndWeeklyDay_EvaluatesConjunction()
    {
        var saturday = new DateOnly(2026, 6, 6);
        var sunday = new DateOnly(2026, 6, 7);
        var wednesday = new DateOnly(2026, 6, 3);

        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        // Saturday specific_date + weekly_day = Sabtu => matches Saturday Weekly Mass on that date (2 slots)
        var satMatch = new LectorRequest
        {
            SourceRowNumber = 2,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            WeeklyDay = WeeklyMassDay.Sabtu,
            SpecificDate = saturday
        };
        List<MassSlot> satSlots = slots.Where(s => satMatch.MatchesSlot(s)).ToList();
        Assert.Equal(2, satSlots.Count);
        Assert.All(satSlots, s =>
        {
            Assert.Equal(saturday, s.Date);
            Assert.Equal(MassType.Mingguan, s.MassType);
        });

        // Sunday specific_date + weekly_day = Sabtu => conjunction matches 0 slots
        var mismatch = new LectorRequest
        {
            SourceRowNumber = 3,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            WeeklyDay = WeeklyMassDay.Sabtu,
            SpecificDate = sunday
        };
        Assert.DoesNotContain(slots, s => mismatch.MatchesSlot(s));

        // Weekday specific_date + weekly_day = Minggu => conjunction matches 0 slots
        var weekdayMismatch = new LectorRequest
        {
            SourceRowNumber = 4,
            LectorId = 1,
            LectorName = "Maria",
            Mode = RequestMode.Include,
            Priority = 1,
            WeeklyDay = WeeklyMassDay.Minggu,
            SpecificDate = wednesday
        };
        Assert.DoesNotContain(slots, s => weekdayMismatch.MatchesSlot(s));
    }

    [Fact]
    public void GeneralAvailability_HarianAndMingguan_PagiSoreKapanSajaCombinedAndRedundant_MatchExpectedSlots()
    {
        IReadOnlyList<MassSlot> slots = MassSlotGenerator.GenerateSlots(
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));
        List<MassSlot> daily = slots.Where(s => s.MassType == MassType.Harian).ToList();
        List<MassSlot> weekly = slots.Where(s => s.MassType == MassType.Mingguan).ToList();

        // Pagi only (Harian: 05:30, 06:00; Mingguan: 07:00, 09:00)
        var pagiOnly = new LectorGeneralAvailability
        {
            HasAvailabilityData = true,
            HarianPagi = true,
            MingguanPagi = true
        };
        Assert.Equal(12, daily.Count(s => pagiOnly.IsAvailableForSlot(s))); // 6 days * 2 morning daily masses
        Assert.DoesNotContain(daily, s => s.Time == "17:30" && pagiOnly.IsAvailableForSlot(s));
        Assert.Equal(2, weekly.Count(s => pagiOnly.IsAvailableForSlot(s))); // Sun 07:00, 09:00
        Assert.All(weekly.Where(s => pagiOnly.IsAvailableForSlot(s)), s => Assert.True(s.Time is "07:00" or "09:00"));

        // Sore only (Harian: 17:30; Mingguan: 16:30, 18:30)
        var soreOnly = new LectorGeneralAvailability
        {
            HasAvailabilityData = true,
            HarianSore = true,
            MingguanSore = true
        };
        Assert.Equal(5, daily.Count(s => soreOnly.IsAvailableForSlot(s))); // Mon-Fri 17:30
        Assert.Equal(4, weekly.Count(s => soreOnly.IsAvailableForSlot(s))); // Sat & Sun 16:30, 18:30

        // Combined Pagi + Sore == all slots
        var combined = new LectorGeneralAvailability
        {
            HasAvailabilityData = true,
            HarianPagi = true,
            HarianSore = true,
            MingguanPagi = true,
            MingguanSore = true
        };
        Assert.Equal(daily.Count, daily.Count(s => combined.IsAvailableForSlot(s)));
        Assert.Equal(weekly.Count, weekly.Count(s => combined.IsAvailableForSlot(s)));

        // Kapan Saja + redundant individual period flags == all slots (no error)
        var redundantKapanSaja = new LectorGeneralAvailability
        {
            HasAvailabilityData = true,
            HarianPagi = true,
            HarianKapanSaja = true,
            MingguanSore = true,
            MingguanKapanSaja = true
        };
        Assert.Equal(daily.Count, daily.Count(s => redundantKapanSaja.IsAvailableForSlot(s)));
        Assert.Equal(weekly.Count, weekly.Count(s => redundantKapanSaja.IsAvailableForSlot(s)));
    }

    [Fact]
    public void Validator_EmptyAvailabilitySelections_RejectsEligibleLectors_AndAllowsExcusedBlankMingguanAndUnexcusedBlankAll()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                // Row 2: Attended missing BOTH Harian & Mingguan -> error
                new() { SourceRowNumber = 2, Name = "Attended Empty", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak" },
                // Row 3: Attended missing Mingguan only -> error
                new() { SourceRowNumber = 3, Name = "Attended No Mingguan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianPagi = "Ya" },
                // Row 4: Attended missing Harian only -> error
                new() { SourceRowNumber = 4, Name = "Attended No Harian", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", MingguanSore = "Ya" },
                // Row 5: Excused missing Harian -> error
                new() { SourceRowNumber = 5, Name = "Excused No Harian", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya" },
                // Row 6: Excused with Harian only (blank Mingguan) -> VALID
                new() { SourceRowNumber = 6, Name = "Excused Valid", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya", HarianSore = "Ya" },
                // Row 7: Unexcused with all blank -> VALID
                new() { SourceRowNumber = 7, Name = "Unexcused Valid", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Tidak" }
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);
        Assert.False(result.IsValid);
        Assert.Equal(4, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 2 && e.Message.Contains("Attended Empty"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 3 && e.Message.Contains("Weekly Mass"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 4 && e.Message.Contains("Daily Mass"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 5 && e.Message.Contains("Excused No Harian"));
        Assert.DoesNotContain(result.Errors, e => e.SourceRowNumber is 6 or 7);
    }

    [Fact]
    public void Validator_GeneralAvailability_AcceptsIndonesianAndEnglishBooleans_AndRejectsInvalidTokens()
    {
        var validBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianPagi = "Yes",
                    HarianSore = "No",
                    HarianKapanSaja = "Tidak",
                    MingguanPagi = "true",
                    MingguanSore = "false",
                    MingguanKapanSaja = "Ya", // Redundant with MingguanPagi = true -> still valid
                    HasSpecificRequest = "Tidak"
                }
            ]
        };

        ScheduleValidationResult validResult = _validator.Validate(validBatch);
        Assert.True(validResult.IsValid);
        Assert.Empty(validResult.Warnings);
        LectorProfile maria = Assert.Single(validResult.Lectors);
        Assert.True(maria.GeneralAvailability.IsHarianPagiAvailable);
        Assert.False(maria.GeneralAvailability.IsHarianSoreAvailable);
        Assert.True(maria.GeneralAvailability.IsMingguanPagiAvailable);
        Assert.True(maria.GeneralAvailability.IsMingguanSoreAvailable);

        var invalidBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Andi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianPagi = "kadang",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "mungkin"
                }
            ]
        };

        ScheduleValidationResult invalidResult = _validator.Validate(invalidBatch);
        Assert.False(invalidResult.IsValid);
        Assert.Contains(invalidResult.Errors, e => e.FieldName == "harian_pagi");
        Assert.Contains(invalidResult.Errors, e => e.FieldName == "has_specific_request");
    }

    [Fact]
    public void Scheduler_GeneralAvailability_EnforcesHardUnavailability_AndInteractsCleanlyWithSpecificIncludeAndExclude()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                // Maria: Harian Pagi ONLY, Mingguan Pagi ONLY, has specific request
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianPagi = "Ya",
                    MingguanPagi = "Ya",
                    HasSpecificRequest = "Ya"
                },
                // Andi: Harian Kapan Saja, Mingguan Kapan Saja
                new()
                {
                    SourceRowNumber = 3,
                    Name = "Andi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                },
                // Budi: Harian Sore ONLY, Mingguan Sore ONLY
                new()
                {
                    SourceRowNumber = 4,
                    Name = "Budi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianSore = "Ya",
                    MingguanSore = "Ya",
                    HasSpecificRequest = "Tidak"
                }
            ],
            RequestRows =
            [
                // Maria prefers Minggu 07:00 (within her Mingguan Pagi general availability)
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Maria",
                    RequestMode = "include",
                    MassType = "mingguan",
                    TimePeriod = "pagi",
                    WeeklyDay = "Minggu",
                    Priority = "5",
                    Notes = "Prefer Minggu pagi"
                },
                // Maria also excludes 2026-06-01 (further restricts eligible slots)
                new()
                {
                    SourceRowNumber = 3,
                    LectorName = "Maria",
                    RequestMode = "exclude",
                    SpecificDate = "2026-06-01",
                    Notes = "Tidak bisa Senin 1 Juni"
                }
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.ValidatedLectors.Count);

        // Maria NEVER assigned to Harian Sore (17:30) or Mingguan Sore (16:30, 18:30) or excluded 2026-06-01
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.Time == "17:30");
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.Date == new DateOnly(2026, 6, 1));
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Maria" || a.Lector2Name == "Maria") && (a.Slot.Time is "16:30" or "18:30"));

        // Budi NEVER assigned to Harian Pagi (05:30, 06:00) or Mingguan Pagi (07:00, 09:00)
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Budi" && a.Slot.Time is "05:30" or "06:00");
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Budi" || a.Lector2Name == "Budi") && (a.Slot.Time is "07:00" or "09:00"));
    }

    [Fact]
    public void Validator_SpecificIncludeOutsideGeneralAvailability_EmitsAvailabilityConflictWarning_AndNeverOverridesGeneralUnavailability()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianPagi = "Ya",
                    HarianSore = "Tidak",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                },
                new()
                {
                    SourceRowNumber = 3,
                    Name = "Andi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                }
            ],
            RequestRows =
            [
                // Conflicts with Maria's General Availability (harian_sore = Tidak)
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Maria",
                    RequestMode = "include",
                    MassType = "harian",
                    TimePeriod = "sore",
                    Priority = "10",
                    Notes = "Konflik dengan kesanggupan umum"
                }
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.AvailabilityConflict &&
            w.Message.Contains("Maria") &&
            w.Message.Contains("harian sore"));

        // General availability still takes precedence: Maria is NEVER assigned to 17:30
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Maria" && a.Slot.Time == "17:30");
    }

    [Fact]
    public void Validator_HasSpecificRequestFlag_DetectsIncompleteEntriesAndFlagMismatches_AndPreservesNotes()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                // Flagged Ya, but 0 rows in Specific Requests -> IncompleteSpecificRequest warning
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                },
                // Flagged Tidak, but HAS a row in Specific Requests -> SpecificRequestFlagMismatch warning
                new()
                {
                    SourceRowNumber = 3,
                    Name = "Andi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                }
            ],
            RequestRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Andi",
                    RequestMode = "exclude",
                    DateStart = "2026-06-02",
                    DateEnd = "2026-06-03",
                    Notes = "  Dinas luar kota  "
                }
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.IncompleteSpecificRequest &&
            w.Message.Contains("Maria"));
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.SpecificRequestFlagMismatch &&
            w.Message.Contains("Andi"));

        LectorRequest req = Assert.Single(result.Requests);
        Assert.Equal("Dinas luar kota", req.Notes);
    }

    [Fact]
    public void Scheduler_MultipleSpecificRequestsPerLector_CombiningSpecificDateDateRangeWeeklyDayDayOfWeekTimePeriodAndNotes()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                },
                new()
                {
                    SourceRowNumber = 3,
                    Name = "Andi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                },
                new()
                {
                    SourceRowNumber = 4,
                    Name = "Budi",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                }
            ],
            RequestRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Maria",
                    RequestMode = "exclude",
                    DateStart = "2026-06-01",
                    DateEnd = "2026-06-02",
                    Notes = "Cuti kerja"
                },
                new()
                {
                    SourceRowNumber = 3,
                    LectorName = "Maria",
                    RequestMode = "exclude",
                    MassType = "mingguan",
                    WeeklyDay = "Sabtu",
                    Notes = "Tidak bisa Sabtu sore"
                },
                new()
                {
                    SourceRowNumber = 4,
                    LectorName = "Maria",
                    RequestMode = "include",
                    MassType = "harian",
                    DayOfWeek = "Rabu",
                    TimePeriod = "sore",
                    SpecificDate = "2026-06-03",
                    Priority = "9",
                    Notes = "Bisa khusus Rabu 3 Juni sore"
                }
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.ValidatedRequests.Count);
        Assert.Equal("Cuti kerja", result.ValidatedRequests[0].Notes);
        Assert.Equal("Bisa khusus Rabu 3 Juni sore", result.ValidatedRequests[2].Notes);

        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.Date <= new DateOnly(2026, 6, 2));
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Maria" || a.Lector2Name == "Maria") && a.Slot.DayOfWeek == DayOfWeek.Saturday);
        Assert.Contains(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.Date == new DateOnly(2026, 6, 3) && a.Slot.Time == "17:30");
    }

    [Fact]
    public void Validator_UnfilledAutoPopulatedPlaceholderRow_EmitsIncompleteWarningInsteadOfMissingRequestModeError_WhilePartialRowStillErrors()
    {
        var unfilledBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                }
            ],
            RequestRows =
            [
                // Auto-populated Column A only; all detail columns B..M are blank
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Maria"
                }
            ]
        };

        ScheduleValidationResult unfilledResult = _validator.Validate(unfilledBatch);
        Assert.True(unfilledResult.IsValid);
        Assert.Empty(unfilledResult.Errors);
        Assert.Empty(unfilledResult.Requests);
        Assert.Contains(unfilledResult.Warnings, w =>
            w.Category == ScheduleWarningCategory.IncompleteSpecificRequest &&
            w.Message.Contains("Maria"));

        // Partially filled row (specific_date populated, but request_mode missing) MUST still report error
        var partialBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows = unfilledBatch.LectorRows,
            RequestRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Maria",
                    SpecificDate = "2026-06-07"
                }
            ]
        };

        ScheduleValidationResult partialResult = _validator.Validate(partialBatch);
        Assert.False(partialResult.IsValid);
        Assert.Contains(partialResult.Errors, e =>
            e.SourceRowNumber == 2 &&
            e.FieldName == "request_mode" &&
            e.Message.Contains("Missing required 'request_mode'"));
    }

    [Fact]
    public void Validator_TimePeriodAndExactTimeConsistency_AcceptsValidPairs_AndRejectsHarianSore1630Discrepancy()
    {
        var validBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                }
            ],
            RequestRows =
            [
                new() { SourceRowNumber = 2, LectorName = "Maria", RequestMode = "include", MassType = "harian", TimePeriod = "pagi", Time = "06:00", Priority = "4" },
                new() { SourceRowNumber = 3, LectorName = "Maria", RequestMode = "include", MassType = "harian", TimePeriod = "sore", Time = "17:30", Priority = "3" },
                new() { SourceRowNumber = 4, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", TimePeriod = "sore", Time = "16:30", Priority = "3" },
                new() { SourceRowNumber = 5, LectorName = "Maria", RequestMode = "exclude", MassType = "mingguan", Time = "18:30" }
            ]
        };

        ScheduleValidationResult validResult = _validator.Validate(validBatch);
        Assert.True(validResult.IsValid);
        Assert.Equal(4, validResult.Requests.Count);
        Assert.Equal("06:00", validResult.Requests[0].Time);
        Assert.Equal("17:30", validResult.Requests[1].Time);
        Assert.Equal("16:30", validResult.Requests[2].Time);
        Assert.Equal("18:30", validResult.Requests[3].Time);

        // Explicitly reject harian + sore + 16:30 (Daily Mass evening is 17:30, not 16:30)
        var conflictBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows = validBatch.LectorRows,
            RequestRows =
            [
                new() { SourceRowNumber = 2, LectorName = "Maria", RequestMode = "include", MassType = "harian", TimePeriod = "sore", Time = "16:30" },
                new() { SourceRowNumber = 3, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", TimePeriod = "pagi", Time = "18:30" }
            ]
        };

        ScheduleValidationResult conflictResult = _validator.Validate(conflictBatch);
        Assert.False(conflictResult.IsValid);
        Assert.Equal(2, conflictResult.Errors.Count);
        Assert.Contains(conflictResult.Errors, e => e.SourceRowNumber == 2 && e.FieldName == "time_period" && e.Message.Contains("17:30"));
        Assert.Contains(conflictResult.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "time_period" && e.Message.Contains("07:00"));
    }

    [Fact]
    public void Validator_DayOfWeek_AcceptsAllSevenIndonesianAndEnglishDays_AndPriorityAliases()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                }
            ],
            RequestRows =
            [
                new() { SourceRowNumber = 2, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Senin", Priority = "normal" },
                new() { SourceRowNumber = 3, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = " selasa ", Priority = "HIGH" },
                new() { SourceRowNumber = 4, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "RABU" },
                new() { SourceRowNumber = 5, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Kamis" },
                new() { SourceRowNumber = 6, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Jumat" },
                new() { SourceRowNumber = 7, LectorName = "Maria", RequestMode = "include", MassType = "harian", DayOfWeek = "Sabtu", TimePeriod = "pagi", Priority = "high" },
                new() { SourceRowNumber = 8, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Sabtu", TimePeriod = "sore" },
                new() { SourceRowNumber = 9, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Minggu", Priority = "normal" },
                new() { SourceRowNumber = 10, LectorName = "Maria", RequestMode = "exclude", DayOfWeek = "Thursday" }
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.FormattedMessage)));
        Assert.Equal(9, result.Requests.Count);
        Assert.Equal(DayOfWeek.Monday, result.Requests[0].DayOfWeek);
        Assert.Equal(1, result.Requests[0].Priority);
        Assert.Equal(DayOfWeek.Tuesday, result.Requests[1].DayOfWeek);
        Assert.Equal(3, result.Requests[1].Priority);
        Assert.Equal(DayOfWeek.Wednesday, result.Requests[2].DayOfWeek);
        Assert.Equal(DayOfWeek.Thursday, result.Requests[3].DayOfWeek);
        Assert.Equal(DayOfWeek.Friday, result.Requests[4].DayOfWeek);
        Assert.Equal(DayOfWeek.Saturday, result.Requests[5].DayOfWeek);
        Assert.Equal(DayOfWeek.Saturday, result.Requests[6].DayOfWeek);
        Assert.Equal(DayOfWeek.Sunday, result.Requests[7].DayOfWeek);
        Assert.Equal(DayOfWeek.Thursday, result.Requests[8].DayOfWeek);
    }

    [Fact]
    public void Validator_DayOfWeekImpossibleCombinations_RejectsZeroSlotMassTypeTimeAndSpecificDateMismatches()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                new()
                {
                    SourceRowNumber = 2,
                    Name = "Maria",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Ya"
                }
            ],
            RequestRows =
            [
                // Row 2: mingguan on Senin (Weekly Mass only on Sabtu/Minggu)
                new() { SourceRowNumber = 2, LectorName = "Maria", RequestMode = "exclude", MassType = "mingguan", DayOfWeek = "Senin" },
                // Row 3: mingguan on Jumat
                new() { SourceRowNumber = 3, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Jumat" },
                // Row 4: harian on Minggu (Daily Mass only on Senin..Sabtu)
                new() { SourceRowNumber = 4, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Minggu" },
                // Row 5: mingguan + Sabtu + pagi (Saturday Weekly Mass only has 16:30, 18:30)
                new() { SourceRowNumber = 5, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Sabtu", TimePeriod = "pagi" },
                // Row 6: harian + Sabtu + sore (Saturday Daily Mass only has 05:30, 06:00)
                new() { SourceRowNumber = 6, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Sabtu", TimePeriod = "sore" },
                // Row 7: harian + Sabtu + 17:30 (no 17:30 Daily Mass on Saturday)
                new() { SourceRowNumber = 7, LectorName = "Maria", RequestMode = "include", MassType = "harian", DayOfWeek = "Sabtu", Time = "17:30" },
                // Row 8: mingguan + Sabtu + 07:00 (07:00 is Sunday Weekly Mass only)
                new() { SourceRowNumber = 8, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Sabtu", Time = "07:00" },
                // Row 9: specific_date (2026-06-07 is Sunday) conflicts with day_of_week = Senin
                new() { SourceRowNumber = 9, LectorName = "Maria", RequestMode = "exclude", DayOfWeek = "Senin", SpecificDate = "2026-06-07" }
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);
        Assert.False(result.IsValid);
        Assert.Equal(8, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 2 && e.FieldName == "day_of_week" && e.Message.Contains("Sabtu and Minggu"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "day_of_week" && e.Message.Contains("Sabtu and Minggu"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 4 && e.FieldName == "day_of_week" && e.Message.Contains("Senin through Sabtu"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 5 && e.FieldName == "time_period" && e.Message.Contains("16:30, 18:30"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 6 && e.FieldName == "time_period" && e.Message.Contains("05:30, 06:00"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 7 && e.FieldName == "time" && e.Message.Contains("05:30, 06:00"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 8 && e.FieldName == "time" && e.Message.Contains("16:30, 18:30"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 9 && e.FieldName == "day_of_week" && e.Message.Contains("2026-06-07") && e.Message.Contains("Minggu"));
    }

    [Fact]
    public void Scheduler_DayOfWeekDailyAndWeeklyRequests_EnforcesMonThuExclusionsAndSatSunWeeklyRules()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            RequestsSheetDisplayName = "Specific Requests",
            LectorRows =
            [
                new() { SourceRowNumber = 2, Name = "Maria", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Ya" },
                new() { SourceRowNumber = 3, Name = "Andi", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Ya" },
                new() { SourceRowNumber = 4, Name = "Budi", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Tidak" }
            ],
            RequestRows =
            [
                // Maria excludes Monday & Thursday Daily Mass, excludes Saturday Weekly Mass, prefers Sunday Weekly Mass
                new() { SourceRowNumber = 2, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Senin" },
                new() { SourceRowNumber = 3, LectorName = "Maria", RequestMode = "exclude", MassType = "harian", DayOfWeek = "Kamis" },
                new() { SourceRowNumber = 4, LectorName = "Maria", RequestMode = "exclude", MassType = "mingguan", DayOfWeek = "Sabtu" },
                new() { SourceRowNumber = 5, LectorName = "Maria", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Minggu", Priority = "high" },
                // Andi prefers Saturday Daily Mass (morning) and Saturday Weekly Mass
                new() { SourceRowNumber = 6, LectorName = "Andi", RequestMode = "include", MassType = "harian", DayOfWeek = "Sabtu", Priority = "high" },
                new() { SourceRowNumber = 7, LectorName = "Andi", RequestMode = "include", MassType = "mingguan", DayOfWeek = "Sabtu", Priority = "high" }
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);

        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.DayOfWeek == DayOfWeek.Monday);
        Assert.DoesNotContain(result.DailyAssignments, a =>
            a.LectorName == "Maria" && a.Slot.DayOfWeek == DayOfWeek.Thursday);
        Assert.DoesNotContain(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Sunday && (a.Lector1Name == "Maria" || a.Lector2Name == "Maria"));
        Assert.Contains(result.DailyAssignments, a =>
            a.LectorName == "Andi" && a.Slot.DayOfWeek == DayOfWeek.Saturday);
        Assert.Contains(result.WeeklyAssignments, a =>
            a.Slot.DayOfWeek == DayOfWeek.Saturday && (a.Lector1Name == "Andi" || a.Lector2Name == "Andi"));
    }

    [Fact]
    public void Validator_LegacyWeeklyDayBackwardCompatibility_MapsIntoDayOfWeek_AndRejectsConflictingPair()
    {
        var compatibleBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                // Legacy weekly_day only -> mapped into unified DayOfWeek
                Request(2, "Maria", "exclude", massType: "mingguan", weeklyDay: "Sabtu"),
                // Both day_of_week and weekly_day agreeing -> accepted cleanly
                Request(3, "Maria", "include", massType: "mingguan", dayOfWeek: "Minggu", weeklyDay: "Minggu")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(compatibleBatch);
        Assert.True(valid.IsValid, string.Join("; ", valid.Errors.Select(e => e.FormattedMessage)));
        Assert.Equal(2, valid.Requests.Count);
        Assert.Equal(DayOfWeek.Saturday, valid.Requests[0].DayOfWeek);
        Assert.Equal(WeeklyMassDay.Sabtu, valid.Requests[0].WeeklyDay);
        Assert.Equal(DayOfWeek.Sunday, valid.Requests[1].DayOfWeek);
        Assert.Equal(WeeklyMassDay.Minggu, valid.Requests[1].WeeklyDay);

        // Conflicting day_of_week and weekly_day on the same row -> clear validation error
        var conflictBatch = new ScheduleInputBatch
        {
            LectorRows = [Lector(2, "Maria", "true", "false")],
            RequestRows =
            [
                Request(2, "Maria", "exclude", massType: "mingguan", dayOfWeek: "Minggu", weeklyDay: "Sabtu")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(conflictBatch);
        Assert.False(invalid.IsValid);
        ScheduleValidationError err = Assert.Single(invalid.Errors);
        Assert.Equal("day_of_week", err.FieldName);
        Assert.Contains("Conflicting 'day_of_week'", err.Message);
        Assert.Contains("weekly_day", err.Message);
    }

    [Fact]
    public void Validator_MonthlyMeetingAttendanceDefaults_BlankDefaultsToTidak_PreservesExplicitValues_AndRejectsInvalidTokens()
    {
        var validBatch = new ScheduleInputBatch
        {
            LectorRows =
            [
                // Both empty/null -> Tidak / Tidak (Unexcused)
                Lector(2, "Dedi", null, null),
                // Both whitespace -> Tidak / Tidak (Unexcused)
                Lector(3, "Eka", "   ", "\t "),
                // Only attended empty, excused = Ya -> Tidak / Ya (Excused)
                Lector(4, "Siti", "", "Ya"),
                // Only excused empty, attended = Ya -> Ya / Tidak (Attended)
                Lector(5, "Maria", "Ya", "   "),
                // Explicit Indonesian Ya / Tidak
                Lector(6, "Budi", "  yA ", " tIdAk  "),
                // Explicit English Yes / No with whitespace and mixed casing
                Lector(7, "Andi", "  YeS ", "  nO "),
                // Explicit Boolean true / false with whitespace and mixed casing
                Lector(8, "Rina", " fAlSe ", " TrUe ")
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid, string.Join("; ", valid.Errors.Select(e => e.FormattedMessage)));
        Assert.Equal(7, valid.Lectors.Count);

        LectorProfile dedi = valid.Lectors.Single(l => l.Name == "Dedi");
        Assert.False(dedi.AttendedMonthlyMeeting);
        Assert.False(dedi.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Unexcused, dedi.Eligibility);
        Assert.Equal(0, dedi.MinHarian);
        Assert.Equal(0, dedi.MaxHarian);
        Assert.Equal(0, dedi.MinMingguan);
        Assert.Equal(0, dedi.MaxMingguan);

        LectorProfile eka = valid.Lectors.Single(l => l.Name == "Eka");
        Assert.False(eka.AttendedMonthlyMeeting);
        Assert.False(eka.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Unexcused, eka.Eligibility);

        LectorProfile siti = valid.Lectors.Single(l => l.Name == "Siti");
        Assert.False(siti.AttendedMonthlyMeeting);
        Assert.True(siti.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Excused, siti.Eligibility);
        Assert.Equal(0, siti.MinHarian);
        Assert.Equal(1, siti.MaxHarian);
        Assert.Equal(0, siti.MinMingguan);
        Assert.Equal(0, siti.MaxMingguan);

        LectorProfile maria = valid.Lectors.Single(l => l.Name == "Maria");
        Assert.True(maria.AttendedMonthlyMeeting);
        Assert.False(maria.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Attended, maria.Eligibility);
        Assert.Equal(1, maria.MinHarian);
        Assert.Null(maria.MaxHarian);
        Assert.Equal(1, maria.MinMingguan);
        Assert.Null(maria.MaxMingguan);

        LectorProfile budi = valid.Lectors.Single(l => l.Name == "Budi");
        Assert.True(budi.AttendedMonthlyMeeting);
        Assert.False(budi.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Attended, budi.Eligibility);

        LectorProfile andi = valid.Lectors.Single(l => l.Name == "Andi");
        Assert.True(andi.AttendedMonthlyMeeting);
        Assert.False(andi.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Attended, andi.Eligibility);

        LectorProfile rina = valid.Lectors.Single(l => l.Name == "Rina");
        Assert.False(rina.AttendedMonthlyMeeting);
        Assert.True(rina.ExcusedMonthlyMeeting);
        Assert.Equal(LectorAttendanceEligibility.Excused, rina.Eligibility);

        // Invalid non-empty values and Ya / Ya combination must still be rejected clearly
        var invalidBatch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "BadAttended", "maybe", ""),
                Lector(3, "BadExcused", "", "izin"),
                Lector(4, "BothYa", "Ya", "Ya")
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Equal(3, invalid.Errors.Count);
        Assert.Contains(invalid.Errors, e =>
            e.SourceRowNumber == 2 &&
            e.FieldName == "attended_monthly_meeting" &&
            e.Message.Contains("Invalid 'attended_monthly_meeting'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(invalid.Errors, e =>
            e.SourceRowNumber == 3 &&
            e.FieldName == "excused_monthly_meeting" &&
            e.Message.Contains("Invalid 'excused_monthly_meeting'", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(invalid.Errors, e =>
            e.SourceRowNumber == 4 &&
            e.FieldName == "attended_monthly_meeting" &&
            e.Message.Contains("cannot both be true", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Generator_MonthlyMeetingDefaults_PreserveExactEligibilityQuotasEndToEnd()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                // Attended with blank excused -> normal eligibility & min 1 Harian + min 1 Mingguan
                Lector(2, "Maria", "Ya", null),
                Lector(3, "Andi", "Yes", "  "),
                // Excused with blank attended -> max 1 Harian, 0 Mingguan
                Lector(4, "Siti", null, "Ya"),
                // Both blank -> Unexcused -> 0 duties (identical to Tidak / Tidak)
                Lector(5, "Dedi", null, ""),
                // Explicit Tidak / Tidak -> Unexcused -> 0 duties
                Lector(6, "Tono", "Tidak", "Tidak")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));

        LectorDutySummary maria = result.LectorSummaries.Single(s => s.LectorName == "Maria");
        Assert.Equal(LectorAttendanceEligibility.Attended, maria.Eligibility);
        Assert.True(maria.DailyDuties >= 1);
        Assert.True(maria.WeeklyDuties >= 1);

        LectorDutySummary andi = result.LectorSummaries.Single(s => s.LectorName == "Andi");
        Assert.Equal(LectorAttendanceEligibility.Attended, andi.Eligibility);
        Assert.True(andi.DailyDuties >= 1);
        Assert.True(andi.WeeklyDuties >= 1);

        LectorDutySummary siti = result.LectorSummaries.Single(s => s.LectorName == "Siti");
        Assert.Equal(LectorAttendanceEligibility.Excused, siti.Eligibility);
        Assert.InRange(siti.DailyDuties, 0, 1);
        Assert.Equal(0, siti.WeeklyDuties);

        LectorDutySummary dedi = result.LectorSummaries.Single(s => s.LectorName == "Dedi");
        Assert.Equal(LectorAttendanceEligibility.Unexcused, dedi.Eligibility);
        Assert.Equal(0, dedi.DailyDuties);
        Assert.Equal(0, dedi.WeeklyDuties);

        LectorDutySummary tono = result.LectorSummaries.Single(s => s.LectorName == "Tono");
        Assert.Equal(LectorAttendanceEligibility.Unexcused, tono.Eligibility);
        Assert.Equal(0, tono.DailyDuties);
        Assert.Equal(0, tono.WeeklyDuties);
    }
}
