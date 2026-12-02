using System.Globalization;

namespace LectorTools.Core.Validators;

public enum AttendanceMarkerKind
{
    Blank,
    PresentTrue,
    PresentFalse,
    StatusCodeSwap,
    StatusCodeSubstitute,
    StatusCodeEmpty,
    Invalid
}

public enum IncomingLectorParseKind
{
    None,
    ValidName,
    BareMarkerWithoutName,
    AmbiguousName
}

public readonly record struct IncomingLectorParseResult(
    IncomingLectorParseKind Kind,
    string? LectorName = null);

public enum EmptySlotParseKind
{
    None,
    Unfilled,
    Covered,
    InvalidMissingCoverName,
    InvalidPrefixedOrNonNameValue,
    InvalidAmbiguousCoverName,
    ConflictingCoverNames
}

public readonly record struct EmptySlotParseResult(
    EmptySlotParseKind Kind,
    string? CoveringLectorName = null,
    string? ErrorDetail = null);

/// <summary>
/// Pure value parsers and normalizers for LOM slot fields.
/// Never inspects or parses free-text notes.
/// </summary>
public static class SlotValueParser
{
    private static readonly CultureInfo IndonesianCulture = CultureInfo.GetCultureInfo("id-ID");

    private static readonly string[] IsoAndDayFirstDateFormats =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd",
        "yyyy.MM.dd",
        "yyyy-M-d",
        "yyyy/M/d",
        "dd-MM-yyyy",
        "d-M-yyyy",
        "dd/MM/yyyy",
        "d/M/yyyy",
        "dd.MM.yyyy",
        "d.M.yyyy",
        "d MMM yyyy",
        "dd MMM yyyy",
        "d MMMM yyyy",
        "dd MMMM yyyy",
        "d-MMM-yyyy",
        "dd-MMM-yyyy"
    ];

    private static readonly string[] MonthFirstDateFormats =
    [
        "MM/dd/yyyy",
        "M/d/yyyy",
        "MM-dd-yyyy",
        "M-d-yyyy",
        "MMM d, yyyy",
        "MMMM d, yyyy"
    ];

    private static readonly string[] AcceptedTimeFormats =
    [
        "HH:mm",
        "H:mm",
        "HH.mm",
        "H.mm",
        "HH:mm:ss",
        "H:mm:ss",
        "HH.mm.ss",
        "H.mm.ss",
        "hh:mm tt",
        "h:mm tt",
        "hh:mm:ss tt",
        "h:mm:ss tt",
        "hh.mm tt",
        "h.mm tt"
    ];

    private static readonly HashSet<string> PresentTrueMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "1", "yes", "y", "v", "✓", "✔", "hadir", "present"
    };

    private static readonly HashSet<string> PresentFalseMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "false", "0", "no", "n", "tidak", "tidak hadir", "absent"
    };

    private static readonly HashSet<string> NegativeIndicatorTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "false", "0", "no", "n", "tidak"
    };

    private static readonly HashSet<string> UnfilledEmptyMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "k", "kosong", "yes", "true", "1", "y", "empty", "unfilled", "v", "✓", "✔"
    };

    private static readonly HashSet<string> SwapBareMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "t", "tukar", "swap", "yes", "true", "1", "y", "v", "✓", "✔", "?", "-"
    };

    private static readonly HashSet<string> SubstituteBareMarkers = new(StringComparer.OrdinalIgnoreCase)
    {
        "g", "ganti", "pengganti", "substitute", "sub", "yes", "true", "1", "y", "v", "✓", "✔", "?", "-"
    };

    private static readonly string[] SwapPrefixes =
    [
        "tukar dengan:", "tukar dengan -", "tukar:", "tukar -",
        "swap with:", "swap with -", "swap:", "swap -",
        "t:", "t -"
    ];

    private static readonly string[] SubstitutePrefixes =
    [
        "digantikan oleh:", "digantikan:", "pengganti:", "pengganti -",
        "ganti:", "ganti -", "substituted by:", "substitute:", "substitute -",
        "sub:", "g:", "g -"
    ];

    private static readonly string[] DisallowedEmptySlotPrefixes =
    [
        "kosong:", "kosong -", "empty:", "empty -",
        "covered by:", "covered by -", "cover:", "cover -",
        "ditutup oleh:", "dicover oleh:", "penutup:", "penutup -",
        "tukar dengan:", "tukar dengan -", "tukar:", "tukar -",
        "swap with:", "swap with -", "swap:", "swap -",
        "digantikan oleh:", "digantikan:", "pengganti:", "pengganti -",
        "ganti:", "ganti -", "substituted by:", "substitute:", "substitute -",
        "sub:", "k:", "k -", "t:", "t -", "g:", "g -"
    ];

    private static readonly HashSet<string> NonNamePlaceholderTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "--", "---", "—", "–", ".", "..", "...", "*",
        "n/a", "na", "none", "null", "nil", "blank", "tbd", "tba", "unknown",
        "tidak ada", "belum ada", "tanpa pengganti", "tidak ada pengganti",
        "kosong tanpa pengganti", "belum ditentukan",
        "hadir", "present", "tidak hadir", "absent", "absen", "alpa",
        "izin", "sakit", "cuti",
        "swap", "tukar", "t",
        "substitute", "sub", "ganti", "pengganti", "g",
        "cover", "covered", "penutup"
    };

    private static readonly string[] NonNamePhrasePrefixes =
    [
        "kosong ", "empty ", "tidak ", "belum ", "tanpa ",
        "absen ", "absent ", "no ", "none ", "izin ", "sakit ",
        "cover ", "covered "
    ];

    private static readonly char[] DisallowedCoverNameCharacters =
        [':', '(', ')', '[', ']', '{', '}', '=', '#', '@'];

    private static readonly char[] AmbiguousNameCharacters = ['/', ',', ';', '&', '+', '|', '?'];

    private static readonly string[] AmbiguousNameConjunctions =
    [
        " atau ", " or ", " dan ", " and "
    ];

    public static bool TryParseDate(string? raw, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();

        // Strip midnight timestamp suffixes commonly produced by spreadsheet DateTime formatting
        int spaceOrT = trimmed.IndexOfAny(['T', ' ']);
        if (spaceOrT >= 8)
        {
            string suffix = trimmed[(spaceOrT + 1)..].Trim();
            if (suffix is "00:00" or "00:00:00" or "12:00:00 AM" or "0:00:00")
            {
                trimmed = trimmed[..spaceOrT].Trim();
            }
        }

        if (DateOnly.TryParseExact(
                trimmed,
                IsoAndDayFirstDateFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out date))
        {
            return true;
        }

        if (DateOnly.TryParseExact(
                trimmed,
                IsoAndDayFirstDateFormats,
                IndonesianCulture,
                DateTimeStyles.None,
                out date))
        {
            return true;
        }

        if (DateOnly.TryParseExact(
                trimmed,
                MonthFirstDateFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out date))
        {
            return true;
        }

        return false;
    }

    public static bool TryNormalizeTime(string? raw, out string normalizedTime)
    {
        normalizedTime = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string candidate = raw.Trim();

        // Support Indonesian regional timezone labels if appended to a valid time (e.g., "07.30 WIB")
        foreach (string tzSuffix in new[] { " WIB", " WITA", " WIT" })
        {
            if (candidate.EndsWith(tzSuffix, StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate[..^tzSuffix.Length].Trim();
                break;
            }
        }

        if (TimeOnly.TryParseExact(
                candidate,
                AcceptedTimeFormats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out TimeOnly time))
        {
            normalizedTime = time.ToString("HH:mm", CultureInfo.InvariantCulture);
            return true;
        }

        return false;
    }

    public static AttendanceMarkerKind ParseAttendanceMarker(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return AttendanceMarkerKind.Blank;
        }

        string trimmed = raw.Trim();

        if (PresentTrueMarkers.Contains(trimmed))
        {
            return AttendanceMarkerKind.PresentTrue;
        }

        if (PresentFalseMarkers.Contains(trimmed))
        {
            return AttendanceMarkerKind.PresentFalse;
        }

        if (trimmed.Equals("t", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("tukar", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("swap", StringComparison.OrdinalIgnoreCase))
        {
            return AttendanceMarkerKind.StatusCodeSwap;
        }

        if (trimmed.Equals("g", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("ganti", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("substitute", StringComparison.OrdinalIgnoreCase))
        {
            return AttendanceMarkerKind.StatusCodeSubstitute;
        }

        if (trimmed.Equals("k", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("kosong", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("empty", StringComparison.OrdinalIgnoreCase))
        {
            return AttendanceMarkerKind.StatusCodeEmpty;
        }

        return AttendanceMarkerKind.Invalid;
    }

    public static IncomingLectorParseResult ParseSwapLector(string? raw) =>
        ParseIncomingLectorCore(raw, SwapBareMarkers, SwapPrefixes);

    public static IncomingLectorParseResult ParseSubstituteLector(string? raw) =>
        ParseIncomingLectorCore(raw, SubstituteBareMarkers, SubstitutePrefixes);

    private static IncomingLectorParseResult ParseIncomingLectorCore(
        string? raw,
        HashSet<string> bareMarkers,
        string[] prefixes)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new IncomingLectorParseResult(IncomingLectorParseKind.None);
        }

        string trimmed = raw.Trim();
        if (NegativeIndicatorTokens.Contains(trimmed))
        {
            return new IncomingLectorParseResult(IncomingLectorParseKind.None);
        }

        if (bareMarkers.Contains(trimmed))
        {
            return new IncomingLectorParseResult(IncomingLectorParseKind.BareMarkerWithoutName);
        }

        string extracted = StripMatchingPrefix(trimmed, prefixes);
        if (string.IsNullOrWhiteSpace(extracted) || bareMarkers.Contains(extracted))
        {
            return new IncomingLectorParseResult(IncomingLectorParseKind.BareMarkerWithoutName);
        }

        if (IsAmbiguousLectorName(extracted))
        {
            return new IncomingLectorParseResult(IncomingLectorParseKind.AmbiguousName, extracted);
        }

        return new IncomingLectorParseResult(IncomingLectorParseKind.ValidName, NormalizePersonName(extracted));
    }

    public static bool IsUnfilledEmptyMarker(string? raw) =>
        !string.IsNullOrWhiteSpace(raw) && UnfilledEmptyMarkers.Contains(raw.Trim());

    public static EmptySlotParseResult ParseEmptyAndCover(string? rawEmptySlot, string? rawCoveredBy)
    {
        EmptySlotParseKind slotKind = EmptySlotParseKind.None;
        string? slotCoverName = null;

        if (!string.IsNullOrWhiteSpace(rawEmptySlot))
        {
            string trimmedEmpty = rawEmptySlot.Trim();
            if (!NegativeIndicatorTokens.Contains(trimmedEmpty))
            {
                if (UnfilledEmptyMarkers.Contains(trimmedEmpty))
                {
                    slotKind = EmptySlotParseKind.Unfilled;
                }
                else if (trimmedEmpty is "?" or "-")
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidMissingCoverName,
                        ErrorDetail: trimmedEmpty);
                }
                else if (TryStripMatchingPrefix(trimmedEmpty, DisallowedEmptySlotPrefixes, out string afterPrefix))
                {
                    if (string.IsNullOrWhiteSpace(afterPrefix) ||
                        UnfilledEmptyMarkers.Contains(afterPrefix) ||
                        afterPrefix is "?" or "-")
                    {
                        return new EmptySlotParseResult(
                            EmptySlotParseKind.InvalidMissingCoverName,
                            ErrorDetail: trimmedEmpty);
                    }

                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidPrefixedOrNonNameValue,
                        ErrorDetail: trimmedEmpty);
                }
                else if (IsNonNameOrPrefixedCoverValue(trimmedEmpty))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidPrefixedOrNonNameValue,
                        ErrorDetail: trimmedEmpty);
                }
                else if (IsAmbiguousLectorName(trimmedEmpty))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidAmbiguousCoverName,
                        ErrorDetail: trimmedEmpty);
                }
                else
                {
                    slotKind = EmptySlotParseKind.Covered;
                    slotCoverName = NormalizePersonName(trimmedEmpty);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(rawCoveredBy))
        {
            string trimmedCover = rawCoveredBy.Trim();
            if (!NegativeIndicatorTokens.Contains(trimmedCover))
            {
                if (trimmedCover is "?" or "-" ||
                    UnfilledEmptyMarkers.Contains(trimmedCover) ||
                    trimmedCover.Equals("cover", StringComparison.OrdinalIgnoreCase))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidMissingCoverName,
                        ErrorDetail: trimmedCover);
                }

                if (TryStripMatchingPrefix(trimmedCover, DisallowedEmptySlotPrefixes, out string afterCoverPrefix))
                {
                    if (string.IsNullOrWhiteSpace(afterCoverPrefix) ||
                        UnfilledEmptyMarkers.Contains(afterCoverPrefix) ||
                        afterCoverPrefix is "?" or "-")
                    {
                        return new EmptySlotParseResult(
                            EmptySlotParseKind.InvalidMissingCoverName,
                            ErrorDetail: trimmedCover);
                    }

                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidPrefixedOrNonNameValue,
                        ErrorDetail: trimmedCover);
                }

                if (IsNonNameOrPrefixedCoverValue(trimmedCover))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidPrefixedOrNonNameValue,
                        ErrorDetail: trimmedCover);
                }

                if (IsAmbiguousLectorName(trimmedCover))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.InvalidAmbiguousCoverName,
                        ErrorDetail: trimmedCover);
                }

                string normalizedCover = NormalizePersonName(trimmedCover);
                if (slotKind == EmptySlotParseKind.Covered &&
                    slotCoverName is not null &&
                    !string.Equals(slotCoverName, normalizedCover, StringComparison.OrdinalIgnoreCase))
                {
                    return new EmptySlotParseResult(
                        EmptySlotParseKind.ConflictingCoverNames,
                        ErrorDetail: $"'{slotCoverName}' vs '{normalizedCover}'");
                }

                return new EmptySlotParseResult(EmptySlotParseKind.Covered, normalizedCover);
            }
        }

        return new EmptySlotParseResult(slotKind, slotCoverName);
    }

    private static bool IsNonNameOrPrefixedCoverValue(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return true;
        }

        if (NonNamePlaceholderTokens.Contains(candidate))
        {
            return true;
        }

        if (!candidate.Any(char.IsLetter))
        {
            return true;
        }

        if (candidate.IndexOfAny(DisallowedCoverNameCharacters) >= 0)
        {
            return true;
        }

        if (candidate.Contains(" - ", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (string phrasePrefix in NonNamePhrasePrefixes)
        {
            if (candidate.StartsWith(phrasePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsAmbiguousLectorName(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return true;
        }

        if (candidate.IndexOfAny(AmbiguousNameCharacters) >= 0)
        {
            return true;
        }

        foreach (string conjunction in AmbiguousNameConjunctions)
        {
            if (candidate.Contains(conjunction, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string NormalizePersonName(string rawName)
    {
        string[] parts = rawName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }

    private static string StripMatchingPrefix(string input, string[] prefixes)
    {
        return TryStripMatchingPrefix(input, prefixes, out string remainder)
            ? remainder
            : input;
    }

    private static bool TryStripMatchingPrefix(string input, string[] prefixes, out string remainder)
    {
        foreach (string prefix in prefixes)
        {
            if (input.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                remainder = input[prefix.Length..].Trim();
                return true;
            }
        }

        remainder = input;
        return false;
    }
}
