# Coordinator User Guide

This step-by-step guide walks church lector ministry coordinators through calculating monthly LOM (Lector of the Month) scores and exporting reports using **Lector Tools**.

---

## 1. Launching Lector Tools

1. Double-click **`LectorTools.exe`**. No internet connection, login, or installation wizard is needed.
2. The **Lector Tools** Dashboard opens with two active module cards:
   - **LOM Calculator** (Module A): Click anywhere on the card to open the monthly attendance & scoring calculator.
   - **Schedule Generator** (Module B): Click anywhere on the card to open the Automated Duty Scheduler.
3. Click **⚙ Settings** in the top-right corner of the Dashboard at any time to adjust special group labels or default display/export preferences.

---

## 2. Configuring Settings

Click **⚙ Settings** on the Dashboard to customize:
- **Special Group Labels**: Comma-separated list of group names (defaults to `EKA, KRISMA, EPJP`). Click **Defaults** to restore the standard list.
- **Ignore special group labels as individual lector identities**:
  - **Checked (recommended default)**: Group labels such as `EKA`, `KRISMA`, and `EPJP` do not appear in individual Summary rankings or receive individual penalties, while still appearing in `Details` and `Source Data` for audit transparency.
  - **Unchecked**: Group labels are scored and ranked just like individual lectors.
- **Default Summary Sort**: Choose whether the Summary table opens sorted by `Total Points (High to Low)`, `Total Points (Low to High)`, or `Lector Name (A to Z)`.
- **Default Export Format**: Choose `.xlsx` (Excel Workbook) or `.csv` (UTF-8 CSV).
- **Highlight highest and lowest total scores**: Toggles visual tinting on top and bottom total score rows.

Click **Save Settings** to save your preferences locally to `%LocalAppData%\LectorTools\settings.json`. If you already have a file open in the LOM Calculator, click **Recalculate** to apply updated settings immediately.

---

## 3. Preparing & Importing Monthly Attendance Data

### Option A: Using the Built-In Excel Template (Recommended)
1. Open **LOM Calculator** from the Dashboard.
2. Click **Download Excel Template** in the top action bar and save `LOM_Attendance_Template.xlsx` to your preferred folder.
3. Open the downloaded workbook in Microsoft Excel (or a compatible spreadsheet application):
   - **`Instructions` worksheet**: Reviews each column, accepted formats, and LOM scoring examples.
   - **`Attendance` worksheet**: Pre-formatted with the 9 supported columns (`day`, `date`, `time`, `lector`, `is_present`, `swap_with`, `substitute`, `empty_slot`, `notes`) and 5 illustrative example rows:
     - **Blue bold headers (`day`, `date`, `time`, `lector`)** are **required** on every row.
     - **Gray italic headers (`is_present`, `swap_with`, `substitute`, `empty_slot`, `notes`)** are **optional**.
   - Replace the example rows with your monthly attendance schedule while keeping Row 1 column headers unchanged:
     - If an empty slot was covered by another lector, enter the covering lector's name **directly** in `empty_slot` (e.g., `Maria` or `Andi`) **without** any `K:` prefix.
     - If an absent lector's slot was **not** covered, leave `empty_slot` blank.
4. Save your completed `.xlsx` file in Excel.

### Option B: Importing Your Completed Excel or CSV File
1. In **LOM Calculator**, click **Import File (.xlsx / .csv)** and select your completed monthly attendance file.
2. **Multi-Sheet Excel Workbooks**: If your `.xlsx` file has more than one worksheet (such as the template's `Attendance` and `Instructions` tabs), the **Select Worksheet** dialog appears with `Attendance` pre-selected—click **Import Sheet** to proceed.
3. During import and calculation, a progress indicator appears in the bottom status bar so the window stays responsive even on large workbooks.

---

## 4. Inspecting & Resolving Validation Errors

Lector Tools validates every row before calculating scores so invalid spreadsheets never produce silent miscalculations.

- If validation errors are found:
  1. A red warning banner appears at the top of the window, and **Export Report...** is disabled until the errors are fixed.
  2. The **Validation Messages** tab opens automatically, listing exact source row numbers and plain-language explanations—for example:
     - `Row 5: Conflicting status indicators — a slot cannot be both Present and Substitute.`
     - `Row 9: Substitute indicator ('G') in 'substitute' is missing the incoming lector's name.`
     - `Row 12: Invalid time value '25:00'. Expected 24-hour HH:mm format.`
  3. **Double-click any validation message** to jump directly to and highlight that row in the **Imported Source Preview** tab.
  4. Correct the indicated row(s) in your original Excel/CSV file, save it, and click **Import File (.xlsx / .csv)** again.

> **Important**: Free-text comments in the `Notes` / `Catatan` column are preserved for reference only. Always enter swaps in `Swap With` (`Tukar`), substitutes in `Substitute` (`Ganti`), and empty/covered slots in `Empty Slot` (`Kosong`).

---

## 5. Reviewing Calculation Results

Once all rows are valid (`Validation: Valid (0 Errors)`), inspect the three data tabs:

### Summary Ranking Tab
- Displays `Rank`, `Lector`, `Present Points`, `Swap Points`, `Substitute Points`, `Empty Penalty`, `Coverage Bonus`, and `Total Points`.
- Top metrics show **Total Records** and **Active Unique Lectors**.
- **Sorting**: Use the **Sort Summary** dropdown (or click the `Lector` or `Total Points` column header) to sort by `Total Points (High → Low)`, `Total Points (Low → High)`, or `Lector Name (A → Z)`. Each lector's competition `Rank` stays accurate regardless of sort order.
- **Visual Indicators**:
  - **Soft Green**: Highest total score(s).
  - **Soft Amber**: Lowest total score(s).
  - **Soft Red**: Negative point cells (`Empty Penalty < 0` or `Total Points < 0`).

### Per-Slot Calculation Details Tab
- Shows every imported service slot row-by-row (`Row`, `Day`, `Date`, `Time`, `Assigned Lector`, `Outcome / Rule Applied`, `Assigned Points`, `Secondary Lector`, `Secondary Points`, `Notes`) so coordinators can verify how every point or penalty was derived.

### Imported Source Preview Tab
- Shows the raw imported cells along with any extra/custom columns (such as `Lingkungan`) from your original spreadsheet.

---

## 6. Exporting Reports

1. Click **Export Report...**.
2. In the **Export LOM Report** save dialog, choose your desired format from **Save as type**:
   - **Excel Workbook (`*.xlsx`)**: Produces a formatted 3-sheet workbook containing `Summary`, `Details`, and `Source Data` (with bold headers, frozen top row, AutoFilter, `yyyy-MM-dd` dates, `HH:mm` times, negative score highlighting, and all original notes and extra columns).
   - **CSV UTF-8 — Summary Ranking (`*.csv`)**: Exports the Summary table as UTF-8 CSV.
   - **CSV UTF-8 — Per-Slot Details (`*.csv`)**: Exports the slot-by-slot audit breakdown as UTF-8 CSV.
3. Choose a destination filename and click **Save**:
   - If you select an existing report file, Windows asks for confirmation before overwriting.
   - **Source File Protection**: Lector Tools blocks saving over the currently loaded input file and displays a warning prompt so your original attendance data is never accidentally overwritten.

---

## 7. Using the Automated Duty Scheduler (Module B)

1. Click **Schedule Generator** on the Dashboard to open the scheduler window.
2. **Download the Input Template**:
   - Click **Download Excel Template** and save `Scheduler_Input_Template.xlsx`.
   - Open the workbook in Excel and fill in:
     - **`Lectors` (General Availability)**: One row per lector (12 columns `A..L`) with Excel dropdowns:
       - **Identity & Gender (`name`, `gender` — Required, Columns `A` & `B`)**: Enter the lector's unique `name` and select **`gender`** (`Laki-laki` or `Perempuan` dropdown; blank by default). Gender is **required** (never inferred from a lector's name) and is used to enforce the **Weekly Mass pairing rule** (`Laki-laki + Perempuan` and `Perempuan + Perempuan` are allowed; only `Laki-laki + Laki-laki` is disallowed). Daily Mass scheduling is unaffected by `gender`.
       - **Attendance (`attended_monthly_meeting`, `excused_monthly_meeting` — Optional, Columns `C` & `D`)**: Both attendance columns are optional and left **blank by default** in the template (with `Ya`/`Tidak` dropdowns); blank cells are treated as **`Tidak`** on import without modifying your file, so you only need to select `Ya` when a lector attended or was officially excused. Unused blank rows are skipped automatically on import.
       - **Leave Status (`sedang_cuti`, optional — Column `E`)**: Left **blank by default** with a `Ya`/`Tidak` dropdown; blank cells are treated as **`Tidak`**. Selecting **`Ya`** marks the lector as **On Leave (`Sedang Cuti`)** — a hard restriction that assigns **0 Daily Mass and 0 Weekly Mass duties** regardless of `attended_monthly_meeting` / `excused_monthly_meeting`, General Availability, or `include` requests, without triggering missing-availability errors or `QuotaNotMet` warnings.
       - **Harian (Daily Mass) availability *(optional — Columns `F..H`, leave all 3 blank for `Kapan Saja` for eligible lectors)***: `harian_pagi` (`05:30`, `06:00`), `harian_sore` (`17:30`), `harian_kapan_saja` (all Daily Mass times).
       - **Mingguan (Weekly Mass) availability *(optional — Columns `I..K`, leave all 3 blank for `Kapan Saja` for eligible lectors)***: `mingguan_pagi` (`07:00`, `09:00`), `mingguan_sore` (`16:30`, `18:30`), `mingguan_kapan_saja` (all Weekly Mass times).
       - **`has_specific_request` (Column `L`)**: Select `Ya` if the lector has additional individual conditions to enter in `Specific Requests`.
       - **Simplified General Availability Defaults**: All 6 availability columns are **optional** and produce zero validation errors when left blank.
         - For **eligible lectors** (`Attended` or `Excused` and not on leave): leaving all 3 **Harian** fields blank automatically defaults to **`harian_kapan_saja`**, and leaving all 3 **Mingguan** fields blank automatically defaults to **`mingguan_kapan_saja`**.
         - For **ineligible lectors** (unexcused TB absentees or **`sedang_cuti = Ya`**): both `Harian Availability` and `Mingguan Availability` always display **`Tidak Eligible`** in the preview (never `Kapan Saja`).
         - If at least one field in a group is filled: selecting `kapan_saja = Ya` overrides individual periods (`pagi`/`sore`); selecting `pagi = Ya` or `sore = Ya` restricts that lector to the selected period(s); explicitly entering `Tidak` without any `Ya` opts out of that group (which still triggers a validation error for eligible lectors who require that Mass type).
     - **`Specific Requests`** *(optional — auto-populated for lectors marked `has_specific_request = Ya`)*:
       - **Primary Auto-Populated Rows (`2..200`, up to 199 lectors)**: Selecting `has_specific_request = Ya` on row `r` of `Lectors` **automatically populates** that lector's name into `Specific Requests` Column A on the exact same row `r`. You only need to fill in the detail columns (`B..M`).
       - **Safe `Ya` → `Tidak` editing**: Because rows `2..200` are 1-to-1 row-aligned with `Lectors`, changing a lector back to `Tidak` never shifts any other lector's rows. If their detail columns are empty, Column A clears cleanly; if details were already entered, their name stays visible so data is never lost, and the importer flags a `SpecificRequestFlagMismatch` warning for review.
       - **Multiple requests per lector (Additional Rows `202..1000`)**: Below the blue divider banner on row `201`, use rows `202..1000` to add 2nd, 3rd, or more requests for any lector marked `has_specific_request = Ya` by picking their name from the `=SpecificRequestLectors` dropdown.
       - **All 13 columns**: `lector_name`, `request_mode` (`include` / `exclude`), `mass_type` (`harian` / `mingguan`), `day_of_week` (`Senin`, `Selasa`, `Rabu`, `Kamis`, `Jumat`, `Sabtu`, `Minggu`), `time_period` (`pagi` / `sore`), `time` (exact 24-hour `HH:mm`, e.g., `06:00`, `16:30`, `18:30`), `specific_date`, `date_start`, `date_end` (`YYYY-MM-DD`), `week_start`, `week_end` (`1`–`5`), `priority` (`low` / `normal` / `medium` / `high` or positive integer `>= 1`), and free-text `notes`.
       - **7-day `day_of_week` examples & validation**: Applies to both Daily Mass (`Senin`–`Jumat` `05:30`/`06:00`/`17:30`, `Sabtu` morning `05:30`/`06:00`) and Weekly Mass (`Sabtu` evening `16:30`/`18:30`, `Minggu` `07:00`/`09:00`/`16:30`/`18:30`) — e.g., `exclude` + `harian` + `Senin`, `exclude` + `harian` + `Kamis`, `exclude` + `mingguan` + `Sabtu`, or `include` + `mingguan` + `Minggu`. Impossible combinations (such as `mingguan` + `Senin`, `harian` + `Minggu`, `mingguan` + `Sabtu` + `pagi`, or `day_of_week` conflicting with `specific_date`) are rejected with a clear error. Legacy workbooks containing `weekly_day` (`Sabtu`/`Minggu`) remain supported automatically.
       - **Note on evening times (`16:30` vs `17:30`)**: Daily Mass evening (`harian sore`) is configured as **`17:30`**, whereas **`16:30`** is a Weekly Mass evening (`mingguan sore`) time. Combining `harian` + `sore` + `16:30` is rejected with a clear validation error.
       - **How General Availability interacts with Specific Requests**: Explicit exclusions and unselected periods in General Availability are hard unavailability boundaries. Specific `exclude` further restricts eligible slots. Specific `include` adds weighted priority on eligible slots and never overrides eligibility, General Unavailability, Weekly gender pairing, Weekly max-1/week, or Daily consecutive-day spacing (if a specific `include` targets a period outside General Availability, a clear diagnostic warning is shown).
       - If a lector is marked `has_specific_request = Ya` without filling detail columns `B..M` (empty auto-populated row), the importer gracefully skips the empty placeholder and flags an `IncompleteSpecificRequest` warning in both the **Availability** and **Validation & Warnings** tabs.
   - You can keep the `Examples` and `Instructions` tabs in place; the importer ignores them. Legacy workbooks using the `Requests` sheet name, `weekly_day`, or omitting `sedang_cuti` or general availability columns remain supported as long as required `name` and `gender` columns are present.
3. **Import & Configure Scheduling Cycle**:
   - Click **Import Input Workbook (.xlsx)** and select your filled workbook.
   - Choose either **Month & Year** (generates all Daily and Weekly Mass slots for that calendar month) or **Start Date + Weeks** (generates exact 7-day weeks of 17 Daily + 6 Weekly slots = 29 assignments per week).
   - Click **Generate Schedule** whenever you change the cycle settings — or click it again to generate a fresh, valid schedule variation.
   - **Automatic Scheduling Rules, Fair Distribution & Schedule Variety**:
     - **Weekly Mass Gender Pairing & Max 1 per Week (Hard Rules)**: Every filled Weekly Mass slot receives **2 distinct lectors** allowing **`Laki-laki + Perempuan`** or **`Perempuan + Perempuan`** — only **`Laki-laki + Laki-laki`** is strictly disallowed (never a partial 1-lector assignment, and never the same lector twice). Each lector is assigned at most **1 Weekly Mass per scheduling weekend** (Saturday Vigil + Sunday combined); serving in different weeks is allowed. A full weekend of 6 Weekly slots requires at least **6 eligible `Perempuan` and 12 total eligible** attended lectors — if a valid pair cannot be formed for a slot (for example, only `Laki-laki` remain available), the slot is left completely unfilled with a clear pairing-conflict warning rather than violating the rule.
     - **Daily Mass Non-Consecutive Spacing (Hard Rule)**: A lector cannot serve two Daily Masses on the **same day** or on **consecutive calendar days** (`|date1 - date2| <= 1`, e.g., Mon+Tue, Tue+Wed, Fri+Sat are blocked; non-consecutive days such as Mon+Wed+Fri or Tue+Thu+Sat are allowed; Saturday Daily → Monday Daily is 2 days apart and allowed). Daily Mass scheduling is **unaffected by `gender`**.
     - **Cross-Type Consecutive-Day Avoidance (Soft Preference)**: Across both Daily (`Harian`) and Weekly (`Mingguan`) Mass, the scheduler softly avoids assigning the same lector on consecutive calendar days (e.g., Friday Daily → Saturday Weekly, Saturday Daily → Sunday Weekly, or Sunday Weekly → Monday Daily) whenever an equally valid alternative exists. Because this is a **soft preference**, consecutive-day assignments remain allowed when required by higher-priority goals (minimum quotas, high-priority `include` requests, limited eligible candidates, gender pairing, or workload fairness) and are surfaced as non-blocking informational **Notices** in the **Validation & Warnings** tab (same-day assignments are handled separately and not classified as consecutive-day).
     - **Fair Workload Distribution**: Daily Mass and Weekly Mass duties are balanced **separately** across eligible lectors so workloads stay within a spread of `<= 1` whenever constraints allow. If unavoidable availability/exclusion/gender-pool constraints force a wider spread (`> 1`), the scheduler emits a `WorkloadImbalance` warning explaining the spread and reason.
     - **Controlled Randomization & Seed Diagnostics**: When multiple lectors or valid Weekly Mass pairs have equal eligibility, request priority, and workload balance, the scheduler uses a fresh random seed on each run so consecutive generations produce varied Daily sequences and Weekly Mass pairings (rather than repeating the same alphabetical/ID order every month). No seed configuration is required for normal usage; the resolved **Seed** is shown in the top **Status**, **Duty Summary** balance strip, and bottom status bar for diagnostics and reproducibility.
4. **Review the 6 Preview Tabs & Edit Reading Titles**:
   - **Daily Schedule**: Chronological preview of `schedule_harian` (Mon–Fri `05:30`/`06:00`/`17:30`, Sat `05:30`/`06:00`), with auto-populated multiline Indonesian Catholic liturgical reading titles (`Reading Title (Editable)`: celebration title + `Bacaan I`, `Mazmur Tanggapan`, `Injil`) and a `Reading` status indicator (`Auto`, `Edited`, or `Unavailable`). Hover over any auto-populated reading title for season/cycle details, or click a cell to enter multiline custom text.
   - **Weekly Schedule**: Chronological preview of `schedule_mingguan` (Sat `16:30`/`18:30` using Sunday Vigil readings, Sun `07:00`/`09:00`/`16:30`/`18:30` using Sunday readings) with `Laki-laki + Perempuan` or `Perempuan + Perempuan` per filled Mass (only `Laki-laki + Laki-laki` disallowed; hover over a lector cell to see their gender, or hover over `(Unfilled — Pairing Conflict)` rows to see the exact conflict reason), editable multiline **Reading Title (Editable)** (`Bacaan I`, `Bacaan II`, `Injil` — intentionally omitting `Mazmur Tanggapan` since it is handled by other singers), and a `Reading` status indicator (`Auto`, `Edited`, or `Unavailable`).
   - **Duty Summary**: Per-lector audit of `Gender` (`Laki-laki` / `Perempuan`), attendance & leave eligibility (`Attended`, `Excused`, `Unexcused`, or `On Leave (Sedang Cuti)`), Daily/Weekly/Total duty counts, minimum-quota compliance, matched `include` requests, plus a **Workload Balance** header strip showing Daily & Weekly min–max spreads, unmet minimum quotas, and any imbalance reason.
   - **Availability**: Dedicated preview of every lector's `Gender`, eligibility, and General Availability (`Harian` and `Mingguan` summaries — clearly noting when defaulted to `Kapan Saja` for eligible lectors, and displaying **`Tidak Eligible`** for unexcused and on-leave lectors), `has_specific_request` flag, specific request count, and highlighted warnings for incomplete entries (`has_specific_request = Ya` with 0 filled entries) or flag mismatches (preserved entries when switched to `Tidak`).
   - **Specific Requests**: Read-only preview of all parsed specific requests showing `Mode`, `Priority` (`low` = 1, `normal` = 1, `medium` = 2, `high` = 3, or custom integer), `Mass Type`, `Day of Week` (`Senin`–`Minggu`), `Specific Date`, `Time Period`, exact `Time`, resolved **Effective Time Window**, `Date Range / Weeks`, `Notes` traceability, and live **Request Fulfillment Reporting** (`Status` and `Fulfillment Detail`, verified strictly against the final generated schedule: `Fulfilled`, `Not Fulfilled (Eligibility)`, `Not Fulfilled (Constraint)`, or `Not Selected (Optimization)` with the exact reason or competing lector).
   - **Validation & Warnings**: Lists blocking input validation errors (e.g., explicit `Tidak` opt-out for an eligible lector, both `attended` and `excused` set to `Ya`, unknown lector name, impossible `day_of_week` + `mass_type`/`time_period`/`specific_date` combinations, `harian` + `sore` + `16:30`, malformed/out-of-range `specific_date`) and non-blocking diagnostic/feasibility warnings (e.g., incomplete specific request entries, flag mismatches, `include` vs. General Availability conflicts, `WorkloadImbalance` spread notices, unmet minimum quotas, or unfillable slots).
5. **Export & Reuse in LOM Calculator**:
   - Click **Export Schedule (.xlsx)** and choose a new destination filename (source-file overwrite is blocked).
   - The exported workbook contains `schedule_harian` and `schedule_mingguan` (both with wrapped multiline auto-populated or manually edited `reading_title` values and automatic row sizing), plus `checklist_harian` and `checklist_mingguan`.
   - After the month's Masses conclude, record attendance directly in `checklist_harian` and `checklist_mingguan` (`present`, `swap`, `substituted`, `empty`, `notes`) and import those worksheets straight into **LOM Calculator** without renaming any headers.
