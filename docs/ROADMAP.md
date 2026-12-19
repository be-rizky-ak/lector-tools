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

## v1.1 / Module B — Automated Duty Scheduler (Current)

- **Active Schedule Generator Module (`ScheduleGeneratorForm`)**:
  - Enabled directly from the Dashboard alongside **LOM Calculator**.
  - Downloadable 4-sheet input template (`Scheduler_Input_Template.xlsx`) with clean, directly importable `Lectors` and `Requests` sheets plus `Examples` and `Instructions`.
  - Deterministic Mass slot generation (17 Daily + 6 Weekly = 29 assignments per standard week) for Month & Year or Start Date + Weeks cycles.
  - Strict attendance eligibility & quota rules, hard exclusions, summed include preference priorities, and two-phase deterministic scheduling (Phase 1 min-cost max-flow + Phase 2 fair load-balanced overflow).
  - 4-sheet Excel export (`schedule_harian`, `schedule_mingguan`, `checklist_harian`, `checklist_mingguan`) with direct Module A (`LOM Calculator`) compatibility.

---

## Future Milestones (Planned / Unscheduled)

### Quality-of-Life Enhancements
- Multi-month LOM trend comparison (comparing several exported monthly summaries side-by-side).
- Printable PDF/summary award certificate or parish bulletin snippet export.
- Optional UI language toggle (English / Bahasa Indonesia labels).
