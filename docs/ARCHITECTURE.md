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
- **Responsibility**: Canonical domain models, header alias mapping (`HeaderMapper`), field value normalization (`SlotValueParser`), row-numbered validation (`LomRecordValidator`, `ScheduleInputValidator`), LOM point calculation & competition ranking (`LomCalculator`), Indonesian Catholic liturgical calendar resolution & reading lookup (`LiturgicalCalendarResolver`, `LiturgicalReadingService`), liturgical Mass slot generation (`MassSlotGenerator`), automated two-phase duty scheduling (`DutyScheduleGenerator` / `IScheduleGenerator`), and service contracts (`Interfaces/`).
- **Strict Invariants**:
  - Zero third-party NuGet packages.
  - Zero references to `System.Windows.Forms`, `ClosedXML`, `LectorTools.Infrastructure`, or `LectorTools.UI`.
  - Runs natively on both Linux and Windows (`dotnet test` executes directly without Windows UI dependencies).

### `src/LectorTools.Infrastructure` (`net10.0`)
- **Responsibility**: Implements file and persistence contracts defined in `LectorTools.Core.Interfaces`:
  - `Excel/ExcelAttendanceReader`: Lists worksheet names (`GetWorksheetNamesAsync`) and reads `.xlsx` sheets via `ClosedXML` (`FileShare.ReadWrite` stream access), normalizing Excel native `DateTime`, `TimeSpan`, OADate serial numbers, fractional day times, booleans, and text cells into `SlotImportBatch`.
  - `Excel/ExcelTemplateGenerator`: Generates the standardized 2-worksheet LOM input template (`Attendance` + `Instructions`) via `ClosedXML` with visually distinct Required vs. Optional headers, 5 valid example rows, formatted `yyyy-MM-dd` dates and `HH:mm` times, and headless-Linux-safe column sizing.
  - `Excel/ExcelSchedulerTemplateGenerator`: Generates the Automated Duty Scheduler template (`Lectors`, `Specific Requests`, `Examples`, `Instructions`, plus hidden `_Lookup`) with General Availability `Ya`/`Tidak` dropdowns, 13-column `Specific Requests` (including exact `HH:mm` `time`), row-safe 1-to-1 auto-population formulas on rows `2..200`, visual divider row `201`, and classic Excel-compatible `=SpecificRequestLectors` dropdown on additional rows `202..1000`.
  - `Excel/ExcelSchedulerInputReader`: Reads normalized `Lectors` (with optional General Availability and `has_specific_request`) and `Specific Requests` (with fallback to legacy `Requests`) sheets via formula-aware `XLCellValue` extraction, skipping visual divider banners and empty formula rows.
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

1. **Deterministic 1-Based Week Indexing**:
   - For any cycle starting on `cycleStartDate` (1st of the selected month or custom start date), each slot's week index is computed as `week = ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1`.
2. **Phase 1 — Minimum Quota Fulfillment via Min-Cost Max-Flow (SPFA)**:
   - To ensure tightly constrained `Attended` lectors are never starved by greedy picks, Phase 1 models Daily (`min_harian = 1`, slot capacity `1`) and Weekly (`min_mingguan = 1`, slot capacity `2`, per-lector-per-slot edge capacity `1`) as separate bipartite flow networks solved via successive shortest augmenting paths (SPFA).
   - Edge cost is `-includeScore * 1_000_000 + sameDayPenalty + slotIndex`, maximizing quota satisfaction cardinality first, summed `include` preference score second, avoiding same-day double-booking third, and breaking ties deterministically.
3. **Phase 2 — Constrained-Slot-First Fair Overflow Distribution**:
   - Open Daily slots (eligible: `Attended` unlimited + `Excused` up to `max_harian = 1`) and open Weekly positions (eligible: `Attended` only, enforcing `lector_1 != lector_2`) are filled in **most-constrained-slot-first** order (fewest eligible candidates, then chronological `SlotId`).
   - Within each slot, eligible lectors are ranked deterministically by: (1) highest summed `include` score, (2) fewest duties of that mass type, (3) fewest total duties, (4) not already assigned on the same date, (5) lowest `lector_id`.
4. **Unfillable Slots & Infeasible Quotas**:
   - Hard `"exclude"` constraints and `lector_1 != lector_2` are **never** violated. When no eligible lector exists for a slot position or a minimum quota cannot be met, the position is left blank and an explicit `ScheduleWarning` is emitted for coordinator review.
5. **General Availability, Centralized Request Validation (`SchedulerValueParser` / `LectorRequestValidator` / `MassSlotMatcher`) & Dynamic Template Dropdowns**:
   - `LectorGeneralAvailability` (on `LectorProfile`) is modeled separately from `LectorRequest`. Unselected periods act as hard unavailability constraints in `DutyScheduleGenerator`; specific `exclude` further restricts slots; specific `include` adds weighted priority on eligible slots and emits `AvailabilityConflict` warnings when targeting a period outside General Availability.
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
