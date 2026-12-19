# Lector Tools

**Lector Tools** is an offline, portable Windows desktop utility built for church lector ministry coordinators. It streamlines monthly lector attendance auditing and **LOM (Lector of the Month)** point calculations without requiring internet access, external databases, or cloud accounts.

---

## Features

### Active Modules
- **Dashboard (`DashboardForm`)**: Clean, High-DPI aware launcher displaying both active modules and application settings.
- **Module A — LOM Calculator (`LomCalculatorForm`)**:
  - **Downloadable Excel Template**: One-click **Download Excel Template** generates a pre-formatted `.xlsx` workbook (`Attendance` + `Instructions` sheets) with required vs. optional column styling and valid example rows ready for Excel and direct import.
  - **Import**: Supports `.xlsx` workbooks (including multi-worksheet selection prompt) and UTF-8 `.csv` files with flexible English and Indonesian column headers (including direct import of `checklist_harian` and `checklist_mingguan` exported by Module B).
  - **Strict Row-Numbered Validation**: Detects missing required fields, invalid dates/times, bare or ambiguous incoming lector names, and contradictory status indicators before any calculation runs—preventing silent miscalculations.
  - **Summary Ranking View**: Aggregates monthly `Present Points`, `Swap Points`, `Substitute Points`, `Empty Penalty`, `Coverage Bonus`, and `Total Points` with competition ranking, sorting (`Total Points` high/low or `Lector` A–Z), and visual highlighting for highest, lowest, and negative scores.
  - **Per-Slot Calculation Detail View**: Full slot-by-slot audit log showing the exact rule applied and points awarded/deducted per row.
  - **Formatted Export**:
    - **Excel (`.xlsx`)**: 3 formatted worksheets (`Summary`, `Details`, `Source Data`) with bold headers, frozen top row, AutoFilter, adjusted column widths, `yyyy-MM-dd` dates, `HH:mm` times, negative score highlighting, and preserved `notes` + custom extra columns.
    - **CSV (`.csv`)**: UTF-8 encoded Summary or Per-Slot Details export.
    - **Source File Protection**: Blocks overwriting the currently loaded source file.
- **Module B — Automated Duty Scheduler (`ScheduleGeneratorForm`)**:
  - **Redesigned Excel Input Template**: One-click **Download Excel Template** generates `Scheduler_Input_Template.xlsx` with a 12-column `Lectors` sheet (`name` + required `gender` with `Laki-laki`/`Perempuan` dropdown in Column `B` + attendance in Columns `C`–`D` + optional `sedang_cuti` leave status in Column `E` + optional `harian_pagi`/`harian_sore`/`harian_kapan_saja` and `mingguan_pagi`/`mingguan_sore`/`mingguan_kapan_saja` `Ya`/`Tidak` dropdowns where leaving all 3 fields in a group blank automatically defaults to `Kapan Saja` for eligible lectors + `has_specific_request` in Column `L`), a 13-column `Specific Requests` sheet with **row-safe auto-population** (marking `has_specific_request = Ya` in Column `L` automatically populates `lector_name` in aligned rows `2..200` without shifting other rows or losing data on `Ya` → `Tidak`, plus additional rows `202..1000` with a `=SpecificRequestLectors` dropdown via hidden `_Lookup` for 2nd/3rd+ requests, unified 7-day `day_of_week` (`Senin`–`Minggu`) dropdown, `time_period`, exact `time` `HH:mm`, date-validated `specific_date`/`date_start`/`date_end`, `week_start`/`week_end` (`1`–`5`), `priority` (`low`/`normal`/`medium`/`high`), and `notes`), plus separated `Examples` and `Instructions` tabs. Backward compatibility is preserved for legacy `weekly_day`, `Requests` workbooks, and workbooks omitting `sedang_cuti` or availability columns (with required `name` and `gender`).
  - **Weekly Mass Slot Definitions & Gender Pairing**: Generates **17 Daily Mass (`harian`) slots** (1 lector/slot, gender-independent: Mon–Fri `05:30`, `06:00`, `17:30`; Sat `05:30`, `06:00`) and **6 Weekly Mass (`mingguan`) slots** (2 distinct lectors/slot allowing **`Laki-laki + Perempuan`** or **`Perempuan + Perempuan`**; **`Laki-laki + Laki-laki`** is strictly disallowed: Sat `16:30`, `18:30`; Sun `07:00`, `09:00`, `16:30`, `18:30`) = **29 assignments per standard week**, for either a **Month & Year** cycle or a custom **Start Date + Number of Weeks** cycle.
  - **General Availability, Leave Status, Eligibility, Gender Pairing, Hard Spacing & Specific Requests**: Enforces monthly-meeting quotas and hard leave rules (`On Leave (Sedang Cuti)` via `sedang_cuti = Ya`: 0 duties, overrides TB attendance; `Attended`: min 1 Daily + min 1 Weekly; `Excused`: max 1 Daily, 0 Weekly; `Unexcused`: 0 duties; rejects both-true), simplified optional General Availability (all-blank group defaults to `Kapan Saja` for eligible lectors, while ineligible unexcused and on-leave lectors always display **`Tidak Eligible`** in the **Availability** preview), strict `"exclude"` hard constraints, **Weekly Mass hard gender pairing** (at least 1 `Perempuan` / at most 1 `Laki-laki` per slot — `Laki-laki + Perempuan` and `Perempuan + Perempuan` allowed, `Laki-laki + Laki-laki` and partial 1-lector assignments strictly disallowed) and **max 1 duty per lector per week** (Saturday Vigil + Sunday combined), **Daily Mass non-consecutive spacing** (no same-day or consecutive-day Daily duties; unaffected by `gender`), and summed `"include"` priority weights, with `Gender` visible in **Duty Summary** and **Availability** and pairing-conflict details in **Weekly Schedule** and **Validation & Warnings**.
  - **Fair Randomized Solver, Soft Consecutive-Day Avoidance, Seed Reproducibility & Workload Visibility**: Solves Weekly Mass via per-weekend exact maximum-cardinality active slot selection + unified global min-cost max-flow (`Lector -> LectorWeekend -> (SlotMaleGate cap 1 for Laki-laki) -> Slot cap 2 -> Sink`) with convex fairness edges and Daily Mass via quota-first flow + spacing-valid constrained-slot assignment + per-week spacing repack repair + convex fairness rebalancing, keeping Daily and Weekly spreads `<= 1` whenever feasible. Softly avoids assigning the same lector on consecutive calendar days across Daily and Weekly Mass (e.g., Fri Daily → Sat Weekly, Sat Daily → Sun Weekly, Sun Weekly → Mon Daily) without overriding hard constraints, quotas, `include` requests, or workload fairness, and reports any unavoidable consecutive-day pairs as non-blocking informational notices. Uses **controlled, seed-reproducible randomization** (Fisher-Yates shuffled traversal and bounded tie-break weights strictly below all hard constraints, quotas, `include` priorities, fairness, and cross-type penalties) so consecutive runs produce varied Daily sequences and Weekly Mass pairs while an explicit `ScheduleCycleConfig.RandomSeed` reproduces the exact same schedule; the resolved `RandomSeed` is surfaced in the preview status and summary.
  - **Offline Indonesian Catholic Liturgical Reading Database (KWI)**: Automatically populates verified multiline Indonesian Scripture reading titles (`reading_title`) for both Daily Masses (`Bacaan I`, `Mazmur Tanggapan`, `Injil`) and Weekly Masses (`Bacaan I`, `Bacaan II`, `Injil` — omitting `Mazmur Tanggapan` because it is handled by other singers) using bundled JSON files under `Data/Liturgical/` (cycles **A/B/C**, **I/II**, Saturday morning weekday vs. Saturday evening Sunday Vigil mapping, solemnities, and Indonesian KWI celebrations such as August 17 *Hari Raya Kemerdekaan Republik Indonesia*). Coordinators can manually edit any multiline `Reading Title` directly in both the Daily and Weekly Schedule preview grids before exporting; unavailable dates remain blank rather than showing fabricated readings.
  - **4-Sheet Schedule & Checklist Export**: Exports `schedule_harian` and `schedule_mingguan` (both with wrapped multiline `reading_title` and automatic row sizing), plus `checklist_harian` and `checklist_mingguan` (2 rows per Weekly Mass slot), with source-file overwrite protection and direct importability into Module A (`LOM Calculator`).
- **Local Settings (`SettingsForm`)**: Persists configurable special group labels (defaulting to `EKA`, `KRISMA`, `EPJP`), group-ignoring toggle, default sort order, and export preferences as local JSON.

---

## Technology Stack

| Layer | Technology | Target Framework |
|---|---|---|
| Domain Core (`LectorTools.Core`) | C# (.NET 10 LTS), zero NuGet dependencies | `net10.0` |
| Infrastructure (`LectorTools.Infrastructure`) | `ClosedXML` (`.xlsx`), native UTF-8 CSV, `System.Text.Json` | `net10.0` |
| Desktop UI (`LectorTools.UI`) | Windows Forms (WinForms) | `net10.0-windows` |
| Automated Tests (`tests/*`) | xUnit (`LectorTools.Core.Tests`, `LectorTools.Infrastructure.Tests`) | `net10.0` |

---

## Repository Layout

```text
LectorTools.sln
├── Data/
│   └── Liturgical/                  # Offline Indonesian Catholic (KWI) liturgical JSON database (2024–2027)
│       ├── liturgical-calendar.json
│       ├── sunday-readings.json
│       └── weekday-readings.json
├── src/
│   ├── LectorTools.Core/            # Domain models, validators, LOM calculator, liturgical resolver, scheduler
│   │   ├── Calculators/
│   │   ├── Interfaces/
│   │   ├── Liturgical/              # LiturgicalCalendarResolver & LiturgicalReadingService
│   │   ├── Models/
│   │   ├── Schedulers/              # MassSlotGenerator & DutyScheduleGenerator
│   │   └── Validators/
│   ├── LectorTools.Infrastructure/  # Excel/CSV readers & exporters, JSON config & liturgical repository
│   │   ├── Configuration/
│   │   ├── Csv/
│   │   ├── Excel/
│   │   ├── Export/
│   │   └── Liturgical/              # JsonLiturgicalReadingRepository
│   └── LectorTools.UI/              # WinForms presentation layer (zero scoring/scheduling logic)
│       ├── Assets/
│       ├── Controls/
│       ├── Forms/
│       └── Program.cs
├── tests/
│   ├── LectorTools.Core.Tests/
│   └── LectorTools.Infrastructure.Tests/
├── docs/
│   ├── ARCHITECTURE.md
│   ├── DATA_FORMAT.md
│   ├── LOM_RULES.md
│   ├── USER_GUIDE.md
│   ├── ROADMAP.md
│   └── skill.md
└── publish/                         # Ignored output folder placeholder (.gitkeep)
```

---

## Build, Test & Publish Commands

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`10.0.x`)

### Build the Solution
```bash
dotnet build LectorTools.sln
```

### Run Automated Tests
```bash
dotnet test LectorTools.sln
```

### Publish Portable Single-File Windows Executable (`win-x64`)
```bash
dotnet publish src/LectorTools.UI/LectorTools.UI.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
To output directly into the git-ignored `publish/` directory:
```bash
dotnet publish src/LectorTools.UI/LectorTools.UI.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```
This produces a standalone `LectorTools.exe` that runs offline on 64-bit Windows 10/11 machines without requiring a separate .NET runtime installation.

---

## Documentation

- [Architecture Overview](docs/ARCHITECTURE.md)
- [Input & Export Data Format Specification](docs/DATA_FORMAT.md)
- [LOM Scoring & Validation Rules](docs/LOM_RULES.md)
- [Coordinator User Guide](docs/USER_GUIDE.md)
- [Project Roadmap](docs/ROADMAP.md)
- [Developer & Agent Guide (`skill.md`)](docs/skill.md)
