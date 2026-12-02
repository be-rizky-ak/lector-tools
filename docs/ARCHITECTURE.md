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
- **Responsibility**: Canonical domain models, header alias mapping (`HeaderMapper`), field value normalization (`SlotValueParser`), row-numbered validation (`LomRecordValidator`), LOM point calculation & competition ranking (`LomCalculator`), service contracts (`Interfaces/`), and the placeholder `IScheduleGenerator` contract (`Schedulers/`).
- **Strict Invariants**:
  - Zero third-party NuGet packages.
  - Zero references to `System.Windows.Forms`, `ClosedXML`, `LectorTools.Infrastructure`, or `LectorTools.UI`.
  - Runs natively on both Linux and Windows (`dotnet test` executes directly without Windows UI dependencies).

### `src/LectorTools.Infrastructure` (`net10.0`)
- **Responsibility**: Implements file and persistence contracts defined in `LectorTools.Core.Interfaces`:
  - `Excel/ExcelAttendanceReader`: Lists worksheet names (`GetWorksheetNamesAsync`) and reads `.xlsx` sheets via `ClosedXML` (`FileShare.ReadWrite` stream access), normalizing Excel native `DateTime`, `TimeSpan`, OADate serial numbers, fractional day times, booleans, and text cells into `SlotImportBatch`.
  - `Excel/ExcelTemplateGenerator`: Generates the standardized 2-worksheet LOM input template (`Attendance` + `Instructions`) via `ClosedXML` with visually distinct Required vs. Optional headers, 5 valid example rows, formatted `yyyy-MM-dd` dates and `HH:mm` times, and headless-Linux-safe column sizing.
  - `Csv/CsvAttendanceReader` & `CsvSerializer`: Native UTF-8 RFC 4180 state-machine parser and writer supporting quoted commas, escaped quotes (`""`), multiline fields, UTF-8 BOM detection, and semicolon-delimiter fallback when no commas appear in the header.
  - `Export/ExcelReportExporter`: Generates formatted 3-worksheet `.xlsx` reports (`Summary`, `Details`, `Source Data`) with bold headers, frozen row 1, AutoFilter, adjusted column widths, `yyyy-MM-dd` dates, `HH:mm` times, and soft red highlighting on negative point cells.
  - `Export/CsvReportExporter`: Writes UTF-8 `.csv` Summary and Per-Slot Details exports.
  - `Export/ExportPathGuard`: Enforces path normalization checks so exports never overwrite the currently loaded source file.
  - `Configuration/JsonSettingsService`: Reads and atomically writes `AppSettings` using `System.Text.Json`.

### `src/LectorTools.UI` (`net10.0-windows`)
- **Responsibility**: High-DPI Windows Forms presentation layer:
  - `Program.cs`: Initializes `PerMonitorV2` High-DPI scaling and wires Core/Infrastructure services into `DashboardForm`.
  - `Forms/DashboardForm`: Hosts the active **LOM Calculator** card, the disabled **Schedule Generator** (`"Coming Soon"`) card, and the **Settings** button.
  - `Forms/LomCalculatorForm`: Orchestrates file selection, worksheet picking (`WorksheetSelectorDialog`), async import/validation/calculation, grid display (`Summary`, `Details`, `Source Preview`, `Validation Messages`), interactive sorting, and report export.
  - `Forms/SettingsForm`: Edits and saves `AppSettings`.
  - `Controls/ModuleCardControl` & `Assets/AppIcons`: Custom GDI+ vector rendering so portable single-file `.exe` builds never depend on loose icon files on disk.
- **Strict Invariant**: Contains **zero** scoring rules, point constants, or validation heuristics. All domain decisions are delegated to `ILomCalculator` and `ILomRecordValidator`.

### `tests/` (`net10.0`)
- `LectorTools.Core.Tests`: Verifies every scoring rule, tie/ranking scenario, special group filter, header mapping alias, date/time normalizer, validation error condition, unmodified `notes` rule, and Core assembly dependency isolation.
- `LectorTools.Infrastructure.Tests`: Verifies multi-sheet `.xlsx` import, 3-sheet formatted `.xlsx` export, tricky UTF-8 `.csv` round-trips, source-file overwrite protection, and local JSON settings persistence/recovery.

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
