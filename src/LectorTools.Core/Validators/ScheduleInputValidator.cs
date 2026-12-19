using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;

namespace LectorTools.Core.Validators;

/// <summary>
/// Validates and normalizes the two-table scheduler input ('Lectors' with optional General Availability
/// and 'Specific Requests' / legacy 'Requests') before schedule generation runs.
/// </summary>
public sealed class ScheduleInputValidator : ISchedulerInputValidator
{
    public const string LectorsSheetName = "Lectors";
    public const string SpecificRequestsSheetName = "Specific Requests";
    public const string RequestsSheetName = "Requests";

    private readonly LectorRequestValidator _requestValidator;

    public ScheduleInputValidator(MassTimePeriodMapping? periodMapping = null)
    {
        _requestValidator = new LectorRequestValidator(periodMapping);
    }

    public ScheduleValidationResult Validate(ScheduleInputBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        var errors = new List<ScheduleValidationError>();
        var warnings = new List<ScheduleWarning>();

        foreach (string headerError in batch.HeaderErrors)
        {
            errors.Add(new ScheduleValidationError("Workbook", 1, "header", headerError));
        }

        if (batch.MissingRequiredHeaders.Count > 0)
        {
            errors.Add(new ScheduleValidationError(
                "Workbook",
                1,
                "header",
                $"Missing required column(s): {string.Join(", ", batch.MissingRequiredHeaders)}."));
        }

        if (errors.Count > 0)
        {
            return new ScheduleValidationResult { Errors = errors };
        }

        if (batch.LectorRows.Count == 0)
        {
            errors.Add(new ScheduleValidationError(
                LectorsSheetName,
                0,
                "name",
                "No lectors found in the 'Lectors' sheet. Add at least one lector row."));
            return new ScheduleValidationResult { Errors = errors };
        }

        bool hasAvailabilitySchema =
            batch.HasGeneralAvailabilityColumns ||
            batch.LectorRows.Any(r => r.HasAnyRawAvailabilityValue);
        bool hasSpecificRequestFlagSchema =
            batch.HasSpecificRequestFlagColumn ||
            batch.LectorRows.Any(r => !string.IsNullOrWhiteSpace(r.HasSpecificRequest));
        string requestsSheetName = !string.IsNullOrWhiteSpace(batch.RequestsSheetDisplayName)
            ? batch.RequestsSheetDisplayName
            : (hasAvailabilitySchema || hasSpecificRequestFlagSchema
                ? SpecificRequestsSheetName
                : RequestsSheetName);

        // First pass: collect explicit valid lector_id values to prevent collisions with auto-assigned IDs.
        var explicitIds = new HashSet<int>();
        foreach (RawLectorInputRow raw in batch.LectorRows)
        {
            if (SchedulerValueParser.TryParsePositiveInt(raw.LectorId, out int parsedId))
            {
                explicitIds.Add(parsedId);
            }
        }

        var lectors = new List<LectorProfile>(batch.LectorRows.Count);
        var nameToIdMap = new Dictionary<string, int>(StringComparer.Ordinal);
        var nameToFirstRow = new Dictionary<string, int>(StringComparer.Ordinal);
        var usedIds = new HashSet<int>();
        int nextAutoId = 1;

        foreach (RawLectorInputRow raw in batch.LectorRows)
        {
            bool rowValid = true;
            int rowNum = raw.SourceRowNumber;

            // 1. Validate lector_id (optional; auto-assigned 1-based integer if omitted)
            int lectorId = 0;
            if (!string.IsNullOrWhiteSpace(raw.LectorId))
            {
                if (!SchedulerValueParser.TryParsePositiveInt(raw.LectorId, out int parsedId))
                {
                    errors.Add(new ScheduleValidationError(
                        LectorsSheetName,
                        rowNum,
                        "lector_id",
                        $"Invalid 'lector_id' value '{raw.LectorId}'. Expected a positive integer or blank."));
                    rowValid = false;
                }
                else if (!usedIds.Add(parsedId))
                {
                    errors.Add(new ScheduleValidationError(
                        LectorsSheetName,
                        rowNum,
                        "lector_id",
                        $"Duplicate 'lector_id' value {parsedId}."));
                    rowValid = false;
                }
                else
                {
                    lectorId = parsedId;
                }
            }
            else
            {
                while (explicitIds.Contains(nextAutoId) || usedIds.Contains(nextAutoId))
                {
                    nextAutoId++;
                }

                lectorId = nextAutoId++;
                usedIds.Add(lectorId);
            }

            // 2. Validate name (required, unique after Trim().ToLowerInvariant())
            string? displayName = null;
            string? normalizedName = null;
            if (string.IsNullOrWhiteSpace(raw.Name))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "name",
                    "Missing required 'name' value."));
                rowValid = false;
            }
            else
            {
                displayName = SlotValueParser.NormalizePersonName(raw.Name);
                normalizedName = NormalizeLectorKey(displayName);

                if (nameToFirstRow.TryGetValue(normalizedName, out int firstRow))
                {
                    errors.Add(new ScheduleValidationError(
                        LectorsSheetName,
                        rowNum,
                        "name",
                        $"Duplicate lector name '{displayName}' (already defined on row {firstRow})."));
                    rowValid = false;
                }
                else
                {
                    nameToFirstRow[normalizedName] = rowNum;
                }
            }

            // 3. Validate gender (required: strictly 'Laki-laki' or 'Perempuan'; never inferred from name)
            LectorGender gender = default;
            if (string.IsNullOrWhiteSpace(raw.Gender))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "gender",
                    $"Missing required 'gender' value for '{displayName ?? raw.Name ?? $"Row {rowNum}"}'. Expected 'Laki-laki' or 'Perempuan'."));
                rowValid = false;
            }
            else if (!SchedulerValueParser.TryParseGender(raw.Gender, out gender))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "gender",
                    $"Invalid 'gender' value '{raw.Gender}' for '{displayName ?? raw.Name ?? $"Row {rowNum}"}'. Expected 'Laki-laki' or 'Perempuan'."));
                rowValid = false;
            }

            // 4. Validate attended_monthly_meeting (defaults to false / Tidak when blank)
            bool attendedParsed = SchedulerValueParser.TryParseOptionalBoolean(raw.AttendedMonthlyMeeting, out bool attended);
            if (!attendedParsed)
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "attended_monthly_meeting",
                    $"Invalid 'attended_monthly_meeting' value '{raw.AttendedMonthlyMeeting}'. Expected Ya/Tidak, Yes/No, true/false, or blank (defaults to Tidak)."));
                rowValid = false;
            }

            // 4. Validate excused_monthly_meeting (defaults to false / Tidak when blank)
            bool excusedParsed = SchedulerValueParser.TryParseOptionalBoolean(raw.ExcusedMonthlyMeeting, out bool excused);
            if (!excusedParsed)
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "excused_monthly_meeting",
                    $"Invalid 'excused_monthly_meeting' value '{raw.ExcusedMonthlyMeeting}'. Expected Ya/Tidak, Yes/No, true/false, or blank (defaults to Tidak)."));
                rowValid = false;
            }

            // 5. Reject invalid attendance combination (both true, regardless of sedang_cuti)
            if (attendedParsed && excusedParsed && attended && excused)
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "attended_monthly_meeting",
                    $"Invalid attendance combination for '{displayName ?? raw.Name ?? $"Row {rowNum}"}': 'attended_monthly_meeting' and 'excused_monthly_meeting' cannot both be true."));
                rowValid = false;
            }

            // 6. Validate optional sedang_cuti leave status (defaults to false / Tidak when blank)
            if (!SchedulerValueParser.TryParseOptionalBoolean(raw.SedangCuti, out bool sedangCuti))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "sedang_cuti",
                    $"Invalid 'sedang_cuti' value '{raw.SedangCuti}'. Expected Ya/Tidak, Yes/No, true/false, or blank (defaults to Tidak)."));
                rowValid = false;
            }

            // 7. Validate optional has_specific_request flag (defaults to false if blank)
            bool hasSpecificRequest = false;
            if (!SchedulerValueParser.TryParseOptionalBoolean(raw.HasSpecificRequest, out hasSpecificRequest))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "has_specific_request",
                    $"Invalid 'has_specific_request' value '{raw.HasSpecificRequest}'. Expected Ya/Tidak, Yes/No, true/false, or blank."));
                rowValid = false;
            }

            // 7. Validate General Availability flags when availability columns are present.
            //    All 6 availability columns are optional:
            //    - All 3 Harian fields blank => defaults to harian_kapan_saja (available for all Daily Mass times).
            //    - All 3 Mingguan fields blank => defaults to mingguan_kapan_saja (available for all Weekly Mass times).
            //    - If at least one field in a group is populated, honor explicit Ya/Tidak selections
            //      (kapan_saja = Ya overrides individual period selections; explicit Tidak with no Ya opts out).
            LectorGeneralAvailability generalAvailability = LectorGeneralAvailability.Unrestricted;
            if (hasAvailabilitySchema)
            {
                bool availParseOk = true;
                bool harianAllBlank =
                    string.IsNullOrWhiteSpace(raw.HarianPagi) &&
                    string.IsNullOrWhiteSpace(raw.HarianSore) &&
                    string.IsNullOrWhiteSpace(raw.HarianKapanSaja);
                bool mingguanAllBlank =
                    string.IsNullOrWhiteSpace(raw.MingguanPagi) &&
                    string.IsNullOrWhiteSpace(raw.MingguanSore) &&
                    string.IsNullOrWhiteSpace(raw.MingguanKapanSaja);

                bool harianPagi = ParseAvailabilityFlag(raw.HarianPagi, "harian_pagi", rowNum, errors, ref availParseOk);
                bool harianSore = ParseAvailabilityFlag(raw.HarianSore, "harian_sore", rowNum, errors, ref availParseOk);
                bool harianKapanSaja = ParseAvailabilityFlag(raw.HarianKapanSaja, "harian_kapan_saja", rowNum, errors, ref availParseOk);
                bool mingguanPagi = ParseAvailabilityFlag(raw.MingguanPagi, "mingguan_pagi", rowNum, errors, ref availParseOk);
                bool mingguanSore = ParseAvailabilityFlag(raw.MingguanSore, "mingguan_sore", rowNum, errors, ref availParseOk);
                bool mingguanKapanSaja = ParseAvailabilityFlag(raw.MingguanKapanSaja, "mingguan_kapan_saja", rowNum, errors, ref availParseOk);

                if (harianAllBlank)
                {
                    harianKapanSaja = true;
                }

                if (mingguanAllBlank)
                {
                    mingguanKapanSaja = true;
                }

                if (!availParseOk)
                {
                    rowValid = false;
                }
                else
                {
                    generalAvailability = new LectorGeneralAvailability
                    {
                        HasAvailabilityData = true,
                        HarianPagi = harianPagi,
                        HarianSore = harianSore,
                        HarianKapanSaja = harianKapanSaja,
                        HarianDefaultedToKapanSaja = harianAllBlank,
                        MingguanPagi = mingguanPagi,
                        MingguanSore = mingguanSore,
                        MingguanKapanSaja = mingguanKapanSaja,
                        MingguanDefaultedToKapanSaja = mingguanAllBlank
                    };

                    // Validate explicit opt-out (all populated fields set to Tidak) for eligible lectors' applicable Mass types.
                    // Lectors on leave (sedang_cuti = Ya) are ineligible regardless of TB attendance and are not required to select availability.
                    if (rowValid && displayName is not null && !sedangCuti)
                    {
                        if (attended)
                        {
                            if (!generalAvailability.HasAnyHarianSelection && !generalAvailability.HasAnyMingguanSelection)
                            {
                                errors.Add(new ScheduleValidationError(
                                    LectorsSheetName,
                                    rowNum,
                                    "harian_kapan_saja",
                                    $"No general availability selected for attended lector '{displayName}': select at least one Daily Mass option (harian_pagi, harian_sore, or harian_kapan_saja) and at least one Weekly Mass option (mingguan_pagi, mingguan_sore, or mingguan_kapan_saja), or leave a group blank to default to Kapan Saja."));
                                rowValid = false;
                            }
                            else
                            {
                                if (!generalAvailability.HasAnyHarianSelection)
                                {
                                    errors.Add(new ScheduleValidationError(
                                        LectorsSheetName,
                                        rowNum,
                                        "harian_kapan_saja",
                                        $"No Daily Mass (Harian) availability selected for attended lector '{displayName}': select at least one of harian_pagi, harian_sore, or harian_kapan_saja (or leave all three blank to default to Kapan Saja)."));
                                    rowValid = false;
                                }

                                if (!generalAvailability.HasAnyMingguanSelection)
                                {
                                    errors.Add(new ScheduleValidationError(
                                        LectorsSheetName,
                                        rowNum,
                                        "mingguan_kapan_saja",
                                        $"No Weekly Mass (Mingguan) availability selected for attended lector '{displayName}': select at least one of mingguan_pagi, mingguan_sore, or mingguan_kapan_saja (or leave all three blank to default to Kapan Saja)."));
                                    rowValid = false;
                                }
                            }
                        }
                        else if (excused && !generalAvailability.HasAnyHarianSelection)
                        {
                            errors.Add(new ScheduleValidationError(
                                LectorsSheetName,
                                rowNum,
                                "harian_kapan_saja",
                                $"No Daily Mass (Harian) availability selected for excused lector '{displayName}': select at least one of harian_pagi, harian_sore, or harian_kapan_saja (or leave all three blank to default to Kapan Saja)."));
                            rowValid = false;
                        }
                    }
                }
            }

            if (rowValid && displayName is not null && normalizedName is not null)
            {
                (LectorAttendanceEligibility eligibility, int minHarian, int? maxHarian, int minMingguan, int? maxMingguan) =
                    ResolveEligibilityAndQuotas(attended, excused, sedangCuti);

                nameToIdMap[normalizedName] = lectorId;
                lectors.Add(new LectorProfile
                {
                    LectorId = lectorId,
                    SourceRowNumber = rowNum,
                    Name = displayName,
                    NormalizedName = normalizedName,
                    Gender = gender,
                    AttendedMonthlyMeeting = attended,
                    ExcusedMonthlyMeeting = excused,
                    SedangCuti = sedangCuti,
                    Eligibility = eligibility,
                    MinHarian = minHarian,
                    MaxHarian = maxHarian,
                    MinMingguan = minMingguan,
                    MaxMingguan = maxMingguan,
                    GeneralAvailability = generalAvailability,
                    HasSpecificRequest = hasSpecificRequest
                });
            }
            else if (normalizedName is not null && !nameToIdMap.ContainsKey(normalizedName) && lectorId > 0)
            {
                // Still register the name temporarily so valid Request references don't produce noisy cascading errors
                nameToIdMap[normalizedName] = lectorId;
            }
        }

        Dictionary<int, LectorProfile> lectorsById = lectors.ToDictionary(l => l.LectorId);

        // Validate Specific Requests (or legacy Requests) rows via centralized LectorRequestValidator
        var requests = new List<LectorRequest>(batch.RequestRows.Count);
        foreach (RawRequestInputRow raw in batch.RequestRows)
        {
            // Skip unfilled auto-populated placeholder rows (lector_name populated via formula, all detail columns blank)
            // so IncompleteSpecificRequest warning flags the lector instead of failing with missing request_mode.
            if (raw.IsUnfilledPlaceholderRow)
            {
                string cleanedKey = NormalizeLectorKey(SlotValueParser.NormalizePersonName(raw.LectorName!));
                if (nameToIdMap.ContainsKey(cleanedKey))
                {
                    continue;
                }
            }

            LectorRequest? validated = _requestValidator.ValidateRow(
                raw,
                requestsSheetName,
                nameToIdMap,
                lectorsById,
                errors,
                warnings);

            if (validated is not null)
            {
                requests.Add(validated);
            }
        }

        // Cross-check has_specific_request flag against Specific Requests entries
        if (hasSpecificRequestFlagSchema)
        {
            Dictionary<int, int> requestCountByLector = requests
                .GroupBy(r => r.LectorId)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (LectorProfile lector in lectors)
            {
                int count = requestCountByLector.TryGetValue(lector.LectorId, out int c) ? c : 0;

                if (lector.HasSpecificRequest && count == 0)
                {
                    warnings.Add(new ScheduleWarning(
                        ScheduleWarningCategory.IncompleteSpecificRequest,
                        $"Lectors Row {lector.SourceRowNumber}: '{lector.Name}' is marked has_specific_request = Ya, but has no filled request details in '{requestsSheetName}'. Complete their specific request row(s) or set has_specific_request to Tidak."));
                }
                else if (!lector.HasSpecificRequest && count > 0)
                {
                    warnings.Add(new ScheduleWarning(
                        ScheduleWarningCategory.SpecificRequestFlagMismatch,
                        $"Lectors Row {lector.SourceRowNumber}: '{lector.Name}' has {count} preserved entry/entries in '{requestsSheetName}', but has_specific_request is set to Tidak/blank on 'Lectors'. Existing request details are preserved for review; set has_specific_request to Ya or clear the request row(s) to keep both sheets in sync."));
                }
            }
        }

        if (errors.Count > 0)
        {
            return new ScheduleValidationResult
            {
                Errors = errors,
                Warnings = warnings
            };
        }

        return new ScheduleValidationResult
        {
            Errors = errors,
            Warnings = warnings,
            Lectors = lectors,
            Requests = requests,
            NameToIdMap = nameToIdMap
        };
    }

    private static bool ParseAvailabilityFlag(
        string? rawValue,
        string fieldName,
        int rowNum,
        List<ScheduleValidationError> errors,
        ref bool parseOk)
    {
        if (SchedulerValueParser.TryParseOptionalBoolean(rawValue, out bool parsed))
        {
            return parsed;
        }

        errors.Add(new ScheduleValidationError(
            LectorsSheetName,
            rowNum,
            fieldName,
            $"Invalid '{fieldName}' value '{rawValue}'. Expected Ya/Tidak, Yes/No, true/false, or blank."));
        parseOk = false;
        return false;
    }

    private static (LectorAttendanceEligibility Eligibility, int MinHarian, int? MaxHarian, int MinMingguan, int? MaxMingguan)
        ResolveEligibilityAndQuotas(bool attended, bool excused, bool sedangCuti)
    {
        // Hard leave override: sedang_cuti = Ya always overrides TB attendance/excused status.
        if (sedangCuti)
        {
            return (LectorAttendanceEligibility.OnLeave, 0, 0, 0, 0);
        }

        if (attended)
        {
            return (LectorAttendanceEligibility.Attended, 1, null, 1, null);
        }

        if (excused)
        {
            return (LectorAttendanceEligibility.Excused, 0, 1, 0, 0);
        }

        return (LectorAttendanceEligibility.Unexcused, 0, 0, 0, 0);
    }

    // Backward-compatible forwarding helpers
    public static string NormalizeLectorKey(string rawName) =>
        SchedulerValueParser.NormalizeLectorKey(rawName);

    public static bool TryParseBoolean(string? raw, out bool value) =>
        SchedulerValueParser.TryParseBoolean(raw, out value);

    public static bool TryParseRequestMode(string? raw, out RequestMode mode) =>
        SchedulerValueParser.TryParseRequestMode(raw, out mode);

    public static bool TryParseDayOfWeek(string? raw, out DayOfWeek dayOfWeek) =>
        SchedulerValueParser.TryParseDayOfWeek(raw, out dayOfWeek);

    public static bool TryParseMassType(string? raw, out MassType massType) =>
        SchedulerValueParser.TryParseMassType(raw, out massType);

    public static bool TryParseTimePeriod(string? raw, out MassTimePeriod timePeriod) =>
        SchedulerValueParser.TryParseTimePeriod(raw, out timePeriod);

    public static bool TryParseWeeklyDay(string? raw, out WeeklyMassDay weeklyDay) =>
        SchedulerValueParser.TryParseWeeklyDay(raw, out weeklyDay);

    public static bool TryParseGender(string? raw, out LectorGender gender) =>
        SchedulerValueParser.TryParseGender(raw, out gender);
}
