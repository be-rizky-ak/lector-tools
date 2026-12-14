using System.Globalization;
using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Core.Validators;

/// <summary>
/// Validates and normalizes the two-table scheduler input ('Lectors' and 'Requests')
/// before schedule generation runs.
/// </summary>
public sealed class ScheduleInputValidator : ISchedulerInputValidator
{
    public const string LectorsSheetName = "Lectors";
    public const string RequestsSheetName = "Requests";

    private static readonly HashSet<string> TrueTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "1", "yes", "y", "ya", "v", "✓", "✔"
    };

    private static readonly HashSet<string> FalseTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "false", "0", "no", "n", "tidak"
    };

    private static readonly Dictionary<string, DayOfWeek> DayOfWeekLookup =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["monday"] = DayOfWeek.Monday,
            ["senin"] = DayOfWeek.Monday,
            ["tuesday"] = DayOfWeek.Tuesday,
            ["selasa"] = DayOfWeek.Tuesday,
            ["wednesday"] = DayOfWeek.Wednesday,
            ["rabu"] = DayOfWeek.Wednesday,
            ["thursday"] = DayOfWeek.Thursday,
            ["kamis"] = DayOfWeek.Thursday,
            ["friday"] = DayOfWeek.Friday,
            ["jumat"] = DayOfWeek.Friday,
            ["jum'at"] = DayOfWeek.Friday,
            ["saturday"] = DayOfWeek.Saturday,
            ["sabtu"] = DayOfWeek.Saturday,
            ["sunday"] = DayOfWeek.Sunday,
            ["minggu"] = DayOfWeek.Sunday
        };

    public ScheduleValidationResult Validate(ScheduleInputBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        var errors = new List<ScheduleValidationError>();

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

        // First pass: collect explicit valid lector_id values to prevent collisions with auto-assigned IDs.
        var explicitIds = new HashSet<int>();
        foreach (RawLectorInputRow raw in batch.LectorRows)
        {
            if (!string.IsNullOrWhiteSpace(raw.LectorId) &&
                int.TryParse(raw.LectorId.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId) &&
                parsedId > 0)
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
                if (!int.TryParse(raw.LectorId.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedId) ||
                    parsedId <= 0)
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

            // 3. Validate attended_monthly_meeting (required boolean)
            if (!TryParseBoolean(raw.AttendedMonthlyMeeting, out bool attended))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "attended_monthly_meeting",
                    string.IsNullOrWhiteSpace(raw.AttendedMonthlyMeeting)
                        ? "Missing required 'attended_monthly_meeting' value (expected true/false)."
                        : $"Invalid 'attended_monthly_meeting' value '{raw.AttendedMonthlyMeeting}'. Expected true or false."));
                rowValid = false;
            }

            // 4. Validate excused_monthly_meeting (required boolean)
            if (!TryParseBoolean(raw.ExcusedMonthlyMeeting, out bool excused))
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "excused_monthly_meeting",
                    string.IsNullOrWhiteSpace(raw.ExcusedMonthlyMeeting)
                        ? "Missing required 'excused_monthly_meeting' value (expected true/false)."
                        : $"Invalid 'excused_monthly_meeting' value '{raw.ExcusedMonthlyMeeting}'. Expected true or false."));
                rowValid = false;
            }

            // 5. Reject invalid attendance combination (both true)
            if (rowValid && attended && excused)
            {
                errors.Add(new ScheduleValidationError(
                    LectorsSheetName,
                    rowNum,
                    "attended_monthly_meeting",
                    $"Invalid attendance combination for '{displayName}': 'attended_monthly_meeting' and 'excused_monthly_meeting' cannot both be true."));
                rowValid = false;
            }

            if (rowValid && displayName is not null && normalizedName is not null)
            {
                LectorAttendanceEligibility eligibility;
                int minHarian;
                int? maxHarian;
                int minMingguan;
                int? maxMingguan;

                if (attended)
                {
                    eligibility = LectorAttendanceEligibility.Attended;
                    minHarian = 1;
                    maxHarian = null;
                    minMingguan = 1;
                    maxMingguan = null;
                }
                else if (excused)
                {
                    eligibility = LectorAttendanceEligibility.Excused;
                    minHarian = 0;
                    maxHarian = 1;
                    minMingguan = 0;
                    maxMingguan = 0;
                }
                else
                {
                    eligibility = LectorAttendanceEligibility.Unexcused;
                    minHarian = 0;
                    maxHarian = 0;
                    minMingguan = 0;
                    maxMingguan = 0;
                }

                nameToIdMap[normalizedName] = lectorId;
                lectors.Add(new LectorProfile
                {
                    LectorId = lectorId,
                    SourceRowNumber = rowNum,
                    Name = displayName,
                    NormalizedName = normalizedName,
                    AttendedMonthlyMeeting = attended,
                    ExcusedMonthlyMeeting = excused,
                    Eligibility = eligibility,
                    MinHarian = minHarian,
                    MaxHarian = maxHarian,
                    MinMingguan = minMingguan,
                    MaxMingguan = maxMingguan
                });
            }
            else if (normalizedName is not null && !nameToIdMap.ContainsKey(normalizedName) && lectorId > 0)
            {
                // Still register the name temporarily so valid Request references don't produce noisy cascading errors
                nameToIdMap[normalizedName] = lectorId;
            }
        }

        Dictionary<int, LectorProfile> lectorsById = lectors.ToDictionary(l => l.LectorId);

        // Validate Requests rows
        var requests = new List<LectorRequest>(batch.RequestRows.Count);
        foreach (RawRequestInputRow raw in batch.RequestRows)
        {
            bool rowValid = true;
            int rowNum = raw.SourceRowNumber;
            string? requestId = string.IsNullOrWhiteSpace(raw.RequestId) ? null : raw.RequestId.Trim();

            // 1. lector_name (required, must resolve in Lectors)
            int resolvedLectorId = 0;
            string resolvedLectorName = string.Empty;
            if (string.IsNullOrWhiteSpace(raw.LectorName))
            {
                errors.Add(new ScheduleValidationError(
                    RequestsSheetName,
                    rowNum,
                    "lector_name",
                    "Missing required 'lector_name' value."));
                rowValid = false;
            }
            else
            {
                string cleanedName = SlotValueParser.NormalizePersonName(raw.LectorName);
                string key = NormalizeLectorKey(cleanedName);
                if (!nameToIdMap.TryGetValue(key, out resolvedLectorId))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "lector_name",
                        $"Unknown lector '{cleanedName}'. Every request must reference a lector present in the 'Lectors' sheet."));
                    rowValid = false;
                }
                else
                {
                    resolvedLectorName = lectorsById.TryGetValue(resolvedLectorId, out LectorProfile? prof)
                        ? prof.Name
                        : cleanedName;
                }
            }

            // 2. request_mode (required: include | exclude)
            RequestMode mode = RequestMode.Include;
            if (string.IsNullOrWhiteSpace(raw.RequestMode))
            {
                errors.Add(new ScheduleValidationError(
                    RequestsSheetName,
                    rowNum,
                    "request_mode",
                    "Missing required 'request_mode' value (expected 'include' or 'exclude')."));
                rowValid = false;
            }
            else if (!TryParseRequestMode(raw.RequestMode, out mode))
            {
                errors.Add(new ScheduleValidationError(
                    RequestsSheetName,
                    rowNum,
                    "request_mode",
                    $"Invalid 'request_mode' value '{raw.RequestMode}'. Expected 'include' or 'exclude'."));
                rowValid = false;
            }

            // 3. priority (optional integer >= 1, default 1)
            int priority = 1;
            if (!string.IsNullOrWhiteSpace(raw.Priority))
            {
                if (!int.TryParse(raw.Priority.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPriority) ||
                    parsedPriority <= 0)
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "priority",
                        $"Invalid 'priority' value '{raw.Priority}'. Expected a positive integer (1 or higher) or blank."));
                    rowValid = false;
                }
                else
                {
                    priority = parsedPriority;
                }
            }

            // 4. week_start / week_end (optional positive integers, week_start <= week_end)
            int? weekStart = null;
            int? weekEnd = null;
            if (!string.IsNullOrWhiteSpace(raw.WeekStart))
            {
                if (!int.TryParse(raw.WeekStart.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ws) || ws <= 0)
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "week_start",
                        $"Invalid 'week_start' value '{raw.WeekStart}'. Expected a positive 1-based week integer."));
                    rowValid = false;
                }
                else
                {
                    weekStart = ws;
                }
            }

            if (!string.IsNullOrWhiteSpace(raw.WeekEnd))
            {
                if (!int.TryParse(raw.WeekEnd.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int we) || we <= 0)
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "week_end",
                        $"Invalid 'week_end' value '{raw.WeekEnd}'. Expected a positive 1-based week integer."));
                    rowValid = false;
                }
                else
                {
                    weekEnd = we;
                }
            }

            if (weekStart.HasValue && weekEnd.HasValue && weekStart.Value > weekEnd.Value)
            {
                errors.Add(new ScheduleValidationError(
                    RequestsSheetName,
                    rowNum,
                    "week_start",
                    $"Invalid week range: 'week_start' ({weekStart.Value}) cannot be greater than 'week_end' ({weekEnd.Value})."));
                rowValid = false;
            }

            // 5. date_start / date_end (optional dates, date_start <= date_end)
            DateOnly? dateStart = null;
            DateOnly? dateEnd = null;
            if (!string.IsNullOrWhiteSpace(raw.DateStart))
            {
                if (!SlotValueParser.TryParseDate(raw.DateStart, out DateOnly ds))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "date_start",
                        $"Invalid 'date_start' value '{raw.DateStart}'. Expected a valid date (e.g., YYYY-MM-DD)."));
                    rowValid = false;
                }
                else
                {
                    dateStart = ds;
                }
            }

            if (!string.IsNullOrWhiteSpace(raw.DateEnd))
            {
                if (!SlotValueParser.TryParseDate(raw.DateEnd, out DateOnly de))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "date_end",
                        $"Invalid 'date_end' value '{raw.DateEnd}'. Expected a valid date (e.g., YYYY-MM-DD)."));
                    rowValid = false;
                }
                else
                {
                    dateEnd = de;
                }
            }

            if (dateStart.HasValue && dateEnd.HasValue && dateStart.Value > dateEnd.Value)
            {
                errors.Add(new ScheduleValidationError(
                    RequestsSheetName,
                    rowNum,
                    "date_start",
                    $"Invalid date range: 'date_start' ({dateStart.Value:yyyy-MM-dd}) cannot be after 'date_end' ({dateEnd.Value:yyyy-MM-dd})."));
                rowValid = false;
            }

            // 6. day_of_week (optional Indonesian or English day name)
            DayOfWeek? dayOfWeek = null;
            if (!string.IsNullOrWhiteSpace(raw.DayOfWeek))
            {
                if (!TryParseDayOfWeek(raw.DayOfWeek, out DayOfWeek parsedDay))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "day_of_week",
                        $"Invalid 'day_of_week' value '{raw.DayOfWeek}'. Expected Indonesian (Senin-Minggu) or English (Monday-Sunday) day name."));
                    rowValid = false;
                }
                else
                {
                    dayOfWeek = parsedDay;
                }
            }

            // 7. time (optional 24-hour HH:mm)
            string? normalizedTime = null;
            if (!string.IsNullOrWhiteSpace(raw.Time))
            {
                if (!SlotValueParser.TryNormalizeTime(raw.Time, out string parsedTime))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "time",
                        $"Invalid 'time' value '{raw.Time}'. Expected 24-hour HH:mm format (e.g., 05:30, 07:00, 18:30)."));
                    rowValid = false;
                }
                else
                {
                    normalizedTime = parsedTime;
                }
            }

            // 8. mass_type (optional: harian | mingguan)
            MassType? massType = null;
            if (!string.IsNullOrWhiteSpace(raw.MassType))
            {
                if (!TryParseMassType(raw.MassType, out MassType parsedMassType))
                {
                    errors.Add(new ScheduleValidationError(
                        RequestsSheetName,
                        rowNum,
                        "mass_type",
                        $"Invalid 'mass_type' value '{raw.MassType}'. Expected 'harian' or 'mingguan'."));
                    rowValid = false;
                }
                else
                {
                    massType = parsedMassType;
                }
            }

            if (rowValid)
            {
                requests.Add(new LectorRequest
                {
                    SourceRowNumber = rowNum,
                    RequestId = requestId,
                    LectorId = resolvedLectorId,
                    LectorName = resolvedLectorName,
                    Mode = mode,
                    Priority = priority,
                    WeekStart = weekStart,
                    WeekEnd = weekEnd,
                    DateStart = dateStart,
                    DateEnd = dateEnd,
                    DayOfWeek = dayOfWeek,
                    Time = normalizedTime,
                    MassType = massType
                });
            }
        }

        if (errors.Count > 0)
        {
            return new ScheduleValidationResult { Errors = errors };
        }

        return new ScheduleValidationResult
        {
            Errors = errors,
            Lectors = lectors,
            Requests = requests,
            NameToIdMap = nameToIdMap
        };
    }

    public static string NormalizeLectorKey(string rawName) =>
        SlotValueParser.NormalizePersonName(rawName).Trim().ToLowerInvariant();

    public static bool TryParseBoolean(string? raw, out bool value)
    {
        value = false;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (TrueTokens.Contains(trimmed))
        {
            value = true;
            return true;
        }

        if (FalseTokens.Contains(trimmed))
        {
            value = false;
            return true;
        }

        return false;
    }

    public static bool TryParseRequestMode(string? raw, out RequestMode mode)
    {
        mode = RequestMode.Include;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("include", StringComparison.OrdinalIgnoreCase))
        {
            mode = RequestMode.Include;
            return true;
        }

        if (trimmed.Equals("exclude", StringComparison.OrdinalIgnoreCase))
        {
            mode = RequestMode.Exclude;
            return true;
        }

        return false;
    }

    public static bool TryParseDayOfWeek(string? raw, out DayOfWeek dayOfWeek)
    {
        dayOfWeek = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return DayOfWeekLookup.TryGetValue(raw.Trim(), out dayOfWeek);
    }

    public static bool TryParseMassType(string? raw, out MassType massType)
    {
        massType = MassType.Harian;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Equals("harian", StringComparison.OrdinalIgnoreCase))
        {
            massType = MassType.Harian;
            return true;
        }

        if (trimmed.Equals("mingguan", StringComparison.OrdinalIgnoreCase))
        {
            massType = MassType.Mingguan;
            return true;
        }

        return false;
    }
}
