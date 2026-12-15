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
Click **Download Excel Template** inside **Schedule Generator** to generate a 4-sheet workbook:
1. **`Lectors`** *(Clean, directly importable — no dummy rows)*:
   - Required columns: `name`, `attended_monthly_meeting`, `excused_monthly_meeting`
   - Optional column: `lector_id` (if omitted, a deterministic 1-based integer is auto-assigned in memory during load)
   - Validation rules: `name` must be non-empty and unique (case-insensitive, trimmed); `attended_monthly_meeting = true` AND `excused_monthly_meeting = true` is rejected as a validation error.
2. **`Requests`** *(Clean, directly importable — zero, one, or many rows per lector)*:
   - Columns: `request_id`, `lector_name`, `request_mode`, `priority`, `week_start`, `week_end`, `date_start`, `date_end`, `day_of_week`, `time`, `mass_type`, `time_period`, `weekly_day`, `specific_date`
   - Excel dropdown & date validations (rows `2..1000`):
     - `lector_name`: Dynamic dropdown (`=LectorNames`) backed by workbook-scoped named range `OFFSET(Lectors!$A$2,0,0,MAX(1,COUNTA(Lectors!$A$2:$A$1000)),1)` so newly added lectors in `Lectors.name` appear automatically.
     - `request_mode`: `include`, `exclude`
     - `mass_type`: `harian`, `mingguan`
     - `time_period`: `pagi`, `sore`
     - `weekly_day`: `Sabtu`, `Minggu`
     - `specific_date`: Excel date validation (`2000-01-01` to `2100-12-31`, `IgnoreBlanks = true`) formatted `yyyy-MM-dd`
   - Required columns: `lector_name` (must match `Lectors.name`, case-insensitive & trimmed; `lector_id` is resolved internally) and `request_mode` (`include` or `exclude`, case-insensitive).
   - Optional filter columns (blank = wildcard; all populated filters evaluated as conjunction):
     - `priority`: positive integer (defaults to `1` if blank); summed across all matching `include` requests for each `(lector, slot)` pair.
     - `week_start`, `week_end`: inclusive 1-based cycle week bounds (`week_start <= week_end`), where `week = ((date.DayNumber - cycleStartDate.DayNumber) / 7) + 1`.
     - `date_start`, `date_end`: inclusive `YYYY-MM-DD` (or Excel date cell) bounds (`date_start <= date_end`).
     - `day_of_week`: Indonesian (`Senin`..`Minggu`) or English (`Monday`..`Sunday`), case-insensitive.
     - `time`: exact 24-hour `HH:mm` (or Excel time cell). Can be left empty when using `time_period`.
     - `mass_type`: `harian` or `mingguan` (case-insensitive).
     - `time_period`: `pagi` or `sore` (case-insensitive, whitespace-tolerant; `morning` is also accepted as an alias for `pagi`). Optional — legacy workbooks without a `time_period` column remain fully compatible. If both `time` and `time_period` are populated, `time` must belong to the mapped times for `time_period` (for the specified `mass_type`, or at least one `MassType` when `mass_type` is blank); conflicts produce a validation error.
     - `weekly_day`: `Sabtu` or `Minggu` (case-insensitive, whitespace-tolerant), or blank (both Saturday and Sunday eligible). Applicable **only** to Weekly Mass (`mingguan`) — matches only `MassType.Mingguan` slots on Saturday (`Sabtu`) or Sunday (`Minggu`), even if `mass_type` is left blank. Unsupported values or combining `weekly_day` with `mass_type = harian` produce a validation error.
     - `specific_date`: exact calendar date formatted `YYYY-MM-DD` (or Excel date cell), or blank (no exact-date restriction). Applies to both Daily (`harian`) and Weekly (`mingguan`) Masses and matches only slots where `slot.Date == specific_date`. If combined with `date_start` and/or `date_end`, `specific_date` must fall within the specified inclusive range; malformed or out-of-range values produce a validation error. Legacy workbooks without `weekly_day` or `specific_date` remain 100% compatible.

   **Period-to-Time Mapping (`MassTimePeriodMapping`)**:

   | `mass_type` | `time_period` | Matched Mass Times (`HH:mm`) |
   |---|---|---|
   | `harian` (Daily) | `pagi` (`morning`) | `05:30`, `06:00` |
   | `harian` (Daily) | `sore` | `17:30` |
   | `mingguan` (Weekly) | `pagi` (`morning`) | `07:00`, `09:00` |
   | `mingguan` (Weekly) | `sore` | `16:30`, `18:30` |

3. **`Examples`**: Reference-only sample `Lectors` and `Requests` tables illustrating `time_period`, exact `time`, `weekly_day`, and `specific_date` patterns (ignored during import).
4. **`Instructions`**: Complete column reference, dropdown guidance, period-to-time mapping, eligibility quota rules, and scheduling conventions.

### 7.2 Exported Schedule Workbook (`.xlsx`) — 4 Required Sheets
1. **`schedule_harian`**: `day`, `date`, `time`, `lector`, `reading_title` (auto-populated with verified Indonesian liturgical reading titles or coordinator manual edits; left blank when unavailable).
2. **`schedule_mingguan`**: `day`, `date`, `time`, `lector_1`, `lector_2` (guaranteed `lector_1 != lector_2`).
3. **`checklist_harian`**: `day`, `date`, `time`, `lector`, `present`, `swap`, `substituted`, `empty`, `notes` (post-Mass recording columns left blank).
4. **`checklist_mingguan`**: `day`, `date`, `time`, `lector`, `present`, `swap`, `substituted`, `empty`, `notes` (expands each Weekly Mass slot into **2 rows**: one for `lector_1` and one for `lector_2`).

All dates are formatted as `yyyy-MM-dd`, times as `HH:mm`, and day names in Indonesian (`Senin`–`Minggu`). Both `checklist_harian` and `checklist_mingguan` can be imported directly into **Module A (LOM Calculator)** without renaming any column headers.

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

### 8.2 Reading Title Format
Each record exposes a consistent `reading_title` formatted as:
`"{celebration_title} ({bacaan_injil})"` (e.g., `Hari Minggu Adven I (Mat. 24:37-44)`, `Hari Raya Kemerdekaan Republik Indonesia (Mat. 22:15-21)`).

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
