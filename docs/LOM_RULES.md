# LOM (Lector of the Month) Scoring & Validation Rules

This document specifies the exact LOM point calculation, special group filtering, ranking, and validation rules implemented in `LectorTools.Core`.

---

## 1. Per-Slot Scoring Table

Every valid attendance row represents a single scheduled lector slot at a specific Mass/service (`date` + `time`). Multiple services on the same day are evaluated independently.

| Outcome / Rule | Condition | Assigned Lector Points | Incoming / Covering Lector Points | Summary Categories Affected |
|---|---|---:|---:|---|
| **1. Present** | `is_present == true` and no swap, substitute, or empty indicators | **`+1`** | — | Assigned: `Present Points` (`+1`) |
| **2. Swap (`T` / Tukar)** | Valid incoming lector in `swap_with` (`is_present` blank/`false`/`T`) | **`0`** | **`+1`** | Incoming: `Swap Points` (`+1`) |
| **3. Substitute (`G` / Ganti)** | Valid incoming lector in `substitute` (`is_present` blank/`false`/`G`) | **`0`** | **`+2`** | Incoming: `Substitute Points` (`+2`) |
| **4a. Empty Without Cover** | Blank `empty_slot` when absent (or bare unfilled marker `K` / `Kosong` with no covering lector) | **`-1`** | — | Assigned: `Empty Penalty` (`-1`) |
| **4b. Empty With Cover** | Covering lector's name entered directly in `empty_slot` (e.g., `Andi`, `Maria` — without `K:` prefix) or in optional `covered_by` | **`-1`** | **`+3`** | Assigned: `Empty Penalty` (`-1`); Covering: `Coverage Bonus` (`+3`) |
| **5. No Attendance / Blank Status** | `is_present` is `false` or blank (`null`) AND `swap_with`, `substitute`, `empty_slot`, and `covered_by` are all empty | **`-1`** | — | Assigned: `Empty Penalty` (`-1`) |

### Total Points Formula
For each active individual lector:
```text
Total Points = Present Points + Swap Points + Substitute Points + Empty Penalty + Coverage Bonus
```
Note that `Empty Penalty` is `0` or negative (for example, two empty slots produce `Empty Penalty = -2`), so `Total Points` is always the exact arithmetic sum of the five point columns and can be negative (`< 0`).

---

## 2. Special Group Label Handling

- Default special group labels: **`EKA`**, **`KRISMA`**, **`EPJP`** (matched case-insensitively after trimming whitespace).
- **Default Behavior (`IgnoreSpecialGroupLabels = true`)**:
  - Special group labels do **not** appear as individual lectors in the `Summary` ranking and do not count toward `Active Unique Lectors`.
  - Assigned points/penalties for an ignored special group slot are recorded as `0` in `Details` with `(Special Group Ignored)` noted in `Outcome / Rule Applied`.
  - If a regular individual lector substitutes for (`+2`) or covers (`+3`) a slot originally assigned to a special group, that individual lector **still receives** their earned points.
- **Override Behavior (`IgnoreSpecialGroupLabels = false` in Settings)**:
  - Special group labels are scored and ranked identically to individual lectors.

---

## 3. Ranking, Tie-Breaking & Sorting Rules

- **Active Unique Lectors**: Includes every non-ignored lector who appeared either as an assigned `lector` (even if their net total is `0` due to swaps/substitutes) or as an incoming swap, substitute, or covering lector.
- **Name Grouping**: Lector names are trimmed, internal multiple spaces are collapsed to a single space, and records are aggregated case-insensitively (`"Budi Santoso"` and `"budi santoso"` aggregate together using the first-seen display casing).
- **Competition Ranking (`1, 1, 3`)**:
  - Ranks are computed from `Total Points` descending.
  - Lectors with identical `Total Points` receive the **same `Rank`** (e.g., if two lectors tie at `5` points for first place, both receive `Rank = 1`, and the next lector receives `Rank = 3`).
  - Changing the UI display sort order (`Total Points` High→Low, `Total Points` Low→High, or `Lector` A→Z) reorders rows visually while preserving each lector's true score `Rank`.
- **Score Highlighting**:
  - `IsHighestScore`: `true` for all lectors tied at the maximum `Total Points`.
  - `IsLowestScore`: `true` for all lectors tied at the minimum `Total Points` whenever at least two distinct score values exist (`max > min`).
  - `HasNegativeScore`: `true` whenever `Total Points < 0`.

---

## 4. Strict Validation Rules

Validation runs across all rows before calculation. If **any** validation error exists, Lector Tools refuses to calculate scores (`IsValid = false`) and reports 1-based source row numbers (`Row N: ...`):

1. **Header Errors (`Row 1`)**:
   - Empty file/worksheet or missing header row.
   - Missing any required column (`day`, `date`, `time`, `lector`).
   - Duplicate columns mapping to the same canonical field.
2. **Missing or Invalid Required Fields (`Row N`)**:
   - Blank `day`, `date`, `time`, or `lector`.
   - Unparseable `date` (e.g., `2026-02-30`, `abc`) or `time` (e.g., `25:00`, `08:75`).
   - Ambiguous multi-person assigned `lector` (e.g., `Andi / Budi`).
3. **Unrecognized Attendance Marker (`Row N`)**:
   - Unrecognized text in `is_present` outside valid boolean/attendance markers or `T`/`G`/`K` codes.
4. **Missing or Ambiguous Incoming / Covering Lector (`Row N`)**:
   - `swap_with` contains only a marker (`T`, `Tukar`, `T:`, `Yes`, `1`) without a name, or `is_present = T` while `swap_with` is blank.
   - `substitute` contains only a marker (`G`, `Ganti`, `G:`, `Yes`, `1`) without a name, or `is_present = G` while `substitute` is blank.
   - `empty_slot` / `covered_by` contains legacy prefixes (such as `K: Andi`, `Kosong - Maria`, `Covered by: Maria`), incomplete prefixes (`K:`), or arbitrary non-name placeholders/status text (`-`, `--`, `?`, `N/A`, `None`, `TBD`, `Tidak ada`, `Tidak hadir`, `Absent`, digits-only, etc.) instead of a valid covering lector name.
   - Multiple/ambiguous names separated by `/`, `,`, `;`, `&`, `+`, `|`, `?`, `atau`, `or`, `dan`, or `and` (e.g., `Budi / Andi`).
   - Conflicting covering lector names between `empty_slot` and `covered_by`.
5. **Contradictory Status Indicators (`Row N`)**:
   - Any combination of two or more mutually exclusive outcomes on the same slot:
     - `Present` + `Swap`
     - `Present` + `Substitute`
     - `Present` + `Empty`
     - `Swap` + `Substitute`
     - `Swap` + `Empty`
     - `Substitute` + `Empty`
6. **Non-Inference from `notes`**:
   - Free-text `notes` are **never** read by the validator or calculator to infer attendance, swaps, substitutes, or coverage.

---

## 5. Worked Example

Suppose a parish imports the following 6 rows for May 2026 (with default `IgnoreSpecialGroupLabels = true`):

| Source Row | Day | Date | Time | Lector | Is Present | Swap With | Substitute | Empty Slot |
|---:|---|---|---|---|---|---|---|---|
| 2 | Sunday | 2026-05-03 | 07:00 | Maria | Yes | | | |
| 3 | Sunday | 2026-05-03 | 17:00 | Maria | Yes | | | |
| 4 | Sunday | 2026-05-10 | 07:00 | Budi | No | Maria | | |
| 5 | Sunday | 2026-05-10 | 09:00 | Andi | | | Siti | |
| 6 | Sunday | 2026-05-17 | 07:00 | Andi | No | | | Siti |
| 7 | Sunday | 2026-05-17 | 17:00 | EKA | Yes | | | |

### Resulting Per-Slot Breakdown
- **Row 2**: Maria Present → Maria `+1` (`Present Points`).
- **Row 3**: Maria Present (second Mass on same Sunday) → Maria `+1` (`Present Points`).
- **Row 4**: Budi swapped with Maria → Budi `0`, Maria `+1` (`Swap Points`).
- **Row 5**: Andi substituted by Siti → Andi `0`, Siti `+2` (`Substitute Points`).
- **Row 6**: Andi empty slot covered by Siti → Andi `-1` (`Empty Penalty`), Siti `+3` (`Coverage Bonus`).
- **Row 7**: `EKA` is a configured special group → ignored in Summary (`0` individual points).

### Resulting Summary Ranking

| Rank | Lector | Present Points | Swap Points | Substitute Points | Empty Penalty | Coverage Bonus | Total Points |
|---:|---|---:|---:|---:|---:|---:|---:|
| 1 | Siti | 0 | 0 | 2 | 0 | 3 | **5** |
| 2 | Maria | 2 | 1 | 0 | 0 | 0 | **3** |
| 3 | Budi | 0 | 0 | 0 | 0 | 0 | **0** |
| 4 | Andi | 0 | 0 | 0 | -1 | 0 | **-1** |
