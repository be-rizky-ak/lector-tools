# Lector Tools

**Lector Tools** is an offline, portable Windows desktop utility built for church lector ministry coordinators. It streamlines monthly lector attendance auditing and **LOM (Lector of the Month)** point calculations without requiring internet access, external databases, or cloud accounts.

---

## v1.0 Features

### Active Modules
- **Dashboard (`DashboardForm`)**: Clean, High-DPI aware launcher displaying available modules and application settings.
- **LOM Calculator (`LomCalculatorForm`)**:
  - **Downloadable Excel Template**: One-click **Download Excel Template** generates a pre-formatted `.xlsx` workbook (`Attendance` + `Instructions` sheets) with required vs. optional column styling and valid example rows ready for Excel and direct import.
  - **Import**: Supports `.xlsx` workbooks (including multi-worksheet selection prompt) and UTF-8 `.csv` files with flexible English and Indonesian column headers.
  - **Strict Row-Numbered Validation**: Detects missing required fields, invalid dates/times, bare or ambiguous incoming lector names, and contradictory status indicators before any calculation runs—preventing silent miscalculations.
  - **Summary Ranking View**: Aggregates monthly `Present Points`, `Swap Points`, `Substitute Points`, `Empty Penalty`, `Coverage Bonus`, and `Total Points` with competition ranking, sorting (`Total Points` high/low or `Lector` A–Z), and visual highlighting for highest, lowest, and negative scores.
  - **Per-Slot Calculation Detail View**: Full slot-by-slot audit log showing the exact rule applied and points awarded/deducted per row.
  - **Formatted Export**:
    - **Excel (`.xlsx`)**: 3 formatted worksheets (`Summary`, `Details`, `Source Data`) with bold headers, frozen top row, AutoFilter, adjusted column widths, `yyyy-MM-dd` dates, `HH:mm` times, negative score highlighting, and preserved `notes` + custom extra columns.
    - **CSV (`.csv`)**: UTF-8 encoded Summary or Per-Slot Details export.
    - **Source File Protection**: Blocks overwriting the currently loaded source file.
- **Local Settings (`SettingsForm`)**: Persists configurable special group labels (defaulting to `EKA`, `KRISMA`, `EPJP`), group-ignoring toggle, default sort order, and export preferences as local JSON.

### Coming Soon
- **Schedule Generator**: Shown as a disabled `"Coming Soon"` card on the Dashboard. No schedule-generation rules are active in v1.0.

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
├── src/
│   ├── LectorTools.Core/            # Domain models, validators, LOM calculator, interfaces
│   │   ├── Calculators/
│   │   ├── Interfaces/
│   │   ├── Models/
│   │   ├── Schedulers/              # Placeholder contract only ("Coming Soon")
│   │   └── Validators/
│   ├── LectorTools.Infrastructure/  # Excel/CSV readers & exporters, JSON config service
│   │   ├── Configuration/
│   │   ├── Csv/
│   │   ├── Excel/
│   │   └── Export/
│   └── LectorTools.UI/              # WinForms presentation layer (zero scoring logic)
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
