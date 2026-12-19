using LectorTools.Core.Models;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Centralized, reusable slot-matching predicates for both general lector availability
/// and specific scheduling requests (conjunction/AND matching across all populated filters).
/// </summary>
public static class MassSlotMatcher
{
    public static bool MatchesWeekRange(MassSlot slot, int? weekStart, int? weekEnd)
    {
        if (weekStart.HasValue && slot.Week < weekStart.Value)
        {
            return false;
        }

        if (weekEnd.HasValue && slot.Week > weekEnd.Value)
        {
            return false;
        }

        return true;
    }

    public static bool MatchesDateRange(MassSlot slot, DateOnly? dateStart, DateOnly? dateEnd)
    {
        if (dateStart.HasValue && slot.Date < dateStart.Value)
        {
            return false;
        }

        if (dateEnd.HasValue && slot.Date > dateEnd.Value)
        {
            return false;
        }

        return true;
    }

    public static bool MatchesSpecificDate(MassSlot slot, DateOnly? specificDate) =>
        !specificDate.HasValue || slot.Date == specificDate.Value;

    public static bool MatchesDayOfWeek(MassSlot slot, DayOfWeek? dayOfWeek) =>
        !dayOfWeek.HasValue || slot.DayOfWeek == dayOfWeek.Value;

    public static bool MatchesExactTime(MassSlot slot, string? normalizedTime) =>
        normalizedTime is null || string.Equals(slot.Time, normalizedTime, StringComparison.Ordinal);

    public static bool MatchesTimePeriod(
        MassSlot slot,
        MassTimePeriod? timePeriod,
        MassTimePeriodMapping? periodMapping = null)
    {
        if (!timePeriod.HasValue)
        {
            return true;
        }

        MassTimePeriodMapping mapping = periodMapping ?? MassTimePeriodMapping.Default;
        return mapping.Matches(slot.MassType, timePeriod.Value, slot.Time);
    }

    public static bool MatchesMassType(MassSlot slot, MassType? massType) =>
        !massType.HasValue || slot.MassType == massType.Value;

    public static bool MatchesWeeklyDay(MassSlot slot, WeeklyMassDay? weeklyDay)
    {
        if (!weeklyDay.HasValue)
        {
            return true;
        }

        if (slot.MassType != MassType.Mingguan)
        {
            return false;
        }

        DayOfWeek expectedDay = weeklyDay.Value == WeeklyMassDay.Sabtu
            ? DayOfWeek.Saturday
            : DayOfWeek.Sunday;
        return slot.DayOfWeek == expectedDay;
    }

    /// <summary>
    /// Evaluates whether a lector's general availability allows serving the given Mass slot.
    /// Legacy profiles without general availability data are unrestricted (always true).
    /// </summary>
    public static bool MatchesGeneralAvailability(
        LectorGeneralAvailability availability,
        MassSlot slot,
        MassTimePeriodMapping? periodMapping = null)
    {
        ArgumentNullException.ThrowIfNull(availability);
        ArgumentNullException.ThrowIfNull(slot);

        if (!availability.HasAvailabilityData)
        {
            return true;
        }

        MassTimePeriodMapping mapping = periodMapping ?? MassTimePeriodMapping.Default;

        if (slot.MassType == MassType.Harian)
        {
            if (availability.HarianKapanSaja)
            {
                return true;
            }

            if (availability.HarianPagi && mapping.Matches(MassType.Harian, MassTimePeriod.Pagi, slot.Time))
            {
                return true;
            }

            if (availability.HarianSore && mapping.Matches(MassType.Harian, MassTimePeriod.Sore, slot.Time))
            {
                return true;
            }

            return false;
        }

        if (availability.MingguanKapanSaja)
        {
            return true;
        }

        if (availability.MingguanPagi && mapping.Matches(MassType.Mingguan, MassTimePeriod.Pagi, slot.Time))
        {
            return true;
        }

        if (availability.MingguanSore && mapping.Matches(MassType.Mingguan, MassTimePeriod.Sore, slot.Time))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Returns true if and only if every non-null filter on the request matches the given Mass slot.
    /// Null filters act as wildcards.
    /// </summary>
    public static bool MatchesRequest(
        LectorRequest request,
        MassSlot slot,
        MassTimePeriodMapping? periodMapping = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(slot);

        return MatchesWeekRange(slot, request.WeekStart, request.WeekEnd) &&
               MatchesDateRange(slot, request.DateStart, request.DateEnd) &&
               MatchesSpecificDate(slot, request.SpecificDate) &&
               MatchesDayOfWeek(slot, request.DayOfWeek) &&
               MatchesExactTime(slot, request.Time) &&
               MatchesTimePeriod(slot, request.TimePeriod, periodMapping) &&
               MatchesMassType(slot, request.MassType) &&
               MatchesWeeklyDay(slot, request.WeeklyDay);
    }
}
