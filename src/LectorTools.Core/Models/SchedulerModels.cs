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
/// Duty eligibility derived from monthly meeting attendance flags.
/// </summary>
public enum LectorAttendanceEligibility
{
    Unexcused = 0,
    Excused = 1,
    Attended = 2
}

/// <summary>
/// Category for non-fatal feasibility or coverage warnings produced during scheduling.
/// </summary>
public enum ScheduleWarningCategory
{
    InfeasibleQuota = 0,
    InsufficientSlots = 1,
    UnfilledSlot = 2,
    QuotaNotMet = 3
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

    public static ScheduleCycleConfig ForCalendarMonth(int year, int month) => new()
    {
        Mode = ScheduleCycleMode.CalendarMonth,
        Year = year,
        Month = month
    };

    public static ScheduleCycleConfig ForWeeks(DateOnly startDate, int weekCount) => new()
    {
        Mode = ScheduleCycleMode.StartDateAndWeeks,
        StartDate = startDate,
        WeekCount = weekCount
    };
}

/// <summary>
/// Raw unvalidated row read from the 'Lectors' worksheet.
/// </summary>
public sealed class RawLectorInputRow
{
    public required int SourceRowNumber { get; init; }
    public string? LectorId { get; init; }
    public string? Name { get; init; }
    public string? AttendedMonthlyMeeting { get; init; }
    public string? ExcusedMonthlyMeeting { get; init; }
}

/// <summary>
/// Raw unvalidated row read from the 'Requests' worksheet.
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
/// Validated lector profile with resolved auto-generated/explicit ID and quota rules.
/// </summary>
public sealed class LectorProfile
{
    public required int LectorId { get; init; }
    public required int SourceRowNumber { get; init; }
    public required string Name { get; init; }
    public required string NormalizedName { get; init; }
    public required bool AttendedMonthlyMeeting { get; init; }
    public required bool ExcusedMonthlyMeeting { get; init; }
    public required LectorAttendanceEligibility Eligibility { get; init; }
    public required int MinHarian { get; init; }
    public int? MaxHarian { get; init; }
    public required int MinMingguan { get; init; }
    public int? MaxMingguan { get; init; }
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

    /// <summary>
    /// Returns true if and only if every non-null filter column matches the given Mass slot.
    /// Null filter columns act as wildcards.
    /// </summary>
    public bool MatchesSlot(MassSlot slot, MassTimePeriodMapping? periodMapping = null)
    {
        ArgumentNullException.ThrowIfNull(slot);

        if (WeekStart.HasValue && slot.Week < WeekStart.Value)
        {
            return false;
        }

        if (WeekEnd.HasValue && slot.Week > WeekEnd.Value)
        {
            return false;
        }

        if (DateStart.HasValue && slot.Date < DateStart.Value)
        {
            return false;
        }

        if (DateEnd.HasValue && slot.Date > DateEnd.Value)
        {
            return false;
        }

        if (SpecificDate.HasValue && slot.Date != SpecificDate.Value)
        {
            return false;
        }

        if (DayOfWeek.HasValue && slot.DayOfWeek != DayOfWeek.Value)
        {
            return false;
        }

        if (Time is not null && !string.Equals(slot.Time, Time, StringComparison.Ordinal))
        {
            return false;
        }

        if (TimePeriod.HasValue)
        {
            MassTimePeriodMapping mapping = periodMapping ?? MassTimePeriodMapping.Default;
            if (!mapping.Matches(slot.MassType, TimePeriod.Value, slot.Time))
            {
                return false;
            }
        }

        if (MassType.HasValue && slot.MassType != MassType.Value)
        {
            return false;
        }

        if (WeeklyDay.HasValue)
        {
            if (slot.MassType != Models.MassType.Mingguan)
            {
                return false;
            }

            DayOfWeek expectedDay = WeeklyDay.Value == WeeklyMassDay.Sabtu
                ? System.DayOfWeek.Saturday
                : System.DayOfWeek.Sunday;
            if (slot.DayOfWeek != expectedDay)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// Outcome of validating a scheduler input batch.
/// </summary>
public sealed class ScheduleValidationResult
{
    public IReadOnlyList<ScheduleValidationError> Errors { get; init; } = [];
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
        string? normalized = string.IsNullOrWhiteSpace(manualTitle) ? null : manualTitle.Trim();
        ReadingTitle = normalized;

        string? autoTitle = LiturgicalReading is { IsAvailable: true }
            ? LiturgicalReading.ReadingTitle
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
/// Assignment result for a Weekly Mass ('mingguan') slot (2 distinct lectors).
/// </summary>
public sealed class WeeklyScheduleAssignment
{
    public required MassSlot Slot { get; init; }
    public int? Lector1Id { get; init; }
    public string? Lector1Name { get; init; }
    public int Lector1PreferenceScore { get; init; }
    public int? Lector2Id { get; init; }
    public string? Lector2Name { get; init; }
    public int Lector2PreferenceScore { get; init; }
    public bool IsFullyFilled => !string.IsNullOrWhiteSpace(Lector1Name) && !string.IsNullOrWhiteSpace(Lector2Name);

    /// <summary>
    /// Resolved Sunday / Vigil liturgical reading metadata for preview visibility.
    /// </summary>
    public LiturgicalReadingResolution? LiturgicalReading { get; init; }

    public string? ReadingTitle => LiturgicalReading is { IsAvailable: true }
        ? LiturgicalReading.ReadingTitle
        : null;
}

/// <summary>
/// Per-lector quota and assignment audit summary for a generated schedule.
/// </summary>
public sealed class LectorDutySummary
{
    public required int LectorId { get; init; }
    public required string LectorName { get; init; }
    public required LectorAttendanceEligibility Eligibility { get; init; }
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
}

/// <summary>
/// Feasibility or coverage warning raised during schedule generation.
/// </summary>
public sealed record ScheduleWarning(
    ScheduleWarningCategory Category,
    string Message);

/// <summary>
/// Complete result of running the Automated Duty Scheduler.
/// </summary>
public sealed class ScheduleGenerationResult
{
    public string? SourceFilePath { get; init; }
    public required ScheduleCycleConfig CycleConfig { get; init; }
    public DateOnly CycleStartDate { get; init; }
    public DateOnly CycleEndDate { get; init; }
    public IReadOnlyList<ScheduleValidationError> ValidationErrors { get; init; } = [];
    public IReadOnlyList<ScheduleWarning> Warnings { get; init; } = [];
    public IReadOnlyList<DailyScheduleAssignment> DailyAssignments { get; init; } = [];
    public IReadOnlyList<WeeklyScheduleAssignment> WeeklyAssignments { get; init; } = [];
    public IReadOnlyList<LectorDutySummary> LectorSummaries { get; init; } = [];
    public IReadOnlyList<LectorRequest> ValidatedRequests { get; init; } = [];
    public int TotalLectors { get; init; }
    public int AttendedLectorCount { get; init; }
    public int ExcusedLectorCount { get; init; }
    public int UnexcusedLectorCount { get; init; }
    public int TotalRequestCount { get; init; }

    public bool IsValid => ValidationErrors.Count == 0;
    public int FilledDailySlots => DailyAssignments.Count(a => a.IsFilled);
    public int FilledWeeklyPositions => WeeklyAssignments.Sum(a =>
        (string.IsNullOrWhiteSpace(a.Lector1Name) ? 0 : 1) +
        (string.IsNullOrWhiteSpace(a.Lector2Name) ? 0 : 1));
    public int TotalWeeklyPositions => WeeklyAssignments.Count * 2;
}
