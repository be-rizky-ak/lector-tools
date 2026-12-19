# Data Format Specification

Lector Tools imports monthly lector attendance records from **Excel (`.xlsx`)** workbooks and **UTF-8 CSV (`.csv`)** files, normalizes each slot into a canonical record, and preserves all free-text notes and unrecognized extra columns.

---

## 1. Normalized Slot Fields

| Canonical Field | Type | Required | Normalized Representation & Purpose |
|---|---|---|---|
| `day` | `string` | **Yes** | Trimmed liturgical/calendar day name (e.g., `Sunday`, `Minggu`, `Sabtu`). |
| `date` | `DateOnly` | **Yes** | Calendar date normalized to ISO `YYYY-MM-DD` (e.g., `2026-05-03`). |
| `time` | `string` | **Yes** | 24-hour service start time normalized to `HH:mm` (e.g., `07:00`, `17:30`). |
| `lector` | `string` | **Yes** | Assigned lector name or special group label (`EKA`, `KRISMA`, `EPJP`). |
| `is_present` | `bool?` | Optional | Attendance indicator (`true`, `false`, or `null` when blank). Also supports single status codes `T`/`G`/`K` (see Section 3). |
| `swap_with` | `string?` | Optional | Name of the incoming lector who swapped (`Tukar`) into this slot. |
| `substitute` | `string?` | Optional | Name of the incoming lector who substituted (`Ganti`) for this slot. |
| `empty_slot` | `string?` | Optional | Covering lector's name entered **directly** without any `K:` prefix (e.g., `Maria`, `Andi`), or left blank when there is no covering lector. |
| `covered_by` | `string?` | Optional | Optional dedicated helper column naming the lector who covered an empty slot. |
| `notes` | `string?` | Optional | Free-text coordinator notes. **Always preserved completely unmodified** and **never** parsed to infer swaps, substitutes, or coverage. |
| *Extra Columns* | `Dictionary<string, string>` | Optional | Any unrecognized columns in the source file are preserved verbatim in original column order and written to the `Source Data` export sheet. |

---

## 1B. Standard Downloadable Excel Template (`LOM_Attendance_Template.xlsx`)

Coordinators can click **Download Excel Template** directly inside the **LOM Calculator** window to save a ready-to-use `.xlsx` workbook containing two worksheets:

1. **`Attendance` (Worksheet 1 — Ready for Direct Import)**:
   - Row 1 contains the exact 9 canonical LOM input columns in standard order:
     `day`, `date`, `time`, `lector`, `is_present`, `swap_with`, `substitute`, `empty_slot`, `notes`
   - **Visual & Structural Required vs. Optional Distinction**:
     - **Required Columns (`day`, `date`, `time`, `lector` — Columns A–D)**: Styled with bold blue headers (`#DBEAFE` fill / `#1E3A8A` text), a medium accent bottom border, and a vertical divider border separating required columns from optional columns.
     - **Optional Columns (`is_present`, `swap_with`, `substitute`, `empty_slot`, `notes` — Columns E–I)**: Styled with soft slate italic headers (`#F3F4F6` fill / `#4B5563` text).
     - Clicking any cell in Excel also displays a non-blocking input prompt indicating whether the column is `Required` or `Optional` along with accepted values.
   - Pre-formatted `date` (`yyyy-MM-dd`) and `time` (`HH:mm`) columns, frozen Row 1, AutoFilter, and readable column widths.
   - Includes **5 valid illustrative example rows** (Rows 2–6) demonstrating:
     1. Regular attendance (`is_present = Yes`)
     2. Swap (`is_present = No`, `swap_with = Andi`)
     3. Substitute (`is_present = No`, `substitute = Siti`)
     4. Empty slot coverage (`is_present = No`, `empty_slot = Maria`)
     5. Unfulfilled assignment — absent with no coverage (`is_present = No`, `empty_slot` blank)
2. **`Instructions` (Worksheet 2 — Coordinator Reference)**:
   - Explains the quick-start workflow, Required vs. Optional column rules, accepted date/time/status formats, scoring impact per column, and examples.

Because `Attendance` is the first worksheet and uses canonical column names, a completed template workbook imports directly into Lector Tools without renaming any headers.

---

## 2. Flexible Header Mapping & Aliases

Column order is **not** fixed. Header matching is case-insensitive and ignores extra spaces, underscores, hyphens, slashes, dots, and question marks (e.g., `"Swap With"`, `"swap_with"`, and `"SWAP-WITH?"` all map to `swap_with`).

| Canonical Field | Accepted English & Indonesian Header Aliases |
|---|---|
| `day` | `day`, `hari`, `day_of_week`, `nama_hari`, `weekday` |
| `date` | `date`, `tanggal`, `tgl`, `service_date`, `mass_date` |
| `time` | `time`, `waktu`, `jam`, `pukul`, `service_time`, `mass_time`, `schedule_time` |
| `lector` | `lector`, `lektor`, `nama`, `name`, `assigned_lector`, `nama_lektor`, `petugas` |
| `is_present` | `is_present`, `present`, `hadir`, `kehadiran`, `attendance`, `status`, `status_kehadiran` |
| `swap_with` | `swap_with`, `swap`, `tukar`, `tukar_dengan`, `swapped_with`, `tukar_jadwal` |
| `substitute` | `substitute`, `sub`, `ganti`, `pengganti`, `digantikan`, `digantikan_oleh`, `substituted`, `substituted_by` |
| `empty_slot` | `empty_slot`, `empty`, `kosong`, `unfilled`, `absen`, `alpa`, `slot_kosong` |
| `covered_by` | `covered_by`, `penutup`, `cover`, `dicover_oleh`, `ditutup_oleh`, `covering_lector`, `pengisi_kosong` |
| `notes` | `notes`, `note`, `catatan`, `keterangan`, `remarks`, `komentar` |

> **Duplicate Mapped Headers**: Including two columns that map to the same canonical field (for example, both `Present` and `Hadir` in one sheet) produces an explicit `Row 1` header validation error so data is never silently ignored.

---

## 3. Accepted Cell Value Conventions

### Dates (`date`)
- Native Excel `Date` / `DateTime` cells and numeric Excel OADate serial cells.
- ISO strings: `2026-05-03`, `2026/05/03`.
- Day-first strings: `03-05-2026`, `03/05/2026`, `3/5/2026`.
- Named months (English & Indonesian): `3 May 2026`, `03 Mei 2026`, `17 Agustus 2026`, `May 3, 2026`.
- Invalid calendar dates (such as `2026-02-30`) produce a row-numbered validation error.

### Times (`time`)
- Native Excel `Time` / `TimeSpan` / `DateTime` cells and numeric fractional-day cells.
- 24-hour text: `07:00`, `7:00`, `07.00`, `7.30`, `17:00:00`.
- 12-hour text: `5:30 PM` (normalized to `17:30`).
- Optional Indonesian regional suffixes: `07.30 WIB`, `18:00 WITA`, `09:00 WIT` (normalized to `07:30`, `18:00`, `09:00`).

### Attendance (`is_present`) & Status Codes (`T` / `G` / `K`)
- **Present (`true`)**: `true`, `1`, `yes`, `y`, `v`, `✓`, `✔`, `hadir`, `present` (case-insensitive).
- **Not Present (`false`)**: `false`, `0`, `no`, `n`, `tidak`, `tidak hadir`, `absent`.
- **Blank (`null`)**: Empty or whitespace cell.
- **Single Status Codes in `is_present` / `status`**:
  - `K` / `Kosong` / `Empty`: Marks the slot as **Empty/Unfilled** (`is_present = false`). Can be paired with a covering lector in `empty_slot` or `covered_by`.
  - `T` / `Tukar` / `Swap`: Confirms **Swap** status (`is_present = false`), requiring the incoming lector's name in `swap_with`. If `swap_with` is empty, validation reports a missing incoming lector error.
  - `G` / `Ganti` / `Substitute`: Confirms **Substitute** status (`is_present = false`), requiring the incoming lector's name in `substitute`. If `substitute` is empty, validation reports a missing incoming lector error.

### Swap (`swap_with`) & Substitute (`substitute`)
- Write the incoming lector's name directly (e.g., `Budi Santoso`) or with an explicit prefix (`T: Budi Santoso`, `Tukar - Budi Santoso`, `G: Siti Rahayu`, `Ganti: Siti Rahayu`).
- Bare markers without a name (`T`, `Tukar`, `G`, `Ganti`, `Yes`, `1`) or ambiguous multi-person strings (`Budi / Andi`, `Siti, Rina`, `Budi atau Andi`) are rejected with a row-numbered validation error.

### Empty Slot & Coverage (`empty_slot` / `covered_by`)
- **Empty With Cover**:
  1. Write the covering lector's name **directly** in `empty_slot` without any prefix (e.g., `Maria`, `Andi`, `Budi`). The covering lector receives `+3` (`Coverage Bonus`) and the originally assigned lector receives `-1` (`Empty Penalty`).
  2. Alternatively, enter the covering lector's name directly in the optional `covered_by` (`Penutup`) column.
- **Uncovered / Unfulfilled Assignment (No Cover)**:
  - Leave `empty_slot` **blank** when an absent lector's slot was not covered (`is_present` = `No` or blank; assigned lector receives `-1` and no `+3` coverage bonus is awarded). Bare unfilled status markers (`K`, `Kosong`, `Yes`, `Empty`, `Unfilled`) without a name also record an unfilled slot (`-1` assigned, `0` coverage bonus).
- **Rejected Values**:
  - Legacy prefixed values (such as `K: Andi`, `Kosong - Maria`, `Covered by: Maria`), incomplete prefixes (`K:`), and arbitrary non-name placeholders (`-`, `?`, `N/A`, `None`, `TBD`, `Tidak ada`, `Tidak hadir`, `Absent`, digits-only) are **rejected** during validation so prefixes or placeholder strings are never misparsed as lector names.
- Explicit negative boolean values (`false`, `0`, `no`, `n`, `tidak`) in `empty_slot`, `swap_with`, `substitute`, or `covered_by` are treated as "not applicable / none" so checkbox-based spreadsheets work cleanly.

---

## 4. Special Group Labels

Labels such as **`EKA`**, **`KRISMA`**, and **`EPJP`** (case-insensitive; customizable in **Settings**) represent liturgical groups rather than individual lectors:
- By default (`IgnoreSpecialGroupLabels = true`), they are excluded from the `Summary` ranking and receive `0` individual points/penalties, while remaining visible in `Details` and `Source Data` for full auditability.
- If an individual lector substitutes for or covers a special group's slot, that individual lector still receives their earned `+2` or `+3` points.

---

## 5. Sample Input Examples

### Sample Canonical CSV (UTF-8)
```csv
day,date,time,lector,is_present,swap_with,substitute,empty_slot,notes,lingkungan
Sunday,2026-05-03,07:00,Maria,Yes,,,,,St. Petrus
Sunday,2026-05-03,09:00,Budi,No,Andi,,,,"Tukaran jadwal minggu depan",St. Paulus
Sunday,2026-05-03,17:00,Dedi,No,,Siti,,"Tugas luar kota",St. Yosef
Sunday,2026-05-10,07:00,Rina,No,,,,"Tidak hadir tanpa kabar",St. Maria
Sunday,2026-05-10,09:00,Andi,No,,,Maria,"Mendadak sakit, ditutup Maria",St. Paulus
Sunday,2026-05-10,17:00,EKA,Yes,,,,"Kelompok EKA",Paroki
```

### Sample Indonesian Excel Layout
| Hari | Tanggal | Jam | Nama Lektor | Hadir | Tukar | Pengganti | Kosong | Catatan |
|---|---|---|---|---|---|---|---|---|
| Minggu | 03/05/2026 | 07.00 | Maria | ✓ | | | | Bacaan I |
| Minggu | 03/05/2026 | 09.00 | Budi | Tidak | Andi | | | |
| Minggu | 03/05/2026 | 17.00 | Dedi | Tidak | | Siti | | Izin kerja |
| Minggu | 10/05/2026 | 07.00 | Rina | Tidak | | | | Tidak hadir tanpa kabar |
| Minggu | 10/05/2026 | 09.00 | Andi | Tidak | | | Maria | Ditutup Maria |

---

## 6. Export Format Structure

### Excel (`.xlsx`) — 3 Formatted Worksheets
1. **`Summary`**: `Rank`, `Lector`, `Present Points`, `Swap Points`, `Substitute Points`, `Empty Penalty`, `Coverage Bonus`, `Total Points`.
2. **`Details`**: `Row`, `Day`, `Date` (`yyyy-MM-dd`), `Time` (`HH:mm`), `Assigned Lector`, `Outcome / Rule Applied`, `Assigned Points`, `Secondary Lector`, `Secondary Points`, `Notes`.
3. **`Source Data`**: `Row`, `Day`, `Date` (`yyyy-MM-dd`), `Time` (`HH:mm`), `Lector`, `Is Present`, `Swap With`, `Substitute`, `Empty Slot`, (`Covered By` when present in input), `Notes`, followed by all preserved extra columns in original order.

All three worksheets include a bold header row, frozen row 1, AutoFilter, adjusted column widths, and soft red highlighting (`#FCE8E6` fill / `#9C0006` bold text) on negative point cells.

### CSV (`.csv`)
UTF-8 encoded RFC 4180 CSV export of either the **Summary Ranking** or **Per-Slot Details** table.

---

## 7. Module B — Automated Duty Scheduler Input & Export Formats

### 7.1 Downloadable Input Template (`Scheduler_Input_Template.xlsx`)
Click **Download Excel Template** inside **Schedule Generator** to generate a workbook with 4 visible sheets (`Lectors`, `Specific Requests`, `Examples`, `Instructions`) plus 1 hidden helper sheet (`_Lookup`):
1. **`Lectors`** *(Clean, directly importable — 12 columns `A..L`, all data rows start blank by default; unused blank rows are skipped cleanly on import)*:
   - **Core identity, gender, attendance & leave columns**:
     - `name` *(Required — Column `A`)*: Must be non-empty and unique (case-insensitive, trimmed).
     - `gender` *(Required — Column `B`)*: Left **blank by default** in the generated template with an editable `Laki-laki`/`Perempuan` dropdown on rows `2..1000`. Trimmed and matched case-insensitively on import (`Laki-laki` or `Perempuan`), normalized to canonical display (`Laki-laki` / `Perempuan`). **Never inferred from a lector's name**; missing or invalid values produce clear row-level validation errors. Used to enforce the hard **Weekly Mass gender pairing rule** (`Laki-laki + Perempuan` and `Perempuan + Perempuan` allowed; only `Laki-laki + Laki-laki` is disallowed; Daily Mass is unaffected by `gender`).
     - `attended_monthly_meeting` (Column `C`), `excused_monthly_meeting` (Column `D`) *(Optional — blank = `Tidak`)*: Left **blank by default** in the generated template (not pre-populated with `Tidak`), with editable `Ya`/`Tidak` dropdowns on rows `2..1000` (also accepts `Yes`/`No`, `true`/`false`, `1`/`0`, case-insensitive/trimmed, and Excel native booleans). Leaving either cell blank or whitespace-only is treated as `Tidak` (`false`) during import/normalization without modifying the input file, while invalid non-empty text still produces a clear validation error.
     - `sedang_cuti` *(Optional — blank = `Tidak`, Column `E`)*: Positioned right after `excused_monthly_meeting`, left **blank by default** with an editable `Ya`/`Tidak` dropdown on rows `2..1000` (also accepts `Yes`/`No`, `true`/`false`, `1`/`0`, case-insensitive/trimmed, and Excel native booleans). Independent of monthly TB attendance; blank/whitespace (or a missing column in legacy workbooks) defaults to `Tidak` (`false`) without modifying the input file. Invalid non-empty text produces a clear validation error.
   - **General Availability columns** *(Optional — Columns `F..K`, `Ya`/`Tidak` dropdown; leaving all 3 fields in a group blank defaults to `Kapan Saja` for eligible lectors)*:
     - Daily Mass (`harian`): `harian_pagi` (`05:30`, `06:00`), `harian_sore` (`17:30`), `harian_kapan_saja` (all Daily Mass times).
     - Weekly Mass (`mingguan`): `mingguan_pagi` (`07:00`, `09:00`), `mingguan_sore` (`16:30`, `18:30`), `mingguan_kapan_saja` (all Weekly Mass times).
   - **Specific request flag**: `has_specific_request` (Column `L`, `Ya`/`Tidak` dropdown; blank treated as `Tidak`).
   - **Validation & hard eligibility rules**:
     - `name` must be non-empty and unique (case-insensitive, trimmed); `gender` must be `Laki-laki` or `Perempuan`; `attended = Ya` AND `excused = Ya` is rejected regardless of `sedang_cuti`.
     - Unused blank rows in `Lectors` (where `lector_id`, `name`, and `gender` are blank and all boolean columns including `sedang_cuti` are blank or `Tidak`/`false`) are skipped cleanly on import; blank-name rows containing non-default values (such as a `gender` value, `Ya`, or invalid text in any flag including `sedang_cuti`) still report validation errors.
     - **Eligibility truth table (`attended_monthly_meeting` / `excused_monthly_meeting` / `sedang_cuti`)**:
       - `Ya` / `Tidak` / `Tidak` → Normal eligibility (`min_harian = 1`, `min_mingguan = 1`, no max cap).
       - `Tidak` / `Ya` / `Tidak` → Excused (`min_harian = 0`, `min_mingguan = 0`, `max_harian = 1`, `max_mingguan = 0`).
       - `Tidak` / `Tidak` / `Tidak` (or blank) → Unexcused (`0` Harian, `0` Mingguan; `Tidak Eligible`).
       - `Ya` / `Tidak` / `Ya` → On Leave (`0` Harian, `0` Mingguan; `Tidak Eligible` — `sedang_cuti = Ya` **always overrides** normal TB attendance).
       - `Tidak` / `Ya` / `Ya` → On Leave (`0` Harian, `0` Mingguan; `Tidak Eligible`).
       - `Tidak` / `Tidak` / `Ya` → On Leave (`0` Harian, `0` Mingguan; `Tidak Eligible`).
       - `Ya` / `Ya` / *(any)* → Validation error (invalid attendance combination).
     - `sedang_cuti = Ya` is a **hard eligibility restriction** applied before optimization: on-leave lectors are never required to select General Availability, never trigger missing-availability errors or `QuotaNotMet` warnings, and never receive duties even if they have General Availability or `include` requests. In scheduling results (`Availability` tab), both `Harian Availability` and `Mingguan Availability` explicitly display **`Tidak Eligible`** (never `Kapan Saja`) for unexcused and on-leave lectors.
     - **Hard Weekly Mass Gender Pairing Rule**: Every filled Weekly Mass slot (`schedule_mingguan`) MUST consist of **2 distinct lectors** where **at least 1 is `Perempuan`** (equivalently: **at most 1 `Laki-laki`** per slot): **`Laki-laki + Perempuan`** and **`Perempuan + Perempuan`** are accepted; only **`Laki-laki + Laki-laki`** is strictly disallowed (never a partial 1-lector assignment, and never the same lector twice). A standard weekend of 6 Weekly Mass slots requires at least `6` eligible `Perempuan` and `12` total eligible attended lectors under max-1/week (0 `Laki-laki` is completely feasible when `>= 12` eligible `Perempuan` exist). Unfillable Weekly slots remain completely unfilled with a clear pairing-conflict warning. Daily Mass (`schedule_harian`) is completely unaffected by `gender`.
     - **Simplified General Availability Defaults** *(for eligible lectors)*:
       - If all 3 **Harian** fields (`harian_pagi`, `harian_sore`, `harian_kapan_saja`) are blank/empty, the group automatically defaults to **`harian_kapan_saja = true`** (zero validation errors).
       - If all 3 **Mingguan** fields (`mingguan_pagi`, `mingguan_sore`, `mingguan_kapan_saja`) are blank/empty, the group automatically defaults to **`mingguan_kapan_saja = true`** (zero validation errors).
       - If **at least one** field in a group is populated: `kapan_saja = Ya` overrides individual periods (`pagi`/`sore`); explicit `pagi = Ya` or `sore = Ya` restricts that lector to the selected period(s); explicitly entering `Tidak` without any `Ya` in that group represents an explicit opt-out (which triggers a validation error for eligible lectors requiring that Mass type: `Attended` needs Harian & Mingguan; `Excused` needs Harian).
     - Unselected periods (when a group is explicitly restricted) act as **hard unavailability constraints** in the scheduler.
   - **Legacy compatibility**: Optional `lector_id` is still accepted on import; `gender` is required on all workbooks; older workbooks without `sedang_cuti` default `sedang_cuti` to `false` (`Tidak`), and legacy workbooks without availability columns default to unrestricted general availability.
2. **`Specific Requests`** *(Two-section row-safe layout — unlimited rows per lector; legacy `Requests` sheet name also accepted on import)*:
   - **Template columns (13 user-friendly columns; technical `request_id`/`lector_id` hidden from ordinary users)**:
     `lector_name`, `request_mode`, `mass_type`, `day_of_week`, `time_period`, `time`, `specific_date`, `date_start`, `date_end`, `week_start`, `week_end`, `priority`, `notes`
   - **Two-section layout & row-safe auto-population**:
     - **Primary Auto-Populated Rows (`2..200`, up to 199 lectors)**: 1-to-1 row-aligned with `Lectors` rows `2..200`. Column A (`lector_name`) contains a classic row-locked Excel formula referencing `has_specific_request` in Column `L`:
       `IF(Lectors!A{r}="","",IF(OR(Lectors!L{r}=TRUE,Lectors!L{r}=1,UPPER(TRIM(Lectors!L{r}))="YA",UPPER(TRIM(Lectors!L{r}))="YES",UPPER(TRIM(Lectors!L{r}))="TRUE",COUNTA(B{r}:M{r})>0),Lectors!A{r},""))`
       - Marking `has_specific_request = Ya` on `Lectors` row `r` immediately displays `Lectors!A{r}` in `Specific Requests!A{r}`.
       - **Safe `Ya` → `Tidak` behavior (no row shift, no data loss)**: Because each primary row is locked to `Lectors` row `r`, toggling `Ya` → `Tidak` never shifts any other lector's rows. If `B{r}:M{r}` is empty, Column A clears to `""`; if `B{r}:M{r}` already has user-entered details, Column A keeps `Lectors!A{r}` visible so existing details remain associated and are flagged with a `SpecificRequestFlagMismatch` warning on import.
       - **Unfilled auto-populated rows**: If `lector_name` is auto-populated while all detail columns `B{r}:M{r}` are blank, the importer skips it as a constraint and emits an `IncompleteSpecificRequest` warning (never failing with a missing `request_mode` error). Partially filled rows missing `request_mode` still fail validation.
     - **Visual Divider Banner (Row `201`)**: Merged section header automatically skipped by `ExcelSchedulerInputReader`.
     - **Additional Request Rows (`202..1000`)**: Used for 2nd, 3rd, or Nth specific requests for any lector marked `has_specific_request = Ya`. Column A uses the dynamic `=SpecificRequestLectors` dropdown backed by the hidden `_Lookup` sheet (`COUNT` + `INDEX`/`MATCH`, classic Excel-compatible with zero `#SPILL!` errors) and defined name `OFFSET(_Lookup!$B$2,0,0,MAX(1,COUNT(_Lookup!$A$2:$A$1000)),1)`.
   - **Excel dropdown, time & date validations (rows `2..200` and `202..1000`)**:
     - `lector_name`: Auto-populated formula on `2..200`; `=SpecificRequestLectors` dropdown on `202..1000`.
     - `request_mode`: `include`, `exclude`
     - `mass_type`: `harian`, `mingguan`
     - `day_of_week`: `Senin`, `Selasa`, `Rabu`, `Kamis`, `Jumat`, `Sabtu`, `Minggu` (case-insensitive; also accepts English `Monday`–`Sunday` on import). Applies to both `harian` and `mingguan` (or omitted `mass_type`).
     - `time_period`: `pagi`, `sore` (also accepts `morning` alias)
     - `time`: Exact 24-hour Mass start time formatted `HH:mm` (e.g., `05:30`, `06:00`, `17:30`, `07:00`, `09:00`, `16:30`, `18:30`)
     - `specific_date`, `date_start`, `date_end`: Excel date validation (`2000-01-01` to `2100-12-31`, `IgnoreBlanks = true`) formatted `yyyy-MM-dd`
     - `week_start`, `week_end`: `1`–`5` dropdown (any positive integer `>= 1` accepted)
     - `priority`: `low` (`1`), `normal` (`1`), `medium` (`2`), `high` (`3`) dropdown (any positive integer `>= 1` also accepted; blank defaults to `1`)
   - **Backward-compatible legacy columns**: `request_id` and legacy `weekly_day` (`Sabtu`/`Minggu`) continue to be supported on import if present in existing workbooks. Legacy `weekly_day` maps into the unified `day_of_week` field; if both `day_of_week` and `weekly_day` are populated on the same row with conflicting values, validation reports a clear error (agreeing values are accepted cleanly).
   - **Interaction, slot feasibility, time consistency & diagnostics**:
     - All populated filters evaluate as conjunction (AND); blank optional columns act as wildcards.
     - **Slot feasibility validation against `MassSlotGenerator`**: Impossible combinations that match zero parish Mass slots are rejected with clear errors — e.g., `mingguan` + `Senin`..`Jumat`, `harian` + `Minggu`, `mingguan` + `Sabtu` + `pagi`, `harian` + `Sabtu` + `sore`/`17:30`, or `day_of_week` conflicting with `specific_date.DayOfWeek`.
     - If both `time_period` and exact `time` are populated, `time` must belong to the mapped times for that `time_period` (and `mass_type`, if specified), otherwise validation fails with a clear error.
     - **Daily Mass evening-time discrepancy (`16:30` vs `17:30`)**: `MassSlotGenerator` defines Daily Mass evening (`harian sore`) as **`17:30`**, whereas **`16:30`** is a Weekly Mass evening (`mingguan sore`) time. Pairing `mass_type = harian`, `time_period = sore`, and `time = 16:30` is intentionally rejected with a clear validation error.
     - `exclude` further restricts eligible slots (hard constraint). `include` adds weighted `priority` (`low` = `1`, `normal` = `1`, `medium` = `2`, `high` = `3`, or custom positive integer `>= 1`) on eligible slots and never overrides hard eligibility (`sedang_cuti`, `Unexcused`, `Excused` `max_harian = 1` / `max_mingguan = 0`), General Unavailability, hard `exclude`, Weekly gender pairing, Weekly max-1/week, or Daily consecutive-day spacing (conflicts emit `AvailabilityConflict` diagnostic warnings and structured per-request fulfillment reports in the **Specific Requests** tab).
     - `has_specific_request = Ya` with 0 filled entries in `Specific Requests` emits `IncompleteSpecificRequest`; `has_specific_request = Tidak` with preserved entries emits `SpecificRequestFlagMismatch`.
     - `notes` (also accepts `catatan`) is preserved trimmed for traceability and shown in the UI preview.

   **Period-to-Time Mapping (`MassTimePeriodMapping`)**:

   | `mass_type` | `time_period` | Matched Mass Times (`HH:mm`) |
   |---|---|---|
   | `harian` (Daily) | `pagi` (`morning`) | `05:30`, `06:00` |
   | `harian` (Daily) | `sore` | `17:30` |
   | `mingguan` (Weekly) | `pagi` (`morning`) | `07:00`, `09:00` |
   | `mingguan` (Weekly) | `sore` | `16:30`, `18:30` |

3. **`Examples`**: Reference-only Indonesian-guided sample `Lectors` (with General Availability & `has_specific_request`) and `Specific Requests` tables (ignored during import).
4. **`Instructions`**: Complete Indonesian-guided workflow, column reference, General Availability rules, and Specific Request rules (ignored during import).
5. **`_Lookup`** *(Hidden)*: Classic Excel-compatible helper sheet powering the `SpecificRequestLectors` dynamic dropdown (ignored during import).

### 7.2 Exported Schedule Workbook (`.xlsx`) — 4 Required Sheets
1. **`schedule_harian`**: `day`, `date`, `time`, `lector`, `reading_title` (multiline wrapped cell auto-populated with verified Indonesian liturgical reading titles — `Bacaan I`, `Mazmur Tanggapan`, `Injil` — or coordinator manual edits; left blank when unavailable).
2. **`schedule_mingguan`**: `day`, `date`, `time`, `lector_1`, `lector_2`, `reading_title` (guaranteed `lector_1 != lector_2`; multiline wrapped cell auto-populated with verified Sunday/Vigil liturgical reading titles — `Bacaan I`, `Bacaan II`, `Injil`, intentionally omitting `Mazmur Tanggapan` because it is handled by other singers — or coordinator manual edits; left blank when unavailable).
3. **`checklist_harian`**: `day`, `date`, `time`, `lector`, `present`, `swap`, `substituted`, `empty`, `notes` (post-Mass recording columns left blank).
4. **`checklist_mingguan`**: `day`, `date`, `time`, `lector`, `present`, `swap`, `substituted`, `empty`, `notes` (expands each Weekly Mass slot into **2 rows**: one for `lector_1` and one for `lector_2`).

All dates are formatted as `yyyy-MM-dd`, times as `HH:mm`, and day names in Indonesian (`Senin`–`Minggu`). Both `schedule_harian` and `schedule_mingguan` enable `WrapText = true` and deterministic multiline row heights on `reading_title`. Both `checklist_harian` and `checklist_mingguan` can be imported directly into **Module A (LOM Calculator)** without renaming any column headers.

---

## 8. Offline Indonesian Catholic Liturgical Reading Database (`Data/Liturgical/`)

Bundled alongside `LectorTools.exe` under `Data/Liturgical/`, the offline database stores **only Scripture references and Indonesian liturgical titles** (never full Bible passages).

### 8.1 Files & JSON Schema
1. **`Data/Liturgical/liturgical-calendar.json`**:
   - `schema_version`: Semantic version (`"1.0.0"`).
   - `metadata`: `verified_year_range` (`"2024-2027"`), `sources` (name, URL, license/attribution), `coverage_notes`, and `known_gaps`.
   - `seasons`: Indonesian season definitions (`Masa Adven`, `Masa Natal`, `Masa Prapaskah`, `Pekan Suci`, `Masa Paskah`, `Masa Biasa`).
   - `fixed_celebrations`: Fixed solemnities and feasts (`month_day`, `liturgical_key`, `rank`, `overrides_ordinary_sunday`, `transfer_if_sunday`, `title_id`), including Indonesian KWI *Hari Raya Kemerdekaan Republik Indonesia* (`08-17`).
   - `movable_feasts`: KWI movable feast rules relative to Easter Sunday and Christmas.
   - `date_overrides`: Verified date-specific entries (`date`, `liturgical_key`, `liturgical_year`, `weekday_cycle`, `liturgical_season`, `celebration_title`, `bacaan_pertama`, `mazmur_tanggapan`, `bacaan_kedua`, `bacaan_injil`, `reading_title`, `source`) for proper readings of saints/feasts and transferred solemnities.
2. **`Data/Liturgical/sunday-readings.json`**:
   - Normalized Sunday, Solemnity, and Feast of the Lord entries keyed by `(liturgical_key, liturgical_year)` where `liturgical_year` is `"A"`, `"B"`, `"C"`, or `"ALL"` (cycle-invariant solemnities).
3. **`Data/Liturgical/weekday-readings.json`**:
   - Normalized Weekday entries keyed by `(liturgical_key, weekday_cycle)` where `weekday_cycle` is `"I"` or `"II"` (Ordinary Time Weeks 1–34) or `"ALL"` (Advent, Christmas, Lent, Holy Week, Easter weekdays).

### 8.2 Reading Title Format (`LiturgicalReadingFormatter`)
Schedule `reading_title` values are formatted as readable multiline strings (`\n`) tailored to Mass type (including `celebration_title` and optional per-reading Indonesian titles when present in the dataset):
- **Harian (Daily Mass)**:
  ```text
  [Celebration Title]
  Bacaan I: [Scripture reference]
  Mazmur Tanggapan: [Psalm reference]
  Injil: [Gospel reference]
  ```
- **Mingguan (Weekly Mass — Saturday Vigil & Sunday)**:
  ```text
  [Celebration Title]
  Bacaan I: [Scripture reference]
  Bacaan II: [Scripture reference]
  Injil: [Gospel reference]
  ```
  *(Intentionally omits `Mazmur Tanggapan` because the Responsorial Psalm in Weekly Mass is handled by other singers.)*

If an individual reading component is unavailable on a partial entry, only that component is omitted without inventing data; if a date has no matching entry at all, `IsAvailable` is `false` and `reading_title` remains blank.

### 8.3 Sources, Attribution & Licensing
- **Primary Source**: **Iman Katolik — Penanggalan Liturgi KWI** (`https://www.imankatolik.or.id/kalender.php`)
  - Attribution per site reuse terms: *"Diperkenankan untuk mengutip sebagian atau seluruhnya isi materi dengan mencantumkan sumber http://www.imankatolik.or.id/"*
- **Cross-Check Reference**: **Roman Catholic Lectionary Reference (*Ordo Lectionum Missae*)** (`https://catholic-resources.org/Lectionary/`)
  - Attribution per non-profit reuse terms: *"Material provided by Rev. Felix Just, S.J., at https://catholic-resources.org"*

### 8.4 Coverage & Known Gaps
- **Verified Coverage**: All 1,461 calendar days from **2024-01-01 through 2027-12-31**, covering all three Sunday cycles (**A, B, C**), both Weekday cycles (**I, II**), and all seasonal weekdays. Because the database is normalized by canonical liturgical key + cycle, dates in **2028+** also resolve automatically for all covered Sundays, solemnities, and weekdays.
- **Known Gaps**:
  - Optional local/diocesan saint memorials outside the general KWI calendar resolve to their verified seasonal/ferial readings unless added to `date_overrides`.
  - In rare early/late Easter years outside 2024–2027, an Ordinary Time week number not occurring in 2024–2027 may be absent; in that case `LiturgicalReadingService` returns `IsAvailable = false` and leaves `reading_title` blank.

### 8.5 Adding Future Liturgical Years (`2028+`)
1. Verify any transferred solemnities or new KWI proper feast dates for the target year from `imankatolik.or.id/kalender.php` (Penanggalan Liturgi KWI).
2. Add date-specific proper reading entries to `date_overrides` in `Data/Liturgical/liturgical-calendar.json` (and any previously unseen Ordinary Time week keys to `sunday-readings.json` / `weekday-readings.json`).
3. Update `metadata.verified_year_range` in `Data/Liturgical/liturgical-calendar.json`.
4. Run `dotnet test LectorTools.sln` to verify JSON deserialization and lookup coverage.
