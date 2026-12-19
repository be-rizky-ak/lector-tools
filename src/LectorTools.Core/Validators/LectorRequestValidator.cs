using LectorTools.Core.Models;
using LectorTools.Core.Schedulers;

namespace LectorTools.Core.Validators;

/// <summary>
/// Centralized parser and validator for individual rows in the 'Specific Requests'
/// (or legacy 'Requests') worksheet, including cross-field consistency checks and
/// general-availability conflict diagnostics.
/// </summary>
public sealed class LectorRequestValidator
{
    private readonly MassTimePeriodMapping _periodMapping;

    public LectorRequestValidator(MassTimePeriodMapping? periodMapping = null)
    {
        _periodMapping = periodMapping ?? MassTimePeriodMapping.Default;
    }

    public LectorRequest? ValidateRow(
        RawRequestInputRow raw,
        string sheetName,
        IReadOnlyDictionary<string, int> nameToIdMap,
        IReadOnlyDictionary<int, LectorProfile> lectorsById,
        List<ScheduleValidationError> errors,
        List<ScheduleWarning> warnings)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(nameToIdMap);
        ArgumentNullException.ThrowIfNull(lectorsById);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(warnings);

        bool rowValid = true;
        int rowNum = raw.SourceRowNumber;
        string? requestId = string.IsNullOrWhiteSpace(raw.RequestId) ? null : raw.RequestId.Trim();
        string? notes = string.IsNullOrWhiteSpace(raw.Notes) ? null : raw.Notes.Trim();

        // 1. lector_name (required, must resolve in Lectors)
        int resolvedLectorId = 0;
        string resolvedLectorName = string.Empty;
        LectorProfile? lectorProfile = null;
        if (string.IsNullOrWhiteSpace(raw.LectorName))
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "lector_name",
                "Missing required 'lector_name' value."));
            rowValid = false;
        }
        else
        {
            string cleanedName = SlotValueParser.NormalizePersonName(raw.LectorName);
            string key = SchedulerValueParser.NormalizeLectorKey(cleanedName);
            if (!nameToIdMap.TryGetValue(key, out resolvedLectorId))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "lector_name",
                    $"Unknown lector '{cleanedName}'. Every request must reference a lector present in the 'Lectors' sheet."));
                rowValid = false;
            }
            else if (lectorsById.TryGetValue(resolvedLectorId, out lectorProfile))
            {
                resolvedLectorName = lectorProfile.Name;
            }
            else
            {
                resolvedLectorName = cleanedName;
            }
        }

        // 2. request_mode (required: include | exclude)
        RequestMode mode = RequestMode.Include;
        if (string.IsNullOrWhiteSpace(raw.RequestMode))
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "request_mode",
                "Missing required 'request_mode' value (expected 'include' or 'exclude')."));
            rowValid = false;
        }
        else if (!SchedulerValueParser.TryParseRequestMode(raw.RequestMode, out mode))
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "request_mode",
                $"Invalid 'request_mode' value '{raw.RequestMode}'. Expected 'include' or 'exclude'."));
            rowValid = false;
        }

        // 3. priority (optional: 'low' = 1, 'normal' = 1, 'medium' = 2, 'high' = 3, or positive integer >= 1; default 1)
        int priority = 1;
        string? rawPriority = null;
        if (!string.IsNullOrWhiteSpace(raw.Priority))
        {
            rawPriority = raw.Priority.Trim();
            if (!SchedulerValueParser.TryParsePriority(rawPriority, out int parsedPriority))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "priority",
                    $"Invalid 'priority' value '{raw.Priority}'. Expected 'low', 'normal', 'medium', 'high', a positive integer (1 or higher), or blank."));
                rowValid = false;
            }
            else
            {
                priority = parsedPriority;
            }
        }

        // 4. week_start / week_end (optional positive integers, week_start <= week_end)
        int? weekStart = ParseOptionalWeek(raw.WeekStart, "week_start", sheetName, rowNum, errors, ref rowValid);
        int? weekEnd = ParseOptionalWeek(raw.WeekEnd, "week_end", sheetName, rowNum, errors, ref rowValid);

        if (weekStart.HasValue && weekEnd.HasValue && weekStart.Value > weekEnd.Value)
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "week_start",
                $"Invalid week range: 'week_start' ({weekStart.Value}) cannot be greater than 'week_end' ({weekEnd.Value})."));
            rowValid = false;
        }

        // 5. date_start / date_end / specific_date
        DateOnly? dateStart = ParseOptionalDate(raw.DateStart, "date_start", sheetName, rowNum, errors, ref rowValid);
        DateOnly? dateEnd = ParseOptionalDate(raw.DateEnd, "date_end", sheetName, rowNum, errors, ref rowValid);

        bool hasInvertedDateRange = dateStart.HasValue && dateEnd.HasValue && dateStart.Value > dateEnd.Value;
        if (hasInvertedDateRange)
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "date_start",
                $"Invalid date range: 'date_start' ({dateStart!.Value:yyyy-MM-dd}) cannot be after 'date_end' ({dateEnd!.Value:yyyy-MM-dd})."));
            rowValid = false;
        }

        DateOnly? specificDate = ParseOptionalDate(raw.SpecificDate, "specific_date", sheetName, rowNum, errors, ref rowValid);
        if (specificDate.HasValue && !hasInvertedDateRange)
        {
            bool beforeStart = dateStart.HasValue && specificDate.Value < dateStart.Value;
            bool afterEnd = dateEnd.HasValue && specificDate.Value > dateEnd.Value;
            if (beforeStart || afterEnd)
            {
                string rangeDescription = (dateStart, dateEnd) switch
                {
                    (DateOnly ds, DateOnly de) => $"{ds:yyyy-MM-dd} to {de:yyyy-MM-dd}",
                    (DateOnly ds, null) => $"on or after {ds:yyyy-MM-dd}",
                    (null, DateOnly de) => $"on or before {de:yyyy-MM-dd}",
                    _ => string.Empty
                };

                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "specific_date",
                    $"'specific_date' ({specificDate.Value:yyyy-MM-dd}) falls outside the specified date range ({rangeDescription})."));
                rowValid = false;
            }
        }

        // 6. day_of_week (optional Indonesian Senin-Minggu or English Monday-Sunday day name)
        DayOfWeek? dayOfWeek = null;
        bool dayOfWeekValid = true;
        if (!string.IsNullOrWhiteSpace(raw.DayOfWeek))
        {
            if (!SchedulerValueParser.TryParseDayOfWeek(raw.DayOfWeek, out DayOfWeek parsedDay))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "day_of_week",
                    $"Invalid 'day_of_week' value '{raw.DayOfWeek}'. Expected Indonesian (Senin-Minggu) or English (Monday-Sunday) day name."));
                rowValid = false;
                dayOfWeekValid = false;
            }
            else
            {
                dayOfWeek = parsedDay;
            }
        }

        // 7. time (optional 24-hour HH:mm)
        string? normalizedTime = null;
        bool timeValid = true;
        if (!string.IsNullOrWhiteSpace(raw.Time))
        {
            if (!SlotValueParser.TryNormalizeTime(raw.Time, out string parsedTime))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "time",
                    $"Invalid 'time' value '{raw.Time}'. Expected 24-hour HH:mm format (e.g., 05:30, 07:00, 18:30)."));
                rowValid = false;
                timeValid = false;
            }
            else
            {
                normalizedTime = parsedTime;
            }
        }

        // 8. mass_type (optional: harian | mingguan)
        MassType? massType = null;
        bool massTypeValid = true;
        if (!string.IsNullOrWhiteSpace(raw.MassType))
        {
            if (!SchedulerValueParser.TryParseMassType(raw.MassType, out MassType parsedMassType))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "mass_type",
                    $"Invalid 'mass_type' value '{raw.MassType}'. Expected 'harian' or 'mingguan'."));
                rowValid = false;
                massTypeValid = false;
            }
            else
            {
                massType = parsedMassType;
            }
        }

        // 9. time_period (optional: pagi / morning | sore)
        MassTimePeriod? timePeriod = null;
        string? rawTimePeriod = null;
        bool timePeriodValid = true;
        if (!string.IsNullOrWhiteSpace(raw.TimePeriod))
        {
            rawTimePeriod = raw.TimePeriod.Trim();
            if (!SchedulerValueParser.TryParseTimePeriod(rawTimePeriod, out MassTimePeriod parsedPeriod))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "time_period",
                    $"Invalid 'time_period' value '{rawTimePeriod}'. Expected 'pagi' (or 'morning') or 'sore', or leave blank."));
                rowValid = false;
                timePeriodValid = false;
            }
            else
            {
                timePeriod = parsedPeriod;
            }
        }

        // 10. Consistency check when both exact 'time' and 'time_period' are specified
        bool timeAndPeriodConsistent = true;
        if (normalizedTime is not null && timePeriod.HasValue && massTypeValid)
        {
            if (!_periodMapping.IsTimeConsistentWithPeriod(normalizedTime, timePeriod.Value, massType))
            {
                string periodToken = MassTimePeriodMapping.ToCanonicalToken(timePeriod.Value);
                string message = massType.HasValue
                    ? $"Conflicting 'time' ('{normalizedTime}') and 'time_period' ('{periodToken}') for mass_type '{massType.Value.ToString().ToLowerInvariant()}'. Expected one of: {string.Join(", ", _periodMapping.GetTimes(massType.Value, timePeriod.Value))}."
                    : $"Conflicting 'time' ('{normalizedTime}') and 'time_period' ('{periodToken}'). Valid times for '{periodToken}' are {_periodMapping.FormatEffectiveTimes(timePeriod.Value, null)}.";

                errors.Add(new ScheduleValidationError(sheetName, rowNum, "time_period", message));
                rowValid = false;
                timeAndPeriodConsistent = false;
            }
        }

        // 11. Legacy weekly_day (optional: Sabtu | Minggu; mapped into unified day_of_week for backward compatibility)
        WeeklyMassDay? weeklyDay = null;
        string? rawWeeklyDay = null;
        bool weeklyDayValid = true;
        bool hasDayWeeklyConflict = false;
        bool hasWeeklyHarianConflict = false;
        if (!string.IsNullOrWhiteSpace(raw.WeeklyDay))
        {
            rawWeeklyDay = raw.WeeklyDay.Trim();
            if (!SchedulerValueParser.TryParseWeeklyDay(rawWeeklyDay, out WeeklyMassDay parsedWeeklyDay))
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "weekly_day",
                    $"Invalid 'weekly_day' value '{rawWeeklyDay}'. Expected 'Sabtu' or 'Minggu', or leave blank."));
                rowValid = false;
                weeklyDayValid = false;
            }
            else
            {
                weeklyDay = parsedWeeklyDay;
            }
        }

        if (weeklyDay.HasValue && massTypeValid && massType == MassType.Harian)
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                "weekly_day",
                "'weekly_day' is only applicable to Weekly Mass ('mingguan') and cannot be used when 'mass_type' is 'harian'."));
            rowValid = false;
            hasWeeklyHarianConflict = true;
        }

        if (weeklyDay.HasValue)
        {
            DayOfWeek weeklyAsDayOfWeek = weeklyDay.Value == WeeklyMassDay.Sabtu
                ? DayOfWeek.Saturday
                : DayOfWeek.Sunday;

            if (dayOfWeek.HasValue)
            {
                if (dayOfWeek.Value != weeklyAsDayOfWeek)
                {
                    errors.Add(new ScheduleValidationError(
                        sheetName,
                        rowNum,
                        "day_of_week",
                        $"Conflicting 'day_of_week' ('{MassSlotGenerator.GetIndonesianDayName(dayOfWeek.Value)}') and legacy 'weekly_day' ('{rawWeeklyDay}') on the same row. Use only 'day_of_week' or ensure both refer to the same day."));
                    rowValid = false;
                    hasDayWeeklyConflict = true;
                }
            }
            else
            {
                dayOfWeek = weeklyAsDayOfWeek;
            }
        }

        // 12. Check day_of_week vs specific_date weekday consistency
        if (dayOfWeek.HasValue && specificDate.HasValue && dayOfWeekValid && !hasDayWeeklyConflict)
        {
            if (specificDate.Value.DayOfWeek != dayOfWeek.Value)
            {
                errors.Add(new ScheduleValidationError(
                    sheetName,
                    rowNum,
                    "day_of_week",
                    $"Conflicting 'day_of_week' ('{MassSlotGenerator.GetIndonesianDayName(dayOfWeek.Value)}') and 'specific_date' ('{specificDate.Value:yyyy-MM-dd}', which is {MassSlotGenerator.GetIndonesianDayName(specificDate.Value.DayOfWeek)})."));
                rowValid = false;
            }
        }

        // 13. Check impossible day_of_week + mass_type / time_period / time combinations against actual MassSlotGenerator slots
        if (dayOfWeek.HasValue &&
            dayOfWeekValid &&
            weeklyDayValid &&
            massTypeValid &&
            timePeriodValid &&
            timeValid &&
            timeAndPeriodConsistent &&
            !hasDayWeeklyConflict &&
            !hasWeeklyHarianConflict)
        {
            ValidateDayOfWeekSlotFeasibility(
                dayOfWeek.Value,
                massType,
                weeklyDay,
                timePeriod,
                normalizedTime,
                sheetName,
                rowNum,
                errors,
                ref rowValid);
        }

        if (!rowValid)
        {
            return null;
        }

        var validated = new LectorRequest
        {
            SourceRowNumber = rowNum,
            RequestId = requestId,
            LectorId = resolvedLectorId,
            LectorName = resolvedLectorName,
            Mode = mode,
            Priority = priority,
            RawPriority = rawPriority,
            WeekStart = weekStart,
            WeekEnd = weekEnd,
            DateStart = dateStart,
            DateEnd = dateEnd,
            DayOfWeek = dayOfWeek,
            Time = normalizedTime,
            TimePeriod = timePeriod,
            RawTimePeriod = rawTimePeriod,
            MassType = massType,
            WeeklyDay = weeklyDay,
            RawWeeklyDay = rawWeeklyDay,
            SpecificDate = specificDate,
            Notes = notes
        };

        // 14. Check for conflicts between an 'include' request and the lector's General Availability
        if (lectorProfile is not null &&
            validated.Mode == RequestMode.Include &&
            lectorProfile.GeneralAvailability.HasAvailabilityData)
        {
            CheckIncludeAvailabilityConflict(lectorProfile, validated, sheetName, warnings);
        }

        return validated;
    }

    private void ValidateDayOfWeekSlotFeasibility(
        DayOfWeek dayOfWeek,
        MassType? massType,
        WeeklyMassDay? weeklyDay,
        MassTimePeriod? timePeriod,
        string? normalizedTime,
        string sheetName,
        int rowNum,
        List<ScheduleValidationError> errors,
        ref bool rowValid)
    {
        IReadOnlyList<MassSlot> canonicalSlots = MassSlotGenerator.GetCanonicalWeeklySlots();
        string indonesianDay = MassSlotGenerator.GetIndonesianDayName(dayOfWeek);

        // First check whether the (day_of_week, mass_type) pair itself has any slots
        if (massType.HasValue)
        {
            bool hasDayAndMassType = canonicalSlots.Any(s =>
                s.DayOfWeek == dayOfWeek && s.MassType == massType.Value);

            if (!hasDayAndMassType)
            {
                string message = massType.Value == MassType.Mingguan
                    ? $"Invalid combination: no Weekly Mass ('mingguan') slots exist on '{indonesianDay}'. Weekly Mass is only held on Sabtu and Minggu."
                    : $"Invalid combination: no Daily Mass ('harian') slots exist on '{indonesianDay}'. Daily Mass is only held on Senin through Sabtu.";

                errors.Add(new ScheduleValidationError(sheetName, rowNum, "day_of_week", message));
                rowValid = false;
                return;
            }
        }

        // Next check whether the full (day_of_week, mass_type, weekly_day, time_period, time) combination matches at least one slot
        bool hasAnyMatchingSlot = canonicalSlots.Any(s =>
            MassSlotMatcher.MatchesDayOfWeek(s, dayOfWeek) &&
            MassSlotMatcher.MatchesMassType(s, massType) &&
            MassSlotMatcher.MatchesWeeklyDay(s, weeklyDay) &&
            MassSlotMatcher.MatchesTimePeriod(s, timePeriod, _periodMapping) &&
            MassSlotMatcher.MatchesExactTime(s, normalizedTime));

        if (!hasAnyMatchingSlot)
        {
            List<MassSlot> daySlots = canonicalSlots
                .Where(s =>
                    MassSlotMatcher.MatchesDayOfWeek(s, dayOfWeek) &&
                    MassSlotMatcher.MatchesMassType(s, massType) &&
                    MassSlotMatcher.MatchesWeeklyDay(s, weeklyDay))
                .ToList();

            string availableDescription = daySlots.Count > 0
                ? string.Join(", ", daySlots.Select(s =>
                    massType.HasValue || weeklyDay.HasValue
                        ? s.Time
                        : $"{s.Time} ({s.MassType.ToString().ToLowerInvariant()})"))
                : "none";

            var filterParts = new List<string>();
            if (massType.HasValue)
            {
                filterParts.Add($"mass_type '{massType.Value.ToString().ToLowerInvariant()}'");
            }

            if (timePeriod.HasValue)
            {
                filterParts.Add($"time_period '{MassTimePeriodMapping.ToCanonicalToken(timePeriod.Value)}'");
            }

            if (normalizedTime is not null)
            {
                filterParts.Add($"time '{normalizedTime}'");
            }

            string fieldName = normalizedTime is not null
                ? "time"
                : (timePeriod.HasValue ? "time_period" : "day_of_week");

            string scopeLabel = massType.HasValue
                ? $"'{massType.Value.ToString().ToLowerInvariant()}' slots"
                : (weeklyDay.HasValue ? "'mingguan' slots" : "slots");

            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                fieldName,
                $"Invalid combination: no Mass slots exist on '{indonesianDay}' matching {string.Join(" and ", filterParts)}. Available {scopeLabel} on {indonesianDay} are: {availableDescription}."));
            rowValid = false;
        }
    }

    private void CheckIncludeAvailabilityConflict(
        LectorProfile lector,
        LectorRequest request,
        string sheetName,
        List<ScheduleWarning> warnings)
    {
        LectorGeneralAvailability availability = lector.GeneralAvailability;
        MassType? effectiveMassType = request.MassType
            ?? (request.WeeklyDay.HasValue
                ? MassType.Mingguan
                : request.DayOfWeek switch
                {
                    DayOfWeek.Sunday => MassType.Mingguan,
                    DayOfWeek.Monday or DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday or DayOfWeek.Friday => MassType.Harian,
                    _ => null
                });

        // Check time_period conflict
        if (request.TimePeriod.HasValue)
        {
            MassTimePeriod period = request.TimePeriod.Value;
            bool anyAvailable = effectiveMassType.HasValue
                ? availability.IsAvailableForPeriod(effectiveMassType.Value, period)
                : availability.IsAvailableForPeriod(MassType.Harian, period) ||
                  availability.IsAvailableForPeriod(MassType.Mingguan, period);

            if (!anyAvailable)
            {
                string massScope = effectiveMassType.HasValue
                    ? effectiveMassType.Value.ToString().ToLowerInvariant()
                    : "Harian or Mingguan";
                string periodToken = MassTimePeriodMapping.ToCanonicalToken(period);
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.AvailabilityConflict,
                    $"{sheetName} Row {request.SourceRowNumber}: Specific 'include' request for '{lector.Name}' targets '{massScope} {periodToken}', which is outside their General Availability on the 'Lectors' sheet. General Availability takes precedence (hard unavailability)."));
                return;
            }
        }

        // Check exact time conflict (when time_period is not already flagging)
        if (request.Time is not null)
        {
            bool anyMatchingPeriodAvailable = false;
            bool timeRecognizedInMapping = false;

            MassType[] candidateMassTypes = effectiveMassType.HasValue
                ? [effectiveMassType.Value]
                : [MassType.Harian, MassType.Mingguan];

            foreach (MassType mt in candidateMassTypes)
            {
                foreach (MassTimePeriod p in new[] { MassTimePeriod.Pagi, MassTimePeriod.Sore })
                {
                    if (_periodMapping.Matches(mt, p, request.Time))
                    {
                        timeRecognizedInMapping = true;
                        if (availability.IsAvailableForPeriod(mt, p))
                        {
                            anyMatchingPeriodAvailable = true;
                        }
                    }
                }
            }

            if (timeRecognizedInMapping && !anyMatchingPeriodAvailable)
            {
                warnings.Add(new ScheduleWarning(
                    ScheduleWarningCategory.AvailabilityConflict,
                    $"{sheetName} Row {request.SourceRowNumber}: Specific 'include' request for '{lector.Name}' targets time '{request.Time}', which is outside their General Availability on the 'Lectors' sheet. General Availability takes precedence (hard unavailability)."));
            }
        }
    }

    private static int? ParseOptionalWeek(
        string? rawValue,
        string fieldName,
        string sheetName,
        int rowNum,
        List<ScheduleValidationError> errors,
        ref bool rowValid)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        if (!SchedulerValueParser.TryParsePositiveInt(rawValue, out int parsed))
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                fieldName,
                $"Invalid '{fieldName}' value '{rawValue}'. Expected a positive 1-based week integer."));
            rowValid = false;
            return null;
        }

        return parsed;
    }

    private static DateOnly? ParseOptionalDate(
        string? rawValue,
        string fieldName,
        string sheetName,
        int rowNum,
        List<ScheduleValidationError> errors,
        ref bool rowValid)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        if (!SlotValueParser.TryParseDate(rawValue, out DateOnly parsed))
        {
            errors.Add(new ScheduleValidationError(
                sheetName,
                rowNum,
                fieldName,
                $"Invalid '{fieldName}' value '{rawValue}'. Expected a valid date (e.g., YYYY-MM-DD)."));
            rowValid = false;
            return null;
        }

        return parsed;
    }
}
