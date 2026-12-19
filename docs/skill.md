# Developer & Agent Guide (`skill.md`)

Concise architectural invariants, domain guardrails, and verification commands for contributors and coding agents working in `be-rizky-ak/lector-tools`.

---

## 1. Non-Negotiable Architectural Invariants

1. **Strict Layer Dependency Direction**:
   - `LectorTools.Core` (`net10.0`) **MUST NOT** reference `ClosedXML`, `System.Windows.Forms`, `LectorTools.Infrastructure`, `LectorTools.UI`, or any third-party NuGet package. This is enforced by `LomValidationAndHeaderTests.CoreAssembly_HasZeroThirdPartyOrUiReferences`.
   - `LectorTools.Infrastructure` (`net10.0`) references `LectorTools.Core` and `ClosedXML` only (no WinForms).
   - `LectorTools.UI` (`net10.0-windows`) contains WinForms presentation and async orchestration only—**never** place point values, scoring formulas, or validation heuristics inside Forms or Controls.
2. **Cross-Platform CI Compatibility**:
   - `LectorTools.Core`, `LectorTools.Infrastructure`, `LectorTools.Core.Tests`, and `LectorTools.Infrastructure.Tests` target `net10.0` so `dotnet test` executes natively on both Linux and Windows.
   - `LectorTools.UI` targets `net10.0-windows` with `<EnableWindowsTargeting>true</EnableWindowsTargeting>` so `dotnet build` and `win-x64` publishing succeed on Linux CI as well as Windows.
   - When adding public settable properties to WinForms `Form` or `Control` subclasses on .NET 10, decorate them with `[DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]` to avoid `WFO1000` analyzer warnings.
   - In `ClosedXML` exporters, keep the fallback character-width calculation around `AdjustToContents()` so `.xlsx` generation succeeds even on minimal headless Linux containers lacking Microsoft TrueType fonts.
3. **Minimal Dependencies**:
   - Do **not** introduce Electron, WebView2, React, Python, SQLite/external databases, cloud SDKs, or third-party UI widget suites.

---

## 2. Core Domain Guardrails

- **LOM Scoring Constants (`LomCalculator`)**:
  - Present: `+1` (`PresentPoints`)
  - Swap (`T` / `Tukar`): `0` assigned, `+1` incoming (`SwapPoints`)
  - Substitute (`G` / `Ganti`): `0` assigned, `+2` incoming (`SubstitutePoints`)
  - Empty without cover (blank `empty_slot` when absent, or bare `K` / `Kosong` marker): `-1` assigned (`EmptyPenalty`), `0` coverage bonus
  - Empty with cover (covering lector's name entered directly in `empty_slot`, e.g., `Andi`): `-1` assigned (`EmptyPenalty`), `+3` covering lector (`CoverageBonus`)
  - No attendance / blank status: `-1` assigned (`EmptyPenalty`)
- **Spreadsheet Input & Excel Template Conventions**:
  - Canonical 9 input columns in `ExcelTemplateGenerator` (`Attendance` sheet): `day`, `date`, `time`, `lector` (Required) and `is_present`, `swap_with`, `substitute`, `empty_slot`, `notes` (Optional), accompanied by an `Instructions` sheet.
  - **`empty_slot` Direct-Name Rule**: `empty_slot` stores the covering lector's name directly (e.g., `Andi`, `Budi`) without any `K:` prefix; blank `empty_slot` means no covering lector (no `+3` bonus). Legacy prefixed values (`K: Andi`, `Kosong - Maria`, etc.) and arbitrary non-name placeholders (`-`, `?`, `N/A`, `None`, `TBD`, `Tidak hadir`, etc.) must be rejected during validation rather than misparsed as lector names.
- **Validation Before Calculation**:
  - `LomCalculator.Calculate` always validates via `ILomRecordValidator` first and refuses to compute `Summaries` or `Details` when `ValidationErrors` is non-empty.
  - All validation messages must preserve accurate 1-based `SourceRowNumber` values (`Row N: ...`).
- **Never Infer from `notes`**:
  - `notes` (`Catatan` / `Keterangan`) must be preserved completely unmodified from import through `Details` and `Source Data` export, and must **never** be parsed to infer swaps, substitutes, or coverage.
- **Preserve Extra Columns**:
  - Unrecognized columns in `.xlsx` or `.csv` inputs must be retained in `RawSlotImportRow.ExtraColumns` / `NormalizedSlotRecord.ExtraColumns` and emitted in original order on the `Source Data` sheet.
- **Protect Source Files**:
  - Never modify or overwrite the currently loaded source file (`ExportPathGuard.EnsureNotOverwritingSource`).
- **Automated Duty Scheduler (Module B) Guardrails**:
  - Standard weekly Mass slots: 17 Daily (`harian`, 1 lector/slot, gender-independent: Mon–Fri `05:30`/`06:00`/`17:30`, Sat `05:30`/`06:00`) + 6 Weekly (`mingguan`, 2 distinct lectors/slot allowing **`Laki-laki + Perempuan`** or **`Perempuan + Perempuan`**; **`Laki-laki + Laki-laki`** strictly disallowed: Sat `16:30`/`18:30`, Sun `07:00`/`09:00`/`16:30`/`18:30`) = 29 assignments/week.
  - Required `gender` (`Laki-laki` / `Perempuan` at Column `B` of `Lectors`, dropdown `"Laki-laki,Perempuan"`, blank by default, trimmed & case-insensitive on import, **never inferred from name**), General Availability (`LectorGeneralAvailability` on `Lectors`: `harian_pagi`, `harian_sore`, `harian_kapan_saja`, `mingguan_pagi`, `mingguan_sore`, `mingguan_kapan_saja`), leave status (`sedang_cuti` at Column `E`, optional, blank = `Tidak`; `sedang_cuti = Ya` maps to `LectorAttendanceEligibility.OnLeave`, always overrides TB attendance with `0` Daily / `0` Weekly duties, exempts from General Availability requirements and `QuotaNotMet` warnings, and is excluded before optimization; `LectorProfile.FormatHarianAvailabilityDisplay()` / `FormatMingguanAvailabilityDisplay()` always return `"Tidak Eligible"` for `Unexcused` and `OnLeave` lectors), and Specific Requests (`Specific Requests` 13-column sheet: `lector_name`, `request_mode`, `mass_type`, `day_of_week` (`Senin`–`Minggu`), `time_period`, `time` (`HH:mm`), `specific_date`, `date_start`, `date_end`, `week_start`, `week_end`, `priority` (`normal`/`high`), `notes`, with legacy `Requests` sheet and legacy `weekly_day` fallback) are separate domain concepts. All 6 availability columns are optional: an all-blank Harian group defaults to `harian_kapan_saja = true` and an all-blank Mingguan group defaults to `mingguan_kapan_saja = true` with zero validation errors; if ≥1 field in a group is populated, `kapan_saja = Ya` overrides individual periods, explicit `Ya` restricts to selected periods, and explicit `Tidak` with no `Ya` opts out (triggering a validation error for eligible lectors requiring that Mass type). `Specific Requests` uses a two-section row-safe layout: primary rows `2..200` auto-populate `lector_name` 1-to-1 from `Lectors` referencing `has_specific_request` in Column `L` (`COUNTA(B{r}:M{r})>0` preserves names if `has_specific_request` is toggled `Ya` → `Tidak` with existing details), divider row `201` is skipped by the reader, and additional rows `202..1000` use the `=SpecificRequestLectors` dropdown via hidden `_Lookup` (classic Excel `COUNT`/`INDEX`/`MATCH` referencing `Lectors!L{r}`, no dynamic arrays). Unfilled auto-populated placeholder rows are skipped as constraints and trigger `IncompleteSpecificRequest` rather than failing with missing `request_mode`.
  - Centralized parsing/validation/matching lives in `SchedulerValueParser`, `LectorRequestValidator`, `MassSlotMatcher`, and `MassTimePeriodMapping` (`harian`: `pagi` = `05:30`/`06:00`, `sore` = `17:30`; `mingguan`: `pagi` = `07:00`/`09:00`, `sore` = `16:30`/`18:30`; note `harian` + `sore` + `16:30` is intentionally rejected). `LectorRequestValidator` validates `day_of_week` combinations against `MassSlotGenerator.GetCanonicalWeeklySlots()` so zero-slot combinations (e.g., `mingguan` + `Senin`..`Jumat`, `harian` + `Minggu`, `mingguan` + `Sabtu` + `pagi`, `harian` + `Sabtu` + `sore`, or `day_of_week` vs `specific_date` mismatch) are rejected with clear errors. Legacy workbooks without availability columns, using `weekly_day`, or using the `Requests` sheet name must remain backward-compatible (with required `name` & `gender`; conflicting `day_of_week` + `weekly_day` on the same row is rejected).
  - Attendance & leave eligibility: `OnLeave (sedang_cuti = Ya)` => `0` Daily / `0` Weekly duties (overrides TB attendance, hard pre-optimization exclusion); `Attended (true, false, false)` => `min_harian = 1`, `min_mingguan = 1`, no upper cap; `Excused (false, true, false)` => `max_harian = 1`, `max_mingguan = 0`; `Unexcused (false, false, false)` => `0` duties; `(true, true, any)` => validation error.
  - Hard scheduling invariants that must **never** be violated: `"exclude"` requests, General Unavailability, **Weekly Mass hard gender pairing (`Laki-laki + Perempuan` or `Perempuan + Perempuan` allowed; only `Laki-laki + Laki-laki` strictly disallowed; never partial 1-lector, never `lector_1 == lector_2`)**, **Weekly Mass max 1 assignment per lector per scheduling weekend** (Saturday Vigil + Sunday combined), and **Daily Mass consecutive-day spacing** (`|date1 - date2| <= 1` blocked across Mon–Sat and week boundaries; non-consecutive multi-duty allowed; Daily Mass unaffected by `gender`). Daily and Weekly workloads are balanced separately with convex fairness; unfillable slots emit clear pairing-conflict/coverage warnings and remain completely blank, and unavoidable spread `> 1` emits `ScheduleWarningCategory.WorkloadImbalance` with spread & reason.
  - **Controlled Randomization & Seed Reproducibility**: Equivalent candidate/slot tie-breaking uses Fisher-Yates shuffled orderings and bounded random tie-break weights (`[0, 499]`, strictly below `SameDayCrossTypePenalty`, `FairnessStepWeight`, `IncludeScoreWeight`, and `QuotaBonus`) derived solely from `ScheduleCycleConfig.RandomSeed` (auto-generated via `Random.Shared.Next()` when `null`, recorded on `ScheduleGenerationResult.RandomSeed`). Validation and hard eligibility logic remain 100% deterministic, and identical inputs + config + explicit seed must always reproduce 100% identical schedules.
  - Never include `Wilayah` anywhere in templates, examples, or documentation.
  - Exported `checklist_harian` and `checklist_mingguan` sheets (`day`, `date`, `time`, `lector`, `present`, `swap`, `substituted`, `empty`, `notes`) must remain directly importable into Module A (`ExcelAttendanceReader` + `LomCalculator`).
- **Offline Indonesian Catholic Liturgical Database Guardrails**:
  - **Store Scripture references and Indonesian liturgical titles ONLY** in `Data/Liturgical/*.json` — NEVER store full Bible passages, and NEVER fabricate or guess missing readings.
  - Preserve source attributions (`imankatolik.or.id` KWI Penanggalan Liturgi & `catholic-resources.org/Lectionary/`) in `Data/Liturgical/liturgical-calendar.json` and documentation.
  - Liturgical year transitions occur on the **First Sunday of Advent** (Nov 27–Dec 3), never January 1; Saturday `Harian` resolves to weekday readings while Saturday `Mingguan` resolves to Sunday Vigil readings of `date.AddDays(1)`.
  - Mass-type `reading_title` formatting (`LiturgicalReadingFormatter`): **Harian** includes `Bacaan I`, `Mazmur Tanggapan`, and `Injil`; **Mingguan** includes `Bacaan I`, `Bacaan II`, and `Injil` and must **never** include `Mazmur Tanggapan` (handled by other singers). Both `schedule_harian` and `schedule_mingguan` export wrapped multiline `reading_title` cells (`WrapText = true`) with headless-Linux-safe row heights.
  - When a reading component is missing on an entry, omit only the missing component without inventing data; when an entire date/entry is unavailable, return `IsAvailable = false` and keep `ReadingTitle` blank (`null` / `""`) — never write placeholder text like `"Unavailable"` into exported Excel cells.
  - Keep `Data/Liturgical/*.json` copied to output and publish directories (`ExcludeFromSingleFile="true"`) so single-file `win-x64` builds work 100% offline.

---

## 3. Standard Verification Checklist

Run all three commands from the repository root before opening or updating a pull request:

```bash
# 1. Build entire solution (must succeed with 0 errors and 0 warnings)
dotnet build LectorTools.sln

# 2. Run all unit & integration tests
dotnet test LectorTools.sln

# 3. Verify self-contained single-file Windows x64 publish
dotnet publish src/LectorTools.UI/LectorTools.UI.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

Finally, verify `git status` is clean and that no build or publish binaries (`*.exe`, `*.dll`, `*.pdb`, `bin/`, `obj/`) are staged in git (`publish/` should contain only `.gitkeep`).
