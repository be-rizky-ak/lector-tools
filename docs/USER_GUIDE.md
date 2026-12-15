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
     - **`Lectors`**: One row per lector (`name`, `attended_monthly_meeting`, `excused_monthly_meeting`). Every name added to `Lectors.name` automatically becomes available in the `Requests.lector_name` dropdown.
     - **`Requests`** *(optional)*: Zero, one, or many preference (`include`) or unavailability (`exclude`) rows per lector, assisted by Excel dropdowns for `lector_name`, `request_mode` (`include` / `exclude`), `mass_type` (`harian` / `mingguan`), `time_period` (`pagi` / `sore`), and `weekly_day` (`Sabtu` / `Minggu`), plus an Excel date-picker-compatible `specific_date` (`YYYY-MM-DD`) column. Blank optional fields mean no preference (wildcard).
       - You can leave `time` empty and select `time_period` (`pagi` or `sore`; `morning` is also accepted as an alias for `pagi`) to match all Masses in that period:
         - **Daily (`harian`)**: `pagi` = `05:30`, `06:00` | `sore` = `17:30`
         - **Weekly (`mingguan`)**: `pagi` = `07:00`, `09:00` | `sore` = `16:30`, `18:30`
       - Exact `time` (`HH:mm`) continues to work; if both `time` and `time_period` are populated, they must be consistent.
       - **`weekly_day`** (`Sabtu` / `Minggu`): Optional Weekly Mass day preference applicable **only** to Weekly Mass (`mingguan`). Leave blank if both Saturday and Sunday are eligible. Using `weekly_day` with `mass_type = harian` produces a validation error.
       - **`specific_date`** (`YYYY-MM-DD`): Optional exact calendar date applicable to both Daily (`harian`) and Weekly (`mingguan`) Masses. Existing `date_start` / `date_end` range fields remain unchanged; if combined with `date_start` / `date_end`, `specific_date` must fall within that range.
   - You can keep the `Examples` and `Instructions` tabs in place; the importer reads `Lectors` and `Requests` directly. Legacy input files without `time_period`, `weekly_day`, or `specific_date` columns remain fully compatible.
3. **Import & Configure Scheduling Cycle**:
   - Click **Import Input Workbook (.xlsx)** and select your filled workbook.
   - Choose either **Month & Year** (generates all Daily and Weekly Mass slots for that calendar month) or **Start Date + Weeks** (generates exact 7-day weeks of 17 Daily + 6 Weekly slots = 29 assignments per week).
   - Click **Generate Schedule** whenever you change the cycle settings.
4. **Review the 5 Preview Tabs & Edit Reading Titles**:
   - **Daily Schedule**: Chronological preview of `schedule_harian` (Mon–Fri `05:30`/`06:00`/`17:30`, Sat `05:30`/`06:00`), with auto-populated Indonesian Catholic liturgical reading titles (`Reading Title (Editable)`) and a subtle `Reading` status indicator (`Auto`, `Edited`, or `Unavailable`). Hover over any auto-populated reading title to view the full Scripture references (`Bacaan I`, `Mazmur`, `Bacaan II`, `Injil`). Click any cell in the **Reading Title (Editable)** column to type a custom parish title — its status updates to `Edited` and is preserved when exporting. Unavailable dates remain blank so placeholder text is never written to Excel.
   - **Weekly Schedule**: Chronological preview of `schedule_mingguan` (Sat `16:30`/`18:30`, Sun `07:00`/`09:00`/`16:30`/`18:30`) with two distinct lectors per Mass plus a read-only **Sunday / Vigil Reading** preview column (Saturday evening Masses automatically show the Vigil reading of the following Sunday).
   - **Duty Summary**: Per-lector audit of attendance eligibility, Daily/Weekly/Total duty counts, minimum-quota compliance, and matched `include` requests.
   - **Requests**: Read-only summary of all parsed requests showing `Mode`, `Priority`, `Mass Type`, `Weekly Day` (`Sabtu` / `Minggu`), `Specific Date` (`YYYY-MM-DD`), exact `Time`, `Time Period` (including original alias if entered, e.g., `pagi (morning)`), the resolved **Effective Time Window**, and other filters (`Day / Range / Weeks`).
   - **Validation & Warnings**: Lists any blocking input validation errors (e.g., both `attended` and `excused` set to `true`, unknown lector name in `Requests`, unsupported `time_period` or `weekly_day`, `weekly_day` used with `mass_type = harian`, malformed or out-of-range `specific_date`, or conflicting `time` + `time_period`) or non-blocking feasibility warnings (e.g., an attended lector whose exclusions block all Weekly Masses, or unfillable slot positions).
5. **Export & Reuse in LOM Calculator**:
   - Click **Export Schedule (.xlsx)** and choose a new destination filename (source-file overwrite is blocked).
   - The exported workbook contains `schedule_harian` (including all auto-populated and manually edited `reading_title` values), `schedule_mingguan`, `checklist_harian`, and `checklist_mingguan`.
   - After the month's Masses conclude, record attendance directly in `checklist_harian` and `checklist_mingguan` (`present`, `swap`, `substituted`, `empty`, `notes`) and import those worksheets straight into **LOM Calculator** without renaming any headers.
