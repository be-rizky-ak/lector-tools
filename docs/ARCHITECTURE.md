# Architecture Overview

Lector Tools follows a strict layered Clean Architecture separating pure ministry domain rules from file I/O libraries and the Windows Forms presentation layer.

---

## 1. Project Boundaries & Dependency Flow

```text
LectorTools.UI  (net10.0-windows, WinForms)
   ├──▶ LectorTools.Infrastructure  (net10.0, ClosedXML + Native CSV + System.Text.Json)
   │       └──▶ LectorTools.Core    (net10.0, pure C#, zero NuGet dependencies)
   └──▶ LectorTools.Core
```

### `src/LectorTools.Core` (`net10.0`)
- **Responsibility**: Canonical domain models, header alias mapping (`HeaderMapper`), field value normalization (`SlotValueParser`), row-numbered validation (`LomRecordValidator`, `ScheduleInputValidator`), LOM point calculation & competition ranking (`LomCalculator`), Indonesian Catholic liturgical calendar resolution, reading lookup & Mass-type multiline formatting (`LiturgicalCalendarResolver`, `LiturgicalReadingService`, `LiturgicalReadingFormatter`), liturgical Mass slot generation (`MassSlotGenerator`), automated two-phase duty scheduling (`DutyScheduleGenerator` / `IScheduleGenerator`), and service contracts (`Interfaces/`).
- **Strict Invariants**:
  - Zero third-party NuGet packages.
  - Zero references to `System.Windows.Forms`, `ClosedXML`, `LectorTools.Infrastructure`, or `LectorTools.UI`.
  - Runs natively on both Linux and Windows (`dotnet test` executes directly without Windows UI dependencies).

### `src/LectorTools.Infrastructure` (`net10.0`)
- **Responsibility**: Implements file and persistence contracts defined in `LectorTools.Core.Interfaces`:
  - `Excel/ExcelAttendanceReader`: Lists worksheet names (`GetWorksheetNamesAsync`) and reads `.xlsx` sheets via `ClosedXML` (`FileShare.ReadWrite` stream access), normalizing Excel native `DateTime`, `TimeSpan`, OADate serial numbers, fractional day times, booleans, and text cells into `SlotImportBatch`.
  - `Excel/ExcelTemplateGenerator`: Generates the standardized 2-worksheet LOM input template (`Attendance` + `Instructions`) via `ClosedXML` with visually distinct Required vs. Optional headers, 5 valid example rows, formatted `yyyy-MM-dd` dates and `HH:mm` times, and headless-Linux-safe column sizing.
  - `Excel/ExcelSchedulerTemplateGenerator`: Generates the Automated Duty Scheduler template (`Lectors` 12 columns `A..L` including required `gender` with `Laki-laki,Perempuan` dropdown at Column `B`, optional `sedang_cuti` at Column `E`, and `has_specific_request` at Column `L`, `Specific Requests`, `Examples`, `Instructions`, plus hidden `_Lookup`) with General Availability `Ya`/`Tidak` dropdowns, 13-column `Specific Requests` (including exact `HH:mm` `time`), row-safe 1-to-1 auto-population formulas on rows `2..200` referencing `Lectors!L{r}`, visual divider row `201`, and classic Excel-compatible `=SpecificRequestLectors` dropdown on additional rows `202..1000`.
  - `Excel/ExcelSchedulerInputReader`: Reads normalized `Lectors` (with required `name` & `gender`, optional `sedang_cuti`, General Availability, and `has_specific_request`, preserving legacy workbooks without `sedang_cuti` or availability columns) and `Specific Requests` (with fallback to legacy `Requests`) sheets via formula-aware `XLCellValue` extraction, skipping visual divider banners and empty formula rows.
  - `Csv/CsvAttendanceReader` & `CsvSerializer`: Native UTF-8 RFC 4180 state-machine parser and writer supporting quoted commas, escaped quotes (`""`), multiline fields, UTF-8 BOM detection, and semicolon-delimiter fallback when no commas appear in the header.
  - `Export/ExcelReportExporter`: Generates formatted 3-worksheet `.xlsx` reports (`Summary`, `Details`, `Source Data`) with bold headers, frozen row 1, AutoFilter, adjusted column widths, `yyyy-MM-dd` dates, `HH:mm` times, and soft red highlighting on negative point cells.
  - `Export/ExcelScheduleExporter`: Generates formatted 4-worksheet schedule & checklist `.xlsx` workbooks (`schedule_harian`, `schedule_mingguan`, `checklist_harian`, `checklist_mingguan`) compatible with direct Module A import.
  - `Export/CsvReportExporter`: Writes UTF-8 `.csv` Summary and Per-Slot Details exports.
  - `Export/ExportPathGuard`: Enforces path normalization checks so exports never overwrite the currently loaded source file.
  - `Configuration/JsonSettingsService`: Reads and atomically writes `AppSettings` using `System.Text.Json`.
  - `Liturgical/JsonLiturgicalReadingRepository`: Loads `Data/Liturgical/liturgical-calendar.json`, `sunday-readings.json`, and `weekday-readings.json` via `System.Text.Json` (zero extra NuGet packages) from `AppContext.BaseDirectory` with thread-safe lazy caching. Bundled alongside `LectorTools.exe` on `win-x64` single-file publish (`ExcludeFromSingleFile="true"`) so the feature works 100% offline.

### `src/LectorTools.UI` (`net10.0-windows`)
- **Responsibility**: High-DPI Windows Forms presentation layer:
  - `Program.cs`: Initializes `PerMonitorV2` High-DPI scaling and wires Core/Infrastructure services into `DashboardForm`.
  - `Forms/DashboardForm`: Hosts both active module cards (**LOM Calculator** and **Schedule Generator**) and the **Settings** button.
  - `Forms/LomCalculatorForm`: Orchestrates file selection, worksheet picking (`WorksheetSelectorDialog`), async import/validation/calculation, grid display (`Summary`, `Details`, `Source Preview`, `Validation Messages`), interactive sorting, and report export.
  - `Forms/ScheduleGeneratorForm`: Orchestrates scheduler template download, two-table `.xlsx` import, cycle selection (Month & Year or Start Date + Weeks), async schedule generation, 6-tab preview (`Daily Schedule`, `Weekly Schedule`, `Duty Summary`, `Availability`, `Specific Requests`, `Validation & Warnings`), and 4-sheet `.xlsx` export.
  - `Forms/SettingsForm`: Edits and saves `AppSettings`.
  - `Controls/ModuleCardControl` & `Assets/AppIcons`: Custom GDI+ vector rendering so portable single-file `.exe` builds never depend on loose icon files on disk.
- **Strict Invariant**: Contains **zero** scoring rules, scheduling rules, point constants, or validation heuristics. All domain decisions are delegated to `ILomCalculator`, `ILomRecordValidator`, `IScheduleGenerator`, and `ISchedulerInputValidator`.

### `tests/` (`net10.0`)
- `LectorTools.Core.Tests`: Verifies every LOM scoring rule, tie/ranking scenario, special group filter, header mapping alias, date/time normalizer, validation error condition, unmodified `notes` rule, Core assembly dependency isolation, and Automated Duty Scheduler slot generation, validation, conjunction matching, eligibility quotas, hard exclusions, summed include preferences, augmenting-path quota satisfaction, and feasibility warnings.
- `LectorTools.Infrastructure.Tests`: Verifies multi-sheet `.xlsx` import, 3-sheet formatted `.xlsx` export, tricky UTF-8 `.csv` round-trips, source-file overwrite protection, local JSON settings persistence/recovery, scheduler template generation/re-import round-trips, and 4-sheet schedule export -> Module A (`ExcelAttendanceReader` + `LomCalculator`) end-to-end compatibility.

---

## 4. Automated Duty Scheduler (Module B) Engineering Decisions

1. **Deterministic 1-Based Week Indexing & Liturgical Weekend Grouping**:
   - For any cycle starting on `cycleStartDate` (1st of the selected month or custom start date), each slot's week index is computed as `week = ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1`.
   - For Weekly Mass scheduling, each Weekly Mass slot is mapped to its liturgical weekend Sunday date (`slot.DayOfWeek == DayOfWeek.Saturday ? slot.Date.AddDays(1) : slot.Date`) so Saturday Vigil (`16:30`, `18:30`) and Sunday (`07:00`, `09:00`, `16:30`, `18:30`) always pair into the same scheduling week even when a calendar month starts on Sunday.
2. **Weekly Mass Solver — Two-Stage Exact Active-Slot Selection + Unified Global Min-Cost Max-Flow (Hard `>= 1 Perempuan` / `<= 1 Laki-laki` + Max-1/Week + Convex Fairness)**:
   - Enforces that every filled Weekly Mass slot receives **2 distinct lectors** allowing **`Laki-laki + Perempuan`** or **`Perempuan + Perempuan`** (strictly disallowing **`Laki-laki + Laki-laki`**, partial 1-lector assignments, and duplicate lectors):
     - **Stage 1 (Per-Weekend Exact Maximum-Cardinality Active Slot Selection)**: Because Weekly Mass feasibility is independent across liturgical weekends (each weekend has `<= 6` slots and `MaxMingguan = null` for `Attended`), each weekend independently fast-path checks full feasibility and, when infeasible, selects the maximum-cardinality feasible subset of slots `A_w` (minimizing single-weekend MCMF cost with controlled seed-based tie-breaking). This guarantees zero partial 1-lector assignments and prevents unfillable slots from stranding/stealing lectors who can form a valid pair on another slot.
     - **Stage 2 (Unified Global Multi-Week MCMF over Active Slots `A = Union_w A_w`)**: Models all active Weekly Mass slots in a single DAG flow network (`Source -> Lector -> LectorWeekend -> [SlotMaleGate cap 1 for Laki-laki] -> Slot cap 2 -> Sink`) solved via SPFA successive shortest augmenting paths over Fisher-Yates shuffled lector/slot orderings with bounded random tie-break weights:
       - `Source -> Lector`: parallel unit-capacity convex-cost edges (`k = 0` carries `-QuotaBonus` to prioritize `min_mingguan = 1`, `k >= 1` carries escalating marginal cost `FairnessStepWeight * k`) so Weekly workloads balance globally across all active `Attended` lectors.
       - `Lector -> LectorWeekend`: capacity `1` per `(lector, weekend)` node, strictly enforcing **at most 1 Weekly Mass per lector per scheduling week** (Saturday Vigil + Sunday combined) and `lector_1 != lector_2`.
       - `LectorWeekend -> SlotMaleGate` (`Laki-laki`) and `LectorWeekend -> Slot` (`Perempuan`): capacity `1` for every eligible slot (respecting eligibility, General Availability, and hard `exclude` requests), carrying `-includeScore * IncludeScoreWeight + sameDayPenalty + randomTieBreak` (`randomTieBreak` in `[0, 499]`, strictly below `SameDayCrossTypePenalty = 50_000`, `FairnessStepWeight = 1_000_000`, `IncludeScoreWeight = 100_000_000`, and `QuotaBonus = 10^12`).
       - `SlotMaleGate -> Slot` (capacity `1`, cost `0`) + `Slot -> Sink` (capacity `2`, cost `0`): mathematically guarantees every active slot receives **exact flow = 2** with **at most 1 `Laki-laki`** (so at least 1 `Perempuan`), making `Laki-laki + Laki-laki`, duplicate lectors, and partial 1-lector assignments impossible while producing genuine variety in valid `Laki-laki + Perempuan` and `Perempuan + Perempuan` pairs across runs.
3. **Daily Mass Solver — Hard Consecutive-Day Spacing (`|d1 - d2| >= 2`), Priority-Respecting Preference Optimization & Fair Balancing (Gender-Independent)**:
   - Enforces a strict hard spacing constraint across all Daily Mass assignments: a lector cannot serve two Daily Masses on the same calendar date or on consecutive calendar dates (`|date1 - date2| <= 1` across Mon–Sat and week boundaries; non-consecutive days such as Mon+Wed+Fri or Sat→Mon are allowed).
   - **Phase 1A (Minimum Quotas with Excused Include Opportunity Cost)**: Min-cost max-flow over Fisher-Yates shuffled lectors/slots with convex day-spread edges and bounded random tie-break weights assigns `min_harian = 1` per `Attended` lector first (each lector gets ≤1 assignment in Phase 1A, trivially spacing-valid). Edge costs incorporate `+maxExcusedIncludeScoreBySlot[slot] * IncludeScoreWeight` as a soft opportunity cost so `Attended` lectors with lower or zero preference avoid taking a slot desired by an eligible `Excused` lector (`max_harian = 1`) whenever other slots can satisfy `min_harian = 1`.
   - **Phase 2A (Critically-Constrained & Preference-First + 1-Step Augmentation & Per-Week Repack Repair)**: Fills remaining Daily slots prioritizing critically constrained slots (`candidates.Count <= 1`) first, then preference-bearing slots (`bestIncludeScore > 0` descending) before zero-preference slots (tie-broken by candidate scarcity, `Date`, then random intra-day rank; eligible: `Attended` + `Excused` up to `max_harian = 1`), preventing earlier zero-preference slots from causing self-inflicted Daily spacing conflicts or premature `max_harian = 1` exhaustion. Candidates are ranked by summed `include` score (`low`/`normal` = 1, `medium` = 2, `high` = 3, or custom positive integer), convex workload fairness, and bounded random tie-break weights. Both 1-step augmenting reassignment (`TryAugmentDailySlot`) and exact per-week spacing repack repair (`TrySlideRepairDailySlot`) preserve `scoreDelta >= 0` so repairs never evict higher-priority `include` assignments.
   - **Phase 2B (Strictly Score-Improving Include Optimization + Convex Fairness Rebalancing)**: `OptimizeDailyIncludePreferences` executes constraint-preserving 1-to-1 swaps and direct transfers whenever a feasible move strictly increases summed Daily `include` scores (preserving eligibility, General Availability, hard `exclude`, min/max quotas, and Daily spacing), followed by `RebalanceDailyWorkload` moving non-quota Daily assignments from higher-load lectors (`count >= 2`) to lower-load spacing-valid lectors (`count_from - count_to >= 2`) without breaking quotas, spacing, or `include` priorities.
   - **Structured Per-Request Fulfillment Verification (`EvaluateRequestFulfillments`)**: After final Daily and Weekly assignments are locked, `DutyScheduleGenerator` verifies every `LectorRequest` directly against the actual assigned lectors and populates `ScheduleGenerationResult.RequestFulfillments` (`RequestFulfillmentReport`) with `Fulfilled`, `NotFulfilledHardEligibility`, `NotFulfilledSchedulingConstraint`, or `NotSelectedDueToOptimization` plus an actionable reason surfaced in the `Specific Requests` preview tab.
4. **Priority Order, Controlled Randomization, Seed Reproducibility & Workload Imbalance Metrics (`WorkloadDistributionMetrics`)**:
   - Strict solver priority order: (1) eligibility, General Availability & hard `exclude`, (2) Weekly hard gender pairing (`Laki-laki + Perempuan` or `Perempuan + Perempuan`; only `Laki-laki + Laki-laki` disallowed), Weekly max-1/week & `lector_1 != lector_2`, (3) Daily consecutive-day spacing, (4) minimum quotas, (5) `include` priority preferences, (6) separate convex workload balancing for Daily and Weekly Mass, (7) controlled seed-based randomized tie-breaking (`[0, 499]`, strictly below all higher priorities).
   - **Seed Reproducibility & Stateless Design**: `ScheduleCycleConfig.RandomSeed` (`int?`, default `null`) controls the solver's `Random` instance. When `null`, each `Generate` call draws a fresh non-fixed seed via `Random.Shared.Next()`; when specified, identical inputs + config + seed produce 100% identical schedules (canonical pre-sort before every Fisher-Yates shuffle ensures cross-run reproducibility). The resolved seed is recorded on `ScheduleGenerationResult.RandomSeed` and surfaced in `ScheduleGeneratorForm`. Historical schedule comparison is not currently persisted because the application is intentionally stateless (no database or schedule-history store; `settings.json` stores Module A preferences only).
   - Hard rules are **never** violated. Unfillable Weekly slots (left completely unfilled with `UnfilledReason` pairing-conflict diagnostics), insufficient weekend capacity (`< S` eligible `Perempuan` or `< 2*S` total eligible lectors for an `S`-slot weekend, or `> W` eligible `Laki-laki` for `min_mingguan = 1` across `W` Weekly slots), or unmet minimum quotas emit explicit `ScheduleWarning` entries. After solving, `WorkloadDistributionMetrics` computes Daily and Weekly `Min`/`Max`/`Spread` across active `Attended` lectors and emits `ScheduleWarningCategory.WorkloadImbalance` with spread and reason (including male-heavy gender pool imbalance when `Laki-laki > Perempuan`) whenever unavoidable constraints produce `Spread > 1`.
5. **General Availability Defaults, Centralized Request Validation (`SchedulerValueParser` / `LectorRequestValidator` / `MassSlotMatcher`) & Dynamic Template Dropdowns**:
   - `LectorGeneralAvailability` (on `LectorProfile`) is modeled separately from `LectorRequest`. Leave status (`sedang_cuti = Ya`, `LectorAttendanceEligibility.OnLeave`) is applied as a hard eligibility override before solver optimization: on-leave lectors receive `0` Daily and `0` Weekly duties regardless of TB attendance, are exempt from General Availability selection checks and `QuotaNotMet` warnings, and are excluded from eligible pools and workload balance metrics. `LectorProfile.FormatHarianAvailabilityDisplay()` and `FormatMingguanAvailabilityDisplay()` return `"Tidak Eligible"` for both `Unexcused` and `OnLeave` lectors (never `"Kapan Saja"`), while retaining normal availability display for eligible lectors. All 6 availability columns on `Lectors` are optional: an all-blank Harian group defaults to `HarianKapanSaja = true` (`HarianDefaultedToKapanSaja = true`) and an all-blank Mingguan group defaults to `MingguanKapanSaja = true` (`MingguanDefaultedToKapanSaja = true`) with zero validation errors. If ≥1 column in a group is populated, `kapan_saja = Ya` overrides individual periods, explicit `Ya` restricts to selected periods, and explicit `Tidak` with no `Ya` acts as an opt-out (preserving validation errors for eligible lectors). Unselected periods act as hard unavailability constraints; specific `exclude` further restricts slots; specific `include` adds weighted priority on eligible slots and emits `AvailabilityConflict` warnings when targeting a period outside General Availability.
   - `SchedulerValueParser`, `LectorRequestValidator`, and `MassSlotMatcher` centralize token parsing, cross-field request validation (including unified 7-day `day_of_week` slot-feasibility checks against `MassSlotGenerator.GetCanonicalWeeklySlots()` and backward-compatible legacy `weekly_day` mapping/conflict detection), and slot-matching predicates in `LectorTools.Core` (with `MassTimePeriodMapping` isolating `pagi`/`sore` time windows).
   - `ExcelSchedulerTemplateGenerator` pre-populates `Specific Requests` Column A on rows `2..200` with a row-locked classic Excel formula (`IF(Lectors!A{r}="","",IF(OR(...,COUNTA(B{r}:M{r})>0),Lectors!A{r},""))`) so marking `has_specific_request = Ya` auto-populates `lector_name` without ever shifting other rows on `Ya` → `Tidak`. It also adds a visual divider on row `201` and a hidden `_Lookup` sheet (`COUNT` + `INDEX`/`MATCH`, zero dynamic-array `#SPILL!` errors) powering `SpecificRequestLectors` (`OFFSET(_Lookup!$B$2,0,0,MAX(1,COUNT(_Lookup!$A$2:$A$1000)),1)`) on additional rows `A202:A1000` for 2nd/3rd+ requests, alongside list dropdowns (including 7-day `day_of_week` `Senin`–`Minggu`, `time_period`, `week_start`/`week_end`, and `priority`), `HH:mm` formatting on `time` (Column F), and `yyyy-MM-dd` date validations.
6. **Offline Liturgical Reading Resolution (`LiturgicalCalendarResolver` & `LiturgicalReadingService`)**:
   - **Liturgical Year Boundary**: Computed from the **First Sunday of Advent** (4th Sunday before December 25, falling Nov 27–Dec 3), never January 1. Sunday cycle (`A`/`B`/`C`) = `liturgicalYear % 3` (`1→A`, `2→B`, `0→C`); Weekday cycle (`I`/`II`) = `odd→I`, `even→II`.
   - **KWI Calendar Rules**: Computes Easter via Meeus-Jones-Butcher Computus; applies Indonesian KWI rules (Epiphany on Sunday Jan 2–8, Ascension on Thursday Easter+39, Corpus Christi on Sunday Easter+63, *Hari Raya Kemerdekaan RI* on August 17, and Dec 8 Immaculate Conception transfer to Dec 9 when Dec 8 is Sunday in Advent).
   - **MassType & Vigil Mapping**: `Harian` (Mon–Sat morning) resolves to the weekday/solemnity reading of `date`; Saturday `Mingguan` (evening Vigil) resolves to the Sunday reading of `date.AddDays(1)`; Sunday `Mingguan` resolves to the Sunday/solemnity reading of `date`.
   - **Explicit Unavailable Handling**: Lookup checks verified `date_overrides` first, then `(liturgical_key, cycle)` / `(liturgical_key, "ALL")` in `sunday-readings.json` or `weekday-readings.json`. If absent, `IsAvailable = false` is returned and `DailyScheduleAssignment.ReadingTitle` stays `null`/blank (never writes `"Unavailable"` to Excel).
   - **Solver Isolation**: `DutyScheduleGenerator` accepts an optional `ILiturgicalReadingService?` and attaches readings *after* assignment solving completes; lector assignment, quotas, eligibility, and request-solving logic are completely unaffected.

---

## 2. Asynchronous UI Workflow

All I/O and batch processing operations execute off the WinForms UI thread using `async`/`await`:
1. **Worksheet Inspection**: `ExcelAttendanceReader.GetWorksheetNamesAsync` inspects `.xlsx` sheets on a background worker while displaying a marquee `ToolStripProgressBar` and disabling duplicate button clicks.
2. **Import & Calculation**: `ReadAsync` and `LomCalculator.Calculate` run asynchronously; once complete, `LomCalculatorForm` binds results on the UI thread inside `SuspendLayout`/`ResumeLayout` blocks.
3. **Validation Gate**: If `LomCalculationResult.IsValid` is `false`, `LomCalculator` returns empty `Summaries` and `Details`, and `LomCalculatorForm` disables the Export button, highlights invalid source rows, displays a warning banner, and focuses the `Validation Messages` tab.
4. **Report Export**: `ExcelReportExporter.ExportAsync` and `CsvReportExporter` write output files asynchronously after checking `ExportPathGuard.IsSameFilePath`.

---

## 3. Local JSON Configuration Design

- **Default Location**: `%LocalAppData%\LectorTools\settings.json` (resolved via `Environment.SpecialFolder.LocalApplicationData`). `JsonSettingsService` also accepts an explicit path for isolated automated testing.
- **Format**: Human-readable indented UTF-8 JSON (`camelCase` properties, string enum names):
  ```json
  {
    "specialGroupLabels": [
      "EKA",
      "KRISMA",
      "EPJP"
    ],
    "ignoreSpecialGroupLabels": true,
    "defaultSortOrder": "TotalPointsDescending",
    "defaultExportFormat": "ExcelXlsx",
    "highlightExtremeScores": true
  }
  ```
- **Resilience & Atomic Save**:
  - Missing or malformed `settings.json` files never crash startup; `JsonSettingsService.LoadAsync` falls back cleanly to `new AppSettings()`.
  - `SaveAsync` writes to `settings.json.tmp` first and atomically replaces `settings.json` via `File.Move(..., overwrite: true)`.
