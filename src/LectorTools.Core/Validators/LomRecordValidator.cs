using LectorTools.Core.Interfaces;
using LectorTools.Core.Models;

namespace LectorTools.Core.Validators;

/// <summary>
/// Validates imported LOM attendance rows, catching missing required fields,
/// invalid dates/times, bare or ambiguous lector markers, and contradictory status combinations.
/// Free-text notes are preserved unmodified and never inspected for scoring or status inference.
/// </summary>
public sealed class LomRecordValidator : ILomRecordValidator
{
    public SlotValidationResult Validate(SlotImportBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);

        var errors = new List<ValidationError>();
        var validRecords = new List<NormalizedSlotRecord>();

        foreach (string headerError in batch.HeaderErrors)
        {
            errors.Add(new ValidationError(1, "header", headerError));
        }

        if (batch.MissingRequiredHeaders.Count > 0)
        {
            string missingList = string.Join(", ", batch.MissingRequiredHeaders);
            errors.Add(new ValidationError(
                1,
                "header",
                $"Missing required column header(s): {missingList}."));

            return new SlotValidationResult
            {
                Errors = errors,
                ValidRecords = []
            };
        }

        if (batch.HeaderErrors.Count > 0)
        {
            return new SlotValidationResult
            {
                Errors = errors,
                ValidRecords = []
            };
        }

        if (batch.Rows.Count == 0)
        {
            errors.Add(new ValidationError(
                1,
                "file",
                "No attendance records were found in the imported file."));

            return new SlotValidationResult
            {
                Errors = errors,
                ValidRecords = []
            };
        }

        foreach (RawSlotImportRow row in batch.Rows)
        {
            ValidateRow(row, errors, validRecords);
        }

        return new SlotValidationResult
        {
            Errors = errors,
            ValidRecords = errors.Count == 0 ? validRecords : []
        };
    }

    private static void ValidateRow(
        RawSlotImportRow row,
        List<ValidationError> errors,
        List<NormalizedSlotRecord> validRecords)
    {
        int rowErrorStartCount = errors.Count;
        int rowNum = row.SourceRowNumber;

        // 1. Required field: day
        string? normalizedDay = null;
        if (string.IsNullOrWhiteSpace(row.Day))
        {
            errors.Add(new ValidationError(rowNum, "day", "Missing required field 'day'."));
        }
        else
        {
            normalizedDay = row.Day.Trim();
        }

        // 2. Required field: date
        DateOnly parsedDate = default;
        if (string.IsNullOrWhiteSpace(row.Date))
        {
            errors.Add(new ValidationError(rowNum, "date", "Missing required field 'date'."));
        }
        else if (!SlotValueParser.TryParseDate(row.Date, out parsedDate))
        {
            errors.Add(new ValidationError(
                rowNum,
                "date",
                $"Invalid date value '{row.Date.Trim()}'. Expected YYYY-MM-DD or a valid calendar date."));
        }

        // 3. Required field: time
        string normalizedTime = string.Empty;
        if (string.IsNullOrWhiteSpace(row.Time))
        {
            errors.Add(new ValidationError(rowNum, "time", "Missing required field 'time'."));
        }
        else if (!SlotValueParser.TryNormalizeTime(row.Time, out normalizedTime))
        {
            errors.Add(new ValidationError(
                rowNum,
                "time",
                $"Invalid time value '{row.Time.Trim()}'. Expected 24-hour HH:mm format."));
        }

        // 4. Required field: lector
        string? normalizedLector = null;
        if (string.IsNullOrWhiteSpace(row.Lector))
        {
            errors.Add(new ValidationError(rowNum, "lector", "Missing required field 'lector'."));
        }
        else
        {
            normalizedLector = SlotValueParser.NormalizePersonName(row.Lector);
            if (SlotValueParser.IsAmbiguousLectorName(normalizedLector))
            {
                errors.Add(new ValidationError(
                    rowNum,
                    "lector",
                    $"Ambiguous assigned lector '{normalizedLector}' — specify a single lector or group label per slot."));
            }
        }

        // 5. Parse attendance, swap, substitute, and empty/cover indicators
        AttendanceMarkerKind attendanceKind = SlotValueParser.ParseAttendanceMarker(row.IsPresent);
        if (attendanceKind == AttendanceMarkerKind.Invalid)
        {
            errors.Add(new ValidationError(
                rowNum,
                "is_present",
                $"Unrecognized attendance marker '{row.IsPresent!.Trim()}' in 'is_present'."));
        }

        IncomingLectorParseResult swapParse = SlotValueParser.ParseSwapLector(row.SwapWith);
        if (swapParse.Kind == IncomingLectorParseKind.BareMarkerWithoutName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "swap_with",
                $"Swap indicator ('{row.SwapWith!.Trim()}') in 'swap_with' is missing the incoming lector's name."));
        }
        else if (swapParse.Kind == IncomingLectorParseKind.AmbiguousName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "swap_with",
                $"Ambiguous incoming lector '{row.SwapWith!.Trim()}' in 'swap_with' — specify a single lector name."));
        }

        IncomingLectorParseResult subParse = SlotValueParser.ParseSubstituteLector(row.Substitute);
        if (subParse.Kind == IncomingLectorParseKind.BareMarkerWithoutName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "substitute",
                $"Substitute indicator ('{row.Substitute!.Trim()}') in 'substitute' is missing the incoming lector's name."));
        }
        else if (subParse.Kind == IncomingLectorParseKind.AmbiguousName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "substitute",
                $"Ambiguous incoming lector '{row.Substitute!.Trim()}' in 'substitute' — specify a single lector name."));
        }

        EmptySlotParseResult emptyParse = SlotValueParser.ParseEmptyAndCover(row.EmptySlot, row.CoveredBy);
        if (emptyParse.Kind == EmptySlotParseKind.InvalidMissingCoverName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "empty_slot",
                $"Empty/cover indicator ('{emptyParse.ErrorDetail}') is missing the covering lector's name."));
        }
        else if (emptyParse.Kind == EmptySlotParseKind.InvalidPrefixedOrNonNameValue)
        {
            errors.Add(new ValidationError(
                rowNum,
                "empty_slot",
                $"Invalid value '{emptyParse.ErrorDetail}' in 'empty_slot' — enter the covering lector's name directly without prefixes (e.g., 'Andi'), or leave blank if uncovered."));
        }
        else if (emptyParse.Kind == EmptySlotParseKind.InvalidAmbiguousCoverName)
        {
            errors.Add(new ValidationError(
                rowNum,
                "empty_slot",
                $"Ambiguous covering lector ('{emptyParse.ErrorDetail}') — specify a single lector name."));
        }
        else if (emptyParse.Kind == EmptySlotParseKind.ConflictingCoverNames)
        {
            errors.Add(new ValidationError(
                rowNum,
                "covered_by",
                $"Conflicting covering lector names between 'empty_slot' and 'covered_by' ({emptyParse.ErrorDetail})."));
        }

        // 6. Check status code ('T' / 'G' / 'K') completeness and cross-column contradictions
        bool hasPresent = attendanceKind == AttendanceMarkerKind.PresentTrue;
        bool hasSwap = swapParse.Kind != IncomingLectorParseKind.None ||
                       attendanceKind == AttendanceMarkerKind.StatusCodeSwap;
        bool hasSubstitute = subParse.Kind != IncomingLectorParseKind.None ||
                             attendanceKind == AttendanceMarkerKind.StatusCodeSubstitute;
        bool hasEmpty = emptyParse.Kind != EmptySlotParseKind.None ||
                        attendanceKind == AttendanceMarkerKind.StatusCodeEmpty;

        var activeStatuses = new List<string>(4);
        if (hasPresent) activeStatuses.Add("Present");
        if (hasSwap) activeStatuses.Add("Swap");
        if (hasSubstitute) activeStatuses.Add("Substitute");
        if (hasEmpty) activeStatuses.Add("Empty");

        if (activeStatuses.Count > 1)
        {
            string conflictText = activeStatuses.Count == 2
                ? $"{activeStatuses[0]} and {activeStatuses[1]}"
                : string.Join(", ", activeStatuses);

            errors.Add(new ValidationError(
                rowNum,
                "status",
                $"Conflicting status indicators — a slot cannot be both {conflictText}."));
        }
        else
        {
            if (attendanceKind == AttendanceMarkerKind.StatusCodeSwap &&
                swapParse.Kind == IncomingLectorParseKind.None)
            {
                errors.Add(new ValidationError(
                    rowNum,
                    "swap_with",
                    "Swap status code ('T') in 'is_present' requires an incoming lector name in 'swap_with'."));
            }

            if (attendanceKind == AttendanceMarkerKind.StatusCodeSubstitute &&
                subParse.Kind == IncomingLectorParseKind.None)
            {
                errors.Add(new ValidationError(
                    rowNum,
                    "substitute",
                    "Substitute status code ('G') in 'is_present' requires an incoming lector name in 'substitute'."));
            }
        }

        if (errors.Count > rowErrorStartCount)
        {
            return;
        }

        // 7. Determine normalized outcome and normalized field values
        bool? normalizedIsPresent = attendanceKind switch
        {
            AttendanceMarkerKind.PresentTrue => true,
            AttendanceMarkerKind.PresentFalse => false,
            AttendanceMarkerKind.StatusCodeSwap => false,
            AttendanceMarkerKind.StatusCodeSubstitute => false,
            AttendanceMarkerKind.StatusCodeEmpty => false,
            _ => null
        };

        SlotOutcomeType outcome;
        string? secondaryLector = null;
        string? normalizedEmptySlot = null;
        string? normalizedCoveredBy = null;

        if (hasPresent)
        {
            outcome = SlotOutcomeType.Present;
        }
        else if (hasSwap)
        {
            outcome = SlotOutcomeType.Swap;
            secondaryLector = swapParse.LectorName;
        }
        else if (hasSubstitute)
        {
            outcome = SlotOutcomeType.Substitute;
            secondaryLector = subParse.LectorName;
        }
        else if (hasEmpty)
        {
            if (emptyParse.Kind == EmptySlotParseKind.Covered)
            {
                outcome = SlotOutcomeType.EmptyCovered;
                secondaryLector = emptyParse.CoveringLectorName;
                if (string.IsNullOrWhiteSpace(row.EmptySlot))
                {
                    normalizedEmptySlot = null;
                }
                else if (SlotValueParser.IsUnfilledEmptyMarker(row.EmptySlot))
                {
                    normalizedEmptySlot = row.EmptySlot.Trim();
                }
                else
                {
                    normalizedEmptySlot = emptyParse.CoveringLectorName;
                }

                normalizedCoveredBy = emptyParse.CoveringLectorName;
            }
            else
            {
                outcome = SlotOutcomeType.EmptyUnfilled;
                normalizedEmptySlot = string.IsNullOrWhiteSpace(row.EmptySlot)
                    ? "K"
                    : row.EmptySlot.Trim();
            }
        }
        else
        {
            outcome = SlotOutcomeType.NoAttendance;
        }

        validRecords.Add(new NormalizedSlotRecord
        {
            SourceRowNumber = rowNum,
            Day = normalizedDay!,
            Date = parsedDate,
            Time = normalizedTime,
            Lector = normalizedLector!,
            IsPresent = normalizedIsPresent,
            SwapWith = swapParse.LectorName,
            Substitute = subParse.LectorName,
            EmptySlot = normalizedEmptySlot,
            CoveredBy = normalizedCoveredBy,
            Notes = row.Notes, // Always preserved completely unmodified
            ExtraColumns = row.ExtraColumns,
            Outcome = outcome,
            SecondaryLector = secondaryLector
        });
    }
}
