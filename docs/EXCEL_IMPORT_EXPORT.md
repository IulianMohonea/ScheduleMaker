# Excel Import & Export

> **Purpose**: The input workbook schema (`Date_Reale.xlsx`) and every derivation rule the importer applies — including how the FR/GER language groups get their grouping labels — plus the two Excel export formats, the Unirea CSV export, the batch exporter, and EPPlus licensing. Code lives in `ProiectOrarV2/Algorithm/Import/` and the `Schedule*Exporter*` / `Unirea*` files.

---

## 1. Import — the `Date_Reale.xlsx` schema

### 1.1 Reader infrastructure

`ExcelScheduleDataReader` is a pure, format-agnostic EPPlus reader: it walks every worksheet's used range and records only **non-blank trimmed cell text** into snapshot DTOs (`ExcelWorkbookSnapshot` → `ExcelWorksheetSnapshot` → `ExcelCellSnapshot`). All schema knowledge lives in `ExcelScheduleDataImporter`.

Two CLI helpers use the raw reader: `--inspect-excel <path>` (dump used ranges + first rows) and `--analyze-excel-data <path>` (import + print counts and warnings).

### 1.2 The two required sheets

Both sheets are required (`InvalidOperationException` otherwise). Header labels sit in **row 4**; data rows are read from **row ≥ 5**. Rows with blank keys are dropped, as are teacher rows with non-positive hours.

**`Clase - rezumat`** ("Classes summary") — **rooms only; it states no hours**:

| Col | Header | Meaning |
|---|---|---|
| A | `Clasa` | Class name (`5A` … `12F`) |
| B | `Materie` | Subject **code** (`MAT`, `ROM`, `FR/GER`, …) |
| C | `Sali` | Room list, e.g. `"15, 21"` |

> **The `Ore_pe_saptamana` column was removed from this sheet** — every weekly-hours figure it carried was derivable from `Profesori - rezumat`, and on the real workbook the two agreed on all 26 subjects, so it only added a second place to get wrong. Its only irreplaceable content was the room list, which is genuinely per **(class, subject)** — `GER` is taught in room 41, labs differ from the home room, and split groups list two rooms (`"14, 16"`) — so the sheet keeps `Materie` as the key for `Sali`.
>
> **Older workbooks still import.** `FindRoomsColumn` locates `Sali` by its **header text in row 4**, so the 4-column layout (rooms in D, hours in C) is read correctly and its hours column is ignored. A fixed column index would silently import hour counts as room numbers. `Date_Reale.xlsx` (4-column) and `Date_Reale_v2.xlsx` (3-column) import to a byte-identical model.

**`Profesori - rezumat`** ("Teachers summary"):

| Col | Header | Meaning |
|---|---|---|
| A | `Profesor` | Teacher name (uppercase Romanian, with diacritics) |
| B | `Clasa` | Class name |
| C | `Materie` | Subject code |
| D | `Ore_pe_saptamana` | Hours per week |

### 1.3 Derivation rules

- **Classes**: union of class names from both sheets, ordered by numeric grade then name. `Profile = "Import Excel"`, **`MaxHoursPerDay = null`** (no daily limit — the school day is the only bound), and the shift **label**: grades 5–8 and 11–12 morning, grades 9–10 afternoon. That label groups the printed Unirea sheets; it no longer sets a start time, so an afternoon-flagged class may be taught in the morning.
- **Subjects**: `Name` = the raw code. **`MaxHoursPerDay = null`** — no per-day limit is derived; `EDF` (sport) is still the only `MinConsecutiveHours = 2`, and `PreferDistributedSchedule = (MinConsecutiveHours == 1)`.
  > **What was dropped, and what it cost.** A subject's cap used to be `max(1, ceil(maxWeeklyAcrossClasses / 5))` — the weekly load spread over five days, floored at 2 for `EDF` — with the weekly figure aggregated from the teacher rows by `GetClassWeeklyHours` (one teacher's hours, or the **largest** when several shared a (class, subject), so two 3h groups read as 3h and not 6h). Import now states what is taught and how much, not how it must be spread: **nothing stops a subject's whole weekly load landing on one day.** If that matters for a subject, set its limit on the Subjects page. `GetClassWeeklyHours` was deleted with its only caller.
- **Teachers**: distinct names from the teacher sheet, alphabetical, sequential ids. (Teacher restrictions are *not* importable — see the context doc.)
- **ClassSubjects**: one per teacher-summary row — a subject taught to one class by two teachers yields two assignments. `PreferredClassroom` = comma-joined distinct `Sali` for that (class, subject); empty when the class summary has no row for it, and then `ClassroomHelper.ResolveLabel` falls back to a synthetic `"Room …"` label for display. **That fallback is a label, not a room**: room occupancy — which the editor and both engines enforce — is read from `PreferredClassroom` alone, so a lesson with no `Sali` row occupies nothing ([SCHEDULEMAKER_CONTEXT.md § 2.5](SCHEDULEMAKER_CONTEXT.md#25-classrooms--a-booked-resource-classroomhelper)).
- **Parallel splits (`IsParallelSplit`)** — only for combined codes containing `/` (`FR/GER`, `MUZ/DES`), and then simply **more than one teacher row** for that (class, subject). The load-bearing comment: single-code subjects (MAT/INF/IST/ROM…) never run two teachers in parallel — a second teacher there is an extra assignment occupying its own hour. This used to also require `sum(teacherHours) > classHours && max(teacherHours) == classHours` against the class summary's hours; with the weekly hours now derived from the same teacher rows that comparison is vacuous. Consequence on the real workbook: `9A`–`9E MUZ/DES` are now parallel like `10A`–`10G`, where before their stale/zero class rows suppressed the detection and gave those five classes two separate hours instead of one shared one.
- **Language groups (`GetLanguageGroup`)** — for `FR`, `GER`, `FR/GER`: classes are split into two chunks per grade by section (chunk 1 ends at `B` for grade 9, `C` for 10, `D` for 11–12) and each assignment gets the full label set that drives co-placement and conflict exemptions:
  - `SynchronizedScheduleGroupId = "LANG_SYNC_{grade}_{chunk}_{hours}H"` (forces same-time placement)
  - `SharedLessonGroupId = "LANG_SHARED_T{teacherId}_{grade}_{chunk}_{hours}H"` (one teacher booking)
  - `ParallelGroupId = "LANG_CLASS_{className}"` (one class cell holds both groups)
  - `DisplayAlias = "Limba moderna 2"`
- **Consistency warnings** (`AddConsistencyWarnings`): the sheets no longer restate each other's hours, so what is cross-checked is **coverage** per (class, subject) — `"9A - DES: listed in the class summary but no teacher summary row assigns it."` and `"9A - MUZ/DES: taught but missing from the class summary, so it has no room."`. Surfaced as `GetData.ImportWarnings` (shown by the console and the web Generate page — the web app copies them onto the profile's run state at import time, because generation never re-reads the workbook; see [WEB_APP.md § 4](WEB_APP.md#4-run-state-schedule-storage--snapshots-dataprofilerunstatecs)). `Date_Reale.xlsx` raises 6, all of them the `9A`/`9B`/`9C` mismatch where the class summary says `DES` and the teacher summary says `MUZ/DES`; the old hours cross-check raised 0 on the same file and could not see them.

> Note on the workbooks at the repo root: `Date_Reale_v2.xlsx` is the 3-column form of `Date_Reale.xlsx` (identical data, `Ore_pe_saptamana` dropped from `Clase - rezumat`); `Date_Reale_Expired.xlsx` / `Date_Reale_Expired2.xlsx` are older snapshots of the 4-column format, kept for reference. `UnireaSettings.json` still points `DataExcelPath` at `Date_Reale.xlsx` — switch it to `Date_Reale_v2.xlsx` to adopt the trimmed sheet.

---

## 2. Export

### 2.1 The contract

> **Every value sits in the middle of its cell, both ways.** The Unirea sheets centre each row as they
> write it (`CentreRange`) rather than leaning on the border pass, which also centres its range —
> narrowing the bordered box would otherwise silently take the alignment with it. The legacy format
> centres its timetable cells and the class/room columns of its teachers sheet (`CentreCell`); they
> used to sit top-left, which in a 50pt-tall row read as if the content belonged to the row above.
> CSV carries no formatting at all, so this is a workbook-only concern.

`IScheduleExporter.ExportToExcel(Schedule, List<Class>, string? filePath = null)`; `ScheduleExporterFactory.Create(ExcelFormat)` → `OrarUnirea → UnireaScheduleExporter`, else `ScheduleExporter`. Both exporters read `RuntimeSchoolSettings.Current` at construction (clock hours, language) and share `ResolveOutputFilePath`:

> ⚠️ **The default output folder is hardcoded**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` (in `ScheduleExporter`, `UnireaScheduleExporter` *and* `ScheduleExportBatch`). Pass an explicit path, or fix this before running on another machine. (The console's closing message claiming the file is "on your Desktop" is wrong for the same reason.)

### 2.2 Legacy format — `ScheduleExporter`

1. **Overview sheet** (`Prezentare`/`Overview`) — title, timestamp, green/red validity status, statistics (total classes, scheduled lessons, **`TotalScore` and `HardSubjectLatePenalty` from the grader**, active teachers), then the full `GetConflicts()` list in red or "No conflicts found!".
2. **One sheet per class** (`Clasa 9A`) — track/shift line, localized day-name headers, rows labelled via `settings.FormatPeriodRange(class, period)` so they follow the day's start time to the minute (`07:30-08:30`), cells = `Subject⏎Teacher⏎Sala Room` (parallel lessons stacked), pastel background per subject. With nothing placed for a class the sheet falls back to `GetScheduleWindowPeriods` rows.
3. **Teachers sheet** — per teacher a name banner and `Zi | Ora | Clasa | Materie` rows ordered by day then **clock hour** (which is now the same order as by period, one day being shared by every class), followed by that teacher's **blocked hours** as italic grey rows (`Luni | 8:00-12:00 | BLOCAT | reason`). The roster is "holds a lesson" **∪** "has a blocked hour", so a teacher blocked all week is still on the sheet; blocked-hour rows print bare `H:00` clock hours, since a restriction belongs to no class.

**Blocked hours** appear in the class sheets too — but only the `Show` ones ([FIXED_HOURS.md § 5.4](FIXED_HOURS.md#54-two-kinds-of-block-shown-and-hidden)): such a period reads `BLOCAT`/`BLOCKED` plus the reason on a grey fill instead of as an empty cell, and the sheet's period count is widened so a block on the last hour still gets a row. A `NoShow` block leaves the cell as free as it looks and widens nothing.

Cosmetic notes: subject colors are indexed by `name.GetHashCode() % 8` — **not stable across runs** (string hashing is randomized in .NET); some intended ✓/✗ glyphs render as `?`.

### 2.3 "Orar Unirea" format — `UnireaScheduleLayout` + `UnireaScheduleExporter`

Ten sheets, named `1_Elevi_Luni` … `5_Elevi_Vineri` then `1_Profesori_Luni` … `5_Profesori_Vineri`.

> **The sheet names are a fixed Romanian scheme, deliberately independent of the export language** — they are how the school files these sheets, not UI text, so an English export names them the same. Plain ASCII (`Marti`, not `Marți`) keeps them safe as file names and inside a zip. **The leading number is the day's position in the week, 1–5**, because a listing is read in name order and `Luni`…`Vineri` do not sort that way on their names alone; the two series are numbered independently, so a folder reads `1_Elevi_Luni, 1_Profesori_Luni, 2_Elevi_Marti, …` — by weekday, with a day's two sheets together. The day heading printed *inside* a sheet still follows the export language. `Translations.ClassesGridSheetPrefix` / `TeachersGridSheetPrefix` are therefore no longer read by this format.

> **The layout is not the writer.** `UnireaScheduleLayout` computes the whole model — sheet order and names, which room owns which column, what each cell reads, the row kinds, the column widths and where the bordered box starts and ends — as plain text plus presentation hints (`UnireaLayoutSheet` / `UnireaLayoutRow` / `UnireaRowKind`, every row padded to the sheet width). `UnireaScheduleExporter` only styles that into a workbook, and `UnireaCsvExporter` (§ 2.4) only serialises it. **Change the layout in one place and both follow**; a fix applied to a writer instead will make them disagree. It takes its `SchoolSettings` as a constructor argument, so a caller that already holds the right settings needn't touch `RuntimeSchoolSettings` — the exporter still reads that static at construction time, as before.

- **Class day sheets are room-centric** — one column per room: a `SALA` row of room numbers, the morning class names, the morning block's period rows, a gap row, the afternoon block, afternoon class names, and a mirrored bottom `SALA` row. Cells show distinct subject codes joined by `" / "`. Below the grid, an `Obs:` note lists German-group rooms that differ from the class home room (`"Grupele de germana la sala 12, 27"`).
- **Each block's hours are read off the schedule** (`GetShiftPeriodRange`), not off a shift start hour — there isn't one any more. A block spans the periods that shift's classes actually occupy across the week (so the five day sheets stay row-comparable), falling back to the whole school day when a shift has nothing placed yet. An afternoon class that has to begin at 09:30 simply makes the lower block start at 09:30, which a fixed boundary could not say. When blocked hours are being marked they widen the range too — an `X` past the last lesson needs a row to sit in — which is why the CSV export, where a block is an empty cell, does not widen it.
- `BuildClassColumns` computes each class's home room from the *scheduled* `Classroom` values (most frequent) and pairs each morning class with an afternoon class sharing that room; unmatched afternoon classes get their own column.
- **A class with no hours placed yet falls back to the catalog**: `ComputeHomeRooms` counts its assignments' `PreferredClassroom` (the `Sali` column) instead. That is the same string `ClassroomHelper.ResolveLabel` stamps on a `TimeSlot` once the hour *is* placed, so the column a class gets while empty is the column it keeps. Without the fallback every hourless class collapsed into a single blank room and lost its pairing — a morning class never met the afternoon class it shares a room with, and both sat out of line with the rest of the grid. A scheduled room always wins over the catalog one.
- **Teacher day sheets**: `Nr. | Profesor |` + one column per clock hour of the **whole school day** (`StartingHour`..`LastStartingHour`); cells = space-joined class names taught at that hour. This used to span only the range the schedule happened to use, which on a half-built timetable printed a grid a few hours wide. The roster is the teachers appearing in the schedule **plus any teacher with a blocked hour**, so a fully-blocked teacher still gets a row.
- **A blocked hour prints its own reason, or nothing at all.** A `Show` block fills its cell with the block's `Reason` — the description standing in for a lesson name — and a `NoShow` block leaves the cell empty ([FIXED_HOURS.md § 5.4](FIXED_HOURS.md#54-two-kinds-of-block-shown-and-hidden)). Both the class grid and the teacher grid follow it. This replaced an `X` marker plus a `Blocat: 9A 12:00 (Consiliu profesoral)` line in the `Obs:` block; the reason is in the cell now, so those lines are gone and `Obs:` is printed only when it has something to hold.

> **Time labels follow the day's start time, to the minute** (`settings.FormatClockHour`): one first hour for every class means every row of every sheet carries one honest time, with no bare-hour fallback for rows two shifts would have disagreed about. The **OrarFix** workbook is the exception — its `7:00`-style labels are parsed back on read, so they stay on whole hours (`OrarFixLayout`).

### 2.4 "Orar Unirea" as CSV — `UnireaCsvExporter`

The same ten sheets from the same `UnireaScheduleLayout`, with the styling dropped. CSV has no notion of sheets, so **each one becomes its own file** — `BuildFiles` returns `Clase LUNI.csv … Profesori VINERI.csv` in workbook order, and `BuildZip` bundles them into one `Orar_Unirea_{yyyyMMdd_HHmmss}.zip` a browser can save. Sheet and day names follow the export **language of the settings passed in**, exactly as the workbook's do.

- **Blocked hours follow the block's own `Show`/`NoShow` kind, exactly as the workbook does** — this format has no say in it any more. With the default `NoShow` a blocked hour reads exactly like a free one, which is what this export always did; a `Show` block prints its reason here too.
- Lines are CRLF, fields are RFC 4180-quoted only where they need it, and **every line carries the same field count** (title and note rows are padded), so the file stays a rectangle a CSV reader can take.
- Files are **UTF-8 with a BOM** — without it Excel opens them in the system codepage and mangles the diacritics in Romanian teacher names. The BOM comes from a `StreamWriter`; `Encoding.GetBytes` never emits a preamble on its own.
- File names come straight from the sheet names, so the zip holds `1_Elevi_Luni.csv` … `5_Profesori_Vineri.csv`.
- Reached from the web app's Schedule page (`GET /api/schedule/export/unirea-csv`, see [WEB_APP.md § 8](WEB_APP.md#8-the-schedule-editor-scheduleviewrazor)). The console does not offer it.

### 2.5 Batch export — `ScheduleExportBatch`

What the applications actually call: exports the whole candidate list into a timestamped run folder,

```
{output root}\{yyyyMMdd_HHmmss}_{RuntimeSchoolSettings.CurrentProfileName}\Schedule_01.xlsx … Schedule_NN.xlsx
```

File names are always `Schedule_NN.xlsx`, even in the Unirea format.

---

## 3. EPPlus licensing

The project pins **EPPlus 5.8.14** — the last major version under the *Polyform Noncommercial* license. Every EPPlus entry point sets `ExcelPackage.LicenseContext = LicenseContext.NonCommercial;` (repeated in `ScheduleExporter`, `UnireaScheduleExporter`, `ExcelScheduleDataReader`, `OrarFixTemplateWriter` and `Program.cs`). Without it, EPPlus 5+ throws `LicenseException` on first use. The `epplus.json` file in the project folder is **empty and unused** (not in the csproj, not copied to output) — the code-level assignments are the actual fix. Upgrading to EPPlus 6+/7+ would require accepting the commercial license model.

## 4. Source-file map

| File / class | Responsibility |
|---|---|
| `Algorithm/Import/ExcelScheduleDataReader.cs` | Raw workbook → snapshots (no schema knowledge) |
| `Algorithm/Import/Excel*Snapshot.cs` | Snapshot DTOs |
| `Algorithm/Import/ExcelScheduleDataImporter.cs` | The schema (incl. `FindRoomsColumn` header sniffing), all derivation rules, `GetClassWeeklyHours`, language groups, warnings |
| `Algorithm/Import/ExcelScheduleDataImportResult.cs` | Import result container |
| `Algorithm/ScheduleExporter.cs` | Legacy 3-part format |
| `Algorithm/UnireaScheduleLayout.cs` | The room-centric per-day layout itself, shared by both Unirea writers |
| `Algorithm/UnireaScheduleExporter.cs` | That layout as a styled workbook |
| `Algorithm/UnireaCsvExporter.cs` | That layout as one CSV per sheet, zipped; blocked hours as empty cells |
| `Algorithm/ScheduleExporterFactory.cs` / `IScheduleExporter.cs` | Format selection |
| `Algorithm/ScheduleExportBatch.cs` | Timestamped run folder, `Schedule_NN.xlsx` |
| `Algorithm/Localization/*` | Export label tables (ro/en) |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — domain model the import feeds; glossary of the Romanian terms and subject codes
- [FIXED_HOURS.md](FIXED_HOURS.md) — the other workbook format (OrarFix)
- [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) — what the grouping labels do inside the engines
