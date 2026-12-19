using LectorTools.Core.Models;

namespace LectorTools.Core.Schedulers;

/// <summary>
/// Isolated, configurable mapping between high-level Mass time periods ('pagi', 'sore')
/// and canonical 24-hour HH:mm Mass start times per MassType ('harian', 'mingguan').
/// </summary>
public sealed class MassTimePeriodMapping
{
    private readonly Dictionary<(MassType MassType, MassTimePeriod Period), IReadOnlyList<string>> _timesByKey;
    private readonly Dictionary<(MassType MassType, MassTimePeriod Period), HashSet<string>> _timeSetsByKey;

    /// <summary>
    /// Default parish period-to-time mapping:
    /// - Daily Mass (harian): pagi = 05:30, 06:00; sore = 17:30
    /// - Weekly Mass (mingguan): pagi = 07:00, 09:00; sore = 16:30, 18:30
    /// Note on evening-time discrepancy: <see cref="MassSlotGenerator"/> defines Daily Mass evening
    /// ('harian sore') as 17:30, whereas 16:30 is a Weekly Mass evening ('mingguan sore') time.
    /// Exact time '16:30' is intentionally rejected as conflicting when paired with 'harian' + 'sore'.
    /// </summary>
    public static MassTimePeriodMapping Default { get; } = new(
        new Dictionary<(MassType, MassTimePeriod), IReadOnlyList<string>>
        {
            [(MassType.Harian, MassTimePeriod.Pagi)] = ["05:30", "06:00"],
            [(MassType.Harian, MassTimePeriod.Sore)] = ["17:30"],
            [(MassType.Mingguan, MassTimePeriod.Pagi)] = ["07:00", "09:00"],
            [(MassType.Mingguan, MassTimePeriod.Sore)] = ["16:30", "18:30"]
        });

    public MassTimePeriodMapping(
        IReadOnlyDictionary<(MassType MassType, MassTimePeriod Period), IReadOnlyList<string>> mappings)
    {
        ArgumentNullException.ThrowIfNull(mappings);

        _timesByKey = new Dictionary<(MassType, MassTimePeriod), IReadOnlyList<string>>();
        _timeSetsByKey = new Dictionary<(MassType, MassTimePeriod), HashSet<string>>();

        foreach (var kvp in mappings)
        {
            string[] normalized = kvp.Value
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Select(t => t.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            _timesByKey[kvp.Key] = normalized;
            _timeSetsByKey[kvp.Key] = new HashSet<string>(normalized, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Returns the configured HH:mm Mass times for the specified MassType and period.
    /// </summary>
    public IReadOnlyList<string> GetTimes(MassType massType, MassTimePeriod period) =>
        _timesByKey.TryGetValue((massType, period), out IReadOnlyList<string>? times)
            ? times
            : [];

    /// <summary>
    /// Returns true if the given normalized HH:mm slot time belongs to the configured period for the MassType.
    /// </summary>
    public bool Matches(MassType massType, MassTimePeriod period, string normalizedSlotTime)
    {
        if (string.IsNullOrWhiteSpace(normalizedSlotTime))
        {
            return false;
        }

        return _timeSetsByKey.TryGetValue((massType, period), out HashSet<string>? times) &&
               times.Contains(normalizedSlotTime.Trim());
    }

    /// <summary>
    /// Validates whether an exact normalized HH:mm time is consistent with a time_period filter
    /// for the specified MassType (or for at least one MassType when massType is null/wildcard).
    /// </summary>
    public bool IsTimeConsistentWithPeriod(string normalizedTime, MassTimePeriod period, MassType? massType)
    {
        if (massType.HasValue)
        {
            return Matches(massType.Value, period, normalizedTime);
        }

        return Matches(MassType.Harian, period, normalizedTime) ||
               Matches(MassType.Mingguan, period, normalizedTime);
    }

    /// <summary>
    /// Formats a human-readable summary of the effective HH:mm times represented by a period filter.
    /// </summary>
    public string FormatEffectiveTimes(MassTimePeriod period, MassType? massType)
    {
        if (massType.HasValue)
        {
            IReadOnlyList<string> times = GetTimes(massType.Value, period);
            return times.Count > 0 ? string.Join(", ", times) : "None";
        }

        IReadOnlyList<string> harianTimes = GetTimes(MassType.Harian, period);
        IReadOnlyList<string> mingguanTimes = GetTimes(MassType.Mingguan, period);

        return $"Harian: {string.Join(", ", harianTimes)} | Mingguan: {string.Join(", ", mingguanTimes)}";
    }

    /// <summary>
    /// Returns the canonical lowercase string token ('pagi' or 'sore') for a MassTimePeriod.
    /// </summary>
    public static string ToCanonicalToken(MassTimePeriod period) => period switch
    {
        MassTimePeriod.Pagi => "pagi",
        MassTimePeriod.Sore => "sore",
        _ => throw new ArgumentOutOfRangeException(nameof(period), period, "Unsupported Mass time period.")
    };
}
