using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Core.Liturgical;

/// <summary>
/// Resolves verified Indonesian Catholic liturgical readings from an offline
/// <see cref="ILiturgicalReadingRepository"/>.
/// Lookup priority:
/// 1. Verified date-specific override (date_overrides in liturgical-calendar.json)
/// 2. Normalized Sunday/Solemnity or Weekday reading matching (liturgical_key, cycle) or (liturgical_key, "ALL")
/// 3. Explicit Unavailable result (never guesses or fabricates readings).
/// </summary>
public sealed class LiturgicalReadingService : ILiturgicalReadingService
{
    private readonly ILiturgicalReadingRepository _repository;

    public LiturgicalReadingService(ILiturgicalReadingRepository repository)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
    }

    public LiturgicalReadingResolution ResolveReading(DateOnly massDate, MassType massType)
    {
        LiturgicalDateContext context = LiturgicalCalendarResolver.ResolveContext(massDate, massType);
        LiturgicalDatabase database = _repository.LoadDatabase();

        // 1. Check date-specific verified overrides for the effective liturgical date
        if (database.DateOverrides.TryGetValue(context.EffectiveLiturgicalDate, out LiturgicalDateOverride? dateOverride))
        {
            return CreateResolution(context, dateOverride.ToReadingEntry(), massType, isDateOverride: true);
        }

        // 2. Look up in the normalized Sunday/Solemnity or Weekday table
        IReadOnlyDictionary<(string Key, string Cycle), LiturgicalReadingEntry> table =
            context.UsesSundayReadingsTable
                ? database.SundayReadings
                : database.WeekdayReadings;

        if (table.TryGetValue((context.LiturgicalKey, context.LookupCycleKey), out LiturgicalReadingEntry? exactEntry))
        {
            return CreateResolution(context, exactEntry, massType);
        }

        if (!string.Equals(context.LookupCycleKey, "ALL", StringComparison.Ordinal) &&
            table.TryGetValue((context.LiturgicalKey, "ALL"), out LiturgicalReadingEntry? allCycleEntry))
        {
            return CreateResolution(context, allCycleEntry, massType);
        }

        // 3. Explicit unavailable result — never invent or guess missing readings
        string tableName = context.UsesSundayReadingsTable ? "sunday-readings.json" : "weekday-readings.json";
        return LiturgicalReadingResolution.Unavailable(
            context,
            $"No verified reading entry found in {tableName} for key '{context.LiturgicalKey}' (cycle '{context.LookupCycleKey}') on {context.EffectiveLiturgicalDate:yyyy-MM-dd}.");
    }

    private static LiturgicalReadingResolution CreateResolution(
        LiturgicalDateContext context,
        LiturgicalReadingEntry entry,
        MassType massType,
        bool isDateOverride = false)
    {
        string? formattedReadingTitle = LiturgicalReadingFormatter.FormatReadingTitle(entry, massType);
        if (string.IsNullOrWhiteSpace(formattedReadingTitle))
        {
            return LiturgicalReadingResolution.Unavailable(
                context,
                $"Reading entry '{entry.LiturgicalKey}' on {context.EffectiveLiturgicalDate:yyyy-MM-dd} has no available reading components for {massType}.");
        }

        return LiturgicalReadingResolution.Available(
            context,
            entry,
            isDateOverride: isDateOverride,
            formattedReadingTitle: formattedReadingTitle);
    }
}
