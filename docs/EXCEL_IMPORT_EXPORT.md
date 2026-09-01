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

- **Classes**: union of class names from both sheets, ordered by numeric grade then name. `Profile = "Import Excel"`, `MaxHoursPerDay = 8`, and the shift rule: **grades 5–8 and 11–12 are morning; grades 9–10 are afternoon**.
- **Subjects**: `Name` = the raw code. `MaxHoursPerDay = max(1, ceil(maxWeeklyAcrossClasses / 5))`, with `EDF` (sport) floored at 2 and the only `MinConsecutiveHours = 2`; `PreferDistributedSchedule = (MinConsecutiveHours == 1)`. `maxWeeklyAcrossClasses` comes from the **teacher** rows via `GetClassWeeklyHours` — one teacher's hours, or the **largest** when several share a (class, subject). That reproduces the figures the class summary used to state; it feeds nothing but `Subject.MaxHoursPerDay`, which both engines enforce **per assignment per day**, so the aggregation only has to be sane, not exact.
- **Teachers**: distinct names from the teacher sheet, alphabetical, sequential ids. (Teacher restrictions are *not* importable — see the context doc.)
- **ClassSubjects**: one per teacher-summary row — a subject taught to one class by two teachers yields two assignments. `PreferredClassroom` = comma-joined distinct `Sali` for that (class, subject); empty when the class summary has no row for it, and then `GetClassroom`/`ResolveClassroom` fall back to a synthetic `"Room …"` label.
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

`IScheduleExporter.ExportToExcel(Schedule, List<Class>, string? filePath = null)`; `ScheduleExporterFactory.Create(ExcelFormat)` → `OrarUnirea → UnireaScheduleExporter`, else `ScheduleExporter`. Both exporters read `RuntimeSchoolSettings.Current` at construction (clock hours, language) and share `ResolveOutputFilePath`:

> ⚠️ **The default output folder is hardcoded**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` (in `ScheduleExporter`, `UnireaScheduleExporter` *and* `ScheduleExportBatch`). Pass an explicit path, or fix this before running on another machine. (The console's closing message claiming the file is "on your Desktop" is wrong for the same reason.)

### 2.2 Legacy format — `ScheduleExporter`

1. **Overview sheet** (`Prezentare`/`Overview`) — title, timestamp, green/red validity status, statistics (total classes, scheduled lessons, **`TotalScore` and `HardSubjectLatePenalty` from the grader**, active teachers), then the full `GetConflicts()` list in red or "No conflicts found!".
2. **One sheet per class** (`Clasa 9A`) — track/shift line, localized day-name headers, rows labelled via `settings.FormatPeriodRange(class, period)` so they follow the shift's start time to the minute (`07:30-08:30` when that shift begins at 07:30), cells = `Subject⏎Teacher⏎Sala Room` (parallel lessons stacked), pastel background per subject.
3. **Teachers sheet** — per teacher a name banner and `Zi | Ora | Clasa | Materie` rows ordered by day then **clock hour** (deliberately, because period order misorders mixed-shift teachers), followed by that teacher's **blocked hours** as italic grey rows (`Luni | 8:00-12:00 | BLOCAT | reason`). The roster is "holds a lesson" **∪** "has a blocked hour", so a teacher blocked all week is still on the sheet; blocked-hour rows print bare `H:00` clock hours, since a restriction belongs to no class and therefore to no shift's ringing minute.

**Blocked hours** appear in the class sheets too: a period the class has blocked reads `BLOCAT`/`BLOCKED` plus the reason on a grey fill instead of as an empty cell, and the sheet's period count is widened so a block on the last hour still gets a row.

Cosmetic notes: subject colors are indexed by `name.GetHashCode() % 8` — **not stable across runs** (string hashing is randomized in .NET); some intended ✓/✗ glyphs render as `?`.

### 2.3 "Orar Unirea" format — `UnireaScheduleLayout` + `UnireaScheduleExporter`

Ten sheets: `Clase LUNI…VINERI` then `Profesori LUNI…VINERI`.

> **The layout is not the writer.** `UnireaScheduleLayout` computes the whole model — sheet order and names, which room owns which column, what each cell reads, the row kinds, the column widths and where the bordered box starts and ends — as plain text plus presentation hints (`UnireaLayoutSheet` / `UnireaLayoutRow` / `UnireaRowKind`, every row padded to the sheet width). `UnireaScheduleExporter` only styles that into a workbook, and `UnireaCsvExporter` (§ 2.4) only serialises it. **Change the layout in one place and both follow**; a fix applied to a writer instead will make them disagree. It takes its `SchoolSettings` as a constructor argument, so a caller that already holds the right settings needn't touch `RuntimeSchoolSettings` — the exporter still reads that static at construction time, as before.

- **Class day sheets are room-centric** — one column per room: a `SALA` row of room numbers, the morning class names, morning period rows (labels `StartingHourMorning + period`), a gap row, the afternoon block (labels `StartingHourAfternoon + period`), afternoon class names, and a mirrored bottom `SALA` row. Cells show distinct subject codes joined by `" / "`. Below the grid, an `Obs:` note lists German-group rooms that differ from the class home room (`"Grupele de germana la sala 12, 27"`).
- `BuildClassColumns` computes each class's home room from the *scheduled* `Classroom` values (most frequent) and pairs each morning class with an afternoon class sharing that room; unmatched afternoon classes get their own column.
- **A class with no hours placed yet falls back to the catalog**: `ComputeHomeRooms` counts its assignments' `PreferredClassroom` (the `Sali` column) instead. That is the same string `GetClassroom` stamps on a `TimeSlot` once the hour *is* placed, so the column a class gets while empty is the column it keeps. Without the fallback every hourless class collapsed into a single blank room and lost its pairing — a morning class never met the afternoon class it shares a room with, and both sat out of line with the rest of the grid. A scheduled room always wins over the catalog one.
- **Teacher day sheets**: `Nr. | Profesor |` + one column per clock hour across the schedule's actual range; cells = space-joined class names taught at that hour. The roster is the teachers appearing in the schedule **plus any teacher with a blocked hour**, so a fully-blocked teacher still gets a row.
- **Blocked hours are a marker, not a sentence, in this format** — an `X` in the cell, because these columns are 6.5 characters wide and the sheet is meant to be printed. The reasons go under the class-day grid in the existing `Obs:` block, one line each: `Blocat: 9A 12:00 (Consiliu profesoral)`. Both the class grid and the teacher grid mark their own blocks.

> **Time labels follow the shift start times, to the minute.** Each shift's own block on the per-day sheets is labelled with that shift's ringing minute; the cross-shift header row goes through `settings.FormatAxisHour`, which drops to a bare hour when the two shifts ring on different minutes, because one row there serves both. The **OrarFix** workbook is the exception — its `7:00`-style labels are parsed back on read, so they stay on whole hours (`OrarFixLayout`).

### 2.4 "Orar Unirea" as CSV — `UnireaCsvExporter`

The same ten sheets from the same `UnireaScheduleLayout`, with the styling dropped. CSV has no notion of sheets, so **each one becomes its own file** — `BuildFiles` returns `Clase LUNI.csv … Profesori VINERI.csv` in workbook order, and `BuildZip` bundles them into one `Orar_Unirea_{yyyyMMdd_HHmmss}.zip` a browser can save. Sheet and day names follow the export **language of the settings passed in**, exactly as the workbook's do.

- **Blocked hours export as empty cells**, and the `Blocat:` lines go with them: in this file a blocked hour reads exactly like a free one. A teacher whose only entry was a blocked hour is left out of the teacher sheets too — the workbook keeps that row because its `X` marks need somewhere to appear, and here there are none. The German-groups `Obs:` line stays, being a fact about the schedule rather than about a block.
- Lines are CRLF, fields are RFC 4180-quoted only where they need it, and **every line carries the same field count** (title and note rows are padded), so the file stays a rectangle a CSV reader can take.
- Files are **UTF-8 with a BOM** — without it Excel opens them in the system codepage and mangles the diacritics in Romanian teacher names. The BOM comes from a `StreamWriter`; `Encoding.GetBytes` never emits a preamble on its own.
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
