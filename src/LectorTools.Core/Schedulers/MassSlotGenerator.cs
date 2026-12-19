using LectorTools.Core.Models;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Generates deterministic liturgical Mass slots for a scheduling cycle.
/// Standard weekly template: 17 Daily ('harian') slots (1 lector each) + 6 Weekly ('mingguan') slots (2 lectors each) = 29 assignments/week.
/// </summary>
public static class MassSlotGenerator
{
    private static readonly string[] WeekdayDailyTimes = ["05:30", "06:00", "17:30"];
    private static readonly string[] SaturdayDailyTimes = ["05:30", "06:00"];
    private static readonly string[] SaturdayWeeklyTimes = ["16:30", "18:30"];
    private static readonly string[] SundayWeeklyTimes = ["07:00", "09:00", "16:30", "18:30"];

    // 2026-01-05 is a Monday; generating 1 week covers Monday..Sunday (17 Daily + 6 Weekly = 23 canonical slots).
    private static readonly IReadOnlyList<MassSlot> CanonicalWeeklySlots =
        GenerateSlots(ScheduleCycleConfig.ForWeeks(new DateOnly(2026, 1, 5), 1));

    /// <summary>
    /// Returns the canonical 7-day set of Mass slots (Monday through Sunday)
    /// defined by the parish schedule.
    /// </summary>
    public static IReadOnlyList<MassSlot> GetCanonicalWeeklySlots() => CanonicalWeeklySlots;

    /// <summary>
    /// Resolves the inclusive start and end dates for a cycle configuration.
    /// </summary>
    public static (DateOnly StartDate, DateOnly EndDate) ResolveCycleBounds(ScheduleCycleConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (config.Mode == ScheduleCycleMode.CalendarMonth)
        {
            if (config.Year < 2000 || config.Year > 2100)
            {
                throw new ArgumentOutOfRangeException(nameof(config), "Year must be between 2000 and 2100.");
            }

            if (config.Month < 1 || config.Month > 12)
            {
                throw new ArgumentOutOfRangeException(nameof(config), "Month must be between 1 and 12.");
            }

            var start = new DateOnly(config.Year, config.Month, 1);
            var end = new DateOnly(config.Year, config.Month, DateTime.DaysInMonth(config.Year, config.Month));
            return (start, end);
        }

        if (config.WeekCount < 1 || config.WeekCount > 52)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "WeekCount must be between 1 and 52.");
        }

        DateOnly weekStart = config.StartDate;
        DateOnly weekEnd = weekStart.AddDays(config.WeekCount * 7 - 1);
        return (weekStart, weekEnd);
    }

    /// <summary>
    /// Computes deterministic 1-based week index from the cycle start date:
    /// week = ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1.
    /// </summary>
    public static int ComputeWeekIndex(DateOnly date, DateOnly cycleStartDate) =>
        ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1;

    /// <summary>
    /// Maps a DayOfWeek to its canonical Indonesian day name.
    /// </summary>
    public static string GetIndonesianDayName(DayOfWeek dayOfWeek) => dayOfWeek switch
    {
        DayOfWeek.Monday => "Senin",
        DayOfWeek.Tuesday => "Selasa",
        DayOfWeek.Wednesday => "Rabu",
        DayOfWeek.Thursday => "Kamis",
        DayOfWeek.Friday => "Jumat",
        DayOfWeek.Saturday => "Sabtu",
        DayOfWeek.Sunday => "Minggu",
        _ => throw new ArgumentOutOfRangeException(nameof(dayOfWeek), dayOfWeek, "Unsupported day of week.")
    };

    /// <summary>
    /// Generates all Daily and Weekly Mass slots in chronological order for the specified cycle.
    /// </summary>
    public static IReadOnlyList<MassSlot> GenerateSlots(ScheduleCycleConfig config)
    {
        (DateOnly startDate, DateOnly endDate) = ResolveCycleBounds(config);
        var slots = new List<MassSlot>();
        int nextSlotId = 1;

        for (DateOnly date = startDate; date <= endDate; date = date.AddDays(1))
        {
            DayOfWeek dow = date.DayOfWeek;
            string dayIndonesian = GetIndonesianDayName(dow);
            int week = ComputeWeekIndex(date, startDate);

            switch (dow)
            {
                case DayOfWeek.Monday:
                case DayOfWeek.Tuesday:
                case DayOfWeek.Wednesday:
                case DayOfWeek.Thursday:
                case DayOfWeek.Friday:
                    foreach (string time in WeekdayDailyTimes)
                    {
                        slots.Add(new MassSlot
                        {
                            SlotId = nextSlotId++,
                            Date = date,
                            DayOfWeek = dow,
                            DayNameIndonesian = dayIndonesian,
                            Time = time,
                            MassType = MassType.Harian,
                            Week = week,
                            RequiredLectors = 1
                        });
                    }

                    break;

                case DayOfWeek.Saturday:
                    foreach (string time in SaturdayDailyTimes)
                    {
                        slots.Add(new MassSlot
                        {
                            SlotId = nextSlotId++,
                            Date = date,
                            DayOfWeek = dow,
                            DayNameIndonesian = dayIndonesian,
                            Time = time,
                            MassType = MassType.Harian,
                            Week = week,
                            RequiredLectors = 1
                        });
                    }

                    foreach (string time in SaturdayWeeklyTimes)
                    {
                        slots.Add(new MassSlot
                        {
                            SlotId = nextSlotId++,
                            Date = date,
                            DayOfWeek = dow,
                            DayNameIndonesian = dayIndonesian,
                            Time = time,
                            MassType = MassType.Mingguan,
                            Week = week,
                            RequiredLectors = 2
                        });
                    }

                    break;

                case DayOfWeek.Sunday:
                    foreach (string time in SundayWeeklyTimes)
                    {
                        slots.Add(new MassSlot
                        {
                            SlotId = nextSlotId++,
                            Date = date,
                            DayOfWeek = dow,
                            DayNameIndonesian = dayIndonesian,
                            Time = time,
                            MassType = MassType.Mingguan,
                            Week = week,
                            RequiredLectors = 2
                        });
                    }

                    break;
            }
        }

        return slots;
    }
}
