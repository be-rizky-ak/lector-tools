# Project Roadmap

This document distinguishes what is shipped and verified in **Lector Tools v1.0** from candidate future milestones.

---

## v1.0 — Initial Release (Current)

- **Portable Offline Windows Application**:
  - Built on .NET 10 LTS (`C#` + WinForms), publishable as a self-contained single-file `win-x64` executable (`LectorTools.exe`).
  - Zero external runtime, database, or internet dependencies.
- **Dashboard & Local Configuration**:
  - High-DPI Dashboard with an active **LOM Calculator** card and a disabled **Schedule Generator** (`"Coming Soon"`) card.
  - Local `System.Text.Json` settings (`%LocalAppData%\LectorTools\settings.json`) for configurable special group labels (`EKA`, `KRISMA`, `EPJP`), group-ignoring behavior, default sort order, and export preferences.
- **LOM Calculator Module**:
  - `.xlsx` (multi-sheet aware via `ClosedXML`) and UTF-8 `.csv` import with flexible English/Indonesian header mapping.
  - Preservation of unmodified `notes` and custom/extra source columns.
  - Strict source-row-numbered validation blocking silent miscalculation on missing, malformed, ambiguous, or contradictory inputs.
  - Auditable per-slot LOM point calculation, competition ranking, Summary sorting, and extreme/negative score highlighting.
  - Formatted 3-sheet `.xlsx` export (`Summary`, `Details`, `Source Data`) and UTF-8 `.csv` export with source-file overwrite protection.

---

## Future Milestones (Planned / Unscheduled)

### v1.x — Quality-of-Life Enhancements (LOM Calculator)
- Multi-month LOM trend comparison (comparing several exported monthly summaries side-by-side).
- Printable PDF/summary award certificate or parish bulletin snippet export.
- Optional UI language toggle (English / Bahasa Indonesia labels).

### v2.0 — Schedule Generator Module (*Currently Placeholder Only*)
- Currently represented on the Dashboard solely as a disabled `"Coming Soon"` card and in `LectorTools.Core.Schedulers.IScheduleGenerator` as an empty placeholder contract.
- **Note**: Parish scheduling constraints, lector availability inputs, Mass slot templates, and fairness rotation rules have **not** been finalized yet and must be explicitly specified and approved by ministry coordinators before implementation begins.
