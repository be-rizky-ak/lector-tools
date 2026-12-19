using LectorTools.Core.Schedulers;

namespace LectorTools.Core.Models;

/// <summary>
/// Mass category for automated duty scheduling.
/// </summary>
public enum MassType
{
    Harian = 0,
    Mingguan = 1
}

/// <summary>
/// High-level Mass time period filter ('pagi' or 'sore') for scheduling requests.
/// </summary>
public enum MassTimePeriod
{
    Pagi = 0,
    Sore = 1
}

/// <summary>
/// Weekly Mass day preference ('Sabtu' or 'Minggu') for scheduling requests.
/// </summary>
public enum WeeklyMassDay
{
    Sabtu = 0,
    Minggu = 1
}

/// <summary>
/// Scheduling request mode: weighted preference ("include") or hard exclusion ("exclude").
/// </summary>
public enum RequestMode
{
    Include = 0,
    Exclude = 1
}

/// <summary>
/// Scheduling cycle definition mode.
/// </summary>
public enum ScheduleCycleMode
{
    CalendarMonth = 0,
    StartDateAndWeeks = 1
}

/// <summary>
/// Lector gender used for Weekly Mass gender pairing (allows Laki-laki + Perempuan or Perempuan + Perempuan; Laki-laki + Laki-laki is disallowed).
/// </summary>
public enum LectorGender
{
    LakiLaki = 0,
    Perempuan = 1
}

/// <summary>
/// Duty eligibility derived from monthly meeting attendance flags and leave status (<c>sedang_cuti</c>).
/// </summary>
public enum LectorAttendanceEligibility
{
    Unexcused = 0,
    Excused = 1,
    Attended = 2,
    OnLeave = 3
}

/// <summary>
/// Category for non-fatal feasibility or coverage warnings produced during scheduling.
/// </summary>
public enum ScheduleWarningCategory
{
    InfeasibleQuota = 0,
    InsufficientSlots = 1,
    UnfilledSlot = 2,
    QuotaNotMet = 3,
    IncompleteSpecificRequest = 4,
    SpecificRequestFlagMismatch = 5,
    AvailabilityConflict = 6,
    WorkloadImbalance = 7,
    ConsecutiveDayDuty = 8
}

/// <summary>
/// Cycle configuration specifying which dates and Mass slots to generate.
/// </summary>
public sealed class ScheduleCycleConfig
{
    public ScheduleCycleMode Mode { get; init; } = ScheduleCycleMode.CalendarMonth;

    /// <summary>
    /// Target calendar year (used when Mode == CalendarMonth).
    /// </summary>
    public int Year { get; init; } = DateTime.Today.Year;

    /// <summary>
    /// Target calendar month 1-12 (used when Mode == CalendarMonth).
    /// </summary>
    public int Month { get; init; } = DateTime.Today.Month;

    /// <summary>
    /// Inclusive cycle start date (used when Mode == StartDateAndWeeks).
    /// </summary>
    public DateOnly StartDate { get; init; } = DateOnly.FromDateTime(DateTime.Today);

    /// <summary>
    /// Number of 7-day weeks to generate (used when Mode == StartDateAndWeeks).
    /// </summary>
    public int WeekCount { get; init; } = 4;

    /// <summary>
    /// Optional seed for controlled randomization of equivalent candidate/slot tie-breaking.
    /// When null (default), a fresh non-fixed seed is generated for each schedule run.
    /// When specified, the same input, cycle configuration, and seed produce an identical schedule.
    /// </summary>
    public int? RandomSeed { get; init; }

    public static ScheduleCycleConfig ForCalendarMonth(int year, int month, int? randomSeed = null) => new()
    {
        Mode = ScheduleCycleMode.CalendarMonth,
        Year = year,
        Month = month,
        RandomSeed = randomSeed
    };

    public static ScheduleCycleConfig ForWeeks(DateOnly startDate, int weekCount, int? randomSeed = null) => new()
    {
        Mode = ScheduleCycleMode.StartDateAndWeeks,
        StartDate = startDate,
        WeekCount = weekCount,
        RandomSeed = randomSeed
    };
}

/// <summary>
/// Raw unvalidated row read from the 'Lectors' worksheet.
/// Supports both the redesigned template (general availability + has_specific_request)
/// and legacy templates without availability columns.
/// </summary>
public sealed class RawLectorInputRow
{
    public required int SourceRowNumber { get; init; }
    public string? LectorId { get; init; }
    public string? Name { get; init; }
    public string? Gender { get; init; }
    public string? AttendedMonthlyMeeting { get; init; }
    public string? ExcusedMonthlyMeeting { get; init; }
    public string? SedangCuti { get; init; }
    public string? HarianPagi { get; init; }
    public string? HarianSore { get; init; }
    public string? HarianKapanSaja { get; init; }
    public string? MingguanPagi { get; init; }
    public string? MingguanSore { get; init; }
    public string? MingguanKapanSaja { get; init; }
    public string? HasSpecificRequest { get; init; }

    public bool HasAnyRawAvailabilityValue =>
        !string.IsNullOrWhiteSpace(HarianPagi) ||
        !string.IsNullOrWhiteSpace(HarianSore) ||
        !string.IsNullOrWhiteSpace(HarianKapanSaja) ||
        !string.IsNullOrWhiteSpace(MingguanPagi) ||
        !string.IsNullOrWhiteSpace(MingguanSore) ||
        !string.IsNullOrWhiteSpace(MingguanKapanSaja);
}

/// <summary>
/// Raw unvalidated row read from the 'Specific Requests' (or legacy 'Requests') worksheet.
/// </summary>
public sealed class RawRequestInputRow
{
    public required int SourceRowNumber { get; init; }
    public string? RequestId { get; init; }
    public string? LectorName { get; init; }
    public string? RequestMode { get; init; }
    public string? Priority { get; init; }
    public string? WeekStart { get; init; }
    public string? WeekEnd { get; init; }
    public string? DateStart { get; init; }
    public string? DateEnd { get; init; }
    public string? DayOfWeek { get; init; }
    public string? Time { get; init; }
    public string? TimePeriod { get; init; }
    public string? MassType { get; init; }
    public string? WeeklyDay { get; init; }
    public string? SpecificDate { get; init; }
    public string? Notes { get; init; }

    public bool HasAnyDetailValue =>
        !string.IsNullOrWhiteSpace(RequestId) ||
        !string.IsNullOrWhiteSpace(RequestMode) ||
        !string.IsNullOrWhiteSpace(Priority) ||
        !string.IsNullOrWhiteSpace(WeekStart) ||
        !string.IsNullOrWhiteSpace(WeekEnd) ||
        !string.IsNullOrWhiteSpace(DateStart) ||
        !string.IsNullOrWhiteSpace(DateEnd) ||
        !string.IsNullOrWhiteSpace(DayOfWeek) ||
        !string.IsNullOrWhiteSpace(Time) ||
        !string.IsNullOrWhiteSpace(TimePeriod) ||
        !string.IsNullOrWhiteSpace(MassType) ||
        !string.IsNullOrWhiteSpace(WeeklyDay) ||
        !string.IsNullOrWhiteSpace(SpecificDate) ||
        !string.IsNullOrWhiteSpace(Notes);

    public bool IsUnfilledPlaceholderRow =>
        !string.IsNullOrWhiteSpace(LectorName) && !HasAnyDetailValue;
}

/// <summary>
/// Normalized two-table raw input batch imported from a scheduler Excel workbook.
/// </summary>
public sealed class ScheduleInputBatch
{
    public string? SourceFilePath { get; init; }
    public IReadOnlyList<RawLectorInputRow> LectorRows { get; init; } = [];
    public IReadOnlyList<RawRequestInputRow> RequestRows { get; init; } = [];
    public IReadOnlyList<string> HeaderErrors { get; init; } = [];
    public IReadOnlyList<string> MissingRequiredHeaders { get; init; } = [];
    public bool HasGeneralAvailabilityColumns { get; init; }
    public bool HasSpecificRequestFlagColumn { get; init; }
    public string? RequestsSheetDisplayName { get; init; }
}

/// <summary>
/// Sheet-and-row-numbered validation error for scheduler input data.
/// </summary>
public sealed record ScheduleValidationError(
    string SheetName,
    int SourceRowNumber,
    string FieldName,
    string Message)
{
    public string FormattedMessage => SourceRowNumber > 0
        ? $"{SheetName} Row {SourceRowNumber}: {Message}"
        : $"{SheetName}: {Message}";

    public override string ToString() => FormattedMessage;
}

/// <summary>
/// General Mass-period availability declared on the 'Lectors' sheet.
/// Expresses hard availability boundaries: periods NOT selected are unavailable for the lector.
/// Legacy workbooks without availability columns use <see cref="Unrestricted"/> (HasAvailabilityData = false).
/// </summary>
public sealed class LectorGeneralAvailability
{
    public static LectorGeneralAvailability Unrestricted { get; } = new()
    {
        HasAvailabilityData = false
    };

    public bool HasAvailabilityData { get; init; } = true;
    public bool HarianPagi { get; init; }
    public bool HarianSore { get; init; }
    public bool HarianKapanSaja { get; init; }
    public bool HarianDefaultedToKapanSaja { get; init; }
    public bool MingguanPagi { get; init; }
    public bool MingguanSore { get; init; }
    public bool MingguanKapanSaja { get; init; }
    public bool MingguanDefaultedToKapanSaja { get; init; }

    public bool IsHarianPagiAvailable => !HasAvailabilityData || HarianKapanSaja || HarianPagi;
    public bool IsHarianSoreAvailable => !HasAvailabilityData || HarianKapanSaja || HarianSore;
    public bool HasAnyHarianSelection => HarianKapanSaja || HarianPagi || HarianSore;

    public bool IsMingguanPagiAvailable => !HasAvailabilityData || MingguanKapanSaja || MingguanPagi;
    public bool IsMingguanSoreAvailable => !HasAvailabilityData || MingguanKapanSaja || MingguanSore;
    public bool HasAnyMingguanSelection => MingguanKapanSaja || MingguanPagi || MingguanSore;

    public bool IsAvailableForPeriod(MassType massType, MassTimePeriod period)
    {
        if (!HasAvailabilityData)
        {
            return true;
        }

        return (massType, period) switch
        {
            (MassType.Harian, MassTimePeriod.Pagi) => IsHarianPagiAvailable,
            (MassType.Harian, MassTimePeriod.Sore) => IsHarianSoreAvailable,
            (MassType.Mingguan, MassTimePeriod.Pagi) => IsMingguanPagiAvailable,
            (MassType.Mingguan, MassTimePeriod.Sore) => IsMingguanSoreAvailable,
            _ => false
        };
    }

    public bool IsAvailableForSlot(MassSlot slot, MassTimePeriodMapping? periodMapping = null) =>
        MassSlotMatcher.MatchesGeneralAvailability(this, slot, periodMapping);

    public string FormatHarianSummary(MassTimePeriodMapping? periodMapping = null)
    {
        if (!HasAvailabilityData)
        {
            return "Unrestricted (Legacy)";
        }

        MassTimePeriodMapping mapping = periodMapping ?? MassTimePeriodMapping.Default;
        if (HarianKapanSaja || (HarianPagi && HarianSore))
        {
            string times = string.Join(", ",
                mapping.GetTimes(MassType.Harian, MassTimePeriod.Pagi)
                    .Concat(mapping.GetTimes(MassType.Harian, MassTimePeriod.Sore)));
            if (HarianDefaultedToKapanSaja)
            {
                return $"Kapan Saja (Default: {times})";
            }

            return HarianKapanSaja ? $"Kapan Saja ({times})" : $"Pagi & Sore ({times})";
        }

        if (HarianPagi)
        {
            return $"Pagi ({string.Join(", ", mapping.GetTimes(MassType.Harian, MassTimePeriod.Pagi))})";
        }

        if (HarianSore)
        {
            return $"Sore ({string.Join(", ", mapping.GetTimes(MassType.Harian, MassTimePeriod.Sore))})";
        }

        return "None";
    }

    public string FormatMingguanSummary(MassTimePeriodMapping? periodMapping = null)
    {
        if (!HasAvailabilityData)
        {
            return "Unrestricted (Legacy)";
        }

        MassTimePeriodMapping mapping = periodMapping ?? MassTimePeriodMapping.Default;
        if (MingguanKapanSaja || (MingguanPagi && MingguanSore))
        {
            string times = string.Join(", ",
                mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Pagi)
                    .Concat(mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Sore)));
            if (MingguanDefaultedToKapanSaja)
            {
                return $"Kapan Saja (Default: {times})";
            }

            return MingguanKapanSaja ? $"Kapan Saja ({times})" : $"Pagi & Sore ({times})";
        }

        if (MingguanPagi)
        {
            return $"Pagi ({string.Join(", ", mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Pagi))})";
        }

        if (MingguanSore)
        {
            return $"Sore ({string.Join(", ", mapping.GetTimes(MassType.Mingguan, MassTimePeriod.Sore))})";
        }

        return "None";
    }
}

/// <summary>
/// Validated lector profile with resolved auto-generated/explicit ID, quota rules,
/// general availability, and specific-request flag.
/// </summary>
public sealed class LectorProfile
{
    public const string IneligibleAvailabilityDisplay = "Tidak Eligible";

    public required int LectorId { get; init; }
    public required int SourceRowNumber { get; init; }
    public required string Name { get; init; }
    public required string NormalizedName { get; init; }
    public required LectorGender Gender { get; init; }
    public required bool AttendedMonthlyMeeting { get; init; }
    public required bool ExcusedMonthlyMeeting { get; init; }
    public bool SedangCuti { get; init; }
    public required LectorAttendanceEligibility Eligibility { get; init; }
    public required int MinHarian { get; init; }
    public int? MaxHarian { get; init; }
    public required int MinMingguan { get; init; }
    public int? MaxMingguan { get; init; }
    public LectorGeneralAvailability GeneralAvailability { get; init; } = LectorGeneralAvailability.Unrestricted;
    public bool HasSpecificRequest { get; init; }

    /// <summary>
    /// True when the lector is ineligible for any duty (unexcused TB absentee or on leave via sedang_cuti = Ya).
    /// </summary>
    public bool IsIneligibleForDuty =>
        SedangCuti || Eligibility is LectorAttendanceEligibility.Unexcused or LectorAttendanceEligibility.OnLeave;

    /// <summary>
    /// Formats the Daily Mass ('Harian') availability display string for scheduling results.
    /// Always returns "Tidak Eligible" for unexcused TB absentees and lectors on leave (sedang_cuti = Ya).
    /// </summary>
    public string FormatHarianAvailabilityDisplay(MassTimePeriodMapping? periodMapping = null) =>
        IsIneligibleForDuty
            ? IneligibleAvailabilityDisplay
            : GeneralAvailability.FormatHarianSummary(periodMapping);

    /// <summary>
    /// Formats the Weekly Mass ('Mingguan') availability display string for scheduling results.
    /// Always returns "Tidak Eligible" for unexcused TB absentees and lectors on leave (sedang_cuti = Ya).
    /// </summary>
    public string FormatMingguanAvailabilityDisplay(MassTimePeriodMapping? periodMapping = null) =>
        IsIneligibleForDuty
            ? IneligibleAvailabilityDisplay
            : GeneralAvailability.FormatMingguanSummary(periodMapping);

    /// <summary>
    /// Formats canonical Indonesian gender display text ("Laki-laki" or "Perempuan").
    /// </summary>
    public string FormatGenderDisplay() => FormatGender(Gender);

    public static string FormatGender(LectorGender gender) => gender switch
    {
        LectorGender.LakiLaki => "Laki-laki",
        LectorGender.Perempuan => "Perempuan",
        _ => "Laki-laki"
    };

    /// <summary>
    /// Formats a clear human-readable eligibility status distinguishing leave (sedang_cuti) from TB attendance.
    /// </summary>
    public string FormatEligibilityDisplay() => FormatEligibilityStatus(Eligibility, SedangCuti);

    public static string FormatEligibilityStatus(LectorAttendanceEligibility eligibility, bool sedangCuti = false)
    {
        if (sedangCuti || eligibility == LectorAttendanceEligibility.OnLeave)
        {
            return "On Leave (Sedang Cuti)";
        }

        return eligibility switch
        {
            LectorAttendanceEligibility.Attended => "Attended",
            LectorAttendanceEligibility.Excused => "Excused",
            _ => "Unexcused"
        };
    }
}

/// <summary>
/// Validated scheduling request with conjunction matching against generated Mass slots.
/// </summary>
public sealed class LectorRequest
{
    public required int SourceRowNumber { get; init; }
    public string? RequestId { get; init; }
    public required int LectorId { get; init; }
    public required string LectorName { get; init; }
    public required RequestMode Mode { get; init; }
    public required int Priority { get; init; }
    public string? RawPriority { get; init; }
    public int? WeekStart { get; init; }
    public int? WeekEnd { get; init; }
    public DateOnly? DateStart { get; init; }
    public DateOnly? DateEnd { get; init; }
    public DayOfWeek? DayOfWeek { get; init; }
    public string? Time { get; init; }
    public MassTimePeriod? TimePeriod { get; init; }
    public string? RawTimePeriod { get; init; }
    public MassType? MassType { get; init; }
    public WeeklyMassDay? WeeklyDay { get; init; }
    public string? RawWeeklyDay { get; init; }
    public DateOnly? SpecificDate { get; init; }
    public string? Notes { get; init; }

    /// <summary>
    /// Returns true if and only if every non-null filter column matches the given Mass slot.
    /// Null filter columns act as wildcards.
    /// </summary>
    public bool MatchesSlot(MassSlot slot, MassTimePeriodMapping? periodMapping = null) =>
        MassSlotMatcher.MatchesRequest(this, slot, periodMapping);
}

/// <summary>
/// Outcome of validating a scheduler input batch.
/// </summary>
public sealed class ScheduleValidationResult
{
    public IReadOnlyList<ScheduleValidationError> Errors { get; init; } = [];
    public IReadOnlyList<ScheduleWarning> Warnings { get; init; } = [];
    public IReadOnlyList<LectorProfile> Lectors { get; init; } = [];
    public IReadOnlyList<LectorRequest> Requests { get; init; } = [];
    public IReadOnlyDictionary<string, int> NameToIdMap { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Represents a single generated liturgical Mass slot in a scheduling cycle.
/// </summary>
public sealed class MassSlot
{
    public required int SlotId { get; init; }
    public required DateOnly Date { get; init; }
    public required DayOfWeek DayOfWeek { get; init; }
    public required string DayNameIndonesian { get; init; }
    public required string Time { get; init; }
    public required MassType MassType { get; init; }
    public required int Week { get; init; }
    public required int RequiredLectors { get; init; }
}

/// <summary>
/// Assignment result for a Daily Mass ('harian') slot (1 lector).
/// </summary>
public sealed class DailyScheduleAssignment
{
    public required MassSlot Slot { get; init; }
    public int? LectorId { get; init; }
    public string? LectorName { get; init; }
    public int PreferenceScore { get; init; }
    public bool IsFilled => !string.IsNullOrWhiteSpace(LectorName);

    /// <summary>
    /// Auto-populated Indonesian liturgical reading title (or null/blank when unavailable),
    /// editable by the coordinator in the preview grid before Excel export.
    /// </summary>
    public string? ReadingTitle { get; set; }

    /// <summary>
    /// Tracks whether ReadingTitle was auto-populated, manually edited, or unavailable.
    /// </summary>
    public ReadingTitleStatus ReadingStatus { get; set; } = ReadingTitleStatus.Unavailable;

    /// <summary>
    /// Full liturgical resolution metadata (season, celebration, Scripture references, availability).
    /// </summary>
    public LiturgicalReadingResolution? LiturgicalReading { get; init; }

    /// <summary>
    /// Applies a coordinator's manual edit to ReadingTitle and updates ReadingStatus accordingly.
    /// </summary>
    public void ApplyManualReadingTitle(string? manualTitle)
    {
        string? normalized = NormalizeReadingTitleInput(manualTitle);
        ReadingTitle = normalized;

        string? autoTitle = LiturgicalReading is { IsAvailable: true }
            ? NormalizeReadingTitleInput(LiturgicalReading.ReadingTitle)
            : null;

        if (string.Equals(normalized, autoTitle, StringComparison.Ordinal))
        {
            ReadingStatus = autoTitle is not null
                ? ReadingTitleStatus.Auto
                : ReadingTitleStatus.Unavailable;
        }
        else
        {
            ReadingStatus = ReadingTitleStatus.Edited;
        }
    }

    internal static string? NormalizeReadingTitleInput(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return null;
        }

        return rawTitle
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }
}

/// <summary>
/// Assignment result for a Weekly Mass ('mingguan') slot (2 distinct lectors).
/// </summary>
public sealed class WeeklyScheduleAssignment
{
    public required MassSlot Slot { get; init; }
    public int? Lector1Id { get; init; }
    public string? Lector1Name { get; init; }
    public LectorGender? Lector1Gender { get; init; }
    public int Lector1PreferenceScore { get; init; }
    public int? Lector2Id { get; init; }
    public string? Lector2Name { get; init; }
    public LectorGender? Lector2Gender { get; init; }
    public int Lector2PreferenceScore { get; init; }
    public string? UnfilledReason { get; init; }
    public bool IsFullyFilled => !string.IsNullOrWhiteSpace(Lector1Name) && !string.IsNullOrWhiteSpace(Lector2Name);

    /// <summary>
    /// Auto-populated Indonesian liturgical reading title for Weekly Mass (Bacaan I, Bacaan II, Injil;
    /// omits Mazmur Tanggapan), editable by the coordinator in the preview grid before Excel export.
    /// </summary>
    public string? ReadingTitle { get; set; }

    /// <summary>
    /// Tracks whether ReadingTitle was auto-populated, manually edited, or unavailable.
    /// </summary>
    public ReadingTitleStatus ReadingStatus { get; set; } = ReadingTitleStatus.Unavailable;

    /// <summary>
    /// Resolved Sunday / Vigil liturgical reading metadata for preview visibility.
    /// </summary>
    public LiturgicalReadingResolution? LiturgicalReading { get; init; }

    /// <summary>
    /// Applies a coordinator's manual edit to ReadingTitle and updates ReadingStatus accordingly.
    /// </summary>
    public void ApplyManualReadingTitle(string? manualTitle)
    {
        string? normalized = DailyScheduleAssignment.NormalizeReadingTitleInput(manualTitle);
        ReadingTitle = normalized;

        string? autoTitle = LiturgicalReading is { IsAvailable: true }
            ? DailyScheduleAssignment.NormalizeReadingTitleInput(LiturgicalReading.ReadingTitle)
            : null;

        if (string.Equals(normalized, autoTitle, StringComparison.Ordinal))
        {
            ReadingStatus = autoTitle is not null
                ? ReadingTitleStatus.Auto
                : ReadingTitleStatus.Unavailable;
        }
        else
        {
            ReadingStatus = ReadingTitleStatus.Edited;
        }
    }
}

/// <summary>
/// Per-lector quota and assignment audit summary for a generated schedule.
/// </summary>
public sealed class LectorDutySummary
{
    public required int LectorId { get; init; }
    public required string LectorName { get; init; }
    public LectorGender Gender { get; init; }
    public required LectorAttendanceEligibility Eligibility { get; init; }
    public bool SedangCuti { get; init; }
    public required int DailyDuties { get; init; }
    public required int WeeklyDuties { get; init; }
    public int TotalDuties => DailyDuties + WeeklyDuties;
    public required int MinDailyQuota { get; init; }
    public int? MaxDailyQuota { get; init; }
    public required int MinWeeklyQuota { get; init; }
    public int? MaxWeeklyQuota { get; init; }
    public required bool MeetsMinimumQuotas { get; init; }
    public required int MatchedIncludePreferences { get; init; }
    public required int TotalPreferenceScore { get; init; }

    public bool IsIneligibleForDuty =>
        SedangCuti || Eligibility is LectorAttendanceEligibility.Unexcused or LectorAttendanceEligibility.OnLeave;

    public string FormatGenderDisplay() => LectorProfile.FormatGender(Gender);

    public string FormatEligibilityDisplay() => LectorProfile.FormatEligibilityStatus(Eligibility, SedangCuti);
}

/// <summary>
/// Feasibility or coverage warning raised during schedule generation.
/// </summary>
public sealed record ScheduleWarning(
    ScheduleWarningCategory Category,
    string Message);

/// <summary>
/// Structured non-fatal diagnostic notice for a retained consecutive-day duty pair
/// (two assignments for the same lector on adjacent calendar dates, |dateB - dateA| == 1,
/// across any combination of Daily and Weekly Mass). Same-day assignments are excluded.
/// </summary>
public sealed class ConsecutiveDayAssignmentNotice
{
    public required int LectorId { get; init; }
    public required string LectorName { get; init; }
    public required MassSlot FirstSlot { get; init; }
    public required DateOnly FirstDate { get; init; }
    public required MassType FirstMassType { get; init; }
    public required string FirstDayNameIndonesian { get; init; }
    public required string FirstTime { get; init; }
    public required MassSlot SecondSlot { get; init; }
    public required DateOnly SecondDate { get; init; }
    public required MassType SecondMassType { get; init; }
    public required string SecondDayNameIndonesian { get; init; }
    public required string SecondTime { get; init; }
    public required string Reason { get; init; }

    public string FormatFirstAssignment() =>
        $"{FirstDayNameIndonesian} {FirstDate:yyyy-MM-dd} {FirstTime} ({FirstMassType})";

    public string FormatSecondAssignment() =>
        $"{SecondDayNameIndonesian} {SecondDate:yyyy-MM-dd} {SecondTime} ({SecondMassType})";

    public string FormatSummaryMessage() =>
        $"Consecutive-day duty for '{LectorName}': {FormatFirstAssignment()} followed by {FormatSecondAssignment()}. Retained because {Reason}.";
}

/// <summary>
/// Outcome of a specific scheduling request verified strictly against the final generated schedule.
/// </summary>
public enum RequestFulfillmentStatus
{
    Fulfilled = 0,
    NotFulfilledHardEligibility = 1,
    NotFulfilledSchedulingConstraint = 2,
    NotSelectedDueToOptimization = 3
}

/// <summary>
/// Structured per-request fulfillment diagnostic verified against the final generated assignments.
/// </summary>
public sealed class RequestFulfillmentReport
{
    public required int SourceRowNumber { get; init; }
    public string? RequestId { get; init; }
    public required int LectorId { get; init; }
    public required string LectorName { get; init; }
    public required RequestMode Mode { get; init; }
    public required int Priority { get; init; }
    public required string PriorityLabel { get; init; }
    public DateOnly? RequestedDate { get; init; }
    public string? RequestedTime { get; init; }
    public required string FilterSummary { get; init; }
    public required RequestFulfillmentStatus Status { get; init; }
    public int MatchingSlotCount { get; init; }
    public int FulfilledSlotCount { get; init; }
    public IReadOnlyList<string> AssignedSlotDescriptions { get; init; } = [];
    public required string Reason { get; init; }

    public bool IsFulfilled => Status == RequestFulfillmentStatus.Fulfilled;

    public string FormatStatusDisplay() => Status switch
    {
        RequestFulfillmentStatus.Fulfilled => Mode == RequestMode.Exclude ? "Enforced" : "Fulfilled",
        RequestFulfillmentStatus.NotFulfilledHardEligibility => "Not Fulfilled (Hard Eligibility)",
        RequestFulfillmentStatus.NotFulfilledSchedulingConstraint => "Not Fulfilled (Scheduling Constraint)",
        RequestFulfillmentStatus.NotSelectedDueToOptimization => "Not Selected (Competing / Optimization)",
        _ => Status.ToString()
    };
}

/// <summary>
/// Per-Mass-type workload balance metrics across equally eligible lectors.
/// </summary>
public sealed class WorkloadDistributionMetrics
{
    public int DailyEligibleLectorCount { get; init; }
    public int DailyMinDuties { get; init; }
    public int DailyMaxDuties { get; init; }
    public int DailySpread => DailyEligibleLectorCount > 0 ? DailyMaxDuties - DailyMinDuties : 0;
    public bool HasDailyImbalance => DailySpread > 1;
    public string? DailyImbalanceReason { get; init; }

    public int WeeklyEligibleLectorCount { get; init; }
    public int WeeklyMinDuties { get; init; }
    public int WeeklyMaxDuties { get; init; }
    public int WeeklySpread => WeeklyEligibleLectorCount > 0 ? WeeklyMaxDuties - WeeklyMinDuties : 0;
    public bool HasWeeklyImbalance => WeeklySpread > 1;
    public string? WeeklyImbalanceReason { get; init; }
}

/// <summary>
/// Complete result of running the Automated Duty Scheduler.
/// </summary>
public sealed class ScheduleGenerationResult
{
    public string? SourceFilePath { get; init; }
    public required ScheduleCycleConfig CycleConfig { get; init; }
    /// <summary>
    /// The resolved random seed used for controlled randomization during this schedule generation run.
    /// </summary>
    public int RandomSeed { get; init; }
    public DateOnly CycleStartDate { get; init; }
    public DateOnly CycleEndDate { get; init; }
    public IReadOnlyList<ScheduleValidationError> ValidationErrors { get; init; } = [];
    public IReadOnlyList<ScheduleWarning> Warnings { get; init; } = [];
    public IReadOnlyList<DailyScheduleAssignment> DailyAssignments { get; init; } = [];
    public IReadOnlyList<WeeklyScheduleAssignment> WeeklyAssignments { get; init; } = [];
    public IReadOnlyList<LectorDutySummary> LectorSummaries { get; init; } = [];
    public WorkloadDistributionMetrics WorkloadMetrics { get; init; } = new();
    public IReadOnlyList<LectorProfile> ValidatedLectors { get; init; } = [];
    public IReadOnlyList<LectorRequest> ValidatedRequests { get; init; } = [];
    public IReadOnlyList<RequestFulfillmentReport> RequestFulfillments { get; init; } = [];
    public IReadOnlyList<ConsecutiveDayAssignmentNotice> ConsecutiveDayAssignments { get; init; } = [];
    public bool HasSpecificRequestFlagColumn { get; init; }
    public int TotalLectors { get; init; }
    public int AttendedLectorCount { get; init; }
    public int ExcusedLectorCount { get; init; }
    public int OnLeaveLectorCount { get; init; }
    public int UnexcusedLectorCount { get; init; }
    public int TotalRequestCount { get; init; }

    public bool IsValid => ValidationErrors.Count == 0;
    public int FilledDailySlots => DailyAssignments.Count(a => a.IsFilled);
    public int FilledWeeklyPositions => WeeklyAssignments.Sum(a =>
        (string.IsNullOrWhiteSpace(a.Lector1Name) ? 0 : 1) +
        (string.IsNullOrWhiteSpace(a.Lector2Name) ? 0 : 1));
    public int TotalWeeklyPositions => WeeklyAssignments.Count * 2;
}
