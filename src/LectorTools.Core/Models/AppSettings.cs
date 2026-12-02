namespace LectorTools.Core.Models;

/// <summary>
/// Application settings persisted locally as JSON.
/// </summary>
public sealed class AppSettings
{
    public static readonly IReadOnlyList<string> DefaultSpecialGroupLabels = ["EKA", "KRISMA", "EPJP"];

    /// <summary>
    /// Case-insensitive special ministry/group labels (e.g., EKA, KRISMA, EPJP).
    /// </summary>
    public List<string> SpecialGroupLabels { get; set; } = [.. DefaultSpecialGroupLabels];

    /// <summary>
    /// When true (default), special group labels are excluded from individual lector scoring and Summary rankings.
    /// </summary>
    public bool IgnoreSpecialGroupLabels { get; set; } = true;

    /// <summary>
    /// Default Summary sort order in the LOM Calculator view.
    /// </summary>
    public LomSortOrder DefaultSortOrder { get; set; } = LomSortOrder.TotalPointsDescending;

    /// <summary>
    /// Default file format selected in the Export dialog.
    /// </summary>
    public ExportFormatPreference DefaultExportFormat { get; set; } = ExportFormatPreference.ExcelXlsx;

    /// <summary>
    /// Whether to visually highlight highest and lowest total scores in the Summary grid.
    /// </summary>
    public bool HighlightExtremeScores { get; set; } = true;

    /// <summary>
    /// Checks whether the supplied name matches any configured special group label (case-insensitive).
    /// </summary>
    public bool MatchesSpecialGroupLabel(string? lectorName)
    {
        if (string.IsNullOrWhiteSpace(lectorName) || SpecialGroupLabels is null || SpecialGroupLabels.Count == 0)
        {
            return false;
        }

        string normalized = lectorName.Trim();
        foreach (string label in SpecialGroupLabels)
        {
            if (!string.IsNullOrWhiteSpace(label) &&
                string.Equals(normalized, label.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns true if the supplied lector label should be ignored as an individual lector identity.
    /// </summary>
    public bool ShouldIgnoreIdentity(string? lectorName) =>
        IgnoreSpecialGroupLabels && MatchesSpecialGroupLabel(lectorName);

    public AppSettings Clone() => new()
    {
        SpecialGroupLabels = SpecialGroupLabels
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList(),
        IgnoreSpecialGroupLabels = IgnoreSpecialGroupLabels,
        DefaultSortOrder = DefaultSortOrder,
        DefaultExportFormat = DefaultExportFormat,
        HighlightExtremeScores = HighlightExtremeScores
    };
}
