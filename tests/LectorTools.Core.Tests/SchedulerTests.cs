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
        string? id = null,
        string? gender = null,
        string? sedangCuti = null,
        string? harianPagi = null,
        string? harianSore = null,
        string? harianKapanSaja = null,
        string? mingguanPagi = null,
        string? mingguanSore = null,
        string? mingguanKapanSaja = null,
        string? hasSpecific = null) => new()
    {
        SourceRowNumber = row,
        LectorId = id,
        Name = name,
        Gender = gender ?? (row % 2 == 0 ? "Laki-laki" : "Perempuan"),
        AttendedMonthlyMeeting = attended,
        ExcusedMonthlyMeeting = excused,
        SedangCuti = sedangCuti,
        HarianPagi = harianPagi,
        HarianSore = harianSore,
        HarianKapanSaja = harianKapanSaja,
        MingguanPagi = mingguanPagi,
        MingguanSore = mingguanSore,
        MingguanKapanSaja = mingguanKapanSaja,
        HasSpecificRequest = hasSpecific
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
        var lectorRows = new List<RawLectorInputRow>
        {
            Lector(2, "Maria", "true", "false"),
            Lector(3, "Andi", "true", "false"),
            Lector(4, "Budi", "true", "false"),
            Lector(5, "Rina", "true", "false")
        };
        for (int i = 5; i <= 12; i++)
        {
            lectorRows.Add(Lector(i + 1, $"Attended{i:D2}", "true", "false"));
        }

        lectorRows.Add(Lector(14, "Siti", "false", "true"));   // Excused: max 1 daily, 0 weekly
        lectorRows.Add(Lector(15, "Dedi", "false", "false"));  // Unexcused: 0 duties

        var batch = new ScheduleInputBatch { LectorRows = lectorRows };

        var config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1);
        ScheduleGenerationResult result = _generator.Generate(batch, config);

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);

        // Attended lectors get >= 1 daily and exactly 1 weekly (12 lectors for 12 positions, max 1/week)
        foreach (string attendedName in new[] { "Maria", "Andi", "Budi", "Rina" })
        {
            LectorDutySummary summary = result.LectorSummaries.Single(s => s.LectorName == attendedName);
            Assert.True(summary.DailyDuties >= 1);
            Assert.Equal(1, summary.WeeklyDuties);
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
                Lector(2, "Andi", "true", "false", gender: "Laki-laki"),
                Lector(3, "Maria", "true", "false", gender: "Perempuan"),
                Lector(4, "Budi", "true", "false", gender: "Laki-laki"),
                Lector(5, "Siti", "true", "false", gender: "Perempuan")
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
        Assert.DoesNotContain(result.Warnings, w => w.Category == ScheduleWarningCategory.QuotaNotMet);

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
                Lector(2, "Maria", "true", "false", gender: "Perempuan"),
                Lector(3, "Andi", "true", "false", gender: "Laki-laki"),
                Lector(4, "Budi", "true", "false", gender: "Laki-laki"),
                Lector(5, "Siti", "true", "false", gender: "Perempuan")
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
        Assert.DoesNotContain(result.Warnings, w => w.Category == ScheduleWarningCategory.QuotaNotMet);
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
                Lector(2, "Maria", "true", "false", gender: "Perempuan"),
                Lector(3, "Andi", "true", "false", gender: "Laki-laki"),
                Lector(4, "Budi", "true", "false", gender: "Laki-laki"),
                Lector(5, "Siti", "true", "false", gender: "Perempuan")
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
        Assert.DoesNotContain(result.Warnings, w => w.Category == ScheduleWarningCategory.QuotaNotMet);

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
                Lector(2, "Maria", "true", "false", gender: "Perempuan"),
                Lector(3, "Andi", "true", "false", gender: "Laki-laki"),
                Lector(4, "Budi", "true", "false", gender: "Laki-laki"),
                Lector(5, "Siti", "true", "false", gender: "Perempuan")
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
        Assert.DoesNotContain(result.Warnings, w => w.Category == ScheduleWarningCategory.QuotaNotMet);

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
    public void Validator_AvailabilityDefaults_BlankGroupsDefaultToKapanSaja_AndExplicitAllTidakOptOutStillRejectsEligibleLectors()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                // Row 2: Attended with all 6 availability fields blank -> VALID (defaults to harian_kapan_saja & mingguan_kapan_saja)
                new() { SourceRowNumber = 2, Name = "Attended All Blank", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak" },
                // Row 3: Attended with HarianPagi=Ya and Mingguan group all blank -> VALID (HarianPagi only, Mingguan Kapan Saja default)
                new() { SourceRowNumber = 3, Name = "Attended Blank Mingguan", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianPagi = "Ya" },
                // Row 4: Attended with all 3 Harian explicitly Tidak -> ERROR (explicit opt-out)
                new() { SourceRowNumber = 4, Name = "Attended Explicit No Harian", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianPagi = "Tidak", HarianSore = "Tidak", HarianKapanSaja = "Tidak" },
                // Row 5: Attended with all 3 Mingguan explicitly Tidak -> ERROR (explicit opt-out)
                new() { SourceRowNumber = 5, Name = "Attended Explicit No Mingguan", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", MingguanPagi = "Tidak", MingguanSore = "Tidak", MingguanKapanSaja = "Tidak" },
                // Row 6: Excused with all 3 Harian explicitly Tidak -> ERROR (explicit opt-out)
                new() { SourceRowNumber = 6, Name = "Excused Explicit No Harian", Gender = "Laki-laki", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya", HarianPagi = "Tidak", HarianSore = "Tidak", HarianKapanSaja = "Tidak" },
                // Row 7: Excused with all 6 blank -> VALID (Harian defaults to Kapan Saja)
                new() { SourceRowNumber = 7, Name = "Excused All Blank", Gender = "Perempuan", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya" },
                // Row 8: Unexcused with all explicitly Tidak -> VALID (unexcused gets 0 duties)
                new() { SourceRowNumber = 8, Name = "Unexcused Explicit No", Gender = "Laki-laki", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Tidak", HarianPagi = "Tidak", HarianSore = "Tidak", HarianKapanSaja = "Tidak", MingguanPagi = "Tidak", MingguanSore = "Tidak", MingguanKapanSaja = "Tidak" }
            ]
        };

        ScheduleValidationResult result = _validator.Validate(batch);
        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
        Assert.DoesNotContain(result.Errors, e => e.SourceRowNumber is 2 or 3 or 7 or 8);
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 4 && e.Message.Contains("Daily Mass"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 5 && e.Message.Contains("Weekly Mass"));
        Assert.Contains(result.Errors, e => e.SourceRowNumber == 6 && e.Message.Contains("Excused Explicit No Harian"));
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
                    Gender = "Perempuan",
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
                    Gender = "Laki-laki",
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
                    Gender = "Perempuan",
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
                    Gender = "Laki-laki",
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
                    Gender = "Laki-laki",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianSore = "Ya",
                    MingguanSore = "Ya",
                    HasSpecificRequest = "Tidak"
                },
                // Siti: Harian Kapan Saja, Mingguan Kapan Saja (balances gender pool for 1-week cycle)
                new()
                {
                    SourceRowNumber = 5,
                    Name = "Siti",
                    Gender = "Perempuan",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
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
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
        Assert.Equal(4, result.ValidatedLectors.Count);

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
                    Gender = "Perempuan",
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
                    Gender = "Laki-laki",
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
                    Gender = "Perempuan",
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
                    Gender = "Laki-laki",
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
                    Gender = "Perempuan",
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
                    Gender = "Laki-laki",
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
                    Gender = "Laki-laki",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanKapanSaja = "Ya",
                    HasSpecificRequest = "Tidak"
                },
                new()
                {
                    SourceRowNumber = 5,
                    Name = "Siti",
                    Gender = "Perempuan",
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
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);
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
                    Gender = "Perempuan",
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
                    Gender = "Perempuan",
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
                    Gender = "Perempuan",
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
                    Gender = "Perempuan",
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
                new() { SourceRowNumber = 2, Name = "Maria", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Ya" },
                new() { SourceRowNumber = 3, Name = "Andi", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Ya" },
                new() { SourceRowNumber = 4, Name = "Budi", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Tidak" },
                new() { SourceRowNumber = 5, Name = "Siti", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya", HasSpecificRequest = "Tidak" }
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
        Assert.DoesNotContain(result.Warnings, w => w.Category is ScheduleWarningCategory.QuotaNotMet or ScheduleWarningCategory.AvailabilityConflict);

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

    // =========================================================================
    // Follow-Up Phase 7: Duty Spacing, Weekly Max-1, Fair Distribution & Availability Defaults
    // =========================================================================

    [Fact]
    public void Solver_WeeklyMass_EnforcesMaxOnePerLectorPerWeek_AndDistinctPairsAcrossSatAndSun()
    {
        // 14 attended lectors across 3 weeks (36 Weekly positions = 12/week)
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 14)
            .Select(i => Lector(i + 1, $"Lektor{i:D2}", "Ya", "Tidak"))
            .ToList();

        var batch = new ScheduleInputBatch { LectorRows = lectors };
        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 3));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(36, result.FilledWeeklyPositions);

        // Every Weekly slot has 2 distinct lectors
        Assert.All(result.WeeklyAssignments, w =>
        {
            Assert.NotNull(w.Lector1Id);
            Assert.NotNull(w.Lector2Id);
            Assert.NotEqual(w.Lector1Id, w.Lector2Id);
        });

        // No lector receives more than 1 Weekly Mass per weekend (Saturday + Sunday combined)
        foreach (IGrouping<DateOnly, WeeklyScheduleAssignment> weekend in result.WeeklyAssignments
            .GroupBy(w => w.Slot.DayOfWeek == DayOfWeek.Saturday ? w.Slot.Date.AddDays(1) : w.Slot.Date))
        {
            List<int> assignedInWeekend = weekend
                .SelectMany(w => new[] { w.Lector1Id!.Value, w.Lector2Id!.Value })
                .ToList();
            Assert.Equal(12, assignedInWeekend.Count);
            Assert.Equal(12, assignedInWeekend.Distinct().Count());
        }

        // Different weeks ARE allowed (each of the 14 lectors gets 2 or 3 Weekly duties over 3 weeks)
        Assert.All(result.LectorSummaries, s => Assert.InRange(s.WeeklyDuties, 2, 3));
        Assert.True(result.WorkloadMetrics.WeeklySpread <= 1);
    }

    [Fact]
    public void Solver_WeeklyMass_SaturdayAndSundaySameWeekBlocked_EvenWithHighPriorityIncludes_AndCalendarMonthStartingSunday()
    {
        // November 2026 starts on Sunday 2026-11-01; Sat 2026-11-07 and Sun 2026-11-08 are the SAME liturgical weekend.
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 12)
            .Select(i => Lector(i + 1, $"Lektor{i:D2}", "Ya", "Tidak"))
            .ToList();

        var batch = new ScheduleInputBatch
        {
            LectorRows = lectors,
            RequestRows =
            [
                // Lektor01 strongly requests BOTH Saturday 2026-11-07 AND Sunday 2026-11-08 -> must get at most ONE of them
                Request(2, "Lektor01", "include", priority: "10", massType: "mingguan", specificDate: "2026-11-07"),
                Request(3, "Lektor01", "include", priority: "10", massType: "mingguan", specificDate: "2026-11-08")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2026, 11));

        Assert.True(result.IsValid);

        int nov7And8Count = result.WeeklyAssignments.Count(w =>
            (w.Slot.Date == new DateOnly(2026, 11, 7) || w.Slot.Date == new DateOnly(2026, 11, 8)) &&
            (w.Lector1Name == "Lektor01" || w.Lector2Name == "Lektor01"));
        Assert.Equal(1, nov7And8Count);

        // Verify across every weekend in the month that no lector appears twice
        foreach (IGrouping<DateOnly, WeeklyScheduleAssignment> weekend in result.WeeklyAssignments
            .GroupBy(w => w.Slot.DayOfWeek == DayOfWeek.Saturday ? w.Slot.Date.AddDays(1) : w.Slot.Date))
        {
            List<int> ids = weekend
                .SelectMany(w => new[] { w.Lector1Id, w.Lector2Id })
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
    }

    [Fact]
    public void Solver_DailyMass_PreventsSameDayAndConsecutiveDayDuties_AndAllowsNonConsecutiveMultiDuty()
    {
        // 6 attended lectors over 1 week (17 Daily slots): average = 2.83 Daily duties/lector.
        // Because Mon-Sat has 6 days, a lector CAN serve up to 3 non-consecutive days (e.g. Mon+Wed+Fri or Tue+Thu+Sat),
        // so 6 lectors * 3 = 18 >= 17 Daily slots CAN all be filled without ANY same-day or consecutive-day duties!
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 6)
            .Select(i => Lector(i + 1, $"DailyLektor{i:D2}", "Ya", "Tidak"))
            .ToList();

        var batch = new ScheduleInputBatch
        {
            LectorRows = lectors,
            RequestRows =
            [
                // DailyLektor01 tries to include BOTH Monday 2026-06-01 and Tuesday 2026-06-02 -> consecutive days must still be blocked!
                Request(2, "DailyLektor01", "include", priority: "10", massType: "harian", specificDate: "2026-06-01"),
                Request(3, "DailyLektor01", "include", priority: "10", massType: "harian", specificDate: "2026-06-02")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Equal(17, result.FilledDailySlots);

        // Check every lector's Daily assignment dates: no same-day (diff=0) and no consecutive-day (diff=1)
        foreach (IGrouping<int, DailyScheduleAssignment> group in result.DailyAssignments
            .Where(a => a.LectorId.HasValue)
            .GroupBy(a => a.LectorId!.Value))
        {
            List<DateOnly> dates = group.Select(a => a.Slot.Date).OrderBy(d => d).ToList();
            for (int i = 1; i < dates.Count; i++)
            {
                int dayGap = dates[i].DayNumber - dates[i - 1].DayNumber;
                Assert.True(dayGap >= 2, $"Lector {group.Key} received Daily duties on {dates[i - 1]:yyyy-MM-dd} and {dates[i]:yyyy-MM-dd} (gap={dayGap}).");
            }
        }

        // Multiple non-consecutive Daily assignments in the same week ARE allowed (each lector has 2 or 3)
        Assert.Contains(result.LectorSummaries, s => s.DailyDuties == 3);
        Assert.All(result.LectorSummaries, s => Assert.InRange(s.DailyDuties, 2, 3));
        Assert.True(result.WorkloadMetrics.DailySpread <= 1);
    }

    [Fact]
    public void Validator_AndScheduler_AllSixAvailabilityFieldsBlank_DefaultToKapanSajaWithNoErrors()
    {
        var lectorRows = Enumerable.Range(1, 12)
            .Select(i => new RawLectorInputRow
            {
                SourceRowNumber = i + 1,
                Name = $"BlankAvail{i:D2}",
                Gender = i % 2 == 0 ? "Laki-laki" : "Perempuan",
                AttendedMonthlyMeeting = "Ya",
                ExcusedMonthlyMeeting = "Tidak"
                // All 6 availability columns intentionally null/blank
            })
            .ToList();

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectorRows
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.True(validation.IsValid);
        Assert.Empty(validation.Warnings);
        Assert.All(validation.Lectors, l =>
        {
            Assert.True(l.GeneralAvailability.HasAvailabilityData);
            Assert.True(l.GeneralAvailability.HarianKapanSaja);
            Assert.True(l.GeneralAvailability.HarianDefaultedToKapanSaja);
            Assert.True(l.GeneralAvailability.MingguanKapanSaja);
            Assert.True(l.GeneralAvailability.MingguanDefaultedToKapanSaja);
            Assert.True(l.GeneralAvailability.IsHarianPagiAvailable);
            Assert.True(l.GeneralAvailability.IsHarianSoreAvailable);
            Assert.True(l.GeneralAvailability.IsMingguanPagiAvailable);
            Assert.True(l.GeneralAvailability.IsMingguanSoreAvailable);
        });

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);
    }

    [Fact]
    public void Validator_IndividualPeriodSelection_AndKapanSajaOverride_AreRespectedAccurately()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                // Row 2: Individual period only (harian_pagi = Ya, rest of Harian blank; Mingguan all blank -> default Kapan Saja)
                new() { SourceRowNumber = 2, Name = "PagiOnly", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", HarianPagi = "Ya" },
                // Row 3: kapan_saja = Ya overrides explicit Tidak on individual periods
                new()
                {
                    SourceRowNumber = 3,
                    Name = "KapanSajaOverride",
                    Gender = "Perempuan",
                    AttendedMonthlyMeeting = "Ya",
                    HarianPagi = "Tidak",
                    HarianSore = "Tidak",
                    HarianKapanSaja = "Ya",
                    MingguanPagi = "Tidak",
                    MingguanSore = "Tidak",
                    MingguanKapanSaja = "Ya"
                }
            ]
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.True(validation.IsValid);

        LectorProfile pagiOnly = validation.Lectors.Single(l => l.Name == "PagiOnly");
        Assert.True(pagiOnly.GeneralAvailability.IsHarianPagiAvailable);
        Assert.False(pagiOnly.GeneralAvailability.IsHarianSoreAvailable);
        Assert.False(pagiOnly.GeneralAvailability.HarianDefaultedToKapanSaja);
        Assert.True(pagiOnly.GeneralAvailability.IsMingguanPagiAvailable);
        Assert.True(pagiOnly.GeneralAvailability.IsMingguanSoreAvailable);
        Assert.True(pagiOnly.GeneralAvailability.MingguanDefaultedToKapanSaja);

        LectorProfile overrideLector = validation.Lectors.Single(l => l.Name == "KapanSajaOverride");
        Assert.True(overrideLector.GeneralAvailability.IsHarianPagiAvailable);
        Assert.True(overrideLector.GeneralAvailability.IsHarianSoreAvailable);
        Assert.True(overrideLector.GeneralAvailability.IsMingguanPagiAvailable);
        Assert.True(overrideLector.GeneralAvailability.IsMingguanSoreAvailable);
    }

    [Fact]
    public void Solver_FairWorkloadDistribution_BalancesDailyAndWeeklySeparately_AndReportsUnavoidableImbalance()
    {
        // Part 1: Unconstrained fair distribution across 16 attended lectors over 4 weeks (68 Daily, 48 Weekly)
        // Daily: 68 / 16 = 4.25 -> every lector gets 4 or 5 (spread = 1)
        // Weekly: 48 / 16 = 3.00 -> every lector gets exactly 3 (spread = 0)
        List<RawLectorInputRow> fairLectors = Enumerable.Range(1, 16)
            .Select(i => Lector(i + 1, $"FairLektor{i:D2}", "Ya", "Tidak"))
            .ToList();

        ScheduleGenerationResult fairResult = _generator.Generate(
            new ScheduleInputBatch { LectorRows = fairLectors },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 4));

        Assert.True(fairResult.IsValid);
        Assert.Empty(fairResult.Warnings);
        Assert.Equal(68, fairResult.FilledDailySlots);
        Assert.Equal(48, fairResult.FilledWeeklyPositions);
        Assert.Equal(4, fairResult.WorkloadMetrics.DailyMinDuties);
        Assert.Equal(5, fairResult.WorkloadMetrics.DailyMaxDuties);
        Assert.Equal(1, fairResult.WorkloadMetrics.DailySpread);
        Assert.False(fairResult.WorkloadMetrics.HasDailyImbalance);
        Assert.Equal(3, fairResult.WorkloadMetrics.WeeklyMinDuties);
        Assert.Equal(3, fairResult.WorkloadMetrics.WeeklyMaxDuties);
        Assert.Equal(0, fairResult.WorkloadMetrics.WeeklySpread);
        Assert.False(fairResult.WorkloadMetrics.HasWeeklyImbalance);

        // Part 2: Unavoidable imbalance — Lektor01 excludes Weeks 1..3 of Weekly Mass (can only serve Week 4 -> max 1 Weekly duty)
        // while 13 other lectors share the remaining 47 Weekly positions over 4 weeks -> spread > 1 triggers WorkloadImbalance warning!
        List<RawLectorInputRow> constrainedLectors = Enumerable.Range(1, 14)
            .Select(i => Lector(i + 1, $"ConstLektor{i:D2}", "Ya", "Tidak"))
            .ToList();
        var imbalancedBatch = new ScheduleInputBatch
        {
            LectorRows = constrainedLectors,
            RequestRows =
            [
                Request(2, "ConstLektor01", "exclude", massType: "mingguan", weekStart: "1", weekEnd: "3")
            ]
        };

        ScheduleGenerationResult imbalancedResult = _generator.Generate(
            imbalancedBatch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 4));

        Assert.True(imbalancedResult.IsValid);
        Assert.Equal(48, imbalancedResult.FilledWeeklyPositions);
        Assert.True(imbalancedResult.WorkloadMetrics.HasWeeklyImbalance);
        Assert.Contains(imbalancedResult.Warnings, w =>
            w.Category == ScheduleWarningCategory.WorkloadImbalance &&
            w.Message.Contains("Weekly Mass") &&
            w.Message.Contains("specific exclusion requests"));
    }

    [Fact]
    public void Solver_InfeasibleScenarios_ReportWarningsAndNeverViolateHardRules()
    {
        // Only 4 attended lectors for 1 week:
        // - Weekly Mass needs 12 positions, max 1/lector/week => at most 4 filled, 8 unfilled!
        // - Daily Mass needs 17 slots, max 3 non-consecutive days/lector => at most 12 filled, 5 unfilled!
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "L1", "Ya", "Tidak"),
                Lector(3, "L2", "Ya", "Tidak"),
                Lector(4, "L3", "Ya", "Tidak"),
                Lector(5, "L4", "Ya", "Tidak")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Equal(4, result.FilledWeeklyPositions);
        Assert.Equal(12, result.FilledDailySlots);
        Assert.Contains(result.Warnings, w => w.Category == ScheduleWarningCategory.InsufficientSlots && w.Message.Contains("max-1 Weekly Mass"));
        Assert.Contains(result.Warnings, w => w.Category == ScheduleWarningCategory.UnfilledSlot && w.Message.Contains("consecutive-day spacing"));
        Assert.Contains(result.Warnings, w => w.Category == ScheduleWarningCategory.UnfilledSlot && w.Message.Contains("Weekly Mass"));

        // Hard rules STILL 100% respected despite infeasibility:
        Assert.All(result.LectorSummaries, s => Assert.Equal(1, s.WeeklyDuties));
        foreach (IGrouping<int, DailyScheduleAssignment> group in result.DailyAssignments
            .Where(a => a.LectorId.HasValue)
            .GroupBy(a => a.LectorId!.Value))
        {
            List<DateOnly> dates = group.Select(a => a.Slot.Date).OrderBy(d => d).ToList();
            for (int i = 1; i < dates.Count; i++)
            {
                Assert.True(dates[i].DayNumber - dates[i - 1].DayNumber >= 2);
            }
        }
    }

    [Fact]
    public void Solver_IsCompletelyDeterministic_ForIdenticalInputs()
    {
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 15)
            .Select(i => Lector(i + 1, $"DetLektor{i:D2}", "Ya", "Tidak"))
            .ToList();
        var batch = new ScheduleInputBatch
        {
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "DetLektor01", "include", priority: "3", massType: "mingguan", dayOfWeek: "Minggu", timePeriod: "pagi"),
                Request(3, "DetLektor02", "exclude", massType: "harian", dayOfWeek: "Senin")
            ]
        };
        ScheduleCycleConfig config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 4, randomSeed: 20260601);

        ScheduleGenerationResult run1 = _generator.Generate(batch, config);
        ScheduleGenerationResult run2 = _generator.Generate(batch, config);

        Assert.Equal(20260601, run1.RandomSeed);
        Assert.Equal(20260601, run2.RandomSeed);
        Assert.Equal(
            run1.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)),
            run2.DailyAssignments.Select(a => (a.Slot.SlotId, a.LectorId)));
        Assert.Equal(
            run1.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)),
            run2.WeeklyAssignments.Select(w => (w.Slot.SlotId, w.Lector1Id, w.Lector2Id)));
        Assert.Equal(
            run1.LectorSummaries.Select(s => (s.LectorId, s.DailyDuties, s.WeeklyDuties)),
            run2.LectorSummaries.Select(s => (s.LectorId, s.DailyDuties, s.WeeklyDuties)));
    }

    // =========================================================================
    // sedang_cuti Leave Status, Hard Leave Eligibility & Tidak Eligible Display
    // =========================================================================

    [Fact]
    public void SedangCuti_EligibilityMatrix_EnforcesHardLeaveOverride_AndPreservesAllCombinations()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                // 1. Ya / Tidak / Tidak -> Normal Attended (min 1/1, no max)
                new RawLectorInputRow { SourceRowNumber = 2, Name = "AttendedNormal", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", SedangCuti = "Tidak" },
                // 2. Ya / blank / blank -> Normal Attended (blank sedang_cuti = Tidak)
                new RawLectorInputRow { SourceRowNumber = 3, Name = "AttendedBlankCuti", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "", SedangCuti = "   " },
                // 3. Tidak / Ya / Tidak -> Excused (max 1 Harian, 0 Mingguan)
                new RawLectorInputRow { SourceRowNumber = 4, Name = "ExcusedNormal", Gender = "Laki-laki", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya", SedangCuti = "Tidak" },
                // 4. Tidak / Tidak / Tidak -> Unexcused (0 / 0)
                new RawLectorInputRow { SourceRowNumber = 5, Name = "UnexcusedNormal", Gender = "Perempuan", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Tidak", SedangCuti = "Tidak" },
                // 5. Ya / Tidak / Ya -> OnLeave (0 / 0, overrides attended TB, explicit Tidak availability allowed)
                new RawLectorInputRow
                {
                    SourceRowNumber = 6,
                    Name = "AttendedOnLeave",
                    Gender = "Perempuan",
                    AttendedMonthlyMeeting = "Ya",
                    ExcusedMonthlyMeeting = "Tidak",
                    SedangCuti = "Ya",
                    HarianPagi = "Tidak",
                    HarianSore = "Tidak",
                    HarianKapanSaja = "Tidak",
                    MingguanPagi = "Tidak",
                    MingguanSore = "Tidak",
                    MingguanKapanSaja = "Tidak"
                },
                // 6. Tidak / Ya / Ya -> OnLeave (0 / 0, overrides excused)
                new RawLectorInputRow { SourceRowNumber = 7, Name = "ExcusedOnLeave", Gender = "Laki-laki", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya", SedangCuti = "  yEs " },
                // 7. Tidak / Tidak / Ya -> OnLeave (0 / 0)
                new RawLectorInputRow { SourceRowNumber = 8, Name = "UnexcusedOnLeave", Gender = "Perempuan", AttendedMonthlyMeeting = "", ExcusedMonthlyMeeting = "", SedangCuti = "TRUE" }
            ]
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.FormattedMessage)));

        LectorProfile attendedNormal = validation.Lectors.Single(l => l.Name == "AttendedNormal");
        Assert.Equal(LectorAttendanceEligibility.Attended, attendedNormal.Eligibility);
        Assert.False(attendedNormal.SedangCuti);
        Assert.Equal(1, attendedNormal.MinHarian);
        Assert.Null(attendedNormal.MaxHarian);
        Assert.Equal(1, attendedNormal.MinMingguan);
        Assert.Null(attendedNormal.MaxMingguan);

        LectorProfile attendedBlank = validation.Lectors.Single(l => l.Name == "AttendedBlankCuti");
        Assert.Equal(LectorAttendanceEligibility.Attended, attendedBlank.Eligibility);
        Assert.False(attendedBlank.SedangCuti);

        LectorProfile excusedNormal = validation.Lectors.Single(l => l.Name == "ExcusedNormal");
        Assert.Equal(LectorAttendanceEligibility.Excused, excusedNormal.Eligibility);
        Assert.False(excusedNormal.SedangCuti);
        Assert.Equal(0, excusedNormal.MinHarian);
        Assert.Equal(1, excusedNormal.MaxHarian);
        Assert.Equal(0, excusedNormal.MinMingguan);
        Assert.Equal(0, excusedNormal.MaxMingguan);

        LectorProfile unexcusedNormal = validation.Lectors.Single(l => l.Name == "UnexcusedNormal");
        Assert.Equal(LectorAttendanceEligibility.Unexcused, unexcusedNormal.Eligibility);
        Assert.Equal(0, unexcusedNormal.MaxHarian);
        Assert.Equal(0, unexcusedNormal.MaxMingguan);

        foreach (string leaveName in new[] { "AttendedOnLeave", "ExcusedOnLeave", "UnexcusedOnLeave" })
        {
            LectorProfile profile = validation.Lectors.Single(l => l.Name == leaveName);
            Assert.Equal(LectorAttendanceEligibility.OnLeave, profile.Eligibility);
            Assert.True(profile.SedangCuti);
            Assert.True(profile.IsIneligibleForDuty);
            Assert.Equal(0, profile.MinHarian);
            Assert.Equal(0, profile.MaxHarian);
            Assert.Equal(0, profile.MinMingguan);
            Assert.Equal(0, profile.MaxMingguan);
        }
    }

    [Fact]
    public void SedangCuti_InvalidValuesAndAttendedPlusExcused_FailValidation()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                // Ya / Ya / Ya -> still invalid combination
                new RawLectorInputRow { SourceRowNumber = 2, Name = "BothTrueOnLeave", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Ya", SedangCuti = "Ya" },
                // Ya / Ya / Tidak -> still invalid combination
                new RawLectorInputRow { SourceRowNumber = 3, Name = "BothTrueNotOnLeave", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Ya", SedangCuti = "Tidak" },
                // Invalid non-empty sedang_cuti token
                new RawLectorInputRow { SourceRowNumber = 4, Name = "InvalidCuti", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", ExcusedMonthlyMeeting = "Tidak", SedangCuti = "Cuti 2 minggu" }
            ]
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.False(validation.IsValid);
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 2 && e.FieldName == "attended_monthly_meeting");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 3 && e.FieldName == "attended_monthly_meeting");
        Assert.Contains(validation.Errors, e => e.SourceRowNumber == 4 && e.FieldName == "sedang_cuti");
    }

    [Fact]
    public void SedangCuti_Normalization_SupportsCaseInsensitiveTrimmedTokens()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                new RawLectorInputRow { SourceRowNumber = 2, Name = "L1", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", SedangCuti = " ya " },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "L2", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = "YES" },
                new RawLectorInputRow { SourceRowNumber = 4, Name = "L3", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", SedangCuti = " true " },
                new RawLectorInputRow { SourceRowNumber = 5, Name = "L4", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = " tidak " },
                new RawLectorInputRow { SourceRowNumber = 6, Name = "L5", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", SedangCuti = "NO" },
                new RawLectorInputRow { SourceRowNumber = 7, Name = "L6", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = "False" },
                new RawLectorInputRow { SourceRowNumber = 8, Name = "L7", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", SedangCuti = null },
                new RawLectorInputRow { SourceRowNumber = 9, Name = "L8", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = "   " }
            ]
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.FormattedMessage)));

        foreach (string onLeave in new[] { "L1", "L2", "L3" })
        {
            LectorProfile p = validation.Lectors.Single(l => l.Name == onLeave);
            Assert.True(p.SedangCuti);
            Assert.Equal(LectorAttendanceEligibility.OnLeave, p.Eligibility);
        }

        foreach (string active in new[] { "L4", "L5", "L6", "L7", "L8" })
        {
            LectorProfile p = validation.Lectors.Single(l => l.Name == active);
            Assert.False(p.SedangCuti);
            Assert.Equal(LectorAttendanceEligibility.Attended, p.Eligibility);
        }
    }

    [Fact]
    public void Scheduler_NeverAssignsOnLeaveOrUnexcusedLectors_EvenWithAvailabilityAndIncludeRequests_AndEmitsNoQuotaWarning()
    {
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 12; i++)
        {
            lectors.Add(new RawLectorInputRow
            {
                SourceRowNumber = i + 1,
                Name = $"Active{i:D2}",
                Gender = i % 2 == 0 ? "Laki-laki" : "Perempuan",
                AttendedMonthlyMeeting = "Ya",
                ExcusedMonthlyMeeting = "Tidak",
                SedangCuti = "Tidak"
            });
        }

        // Attended TB + sedang_cuti = Ya, with explicit Kapan Saja availability and high-priority include requests
        lectors.Add(new RawLectorInputRow
        {
            SourceRowNumber = 14,
            Name = "AttendedCuti",
            Gender = "Perempuan",
            AttendedMonthlyMeeting = "Ya",
            ExcusedMonthlyMeeting = "Tidak",
            SedangCuti = "Ya",
            HarianKapanSaja = "Ya",
            MingguanKapanSaja = "Ya"
        });

        // Excused TB + sedang_cuti = Ya
        lectors.Add(new RawLectorInputRow
        {
            SourceRowNumber = 15,
            Name = "ExcusedCuti",
            Gender = "Laki-laki",
            AttendedMonthlyMeeting = "Tidak",
            ExcusedMonthlyMeeting = "Ya",
            SedangCuti = "Ya",
            HarianKapanSaja = "Ya"
        });

        // Excused TB + sedang_cuti = Tidak (retains max 1 Harian / 0 Mingguan)
        lectors.Add(new RawLectorInputRow
        {
            SourceRowNumber = 16,
            Name = "ExcusedActive",
            Gender = "Perempuan",
            AttendedMonthlyMeeting = "Tidak",
            ExcusedMonthlyMeeting = "Ya",
            SedangCuti = "Tidak",
            HarianPagi = "Ya"
        });

        // Unexcused TB + blank sedang_cuti, with explicit availability and include request
        lectors.Add(new RawLectorInputRow
        {
            SourceRowNumber = 17,
            Name = "UnexcusedWithPrefs",
            Gender = "Laki-laki",
            AttendedMonthlyMeeting = "Tidak",
            ExcusedMonthlyMeeting = "Tidak",
            SedangCuti = "",
            HarianKapanSaja = "Ya",
            MingguanKapanSaja = "Ya"
        });

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "AttendedCuti", "include", priority: "high", massType: "harian"),
                Request(3, "AttendedCuti", "include", priority: "high", massType: "mingguan"),
                Request(4, "ExcusedCuti", "include", priority: "high", massType: "harian"),
                Request(5, "UnexcusedWithPrefs", "include", priority: "high", massType: "harian"),
                Request(6, "UnexcusedWithPrefs", "include", priority: "high", massType: "mingguan")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Equal(12, result.AttendedLectorCount);
        Assert.Equal(1, result.ExcusedLectorCount);
        Assert.Equal(2, result.OnLeaveLectorCount);
        Assert.Equal(1, result.UnexcusedLectorCount);

        // No QuotaNotMet warnings for on-leave or unexcused lectors
        Assert.DoesNotContain(result.Warnings, w => w.Category == ScheduleWarningCategory.QuotaNotMet);

        // Zero assignments for all on-leave and unexcused lectors
        foreach (string ineligible in new[] { "AttendedCuti", "ExcusedCuti", "UnexcusedWithPrefs" })
        {
            Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == ineligible);
            Assert.DoesNotContain(result.WeeklyAssignments, w => w.Lector1Name == ineligible || w.Lector2Name == ineligible);
            LectorDutySummary summary = result.LectorSummaries.Single(s => s.LectorName == ineligible);
            Assert.Equal(0, summary.DailyDuties);
            Assert.Equal(0, summary.WeeklyDuties);
            Assert.Equal(0, summary.TotalDuties);
        }

        // ExcusedActive retains max 1 Harian / 0 Mingguan
        LectorDutySummary excusedSummary = result.LectorSummaries.Single(s => s.LectorName == "ExcusedActive");
        Assert.Equal(LectorAttendanceEligibility.Excused, excusedSummary.Eligibility);
        Assert.InRange(excusedSummary.DailyDuties, 0, 1);
        Assert.Equal(0, excusedSummary.WeeklyDuties);

        // Workload balance pool excludes ineligible lectors (only 12 active attended lectors in Weekly pool)
        Assert.Equal(12, result.WorkloadMetrics.WeeklyEligibleLectorCount);
    }

    [Fact]
    public void AvailabilityDisplayHelpers_ReturnTidakEligibleForUnexcusedAndOnLeave_NeverKapanSaja_AndPreserveEligibleDisplay()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                // Attended + blank availability => Kapan Saja (Default: ...)
                new RawLectorInputRow { SourceRowNumber = 2, Name = "AttendedDefault", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya" },
                // Excused + Harian Pagi, blank Mingguan => retains existing display
                new RawLectorInputRow { SourceRowNumber = 3, Name = "ExcusedPagi", Gender = "Perempuan", ExcusedMonthlyMeeting = "Ya", HarianPagi = "Ya" },
                // Unexcused + blank availability (would otherwise default to Kapan Saja) => MUST be Tidak Eligible
                new RawLectorInputRow { SourceRowNumber = 4, Name = "UnexcusedBlank", Gender = "Laki-laki", AttendedMonthlyMeeting = "", ExcusedMonthlyMeeting = "" },
                // Attended + sedang_cuti = Ya + blank availability => MUST be Tidak Eligible
                new RawLectorInputRow { SourceRowNumber = 5, Name = "AttendedCutiBlank", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = "Ya" },
                // Attended + sedang_cuti = Ya + explicit Kapan Saja => MUST still be Tidak Eligible
                new RawLectorInputRow { SourceRowNumber = 6, Name = "AttendedCutiExplicit", Gender = "Laki-laki", AttendedMonthlyMeeting = "Ya", SedangCuti = "Ya", HarianKapanSaja = "Ya", MingguanKapanSaja = "Ya" },
                // Excused + sedang_cuti = Ya => MUST be Tidak Eligible
                new RawLectorInputRow { SourceRowNumber = 7, Name = "ExcusedCuti", Gender = "Perempuan", ExcusedMonthlyMeeting = "Ya", SedangCuti = "Ya", HarianSore = "Ya" }
            ]
        };

        ScheduleValidationResult validation = _validator.Validate(batch);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(e => e.FormattedMessage)));

        LectorProfile attendedDefault = validation.Lectors.Single(l => l.Name == "AttendedDefault");
        Assert.StartsWith("Kapan Saja (Default:", attendedDefault.FormatHarianAvailabilityDisplay());
        Assert.StartsWith("Kapan Saja (Default:", attendedDefault.FormatMingguanAvailabilityDisplay());
        Assert.Equal("Attended", attendedDefault.FormatEligibilityDisplay());

        LectorProfile excusedPagi = validation.Lectors.Single(l => l.Name == "ExcusedPagi");
        Assert.StartsWith("Pagi (", excusedPagi.FormatHarianAvailabilityDisplay());
        Assert.StartsWith("Kapan Saja (Default:", excusedPagi.FormatMingguanAvailabilityDisplay());
        Assert.Equal("Excused", excusedPagi.FormatEligibilityDisplay());

        foreach (string ineligibleName in new[] { "UnexcusedBlank", "AttendedCutiBlank", "AttendedCutiExplicit", "ExcusedCuti" })
        {
            LectorProfile p = validation.Lectors.Single(l => l.Name == ineligibleName);
            string harianDisplay = p.FormatHarianAvailabilityDisplay();
            string mingguanDisplay = p.FormatMingguanAvailabilityDisplay();

            Assert.Equal("Tidak Eligible", harianDisplay);
            Assert.Equal("Tidak Eligible", mingguanDisplay);
            Assert.DoesNotContain("Kapan Saja", harianDisplay, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Kapan Saja", mingguanDisplay, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Equal("Unexcused", validation.Lectors.Single(l => l.Name == "UnexcusedBlank").FormatEligibilityDisplay());
        Assert.Equal("On Leave (Sedang Cuti)", validation.Lectors.Single(l => l.Name == "AttendedCutiBlank").FormatEligibilityDisplay());
        Assert.Equal("On Leave (Sedang Cuti)", validation.Lectors.Single(l => l.Name == "ExcusedCuti").FormatEligibilityDisplay());
    }

    [Fact]
    public void Validator_Gender_RequiresValidValue_NormalizesCaseAndWhitespace_AndNeverInfersFromName()
    {
        var validBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                new RawLectorInputRow { SourceRowNumber = 2, Name = "Andi", Gender = "  laki-laki ", AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "Maria", Gender = " PEREMPUAN ", AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 4, Name = "Budi", Gender = "Laki-Laki", AttendedMonthlyMeeting = "Tidak", ExcusedMonthlyMeeting = "Ya" }
            ]
        };

        ScheduleValidationResult valid = _validator.Validate(validBatch);
        Assert.True(valid.IsValid, string.Join("; ", valid.Errors.Select(e => e.FormattedMessage)));
        Assert.Equal(LectorGender.LakiLaki, valid.Lectors[0].Gender);
        Assert.Equal("Laki-laki", valid.Lectors[0].FormatGenderDisplay());
        Assert.Equal(LectorGender.Perempuan, valid.Lectors[1].Gender);
        Assert.Equal("Perempuan", valid.Lectors[1].FormatGenderDisplay());
        Assert.Equal(LectorGender.LakiLaki, valid.Lectors[2].Gender);

        // Missing or invalid gender MUST error and NEVER be inferred from Indonesian names
        var invalidBatch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                new RawLectorInputRow { SourceRowNumber = 2, Name = "Maria", Gender = null, AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 3, Name = "Budi", Gender = "   ", AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 4, Name = "Andi", Gender = "Male", AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 5, Name = "Siti", Gender = "P", AttendedMonthlyMeeting = "Ya" },
                new RawLectorInputRow { SourceRowNumber = 6, Name = "Dedi", Gender = "Laki", AttendedMonthlyMeeting = "Ya" }
            ]
        };

        ScheduleValidationResult invalid = _validator.Validate(invalidBatch);
        Assert.False(invalid.IsValid);
        Assert.Equal(5, invalid.Errors.Count);
        Assert.All(invalid.Errors, e =>
        {
            Assert.Equal("Lectors", e.SheetName);
            Assert.Equal("gender", e.FieldName);
            Assert.Contains("Laki-laki", e.Message, StringComparison.Ordinal);
            Assert.Contains("Perempuan", e.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void WeeklyMass_GenderPairing_AcceptsMaleFemaleAndFemaleFemale_NeverMaleMaleOrDuplicate()
    {
        // Balanced pool: 8 Laki-laki + 8 Perempuan over 4 weeks (24 Weekly slots = 48 positions)
        // Every lector gets 3 Weekly duties (24 male + 24 female across 24 slots -> 24 Laki-laki + Perempuan pairs)
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 8; i++)
        {
            lectors.Add(Lector(i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"));
            lectors.Add(Lector(i + 9, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan"));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 4));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);
        Assert.Equal(48, result.FilledWeeklyPositions);

        Dictionary<string, LectorGender> genderByName = result.ValidatedLectors.ToDictionary(l => l.Name, l => l.Gender);

        Assert.All(result.WeeklyAssignments, a =>
        {
            Assert.True(a.IsFullyFilled);
            Assert.NotNull(a.Lector1Name);
            Assert.NotNull(a.Lector2Name);
            Assert.NotEqual(a.Lector1Name, a.Lector2Name);
            Assert.NotNull(a.Lector1Gender);
            Assert.NotNull(a.Lector2Gender);
            // At least one Perempuan (never Laki-laki + Laki-laki)
            Assert.False(a.Lector1Gender == LectorGender.LakiLaki && a.Lector2Gender == LectorGender.LakiLaki);
            Assert.True(a.Lector1Gender == LectorGender.Perempuan || a.Lector2Gender == LectorGender.Perempuan);
            Assert.Equal(genderByName[a.Lector1Name!], a.Lector1Gender);
            Assert.Equal(genderByName[a.Lector2Name!], a.Lector2Gender);
            Assert.Null(a.UnfilledReason);
        });

        // Balanced 8+8 over 24 slots produces 24 Laki-laki + Perempuan pairs with 0 spread
        Assert.Equal(24, result.WeeklyAssignments.Count(a => a.Lector1Gender != a.Lector2Gender));
        Assert.Equal(0, result.WorkloadMetrics.WeeklySpread);
    }

    [Fact]
    public void WeeklyMass_GenderPairing_AcceptsPerempuanPerempuan_WhenOnlyFemalesAvailable()
    {
        // All-female pool: 0 Laki-laki + 12 Perempuan in 1 week (6 Weekly slots = 12 positions)
        // Must fill all 6 slots cleanly as Perempuan + Perempuan with 0 warnings and 0 spread
        List<RawLectorInputRow> femalesOnly = Enumerable.Range(1, 12)
            .Select(i => Lector(i + 1, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan"))
            .ToList();

        ScheduleGenerationResult result = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = femalesOnly },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);
        Assert.Equal(12, result.FilledWeeklyPositions);
        Assert.All(result.WeeklyAssignments, a =>
        {
            Assert.True(a.IsFullyFilled);
            Assert.NotEqual(a.Lector1Name, a.Lector2Name);
            Assert.Equal(LectorGender.Perempuan, a.Lector1Gender);
            Assert.Equal(LectorGender.Perempuan, a.Lector2Gender);
            Assert.Null(a.UnfilledReason);
        });
        Assert.Equal(0, result.WorkloadMetrics.WeeklySpread);
    }

    [Fact]
    public void WeeklyMass_GenderPairing_MixedPoolTwoMalesTenFemales_FillsAllSixSlotsWithFairnessAndMaxOnePerWeek()
    {
        // Mixed pool: 2 Laki-laki + 10 Perempuan over 2 weeks (12 slots = 24 positions)
        // Each weekend must fill all 6 slots cleanly: 2 (Laki-laki + Perempuan) + 4 (Perempuan + Perempuan),
        // respecting max-1/week and convex fairness (every lector serves exactly once per weekend -> spread = 0).
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 2; i++)
        {
            lectors.Add(Lector(i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"));
        }
        for (int i = 1; i <= 10; i++)
        {
            lectors.Add(Lector(i + 3, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan"));
        }

        ScheduleGenerationResult result = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = lectors },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2));

        Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));
        Assert.Empty(result.Warnings);
        Assert.Equal(24, result.FilledWeeklyPositions);
        Assert.Equal(0, result.WorkloadMetrics.WeeklySpread);

        foreach (int week in new[] { 1, 2 })
        {
            List<WeeklyScheduleAssignment> weekSlots = result.WeeklyAssignments
                .Where(a => a.Slot.Week == week)
                .ToList();

            Assert.Equal(6, weekSlots.Count);
            Assert.All(weekSlots, a =>
            {
                Assert.True(a.IsFullyFilled);
                Assert.NotEqual(a.Lector1Name, a.Lector2Name);
                Assert.False(a.Lector1Gender == LectorGender.LakiLaki && a.Lector2Gender == LectorGender.LakiLaki);
                Assert.Null(a.UnfilledReason);
            });

            int maleFemaleCount = weekSlots.Count(a => a.Lector1Gender != a.Lector2Gender);
            int femaleFemaleCount = weekSlots.Count(a => a.Lector1Gender == LectorGender.Perempuan && a.Lector2Gender == LectorGender.Perempuan);
            Assert.Equal(2, maleFemaleCount);
            Assert.Equal(4, femaleFemaleCount);

            // Strict max-1/week per lector
            List<string> assignedNames = weekSlots.SelectMany(a => new[] { a.Lector1Name!, a.Lector2Name! }).ToList();
            Assert.Equal(12, assignedNames.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Fact]
    public void WeeklyMass_GenderPairing_StrictlyRejectsMaleMale_AndLeavesUnfillableSlotsCompletelyUnfilled()
    {
        // Case A: Only Laki-laki lectors exist (6 Laki-laki, 0 Perempuan) -> 0 Weekly slots filled, no partial 1-lector slots
        var malesOnly = Enumerable.Range(1, 6)
            .Select(i => Lector(i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"))
            .ToList();

        ScheduleGenerationResult maleOnlyResult = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = malesOnly },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(maleOnlyResult.IsValid);
        Assert.Equal(0, maleOnlyResult.FilledWeeklyPositions);
        Assert.All(maleOnlyResult.WeeklyAssignments, a =>
        {
            Assert.Null(a.Lector1Name);
            Assert.Null(a.Lector2Name);
            Assert.False(a.IsFullyFilled);
            Assert.NotNull(a.UnfilledReason);
            Assert.Contains("Perempuan", a.UnfilledReason!, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("Laki-laki + Laki-laki", a.UnfilledReason!, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains(maleOnlyResult.Warnings, w =>
            w.Category == ScheduleWarningCategory.InsufficientSlots &&
            w.Message.Contains("Perempuan", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(maleOnlyResult.Warnings, w =>
            w.Category == ScheduleWarningCategory.UnfilledSlot &&
            w.Message.Contains("pairing", StringComparison.OrdinalIgnoreCase));

        // Case B: Scarcity — 6 Laki-laki + 2 Perempuan in 1 week -> at most 2 complete pairs (4 positions), 4 completely unfilled slots
        var scarcePool = new List<RawLectorInputRow>();
        for (int i = 1; i <= 6; i++)
        {
            scarcePool.Add(Lector(i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"));
        }
        scarcePool.Add(Lector(8, "Wanita01", "Ya", "Tidak", gender: "Perempuan"));
        scarcePool.Add(Lector(9, "Wanita02", "Ya", "Tidak", gender: "Perempuan"));

        ScheduleGenerationResult scarceResult = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = scarcePool },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(scarceResult.IsValid);
        Assert.Equal(4, scarceResult.FilledWeeklyPositions); // 2 full pairs
        Assert.Equal(2, scarceResult.WeeklyAssignments.Count(a => a.IsFullyFilled));
        Assert.Equal(4, scarceResult.WeeklyAssignments.Count(a => a.Lector1Name is null && a.Lector2Name is null));
        // NEVER a partial 1-lector assignment
        Assert.DoesNotContain(scarceResult.WeeklyAssignments, a => (a.Lector1Name is null) != (a.Lector2Name is null));
        // Every filled slot is Laki-laki + Perempuan (never Laki-laki + Laki-laki)
        Assert.All(scarceResult.WeeklyAssignments.Where(a => a.IsFullyFilled), a =>
        {
            Assert.False(a.Lector1Gender == LectorGender.LakiLaki && a.Lector2Gender == LectorGender.LakiLaki);
            Assert.True(a.Lector1Gender == LectorGender.Perempuan || a.Lector2Gender == LectorGender.Perempuan);
        });
        // Unfilled slots carry clear conflict warning & UnfilledReason
        Assert.All(scarceResult.WeeklyAssignments.Where(a => !a.IsFullyFilled), a =>
            Assert.False(string.IsNullOrWhiteSpace(a.UnfilledReason)));
        Assert.Equal(4, scarceResult.Warnings.Count(w => w.Category == ScheduleWarningCategory.UnfilledSlot));
    }

    [Fact]
    public void WeeklyMass_GenderPairing_NeverStrandsLectorsOnPartialSlots_WhenCompetingPreferencesExist()
    {
        // Only 2 Perempuan lectors exist for the weekend, each with a high-priority include on a DIFFERENT slot.
        // Solver MUST pair them together on 1 slot (2 filled positions, 5 unfilled) rather than stranding each alone!
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                Lector(2, "WanitaA", "Ya", "Tidak", gender: "Perempuan"),
                Lector(3, "WanitaB", "Ya", "Tidak", gender: "Perempuan")
            ],
            RequestRows =
            [
                Request(2, "WanitaA", "include", priority: "high", massType: "mingguan", dayOfWeek: "Sabtu", time: "16:30"),
                Request(3, "WanitaB", "include", priority: "high", massType: "mingguan", dayOfWeek: "Minggu", time: "07:00")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Equal(2, result.FilledWeeklyPositions);
        Assert.Equal(1, result.WeeklyAssignments.Count(a => a.IsFullyFilled));
        Assert.Equal(5, result.WeeklyAssignments.Count(a => a.Lector1Name is null && a.Lector2Name is null));
        Assert.DoesNotContain(result.WeeklyAssignments, a => (a.Lector1Name is null) != (a.Lector2Name is null));

        WeeklyScheduleAssignment filled = Assert.Single(result.WeeklyAssignments, a => a.IsFullyFilled);
        Assert.Equal(LectorGender.Perempuan, filled.Lector1Gender);
        Assert.Equal(LectorGender.Perempuan, filled.Lector2Gender);
        Assert.Equal("WanitaA", filled.Lector1Name);
        Assert.Equal("WanitaB", filled.Lector2Name);
    }

    [Fact]
    public void WeeklyMass_GenderPairing_NeverUsesIneligibleOrExcludedLectorsToCompletePair()
    {
        // 2 eligible Laki-laki, 0 eligible Perempuan (one Perempuan is OnLeave, one is Excused, one is Unexcused, one excludes Mingguan)
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                Lector(2, "PriaAktif1", "Ya", "Tidak", gender: "Laki-laki"),
                Lector(3, "PriaAktif2", "Ya", "Tidak", gender: "Laki-laki"),
                new RawLectorInputRow { SourceRowNumber = 4, Name = "WanitaCuti", Gender = "Perempuan", AttendedMonthlyMeeting = "Ya", SedangCuti = "Ya" },
                Lector(5, "WanitaIzin", "Tidak", "Ya", gender: "Perempuan"),
                Lector(6, "WanitaAbsen", "Tidak", "Tidak", gender: "Perempuan"),
                Lector(7, "WanitaExclude", "Ya", "Tidak", gender: "Perempuan")
            ],
            RequestRows =
            [
                Request(2, "WanitaExclude", "exclude", massType: "mingguan")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Equal(0, result.FilledWeeklyPositions);
        Assert.All(result.WeeklyAssignments, a =>
        {
            Assert.Null(a.Lector1Name);
            Assert.Null(a.Lector2Name);
            Assert.False(string.IsNullOrWhiteSpace(a.UnfilledReason));
        });
        foreach (string forbidden in new[] { "WanitaCuti", "WanitaIzin", "WanitaAbsen", "WanitaExclude" })
        {
            Assert.DoesNotContain(result.WeeklyAssignments, a => a.Lector1Name == forbidden || a.Lector2Name == forbidden);
        }
    }

    [Fact]
    public void WeeklyMass_GenderPairing_EnforcesWeeklyMaxOnePerWeek_AndChecksPerGenderCapacity()
    {
        // 10 Laki-laki + 4 Perempuan -> 14 total (>= 12), yet Perempuan < 6 so weekly per-gender capacity warning MUST fire
        // and each Perempuan can still serve AT MOST 1 Weekly Mass per week.
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 10; i++)
        {
            lectors.Add(Lector(i + 1, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"));
        }
        for (int i = 1; i <= 4; i++)
        {
            lectors.Add(Lector(i + 11, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan"));
        }

        ScheduleGenerationResult result = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = lectors },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2));

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w =>
            w.Category == ScheduleWarningCategory.InsufficientSlots &&
            w.Message.Contains("Perempuan", StringComparison.OrdinalIgnoreCase));

        // Max 4 pairs per week * 2 weeks = 8 pairs = 16 filled positions
        Assert.Equal(16, result.FilledWeeklyPositions);

        // Verify strict max-1-per-week per lector
        foreach (int week in new[] { 1, 2 })
        {
            List<string> assignedInWeek = result.WeeklyAssignments
                .Where(a => a.Slot.Week == week && a.IsFullyFilled)
                .SelectMany(a => new[] { a.Lector1Name!, a.Lector2Name! })
                .ToList();
            Assert.Equal(assignedInWeek.Count, assignedInWeek.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }
    }

    [Fact]
    public void DailyMass_RemainsCompletelyUnaffectedByGender()
    {
        // All-male pool (6 Laki-laki, 0 Perempuan) -> Daily Mass fills 100% of 17 slots with zero gender restrictions
        var malesOnly = Enumerable.Range(1, 6)
            .Select(i => Lector(i + 1, $"PriaHarian{i:D2}", "Ya", "Tidak", gender: "Laki-laki"))
            .ToList();

        ScheduleGenerationResult result = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = malesOnly },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1));

        Assert.True(result.IsValid);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.All(result.DailyAssignments, a => Assert.False(string.IsNullOrWhiteSpace(a.LectorName)));
        Assert.True(result.WorkloadMetrics.DailySpread <= 1);
    }

    // =========================================================================
    // Controlled Randomization, Seed Reproducibility & Multi-Seed Variety
    // =========================================================================

    [Fact]
    public void Randomization_DifferentSeeds_ProduceVariedDailyAndWeeklySchedules_WhilePreservingAllHardAndSoftConstraints()
    {
        var lectors = new List<RawLectorInputRow>();
        int row = 2;
        for (int i = 1; i <= 8; i++)
        {
            lectors.Add(Lector(row++, $"Pria{i:D2}", "Ya", "Tidak", gender: "Laki-laki"));
        }
        for (int i = 1; i <= 10; i++)
        {
            lectors.Add(Lector(row++, $"Wanita{i:D2}", "Ya", "Tidak", gender: "Perempuan"));
        }

        // Add constrained/ineligible profiles to verify hard rules are never bypassed across seeds
        lectors.Add(Lector(row++, "IzinOnly", "Tidak", "Ya", gender: "Perempuan"));
        lectors.Add(new RawLectorInputRow
        {
            SourceRowNumber = row++,
            Name = "CutiLektor",
            Gender = "Perempuan",
            AttendedMonthlyMeeting = "Ya",
            ExcusedMonthlyMeeting = "Tidak",
            SedangCuti = "Ya"
        });
        lectors.Add(Lector(row++, "AbsenLektor", "Tidak", "Tidak", gender: "Laki-laki"));

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "Pria01", "exclude", massType: "harian", dayOfWeek: "Senin"),
                Request(3, "Wanita01", "exclude", massType: "mingguan", dayOfWeek: "Sabtu"),
                Request(4, "Wanita02", "include", priority: "5", massType: "mingguan", dayOfWeek: "Minggu", time: "07:00", weekStart: "1", weekEnd: "1")
            ]
        };

        int[] seeds = [101, 202, 303, 404, 505];
        var dailySignatures = new HashSet<string>(StringComparer.Ordinal);
        var weeklySlotSignatures = new HashSet<string>(StringComparer.Ordinal);
        var weeklyCoupleSets = new HashSet<string>(StringComparer.Ordinal);

        foreach (int seed in seeds)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 4, randomSeed: seed));

            Assert.True(result.IsValid);
            Assert.Equal(seed, result.RandomSeed);

            // Zero unnecessary unfilled slots
            Assert.Equal(result.DailyAssignments.Count, result.FilledDailySlots);
            Assert.Equal(result.TotalWeeklyPositions, result.FilledWeeklyPositions);

            // Hard exclusions: OnLeave, Unexcused, Excused caps, Specific excludes
            Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName is "CutiLektor" or "AbsenLektor");
            Assert.DoesNotContain(result.WeeklyAssignments, w =>
                w.Lector1Name is "CutiLektor" or "AbsenLektor" or "IzinOnly" ||
                w.Lector2Name is "CutiLektor" or "AbsenLektor" or "IzinOnly");
            Assert.True(result.DailyAssignments.Count(a => a.LectorName == "IzinOnly") <= 1);
            Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "Pria01" && a.Slot.DayOfWeek == DayOfWeek.Monday);
            Assert.DoesNotContain(result.WeeklyAssignments, w =>
                w.Slot.DayOfWeek == DayOfWeek.Saturday && (w.Lector1Name == "Wanita01" || w.Lector2Name == "Wanita01"));

            // High-priority include honored regardless of seed
            WeeklyScheduleAssignment wk1Sun07 = result.WeeklyAssignments.Single(w =>
                w.Slot.Week == 1 && w.Slot.DayOfWeek == DayOfWeek.Sunday && w.Slot.Time == "07:00");
            Assert.True(wk1Sun07.Lector1Name == "Wanita02" || wk1Sun07.Lector2Name == "Wanita02");

            // Hard Daily Mass spacing (|d1 - d2| >= 2)
            foreach (IGrouping<int?, DailyScheduleAssignment> group in result.DailyAssignments.GroupBy(a => a.LectorId))
            {
                List<DateOnly> dates = group.Select(a => a.Slot.Date).OrderBy(d => d).ToList();
                for (int i = 1; i < dates.Count; i++)
                {
                    Assert.True(dates[i].DayNumber - dates[i - 1].DayNumber >= 2);
                }
            }

            // Hard Weekly Mass rules: 2 distinct lectors, zero Laki-laki + Laki-laki, max 1 per weekend
            foreach (WeeklyScheduleAssignment w in result.WeeklyAssignments)
            {
                Assert.True(w.IsFullyFilled);
                Assert.NotEqual(w.Lector1Id, w.Lector2Id);
                Assert.False(w.Lector1Gender == LectorGender.LakiLaki && w.Lector2Gender == LectorGender.LakiLaki);
                Assert.True(w.Lector1Gender == LectorGender.Perempuan || w.Lector2Gender == LectorGender.Perempuan);
            }

            foreach (IGrouping<DateOnly, WeeklyScheduleAssignment> weekend in result.WeeklyAssignments.GroupBy(w => w.Slot.DayOfWeek == DayOfWeek.Saturday ? w.Slot.Date.AddDays(1) : w.Slot.Date))
            {
                List<int> assignedIds = weekend.SelectMany(w => new[] { w.Lector1Id!.Value, w.Lector2Id!.Value }).ToList();
                Assert.Equal(assignedIds.Count, assignedIds.Distinct().Count());
            }

            // Minimum quotas and fair workload spread
            Assert.All(
                result.LectorSummaries.Where(s => s.Eligibility == LectorAttendanceEligibility.Attended),
                s => Assert.True(s.MeetsMinimumQuotas));
            Assert.True(result.WorkloadMetrics.DailySpread <= 1);
            Assert.True(result.WorkloadMetrics.WeeklySpread <= 1);

            dailySignatures.Add(string.Join(",", result.DailyAssignments.Select(a => $"{a.Slot.SlotId}:{a.LectorId}")));
            weeklySlotSignatures.Add(string.Join(",", result.WeeklyAssignments.Select(w => $"{w.Slot.SlotId}:{w.Lector1Id}+{w.Lector2Id}")));
            weeklyCoupleSets.Add(string.Join(",", result.WeeklyAssignments
                .Select(w => $"{Math.Min(w.Lector1Id!.Value, w.Lector2Id!.Value)}+{Math.Max(w.Lector1Id!.Value, w.Lector2Id!.Value)}")
                .OrderBy(p => p, StringComparer.Ordinal)));
        }

        // Different seeds must produce genuinely varied Daily sequences, Weekly slot assignments, and Weekly couples
        Assert.True(dailySignatures.Count >= 4, $"Expected varied Daily schedules across 5 seeds, got {dailySignatures.Count} distinct.");
        Assert.True(weeklySlotSignatures.Count >= 4, $"Expected varied Weekly slot assignments across 5 seeds, got {weeklySlotSignatures.Count} distinct.");
        Assert.True(weeklyCoupleSets.Count >= 4, $"Expected varied Weekly Mass couples across 5 seeds, got {weeklyCoupleSets.Count} distinct.");
    }

    [Fact]
    public void Randomization_DefaultNullSeed_GeneratesNonFixedSeedAndValidSchedule()
    {
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 14)
            .Select(i => Lector(i + 1, $"AutoSeed{i:D2}", "Ya", "Tidak", gender: i % 2 == 0 ? "Laki-laki" : "Perempuan"))
            .ToList();
        var batch = new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = lectors };
        ScheduleCycleConfig config = ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2);
        Assert.Null(config.RandomSeed);

        var observedSeeds = new HashSet<int>();
        for (int run = 0; run < 6; run++)
        {
            ScheduleGenerationResult result = _generator.Generate(batch, config);
            Assert.True(result.IsValid);
            Assert.True(result.RandomSeed >= 0);
            Assert.Equal(result.DailyAssignments.Count, result.FilledDailySlots);
            Assert.Equal(result.TotalWeeklyPositions, result.FilledWeeklyPositions);
            observedSeeds.Add(result.RandomSeed);
        }

        Assert.True(observedSeeds.Count >= 2, "Default null RandomSeed should generate non-fixed seeds across consecutive runs.");
    }

    [Fact]
    public void Randomization_HigherPriorityIncludeRequest_AlwaysWinsRegardlessOfSeed()
    {
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 14)
            .Select(i => Lector(i + 1, $"PrefLektor{i:D2}", "Ya", "Tidak", gender: i % 2 == 0 ? "Laki-laki" : "Perempuan"))
            .ToList();

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors,
            RequestRows =
            [
                // Two females competing for the exact same Daily slot: priority 5 must ALWAYS beat priority 1 across all seeds
                Request(2, "PrefLektor01", "include", priority: "1", massType: "harian", specificDate: "2026-06-01", time: "05:30"),
                Request(3, "PrefLektor03", "include", priority: "5", massType: "harian", specificDate: "2026-06-01", time: "05:30"),
                // Two males competing for the exact same Weekly slot (at most 1 Laki-laki per slot): priority 5 must ALWAYS beat priority 1
                Request(4, "PrefLektor02", "include", priority: "1", massType: "mingguan", specificDate: "2026-06-07", time: "07:00"),
                Request(5, "PrefLektor04", "include", priority: "5", massType: "mingguan", specificDate: "2026-06-07", time: "07:00")
            ]
        };

        for (int seed = 1; seed <= 10; seed++)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1, randomSeed: seed));

            Assert.True(result.IsValid);

            DailyScheduleAssignment mon0530 = result.DailyAssignments.Single(a =>
                a.Slot.Date == new DateOnly(2026, 6, 1) && a.Slot.Time == "05:30");
            Assert.Equal("PrefLektor03", mon0530.LectorName);

            WeeklyScheduleAssignment sun0700 = result.WeeklyAssignments.Single(w =>
                w.Slot.Date == new DateOnly(2026, 6, 7) && w.Slot.Time == "07:00");
            Assert.True(sun0700.Lector1Name == "PrefLektor04" || sun0700.Lector2Name == "PrefLektor04");
            Assert.False(sun0700.Lector1Name == "PrefLektor02" || sun0700.Lector2Name == "PrefLektor02");
        }
    }

    [Fact]
    public void Randomization_SingleFeasibleSolution_ProducesExactValidSolutionAcrossAllSeeds()
    {
        // Only 2 attended lectors (1 Laki-laki + 1 Perempuan), both excluded from all Weekly slots EXCEPT Sunday 07:00,
        // and only 1 lector available for Monday 05:30 while excluded from other days.
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows =
            [
                Lector(2, "SoloPria", "Ya", "Tidak", gender: "Laki-laki"),
                Lector(3, "SoloWanita", "Ya", "Tidak", gender: "Perempuan")
            ],
            RequestRows =
            [
                Request(2, "SoloPria", "exclude", massType: "mingguan", dayOfWeek: "Sabtu"),
                Request(3, "SoloPria", "exclude", massType: "mingguan", time: "09:00"),
                Request(4, "SoloPria", "exclude", massType: "mingguan", time: "16:30"),
                Request(5, "SoloPria", "exclude", massType: "mingguan", time: "18:30"),
                Request(6, "SoloWanita", "exclude", massType: "mingguan", dayOfWeek: "Sabtu"),
                Request(7, "SoloWanita", "exclude", massType: "mingguan", time: "09:00"),
                Request(8, "SoloWanita", "exclude", massType: "mingguan", time: "16:30"),
                Request(9, "SoloWanita", "exclude", massType: "mingguan", time: "18:30")
            ]
        };

        for (int seed = 10; seed < 20; seed++)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1, randomSeed: seed));

            Assert.True(result.IsValid);
            WeeklyScheduleAssignment sun07 = result.WeeklyAssignments.Single(w =>
                w.Slot.DayOfWeek == DayOfWeek.Sunday && w.Slot.Time == "07:00");
            Assert.True(sun07.IsFullyFilled);
            Assert.Equal("SoloPria", sun07.Lector1Name);
            Assert.Equal("SoloWanita", sun07.Lector2Name);
            Assert.Equal(2, result.FilledWeeklyPositions);
        }
    }

    [Fact]
    public void Randomization_TightDailySpacingCapacity_NeverCausesUnnecessaryUnfilledSlotsAcross30Seeds()
    {
        var batch = new ScheduleInputBatch
        {
            LectorRows =
            [
                Lector(2, "Tight1", "Ya", "Tidak", gender: "Laki-laki"),
                Lector(3, "Tight2", "Ya", "Tidak", gender: "Perempuan"),
                Lector(4, "Tight3", "Ya", "Tidak", gender: "Laki-laki"),
                Lector(5, "Tight4", "Ya", "Tidak", gender: "Perempuan")
            ]
        };

        for (int seed = 1; seed <= 30; seed++)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1, randomSeed: seed));

            Assert.True(result.IsValid);
            string diag = $"Seed={seed}, Filled={result.FilledDailySlots}, Assignments=" +
                string.Join(" | ", result.DailyAssignments
                    .Where(a => a.IsFilled)
                    .GroupBy(a => a.LectorName)
                    .Select(g => $"{g.Key}:[{string.Join(",", g.Select(x => x.Slot.DayNameIndonesian))}]"));
            Assert.True(result.FilledDailySlots == 12, diag);
            Assert.Equal(4, result.FilledWeeklyPositions);
        }
    }

    // =========================================================================
    // High-Priority Specific Request Matching, Scheduling & Fulfillment Tests
    // =========================================================================

    [Fact]
    public void HighPriorityInclude_LuciReproductionCase_AttendedAndExcused_AlwaysAssignedAcross20Seeds()
    {
        // Exact reproduction case:
        // Lector: Luci | Mode: include | Mass Type: harian | Period: pagi | Time: 05:30 | Specific Date: 2027-01-07 | Priority: high
        foreach (bool luciIsExcused in new[] { false, true })
        {
            var lectorRows = new List<RawLectorInputRow>
            {
                Lector(2, "Luci", attended: luciIsExcused ? "Tidak" : "Ya", excused: luciIsExcused ? "Ya" : "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
                Lector(3, "Maura", "Ya", "Tidak", gender: "Perempuan")
            };

            for (int i = 1; i <= 14; i++)
            {
                lectorRows.Add(Lector(
                    3 + i,
                    $"Lektor{i:D2}",
                    "Ya",
                    "Tidak",
                    gender: i % 2 == 0 ? "Laki-laki" : "Perempuan"));
            }

            var requestRows = new List<RawRequestInputRow>
            {
                new()
                {
                    SourceRowNumber = 2,
                    LectorName = "Luci",
                    RequestMode = "include",
                    MassType = "harian",
                    TimePeriod = "pagi",
                    Time = "05:30",
                    SpecificDate = "2027-01-07",
                    Priority = "high"
                }
            };

            // For Attended Luci, also add a second high-priority Daily request on 2027-01-14 to verify
            // Phase 1A + Phase 2A + post-pass optimization honors BOTH without Maura stealing 2027-01-07.
            if (!luciIsExcused)
            {
                requestRows.Add(new RawRequestInputRow
                {
                    SourceRowNumber = 202,
                    LectorName = "Luci",
                    RequestMode = "include",
                    MassType = "harian",
                    TimePeriod = "pagi",
                    Time = "05:30",
                    SpecificDate = "2027-01-14",
                    Priority = "high"
                });
            }

            var batch = new ScheduleInputBatch
            {
                HasGeneralAvailabilityColumns = false,
                HasSpecificRequestFlagColumn = true,
                RequestsSheetDisplayName = "Specific Requests",
                LectorRows = lectorRows,
                RequestRows = requestRows
            };

            for (int seed = 1; seed <= 20; seed++)
            {
                ScheduleGenerationResult result = _generator.Generate(
                    batch,
                    ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: seed));

                Assert.True(result.IsValid, string.Join("; ", result.ValidationErrors.Select(e => e.FormattedMessage)));

                DailyScheduleAssignment targetSlot = result.DailyAssignments.Single(a =>
                    a.Slot.Date == new DateOnly(2027, 1, 7) && a.Slot.Time == "05:30");

                Assert.True(
                    targetSlot.LectorName == "Luci",
                    $"Expected Luci (Excused={luciIsExcused}) on 2027-01-07 05:30 (seed={seed}), but got '{targetSlot.LectorName}'.");

                RequestFulfillmentReport report = result.RequestFulfillments.Single(r =>
                    r.LectorName == "Luci" && r.RequestedDate == new DateOnly(2027, 1, 7));
                Assert.Equal(RequestFulfillmentStatus.Fulfilled, report.Status);
                Assert.True(report.IsFulfilled);
                Assert.Equal("high", report.PriorityLabel);
                Assert.Equal("05:30", report.RequestedTime);
                Assert.Equal(1, report.MatchingSlotCount);
                Assert.Equal(1, report.FulfilledSlotCount);
                Assert.Contains("2027-01-07 05:30", report.Reason, StringComparison.Ordinal);

                if (luciIsExcused)
                {
                    // Excused hard cap max_harian = 1 and max_mingguan = 0 must still be strictly enforced
                    LectorDutySummary luciSummary = result.LectorSummaries.Single(s => s.LectorName == "Luci");
                    Assert.Equal(1, luciSummary.DailyDuties);
                    Assert.Equal(0, luciSummary.WeeklyDuties);
                }
                else
                {
                    DailyScheduleAssignment secondSlot = result.DailyAssignments.Single(a =>
                        a.Slot.Date == new DateOnly(2027, 1, 14) && a.Slot.Time == "05:30");
                    Assert.Equal("Luci", secondSlot.LectorName);
                }
            }
        }
    }

    [Fact]
    public void PriorityLevels_LowNormalMediumHigh_OrderedPrecedenceAndCompetingOptimizationReport()
    {
        var lectorRows = new List<RawLectorInputRow>
        {
            Lector(2, "HighLector", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
            Lector(3, "MediumLector", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
            Lector(4, "NormalLector", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
            Lector(5, "LowLector", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya")
        };

        for (int i = 1; i <= 12; i++)
        {
            lectorRows.Add(Lector(5 + i, $"Pool{i:D2}", "Ya", "Tidak", gender: i % 2 == 0 ? "Laki-laki" : "Perempuan"));
        }

        // Test 1: high vs medium vs normal vs low on 2027-01-07 05:30 -> high MUST win across all seeds
        var batchHighVsOthers = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = false,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectorRows,
            RequestRows =
            [
                Request(2, "LowLector", "include", priority: "low", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(3, "NormalLector", "include", priority: "normal", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(4, "MediumLector", "include", priority: "medium", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(5, "HighLector", "include", priority: "high", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07")
            ]
        };

        for (int seed = 100; seed < 110; seed++)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batchHighVsOthers,
                ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: seed));

            Assert.True(result.IsValid);
            DailyScheduleAssignment slot = result.DailyAssignments.Single(a =>
                a.Slot.Date == new DateOnly(2027, 1, 7) && a.Slot.Time == "05:30");
            Assert.Equal("HighLector", slot.LectorName);

            RequestFulfillmentReport highReport = result.RequestFulfillments.Single(r => r.LectorName == "HighLector");
            Assert.Equal(RequestFulfillmentStatus.Fulfilled, highReport.Status);
            Assert.Equal("high", highReport.PriorityLabel);

            RequestFulfillmentReport mediumReport = result.RequestFulfillments.Single(r => r.LectorName == "MediumLector");
            Assert.False(mediumReport.IsFulfilled);
            Assert.Equal("medium", mediumReport.PriorityLabel);
            Assert.True(
                mediumReport.Status is RequestFulfillmentStatus.NotSelectedDueToOptimization or RequestFulfillmentStatus.NotFulfilledSchedulingConstraint);
        }

        // Test 2: medium vs low on 2027-01-07 05:30 -> medium MUST win across all seeds
        var batchMediumVsLow = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = false,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectorRows,
            RequestRows =
            [
                Request(2, "LowLector", "include", priority: "low", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(3, "MediumLector", "include", priority: "medium", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07")
            ]
        };

        for (int seed = 200; seed < 210; seed++)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batchMediumVsLow,
                ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: seed));

            Assert.True(result.IsValid);
            DailyScheduleAssignment slot = result.DailyAssignments.Single(a =>
                a.Slot.Date == new DateOnly(2027, 1, 7) && a.Slot.Time == "05:30");
            Assert.Equal("MediumLector", slot.LectorName);
        }
    }

    [Fact]
    public void HighPriorityInclude_HardEligibilityRestrictions_NeverOverridden_AndReportedAsHardEligibility()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = false,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                Lector(2, "UnexcusedLuci", "Tidak", "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
                Lector(3, "OnLeaveLuci", "Ya", "Tidak", gender: "Perempuan", sedangCuti: "Ya", hasSpecific: "Ya"),
                Lector(4, "ExcusedWeeklyLuci", "Tidak", "Ya", gender: "Perempuan", hasSpecific: "Ya"),
                Lector(5, "EligibleA", "Ya", "Tidak", gender: "Perempuan"),
                Lector(6, "EligibleB", "Ya", "Tidak", gender: "Laki-laki"),
                Lector(7, "EligibleC", "Ya", "Tidak", gender: "Perempuan"),
                Lector(8, "EligibleD", "Ya", "Tidak", gender: "Laki-laki")
            ],
            RequestRows =
            [
                Request(2, "UnexcusedLuci", "include", priority: "high", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(3, "OnLeaveLuci", "include", priority: "high", massType: "harian", timePeriod: "pagi", time: "06:00", specificDate: "2027-01-07"),
                Request(4, "ExcusedWeeklyLuci", "include", priority: "high", massType: "mingguan", timePeriod: "pagi", time: "07:00", specificDate: "2027-01-10")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: 42));

        Assert.True(result.IsValid);
        Assert.Equal(0, result.LectorSummaries.Single(s => s.LectorName == "UnexcusedLuci").TotalDuties);
        Assert.Equal(0, result.LectorSummaries.Single(s => s.LectorName == "OnLeaveLuci").TotalDuties);
        Assert.Equal(0, result.LectorSummaries.Single(s => s.LectorName == "ExcusedWeeklyLuci").WeeklyDuties);

        RequestFulfillmentReport unexcusedRep = result.RequestFulfillments.Single(r => r.LectorName == "UnexcusedLuci");
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledHardEligibility, unexcusedRep.Status);
        Assert.Contains("Unexcused", unexcusedRep.Reason, StringComparison.OrdinalIgnoreCase);

        RequestFulfillmentReport onLeaveRep = result.RequestFulfillments.Single(r => r.LectorName == "OnLeaveLuci");
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledHardEligibility, onLeaveRep.Status);
        Assert.Contains("sedang_cuti", onLeaveRep.Reason, StringComparison.OrdinalIgnoreCase);

        RequestFulfillmentReport excusedWeeklyRep = result.RequestFulfillments.Single(r => r.LectorName == "ExcusedWeeklyLuci");
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledHardEligibility, excusedWeeklyRep.Status);
        Assert.Contains("max_mingguan = 0", excusedWeeklyRep.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HighPriorityInclude_HardSchedulingConstraints_NeverOverridden_AndReportedAsSchedulingConstraint()
    {
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                // General availability mismatch: only Harian Sore, requests Harian Pagi 05:30
                Lector(2, "SoreOnly", "Ya", "Tidak", gender: "Perempuan", harianSore: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya"),
                // Hard exclude overrides high include on same date
                Lector(3, "ExcludedSameDay", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya"),
                // Consecutive-day Daily requests (2027-01-06 and 2027-01-07)
                Lector(4, "ConsecutiveDaily", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya"),
                // Same-weekend Weekly requests (2027-01-09 Sat and 2027-01-10 Sun)
                Lector(5, "SameWeekendWeekly", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya"),
                // Out-of-cycle date (2027-02-07 in Jan 2027 cycle)
                Lector(6, "OutOfCycle", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya", hasSpecific: "Ya"),
                Lector(7, "Helper01", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya"),
                Lector(8, "Helper02", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya"),
                Lector(9, "Helper03", "Ya", "Tidak", gender: "Laki-laki", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya"),
                Lector(10, "Helper04", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya"),
                Lector(11, "Helper05", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya"),
                Lector(12, "Helper06", "Ya", "Tidak", gender: "Perempuan", harianKapanSaja: "Ya", mingguanKapanSaja: "Ya")
            ],
            RequestRows =
            [
                Request(2, "SoreOnly", "include", priority: "high", massType: "harian", timePeriod: "pagi", time: "05:30", specificDate: "2027-01-07"),
                Request(3, "ExcludedSameDay", "exclude", massType: "harian", specificDate: "2027-01-07"),
                Request(4, "ExcludedSameDay", "include", priority: "high", massType: "harian", timePeriod: "pagi", time: "06:00", specificDate: "2027-01-07"),
                Request(5, "ConsecutiveDaily", "include", priority: "high", massType: "harian", time: "05:30", specificDate: "2027-01-06"),
                Request(6, "ConsecutiveDaily", "include", priority: "high", massType: "harian", time: "05:30", specificDate: "2027-01-07"),
                Request(7, "SameWeekendWeekly", "include", priority: "high", massType: "mingguan", time: "16:30", specificDate: "2027-01-09"),
                Request(8, "SameWeekendWeekly", "include", priority: "high", massType: "mingguan", time: "07:00", specificDate: "2027-01-10"),
                Request(9, "OutOfCycle", "include", priority: "high", massType: "harian", time: "05:30", specificDate: "2027-02-07")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: 77));

        Assert.True(result.IsValid);

        // 1. General Availability never overridden
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "SoreOnly" && a.Slot.Time == "05:30");
        RequestFulfillmentReport soreRep = result.RequestFulfillments.Single(r => r.LectorName == "SoreOnly");
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, soreRep.Status);
        Assert.Contains("General Availability", soreRep.Reason, StringComparison.OrdinalIgnoreCase);

        // 2. Hard exclude never overridden
        Assert.DoesNotContain(result.DailyAssignments, a => a.LectorName == "ExcludedSameDay" && a.Slot.Date == new DateOnly(2027, 1, 7));
        RequestFulfillmentReport excRep = result.RequestFulfillments.Single(r => r.LectorName == "ExcludedSameDay" && r.Mode == RequestMode.Exclude);
        Assert.Equal(RequestFulfillmentStatus.Fulfilled, excRep.Status);
        RequestFulfillmentReport incBlockedRep = result.RequestFulfillments.Single(r => r.LectorName == "ExcludedSameDay" && r.Mode == RequestMode.Include);
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, incBlockedRep.Status);
        Assert.Contains("exclude", incBlockedRep.Reason, StringComparison.OrdinalIgnoreCase);

        // 3. Consecutive-day Daily spacing never overridden (exactly 1 fulfilled, 1 blocked by spacing)
        List<RequestFulfillmentReport> consecReps = result.RequestFulfillments
            .Where(r => r.LectorName == "ConsecutiveDaily")
            .ToList();
        Assert.Equal(1, consecReps.Count(r => r.IsFulfilled));
        RequestFulfillmentReport blockedConsec = consecReps.Single(r => !r.IsFulfilled);
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, blockedConsec.Status);
        Assert.Contains("spacing", blockedConsec.Reason, StringComparison.OrdinalIgnoreCase);

        // 4. Weekly max-1/week never overridden (exactly 1 fulfilled, 1 blocked by max-1/week)
        List<RequestFulfillmentReport> weekendReps = result.RequestFulfillments
            .Where(r => r.LectorName == "SameWeekendWeekly")
            .ToList();
        Assert.Equal(1, weekendReps.Count(r => r.IsFulfilled));
        RequestFulfillmentReport blockedWeekend = weekendReps.Single(r => !r.IsFulfilled);
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, blockedWeekend.Status);
        Assert.Contains("max-1-per-week", blockedWeekend.Reason, StringComparison.OrdinalIgnoreCase);

        // 5. Out-of-cycle date reported as scheduling constraint (no matching slot)
        RequestFulfillmentReport outOfCycleRep = result.RequestFulfillments.Single(r => r.LectorName == "OutOfCycle");
        Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, outOfCycleRep.Status);
        Assert.Equal(0, outOfCycleRep.MatchingSlotCount);
        Assert.Contains("no Mass slot", outOfCycleRep.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void HighPriorityInclude_WeeklyGenderPairingRestriction_NeverOverridden_AndReportedAccurately()
    {
        // Only 2 Laki-laki attended lectors (0 Perempuan): Laki-laki + Laki-laki is strictly disallowed
        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = false,
            HasSpecificRequestFlagColumn = true,
            LectorRows =
            [
                Lector(2, "PriaA", "Ya", "Tidak", gender: "Laki-laki", hasSpecific: "Ya"),
                Lector(3, "PriaB", "Ya", "Tidak", gender: "Laki-laki", hasSpecific: "Ya")
            ],
            RequestRows =
            [
                Request(2, "PriaA", "include", priority: "high", massType: "mingguan", time: "07:00", specificDate: "2027-01-10"),
                Request(3, "PriaB", "include", priority: "high", massType: "mingguan", time: "07:00", specificDate: "2027-01-10")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2027, 1, randomSeed: 123));

        Assert.True(result.IsValid);
        Assert.Equal(0, result.FilledWeeklyPositions);

        Assert.All(result.RequestFulfillments, rep =>
        {
            Assert.Equal(RequestFulfillmentStatus.NotFulfilledSchedulingConstraint, rep.Status);
            Assert.Contains("gender pairing", rep.Reason, StringComparison.OrdinalIgnoreCase);
        });
    }

    // =========================================================================
    // Phase 13: Soft Consecutive-Day Duty Avoidance Across Daily & Weekly Mass
    // =========================================================================

    [Fact]
    public void ConsecutiveDayDetector_IdentifiesAllFourMassTypeCombinations_WithoutDoubleCounting_AndExcludesSameDay()
    {
        // Covers Scenarios 1, 2, 3, 4, 5, and 9 directly via the detector on actual DateOnly dates:
        // - Scenario 1: Friday Harian (2026-06-05) -> Saturday Harian (2026-06-06)
        // - Scenario 2: Friday Harian (2026-06-05) -> Saturday Mingguan (2026-06-06)
        // - Scenario 3: Saturday Harian (2026-06-06) -> Sunday Mingguan (2026-06-07)
        // - Scenario 4: Saturday Mingguan (2026-06-06) -> Sunday Harian (2026-06-07)
        // - Scenario 5: Saturday Mingguan (2026-06-06) -> Sunday Mingguan (2026-06-07)
        // - Scenario 9: Same-day Saturday Harian (2026-06-06) + Saturday Mingguan (2026-06-06) NOT reported
        static MassSlot MakeSlot(int id, DateOnly date, string time, MassType type) => new()
        {
            SlotId = id,
            Date = date,
            DayOfWeek = date.DayOfWeek,
            DayNameIndonesian = MassSlotGenerator.GetIndonesianDayName(date.DayOfWeek),
            Time = time,
            MassType = type,
            Week = 1,
            RequiredLectors = type == MassType.Harian ? 1 : 2
        };

        var fri = new DateOnly(2026, 6, 5);
        var sat = new DateOnly(2026, 6, 6);
        var sun = new DateOnly(2026, 6, 7);
        var mon = new DateOnly(2026, 6, 8);

        var daily = new List<DailyScheduleAssignment>
        {
            // Lector 1: Fri Harian -> Sat Harian (Scenario 1)
            new() { Slot = MakeSlot(1, fri, "05:30", MassType.Harian), LectorId = 1, LectorName = "LektorHH" },
            new() { Slot = MakeSlot(2, sat, "06:00", MassType.Harian), LectorId = 1, LectorName = "LektorHH" },
            // Lector 2: Fri Harian -> Sat Mingguan (Scenario 2)
            new() { Slot = MakeSlot(3, fri, "17:30", MassType.Harian), LectorId = 2, LectorName = "LektorHM" },
            // Lector 3: Sat Harian -> Sun Mingguan (Scenario 3)
            new() { Slot = MakeSlot(4, sat, "05:30", MassType.Harian), LectorId = 3, LectorName = "LektorSatHSunM" },
            // Lector 4: Sat Mingguan -> Sun Harian (Scenario 4)
            new() { Slot = MakeSlot(5, sun, "05:30", MassType.Harian), LectorId = 4, LectorName = "LektorMH" },
            // Lector 6: Same-day ONLY (Sat Harian + Sat Mingguan -> Scenario 9, must produce 0 notices)
            new() { Slot = MakeSlot(6, sat, "06:00", MassType.Harian), LectorId = 6, LectorName = "LektorSameDay" },
            // Lector 7: Sun Mingguan -> Mon Harian (consecutive across weekend into Monday)
            new() { Slot = MakeSlot(7, mon, "05:30", MassType.Harian), LectorId = 7, LectorName = "LektorSunMMonH" }
        };

        var weekly = new List<WeeklyScheduleAssignment>
        {
            // Lector 2 on Sat Mingguan; Lector 5 on Sat Mingguan + Sun Mingguan (Scenario 5)
            new()
            {
                Slot = MakeSlot(101, sat, "16:30", MassType.Mingguan),
                Lector1Id = 2, Lector1Name = "LektorHM", Lector1Gender = LectorGender.Perempuan,
                Lector2Id = 5, Lector2Name = "LektorMM", Lector2Gender = LectorGender.Perempuan
            },
            // Lector 4 on Sat Mingguan; Lector 6 on Sat Mingguan (same-day with slot 6)
            new()
            {
                Slot = MakeSlot(102, sat, "18:30", MassType.Mingguan),
                Lector1Id = 4, Lector1Name = "LektorMH", Lector1Gender = LectorGender.Perempuan,
                Lector2Id = 6, Lector2Name = "LektorSameDay", Lector2Gender = LectorGender.Perempuan
            },
            // Lector 3 on Sun Mingguan; Lector 5 on Sun Mingguan
            new()
            {
                Slot = MakeSlot(103, sun, "07:00", MassType.Mingguan),
                Lector1Id = 3, Lector1Name = "LektorSatHSunM", Lector1Gender = LectorGender.Perempuan,
                Lector2Id = 5, Lector2Name = "LektorMM", Lector2Gender = LectorGender.Perempuan
            },
            // Lector 7 on Sun Mingguan
            new()
            {
                Slot = MakeSlot(104, sun, "18:30", MassType.Mingguan),
                Lector1Id = 7, Lector1Name = "LektorSunMMonH", Lector1Gender = LectorGender.Perempuan
            }
        };

        IReadOnlyList<ConsecutiveDayAssignmentNotice> notices =
            DutyScheduleGenerator.DetectConsecutiveDayAssignments(daily, weekly);

        // Exactly 6 distinct consecutive-day pairs (1 each for Lectors 1,2,3,4,5,7; 0 for Lector 6 SameDay)
        Assert.Equal(6, notices.Count);

        ConsecutiveDayAssignmentNotice n1 = Assert.Single(notices, n => n.LectorId == 1);
        Assert.Equal(fri, n1.FirstDate);
        Assert.Equal(MassType.Harian, n1.FirstMassType);
        Assert.Equal(sat, n1.SecondDate);
        Assert.Equal(MassType.Harian, n1.SecondMassType);

        ConsecutiveDayAssignmentNotice n2 = Assert.Single(notices, n => n.LectorId == 2);
        Assert.Equal(fri, n2.FirstDate);
        Assert.Equal(MassType.Harian, n2.FirstMassType);
        Assert.Equal(sat, n2.SecondDate);
        Assert.Equal(MassType.Mingguan, n2.SecondMassType);

        ConsecutiveDayAssignmentNotice n3 = Assert.Single(notices, n => n.LectorId == 3);
        Assert.Equal(sat, n3.FirstDate);
        Assert.Equal(MassType.Harian, n3.FirstMassType);
        Assert.Equal(sun, n3.SecondDate);
        Assert.Equal(MassType.Mingguan, n3.SecondMassType);

        ConsecutiveDayAssignmentNotice n4 = Assert.Single(notices, n => n.LectorId == 4);
        Assert.Equal(sat, n4.FirstDate);
        Assert.Equal(MassType.Mingguan, n4.FirstMassType);
        Assert.Equal(sun, n4.SecondDate);
        Assert.Equal(MassType.Harian, n4.SecondMassType);

        ConsecutiveDayAssignmentNotice n5 = Assert.Single(notices, n => n.LectorId == 5);
        Assert.Equal(sat, n5.FirstDate);
        Assert.Equal(MassType.Mingguan, n5.FirstMassType);
        Assert.Equal(sun, n5.SecondDate);
        Assert.Equal(MassType.Mingguan, n5.SecondMassType);

        Assert.DoesNotContain(notices, n => n.LectorId == 6);

        ConsecutiveDayAssignmentNotice n7 = Assert.Single(notices, n => n.LectorId == 7);
        Assert.Equal(sun, n7.FirstDate);
        Assert.Equal(MassType.Mingguan, n7.FirstMassType);
        Assert.Equal(mon, n7.SecondDate);
        Assert.Equal(MassType.Harian, n7.SecondMassType);
    }

    [Fact]
    public void ConsecutiveDayAvoidance_AvoidsFridayHarianToSaturdayMingguan_AndSaturdayHarianToSundayMingguan_AcrossMultipleSeeds()
    {
        // Scenarios 2, 3, and 6: With 18 attended lectors (9 Laki-laki, 9 Perempuan) over a 2-week cycle,
        // plenty of equally valid non-conflicting alternatives exist. Across multiple seeds, the scheduler
        // must avoid consecutive-day cross-type assignments (Fri Harian->Sat Mingguan, Sat Harian->Sun Mingguan,
        // Sun Mingguan->Mon Harian) while preserving Daily spacing, Weekly max-1/week, gender pairing, and fairness.
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 18; i++)
        {
            string gender = i % 2 == 0 ? "Perempuan" : "Laki-laki";
            lectors.Add(Lector(i + 1, $"Lektor{i:D2}", "Ya", "Tidak", gender: gender));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors
        };

        int[] seeds = [11, 22, 33, 44, 55, 66, 77, 88];
        foreach (int seed in seeds)
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: seed));

            Assert.True(result.IsValid);
            Assert.Empty(result.Warnings);
            Assert.Equal(34, result.FilledDailySlots);
            Assert.Equal(24, result.FilledWeeklyPositions);
            Assert.True(result.WorkloadMetrics.DailySpread <= 1);
            Assert.True(result.WorkloadMetrics.WeeklySpread <= 1);

            // Zero consecutive-day assignments should remain when ample alternatives exist
            Assert.Empty(result.ConsecutiveDayAssignments);
            Assert.Empty(DutyScheduleGenerator.DetectConsecutiveDayAssignments(result.DailyAssignments, result.WeeklyAssignments));
        }
    }

    [Fact]
    public void ConsecutiveDayAvoidance_AvoidsAdjacentDailySlotWhenWeeklyIncludeFixesWeekend_AcrossSeeds()
    {
        // Scenario 2 & 3 reverse direction (Weekly -> Daily feedback):
        // Target lector 'Sinta' has a high-priority include on Sunday Mingguan (2026-06-07 07:00),
        // and another lector 'Budi' has a high-priority include on Saturday Mingguan (2026-06-06 16:30).
        // With 16 attended lectors over 2 weeks, Sinta must NOT be assigned to Sat Harian (2026-06-06)
        // or Mon Harian (2026-06-08), and Budi must NOT be assigned to Fri Harian (2026-06-05).
        var lectors = new List<RawLectorInputRow>
        {
            Lector(2, "Sinta", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya"),
            Lector(3, "Budi", "Ya", "Tidak", gender: "Laki-laki", hasSpecific: "Ya")
        };
        for (int i = 3; i <= 16; i++)
        {
            string gender = i % 2 == 0 ? "Perempuan" : "Laki-laki";
            lectors.Add(Lector(i + 1, $"Pool{i:D2}", "Ya", "Tidak", gender: gender));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "Sinta", "include", priority: "high", massType: "mingguan", time: "07:00", specificDate: "2026-06-07"),
                Request(3, "Budi", "include", priority: "high", massType: "mingguan", time: "16:30", specificDate: "2026-06-06")
            ]
        };

        foreach (int seed in new[] { 101, 202, 303, 404, 505 })
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: seed));

            Assert.True(result.IsValid);
            Assert.Empty(result.Warnings);
            Assert.All(result.RequestFulfillments, r => Assert.True(r.IsFulfilled));

            // Sinta got Sunday Mingguan 2026-06-07 and has NO adjacent Daily on 2026-06-06 or 2026-06-08
            Assert.DoesNotContain(result.DailyAssignments, a =>
                a.LectorName == "Sinta" &&
                (a.Slot.Date == new DateOnly(2026, 6, 6) || a.Slot.Date == new DateOnly(2026, 6, 8)));

            // Budi got Saturday Mingguan 2026-06-06 and has NO adjacent Daily on 2026-06-05
            Assert.DoesNotContain(result.DailyAssignments, a =>
                a.LectorName == "Budi" && a.Slot.Date == new DateOnly(2026, 6, 5));

            Assert.Empty(result.ConsecutiveDayAssignments);
        }
    }

    [Fact]
    public void ConsecutiveDayAvoidance_RemainsAllowedWhenUnavoidable_StaysValid_AndEmitsStructuredNotice()
    {
        // Scenario 7: In a 1-week schedule with exactly 12 attended lectors (12 Weekly positions),
        // every lector must serve on the weekend (4 on Sat Mingguan, 8 on Sun Mingguan).
        // The 2 Saturday Harian slots (2026-06-06) must therefore be assigned to lectors who also serve
        // on that weekend — the solver prefers Sat Harian + Sun Mingguan (consecutive, penalty 20,000)
        // over Sat Harian + Sat Mingguan (same-day, penalty 50,000), keeps the schedule completely valid,
        // and reports structured ConsecutiveDayAssignments notices with lector, both dates, both Mass types, and reason.
        List<RawLectorInputRow> lectors = Enumerable.Range(1, 12)
            .Select(i => Lector(i + 1, $"Tight{i:D2}", "Ya", "Tidak", gender: i <= 6 ? "Perempuan" : "Laki-laki"))
            .ToList();

        ScheduleGenerationResult result = _generator.Generate(
            new ScheduleInputBatch { HasGeneralAvailabilityColumns = true, LectorRows = lectors },
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 1, randomSeed: 42));

        Assert.True(result.IsValid);
        Assert.Empty(result.ValidationErrors);
        Assert.Empty(result.Warnings);
        Assert.Equal(17, result.FilledDailySlots);
        Assert.Equal(12, result.FilledWeeklyPositions);

        // Exactly 2 Saturday Harian -> Sunday Mingguan notices retained (0 Friday Harian -> Sat Mingguan!)
        Assert.Equal(2, result.ConsecutiveDayAssignments.Count);
        Assert.All(result.ConsecutiveDayAssignments, notice =>
        {
            Assert.False(string.IsNullOrWhiteSpace(notice.LectorName));
            Assert.Equal(new DateOnly(2026, 6, 6), notice.FirstDate);
            Assert.Equal(MassType.Harian, notice.FirstMassType);
            Assert.Equal(new DateOnly(2026, 6, 7), notice.SecondDate);
            Assert.Equal(MassType.Mingguan, notice.SecondMassType);
            Assert.Equal(1, notice.SecondDate.DayNumber - notice.FirstDate.DayNumber);
            Assert.False(string.IsNullOrWhiteSpace(notice.FirstTime));
            Assert.False(string.IsNullOrWhiteSpace(notice.SecondTime));
            Assert.False(string.IsNullOrWhiteSpace(notice.Reason));

            string summary = notice.FormatSummaryMessage();
            Assert.Contains(notice.LectorName, summary);
            Assert.Contains("2026-06-06", summary);
            Assert.Contains("2026-06-07", summary);
            Assert.Contains("Harian", summary);
            Assert.Contains("Mingguan", summary);
        });
    }

    [Fact]
    public void ConsecutiveDayAvoidance_HighPriorityIncludeRequestsRetainPrecedence_AndReportIncludeReason()
    {
        // Scenario 8: A lector with high-priority 'include' requests on BOTH Friday Harian (2026-06-05 05:30)
        // AND Saturday Mingguan (2026-06-06 16:30) must have BOTH requests honored (include > consecutive-day avoidance),
        // schedule remains valid, and the retained consecutive-day notice explains the include preference.
        var lectors = new List<RawLectorInputRow>
        {
            Lector(2, "Maria", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya")
        };
        for (int i = 2; i <= 16; i++)
        {
            string gender = i % 2 == 0 ? "Perempuan" : "Laki-laki";
            lectors.Add(Lector(i + 1, $"Other{i:D2}", "Ya", "Tidak", gender: gender));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "Maria", "include", priority: "high", massType: "harian", time: "05:30", specificDate: "2026-06-05"),
                Request(3, "Maria", "include", priority: "high", massType: "mingguan", time: "16:30", specificDate: "2026-06-06")
            ]
        };

        foreach (int seed in new[] { 7, 19, 83 })
        {
            ScheduleGenerationResult result = _generator.Generate(
                batch,
                ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: seed));

            Assert.True(result.IsValid);
            Assert.Empty(result.ValidationErrors);
            Assert.All(result.RequestFulfillments, r => Assert.True(r.IsFulfilled));

            Assert.Contains(result.DailyAssignments, a =>
                a.LectorName == "Maria" && a.Slot.Date == new DateOnly(2026, 6, 5) && a.Slot.Time == "05:30");
            Assert.Contains(result.WeeklyAssignments, a =>
                (a.Lector1Name == "Maria" || a.Lector2Name == "Maria") &&
                a.Slot.Date == new DateOnly(2026, 6, 6) && a.Slot.Time == "16:30");

            ConsecutiveDayAssignmentNotice mariaNotice = Assert.Single(result.ConsecutiveDayAssignments, n => n.LectorName == "Maria");
            Assert.Equal(new DateOnly(2026, 6, 5), mariaNotice.FirstDate);
            Assert.Equal(MassType.Harian, mariaNotice.FirstMassType);
            Assert.Equal(new DateOnly(2026, 6, 6), mariaNotice.SecondDate);
            Assert.Equal(MassType.Mingguan, mariaNotice.SecondMassType);
            Assert.Contains("include", mariaNotice.Reason, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ConsecutiveDayAvoidance_SameDayCrossTypeAssignment_IsNotReportedAsConsecutiveDay()
    {
        // Scenario 9 (end-to-end): Lector 'Agnes' requests BOTH Saturday Harian (2026-06-06 05:30)
        // AND Saturday Mingguan (2026-06-06 16:30) with high priority. Both are honored on the same day,
        // and Agnes must NOT appear in ConsecutiveDayAssignments because dateA == dateB.
        var lectors = new List<RawLectorInputRow>
        {
            Lector(2, "Agnes", "Ya", "Tidak", gender: "Perempuan", hasSpecific: "Ya")
        };
        for (int i = 2; i <= 18; i++)
        {
            string gender = i % 2 == 0 ? "Perempuan" : "Laki-laki";
            lectors.Add(Lector(i + 1, $"Peer{i:D2}", "Ya", "Tidak", gender: gender));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            HasSpecificRequestFlagColumn = true,
            LectorRows = lectors,
            RequestRows =
            [
                Request(2, "Agnes", "include", priority: "high", massType: "harian", time: "05:30", specificDate: "2026-06-06"),
                Request(3, "Agnes", "include", priority: "high", massType: "mingguan", time: "16:30", specificDate: "2026-06-06")
            ]
        };

        ScheduleGenerationResult result = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 6, 1), weekCount: 2, randomSeed: 99));

        Assert.True(result.IsValid);
        Assert.Contains(result.DailyAssignments, a => a.LectorName == "Agnes" && a.Slot.Date == new DateOnly(2026, 6, 6));
        Assert.Contains(result.WeeklyAssignments, a =>
            (a.Lector1Name == "Agnes" || a.Lector2Name == "Agnes") && a.Slot.Date == new DateOnly(2026, 6, 6));

        // Same-day assignment must NOT be classified as consecutive-day
        Assert.DoesNotContain(result.ConsecutiveDayAssignments, n => n.LectorName == "Agnes");
    }

    [Fact]
    public void ConsecutiveDayAvoidance_PreservesRandomSeedReproducibility_GenderPairing_AndWorkloadFairness()
    {
        // Scenario 10: Verify identical seed produces identical schedule & notices,
        // different seeds still produce varied valid schedules, Weekly gender pairing (L+P & P+P allowed, L+L rejected)
        // is strictly enforced, and Daily/Weekly workload spreads stay <= 1.
        var lectors = new List<RawLectorInputRow>();
        for (int i = 1; i <= 18; i++)
        {
            // 6 Laki-laki + 12 Perempuan -> exercises both L+P and P+P pairings
            string gender = i <= 6 ? "Laki-laki" : "Perempuan";
            lectors.Add(Lector(i + 1, $"Member{i:D2}", "Ya", "Tidak", gender: gender));
        }

        var batch = new ScheduleInputBatch
        {
            HasGeneralAvailabilityColumns = true,
            LectorRows = lectors
        };

        ScheduleGenerationResult runA1 = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2026, 7, randomSeed: 202607));
        ScheduleGenerationResult runA2 = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2026, 7, randomSeed: 202607));
        ScheduleGenerationResult runB = _generator.Generate(
            batch,
            ScheduleCycleConfig.ForCalendarMonth(2026, 7, randomSeed: 999999));

        Assert.True(runA1.IsValid);
        Assert.True(runA2.IsValid);
        Assert.True(runB.IsValid);

        // Exact seed reproducibility
        Assert.Equal(
            runA1.DailyAssignments.Select(a => a.LectorId),
            runA2.DailyAssignments.Select(a => a.LectorId));
        Assert.Equal(
            runA1.WeeklyAssignments.Select(a => (a.Lector1Id, a.Lector2Id)),
            runA2.WeeklyAssignments.Select(a => (a.Lector1Id, a.Lector2Id)));
        Assert.Equal(runA1.ConsecutiveDayAssignments.Count, runA2.ConsecutiveDayAssignments.Count);

        // Different seed produces distinct assignments
        Assert.NotEqual(
            runA1.DailyAssignments.Select(a => a.LectorId),
            runB.DailyAssignments.Select(a => a.LectorId));

        foreach (ScheduleGenerationResult run in new[] { runA1, runB })
        {
            Assert.Empty(run.Warnings);
            Assert.Empty(run.ConsecutiveDayAssignments);
            Assert.True(run.WorkloadMetrics.DailySpread <= 1);
            Assert.True(run.WorkloadMetrics.WeeklySpread <= 1);
            Assert.All(run.WeeklyAssignments, w =>
            {
                Assert.True(w.IsFullyFilled);
                Assert.NotEqual(w.Lector1Id, w.Lector2Id);
                Assert.False(w.Lector1Gender == LectorGender.LakiLaki && w.Lector2Gender == LectorGender.LakiLaki);
            });
        }
    }
}
