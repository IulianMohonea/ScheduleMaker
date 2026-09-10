# Excel Import & Export

> **Purpose**: The input workbook schema (`Date_Reale.xlsx`) and every derivation rule the importer applies plus the two Excel export formats, the Unirea CSV export, the batch exporter, and EPPlus licensing. Code lives in `ProiectOrarV2/Algorithm/Import/` and the `Schedule*Exporter*` / `Unirea*` files.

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

- **Classes**: union of class names from both sheets, ordered by numeric grade then name. `Profile = "Import Excel"`, **`MaxHoursPerDay = null`** (no daily limit — the school day is the only bound), and the **shift**: `SchoolSettings.AfternoonGrades` (`[9, 10]`) decides it, so grades 5–8 and 11–12 come in as morning classes and grades 9–10 as afternoon ones, every section alike. That is the one settings-dependent thing the importer derives (`ExcelScheduleDataImporter(settings)`), and it is load-bearing: an afternoon class's day may not start before `AfternoonStartingHour` (11:30). It also groups the printed Unirea sheets. Changing the rule does not relabel classes already imported — re-import the workbook.
- **Subjects**: `Name` = the raw code. **`MaxHoursPerDay = null`** — no per-day limit is derived; `EDF` (sport) is still the only `MinConsecutiveHours = 2`, and `PreferDistributedSchedule = (MinConsecutiveHours == 1)`.
  > **What was dropped, and what it cost.** A subject's cap used to be `max(1, ceil(maxWeeklyAcrossClasses / 5))` — the weekly load spread over five days, floored at 2 for `EDF` — with the weekly figure aggregated from the teacher rows by `GetClassWeeklyHours` (one teacher's hours, or the **largest** when several shared a (class, subject), so two 3h groups read as 3h and not 6h). Import now states what is taught and how much, not how it must be spread: **nothing stops a subject's whole weekly load landing on one day.** If that matters for a subject, set its limit on the Subjects page. `GetClassWeeklyHours` was deleted with its only caller.
- **Teachers**: distinct names from the teacher sheet, alphabetical, sequential ids. (Teacher restrictions are *not* importable — see the context doc.)
> ⚠️ **The two sheets must spell a subject the same way.** Matching is on the exact `{class}|{code}` pair, so one disagreement produces **both** coverage warnings at once — the code is "declared but untaught" from one side and "taught with no room" from the other. The worked example is the grade-9 art lesson: `Profesori - rezumat` spells the split `MUZ/DES` (GIUCLEA ROLIANA and RUSU ANA MARIA, 1h each) while `Clase - rezumat` used to say plain `DES`. **Fixed in `Date_Reale_v2.xlsx`**: rows 120/134/148 of the class sheet now say `MUZ/DES` too, keeping the rooms already there (26 / 17 / 31, each class's own room), which clears all six warnings and gives the split its room. `Date_Reale.xlsx` still carries the mismatch, and there its room is the placeholder `0` — a value the importer would take literally as a room named "0".

- **ClassSubjects**: one per teacher-summary row — a subject taught to one class by two teachers yields two assignments. `PreferredClassroom` = comma-joined distinct `Sali` for that (class, subject); empty when the class summary has no row for it, and then `ClassroomHelper.ResolveLabel` falls back to a synthetic `"Room …"` label for display. **That fallback is a label, not a room**: room occupancy — which the editor and the solver both enforce — is read from `PreferredClassroom` alone, so a lesson with no `Sali` row occupies nothing ([SCHEDULEMAKER_CONTEXT.md § 2.5](SCHEDULEMAKER_CONTEXT.md#25-classrooms--a-booked-resource-classroomhelper)).
- **No grouping labels.** The importer used to derive `ParallelGroupId` for `/` codes taught by two teachers (`IsParallelSplit`) and the full synchronized / combined / parallel label set plus `DisplayAlias = "Limba moderna 2"` for the second-language rows of grades 9–12 (`GetLanguageGroup`, with a chunk boundary per grade). Those exemptions were retired from the engine ([ORTOOLS_ALGORITHM § 3.2](ORTOOLS_ALGORITHM.md#32-occupancy-units--no-exemptions)), so **nothing is written** to `ParallelGroupId`, `SharedLessonGroupId`, `SynchronizedScheduleGroupId` or `DisplayAlias`: every teacher row is one ordinary assignment with its own hours, its own class cell, its own teacher hour and its own room. The fields survive on `ClassSubject` only so saved profiles and bundles keep loading. Consequence for the real workbook: a class listing `FR/GER` under two teachers now needs a cell for each, and a teacher who took several classes' German at once needs an hour for each class.
- **Consistency warnings** (`AddConsistencyWarnings`): the sheets no longer restate each other's hours, so what is cross-checked is **coverage** per (class, subject) — `"9A - DES: listed in the class summary but no teacher summary row assigns it."` and `"9A - MUZ/DES: taught but missing from the class summary, so it has no room."`. Surfaced as `GetData.ImportWarnings` (shown by the console and the web Generate page — the web app copies them onto the profile's run state at import time, because generation never re-reads the workbook; see [WEB_APP.md § 4](WEB_APP.md#4-run-state-schedule-storage--snapshots-dataprofilerunstatecs)). `Date_Reale.xlsx` raises 6, all of them the `9A`/`9B`/`9C` mismatch where the class summary says `DES` and the teacher summary says `MUZ/DES`; the old hours cross-check raised 0 on the same file and could not see them.

> Note on the workbooks at the repo root: `Date_Reale_v2.xlsx` is the 3-column form of `Date_Reale.xlsx` (identical data, `Ore_pe_saptamana` dropped from `Clase - rezumat`); `Date_Reale_Expired.xlsx` / `Date_Reale_Expired2.xlsx` are older snapshots of the 4-column format, kept for reference. `UnireaSettings.json` still points `DataExcelPath` at `Date_Reale.xlsx` — switch it to `Date_Reale_v2.xlsx` to adopt the trimmed sheet.

### 1.4 The catalog back out as an input workbook — `ExcelScheduleDataWorkbookWriter`

The importer has an inverse. `ExcelScheduleDataWorkbookWriter.Build(GetData)` (or `Build(IEnumerable<ClassSubject>)`) writes a catalog as a workbook in **exactly the schema of § 1.2** — the modern 3-column `Clase - rezumat` and the 4-column `Profesori - rezumat`, headers in row 4, data from row 5, a one-line description in row 1 that the importer never reads — so a profile that was edited in the web app can be downloaded, worked on in Excel and imported again, instead of the original `Date_Reale.xlsx` being maintained by hand beside it. The web app serves it from the Data Management page (`GET /api/profile/export/workbook`, [WEB_APP.md § 7](WEB_APP.md#7-pages--user-workflow)), reading the **live profile** at request time — never a workbook on disk.

> **The sheet names, header labels and row numbers are constants in `ExcelScheduleDataSchema`, and the importer and the writer both read them from there.** That is what makes the round trip safe: a workbook the writer produces is, by construction, one the importer accepts. The *meaning* of a column and every derivation rule stay in the importer; the schema class only says where things are.

**Rows.**
- `Profesori - rezumat`: **one row per `ClassSubject`** — teacher name, class name, subject name, `NumberOfHoursPerWeek` (written as a number). Ordered by teacher name, then class by grade then name, then subject — the order a person reads a teacher's load in (the importer re-sorts on the way back, so the order carries no information). Two assignments with the same teacher, class and subject stay two rows, as the importer makes two assignments of them. Hours are written as they are; the importer's positive-only rule applies on re-import.
- `Clase - rezumat`: **one row per distinct (class, subject) pair** among the assignments, ordered like the importer orders them (grade, class name, subject code), with `Sali` = the pair's rooms. In the common case — one assignment, or several that agree — the `PreferredClassroom` string is written **verbatim**, so `"14, 16"` comes back as `"14, 16"` and `"14,16"` as `"14,16"`. Only when the assignments of one pair disagree on their rooms (possible only through the Teachers page, where a room is per assignment; in the workbook it is per pair) is the union of their individual rooms written, `", "`-joined, and a re-import then gives every assignment of the pair that union.

**No room — two states, kept apart.** The importer tells two things apart and so does the writer, so that a re-import produces the identical model *and* the same coverage warnings:
- `PreferredClassroom == null` (the pair had no class-summary row at import, or the assignment was added on the Teachers page with no room) → **the pair gets no class-sheet row**. Re-import gives `null` back and raises the same `"9A - BIO: taught but missing from the class summary, so it has no room."` warning the original import did.
- `PreferredClassroom == ""` (a class-summary row whose `Sali` cell was blank) → a row **with a blank `Sali` cell**. Re-import gives `""` back and no warning.

**What is not carried.** The importer derives classes, subjects and teachers *from the assignment rows*, so the workbook has no place for anything that is not an assignment:
- **A teacher, class or subject with no assignment** is not in the workbook, and does not come back from a re-import. (A class the summary declared but nobody taught is such a class in the imported model — it disappears on the round trip, along with its `"listed in the class summary but no teacher summary row assigns it"` warning. That warning is the one thing the importer emits that the round trip cannot reproduce: the pair it describes is not a model entity.)
- **Teacher restrictions and class blocked hours, `MaxHoursPerDay` on classes and subjects, a shift flipped by hand away from the `AfternoonGrades` rule, `IsLocked`, hard pins and the timetable itself** stay in the profile — the schema has no column for them and none is added. On re-import the shift comes from the grade rule again, the limits are `null` and `Profile` is `"Import Excel"`, exactly as § 1.3 says. The profile file (WEB_APP § 5) is the export that carries all of it.

An **empty catalog** writes a headers-only template (both sheets, the description and the header row, nothing below), which imports to nothing with no warnings — and is the natural thing to start filling in. `SuggestedFileName(profileName)` names the download after the profile: letters, digits, `_` and `-` are kept and any other run of characters becomes one dash, so a profile named after the workbook it was imported from (`Date_Reale_v2`) downloads as `Date_Reale_v2.xlsx`; a blank name falls back to `Date.xlsx`.

Checked on the real data: `Date_Reale_v2.xlsx` imported, written and imported again analyses identically (`--analyze-excel-data` on both). Covered by `ScheduleMaker.Tests/ExcelWorkbookWriterTests.cs`.

---

## 2. Export

### 2.1 The contract

> **Every value sits in the middle of its cell, both ways — text, numbers, titles, notes, the lot.**
> Both writers do it the same way: one `CentreSheet(worksheet)` pass over the used range once the
> sheet is fully written (`ScheduleExporter` per sheet, `UnireaScheduleExporter` at the end of
> `WriteSheet`). It replaced per-row/per-cell centring calls, which covered whatever a writer
> remembered and left the rest top-left — the legacy overview's statistics and the Unirea `Obs:`
> notes among them — and it is what puts **numbers** in the middle too, where Excel would otherwise
> right-align them. Deliberately not a side effect of the border pass (`ApplyGridBorders` no longer
> touches alignment): narrowing the bordered box would silently take the alignment with it, and
> where a value sits in its cell is not the border pass's business. CSV carries no formatting at
> all, so this is a workbook-only concern.

`IScheduleExporter.ExportToExcel(Schedule, List<Class>, string? filePath = null)`; `ScheduleExporterFactory.Create(ExcelFormat)` → `OrarUnirea → UnireaScheduleExporter`, else `ScheduleExporter`. Both exporters read `RuntimeSchoolSettings.Current` at construction (clock hours, language) and share `ResolveOutputFilePath`:

> **Everything a sheet is labelled with is Romanian unless English is explicitly asked for** — sheet names (`Prezentare`, `Clasa 9A`, `Profesori`), the `Ora` / `Sala:` / `BLOCAT` labels, and the day names (`Luni`…`Vineri`, capitalised: the culture spells them `luni`). `SchoolSettings.Language` defaults to `ro-RO` and `LocalizationProvider` falls back to Romanian, so only an `en-*` tag switches a sheet to `Monday` / `Room:`. See [SCHEDULEMAKER_CONTEXT.md § 10](SCHEDULEMAKER_CONTEXT.md#10-localization).

> ⚠️ **The default output folder is hardcoded**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` (in `ScheduleExporter`, `UnireaScheduleExporter` *and* `ScheduleExportBatch`). Pass an explicit path, or fix this before running on another machine. (The console's closing message claiming the file is "on your Desktop" is wrong for the same reason.)

### 2.2 Legacy format — `ScheduleExporter`

1. **Overview sheet** (`Prezentare`/`Overview`) — title, timestamp, green/red validity status, statistics (total classes, scheduled lessons, **`TotalScore` and `HardSubjectLatePenalty` from the grader**, active teachers), then the full `GetConflicts()` list in red or "No conflicts found!".
2. **One sheet per class** (`Clasa 9A`) — track/shift line, localized day-name headers, rows labelled via `settings.FormatPeriodRange(class, period)` so they follow the day's start time to the minute (`07:30-08:30`), cells = `Sala: Room⏎Subject⏎Teacher` (parallel lessons stacked, separated by a blank line) — **the room leads the cell**; it used to trail after the teacher name, where a printed sheet buried the one thing a reader looks for first. A lesson the catalog gives no room starts at its subject instead, pastel background per subject. With nothing placed for a class the sheet falls back to `GetScheduleWindowPeriods` rows.
3. **Teachers sheet** — **the teachers in `Teacher.ByExternalIdThenName` order** (the school's own number first, the name within one number — the order the web app lists them in, so the printed sheet and the screen agree); per teacher a name banner and `Zi | Ora | Clasa | Materie` rows ordered by day then **clock hour** (which is now the same order as by period, one day being shared by every class), followed by that teacher's **blocked hours** as italic grey rows (`Luni | 8:00-12:00 | BLOCAT | reason`). The roster is "holds a lesson" **∪** "has a blocked hour", so a teacher blocked all week is still on the sheet; blocked-hour rows print bare `H:00` clock hours, since a restriction belongs to no class.

**Blocked hours** appear in the class sheets too — but only the `Show` ones ([FIXED_HOURS.md § 5.4](FIXED_HOURS.md#54-two-kinds-of-block-shown-and-hidden)): such a period reads `BLOCAT`/`BLOCKED` plus the reason on a grey fill instead of as an empty cell, and the sheet's period count is widened so a block on the last hour still gets a row. A `NoShow` block leaves the cell as free as it looks and widens nothing.

Cosmetic notes: subject colors are indexed by `name.GetHashCode() % 8` — **not stable across runs** (string hashing is randomized in .NET); some intended ✓/✗ glyphs render as `?`.

### 2.3 "Orar Unirea" format — `UnireaScheduleLayout` + `UnireaScheduleExporter`

Ten worksheets, named `Elevi_Luni` … `Elevi_Vineri` then `Profesori_Luni` … `Profesori_Vineri`, in that order.

> **The sheet names are a fixed Romanian scheme, deliberately independent of the export language** — they are how the school files these sheets, not UI text, so an English export names them the same. Plain ASCII (`Marti`, not `Marți`) keeps them safe as file names and inside a zip. **The worksheet names carry no day number.** They used to lead with one (`1_Elevi_Luni`) so that anything reading them in name order got the week in order, but a workbook keeps its tabs in the order the writer adds them — which is already Monday-first — so on a tab the number was pure clutter. `UnireaLayoutSheet.DayNumber` (1–5) carries it instead, for the one output whose only order is its names: see § 2.4. The day heading printed *inside* a sheet still follows the export language. `Translations.ClassesGridSheetPrefix` / `TeachersGridSheetPrefix` are therefore no longer read by this format.

Two entry points write it: `ExportToExcel` (a file, for the console and the Generate page's batch) and `BuildWorkbook` (the same bytes, for the web download). Both take their `SchoolSettings` from the constructor — the parameterless one still reads `RuntimeSchoolSettings.Current`, so console callers are unchanged.

> **The layout is not the writer.** `UnireaScheduleLayout` computes the whole model — sheet order and names, which room owns which column, what each cell reads, the row kinds, the column widths and where the bordered box starts and ends — as plain text plus presentation hints (`UnireaLayoutSheet` / `UnireaLayoutRow` / `UnireaRowKind`, every row padded to the sheet width). `UnireaScheduleExporter` only styles that into a workbook, and `UnireaCsvExporter` (§ 2.4) only serialises it. **Change the layout in one place and both follow**; a fix applied to a writer instead will make them disagree. It takes its `SchoolSettings` as a constructor argument, so a caller that already holds the right settings needn't touch `RuntimeSchoolSettings` — the exporter still reads that static at construction time, as before.

- **Class day sheets are room-centric** — one column per room: a `SALA` row of room numbers, the morning class names, the morning block's period rows, a gap row, the afternoon block, afternoon class names, and a mirrored bottom `SALA` row. Cells show distinct subject codes joined by `" / "` — **with the room stuck onto the code when the lesson is not in the column's room**: `IST` in the class's own room, `ISTsport` for the hour it spends in `sport`. The grid is keyed by class, so an hour held elsewhere would otherwise be indistinguishable from one held in the column's room. The marking reads **the room the hour was actually placed in** — `ClassroomHelper.GetOccupiedRooms(TimeSlot)`, i.e. the room the solver stamped on the slot — so an assignment the workbook gives no room marks nothing rather than printing the synthetic `"Room …"` label. ⚠️ It used to read the assignment's whole `Sali` list instead, which marked *every* hour of a two-room row with the other room: chemistry listed as `"30, labC"` printed `CHIlabC` for the hours held in room 30 as well as the lab ones, so the suffix said "this subject is sometimes in the lab" (a catalog fact) where the cell is asking "is **this hour** somewhere else". An hour whose stamp does not resolve to a single declared room — a schedule saved before the solver stamped one concrete choice — still lists every room it could be in (`FR14 / FR16`), which is what `GetOccupiedRooms` answers for every other caller too. **A room id is a string, never a number** — `sport`, `L2` and `25` are all just names, and nothing parses or sorts them numerically. Below the grid, an `Obs:` note still lists German-group rooms that differ from the class home room (`"Grupele de germana la sala 12, 27"`).
- **Each block's hours are read off the schedule** (`GetShiftPeriodRange`), not off the shift's configured start hour. A block spans the periods that shift's classes actually occupy across the week (so the five day sheets stay row-comparable), falling back to the whole school day when a shift has nothing placed yet. An afternoon class that has to begin at 09:30 simply makes the lower block start at 09:30, which a fixed boundary could not say. When blocked hours are being marked they widen the range too — an `X` past the last lesson needs a row to sit in — which is why the CSV export, where a block is an empty cell, does not widen it.
- `BuildClassColumns` computes each class's home room from the *scheduled* `Classroom` values (most frequent) and pairs each morning class with an afternoon class sharing that room; unmatched afternoon classes get their own column.
- **A class with no hours placed yet falls back to the catalog**: `ComputeHomeRooms` counts its assignments' `PreferredClassroom` (the `Sali` column) instead. That is the same string `ClassroomHelper.ResolveLabel` stamps on a `TimeSlot` once the hour *is* placed, so the column a class gets while empty is the column it keeps. Without the fallback every hourless class collapsed into a single blank room and lost its pairing — a morning class never met the afternoon class it shares a room with, and both sat out of line with the rest of the grid. A scheduled room always wins over the catalog one.
- **Teacher day sheets**: `Id | Profesor |` + one column per clock hour of the **whole school day** (`StartingHour`..`LastStartingHour`); cells = space-joined class names taught at that hour. **The `Id` column is the teacher's own identifier** (`Teacher.ExternalId`, blank when they have none) — printed verbatim, and the id the rows are sorted by, so a reader finds a teacher by the code the school knows them by. It used to be a bare row counter headed `Nr.`/`No.`; `Translations.TeacherExternalIdHeader` heads it and reads `Id` in both languages. **The rows are ordered by `Teacher.ByExternalIdThenName`** — the school's own number first, the name within one number — the same order the web app lists teachers in; it used to be the domain id, i.e. whatever order the catalog was built in. This used to span only the range the schedule happened to use, which on a half-built timetable printed a grid a few hours wide. The roster is the teachers appearing in the schedule **plus any teacher with a blocked hour**, so a fully-blocked teacher still gets a row.
- **A blocked hour prints its own reason, or nothing at all.** A `Show` block fills its cell with the block's `Reason` — the description standing in for a lesson name — and a `NoShow` block leaves the cell empty ([FIXED_HOURS.md § 5.4](FIXED_HOURS.md#54-two-kinds-of-block-shown-and-hidden)). Both the class grid and the teacher grid follow it. This replaced an `X` marker plus a `Blocat: 9A 12:00 (Consiliu profesoral)` line in the `Obs:` block; the reason is in the cell now, so those lines are gone and `Obs:` is printed only when it has something to hold.

> **Time labels follow the day's start time, to the minute** (`settings.FormatClockHour`): one period axis for every class — a shift moves only which part of it a class uses — means every row of every sheet carries one honest time, with no bare-hour fallback for rows two shift origins would have disagreed about. The **OrarFix** workbook is the exception — its `7:00`-style labels are parsed back on read, so they stay on whole hours (`OrarFixLayout`).

### 2.4 "Orar Unirea" as CSV — `UnireaCsvExporter`

The same ten sheets from the same `UnireaScheduleLayout`, with the styling dropped. CSV has no notion of sheets, so **each one becomes its own file** — `BuildFiles` returns `Clase LUNI.csv … Profesori VINERI.csv` in workbook order, and `BuildZip` bundles them into one `Orar_Unirea_{yyyyMMdd_HHmmss}.zip` a browser can save. Sheet and day names follow the export **language of the settings passed in**, exactly as the workbook's do.

- **Blocked hours follow the block's own `Show`/`NoShow` kind, exactly as the workbook does** — this format has no say in it any more. With the default `NoShow` a blocked hour reads exactly like a free one, which is what this export always did; a `Show` block prints its reason here too.
- Lines are CRLF, fields are RFC 4180-quoted only where they need it, and **every line carries the same field count** (title and note rows are padded), so the file stays a rectangle a CSV reader can take.
- Files are **UTF-8 with a BOM** — without it Excel opens them in the system codepage and mangles the diacritics in Romanian teacher names. The BOM comes from a `StreamWriter`; `Encoding.GetBytes` never emits a preamble on its own.
- **File names keep the day number the worksheets dropped** — `$"{sheet.DayNumber}_{sheet.Name}.csv"`, so the zip holds `1_Elevi_Luni.csv` … `5_Profesori_Vineri.csv`. A zip or folder listing is read in name order and `Luni`…`Vineri` do not sort chronologically; the two series are numbered independently, so a listing reads `1_Elevi_Luni, 1_Profesori_Luni, 2_Elevi_Marti, …` — by weekday, with a day's two files together.
- Reached from the web app's Schedule page (`GET /api/schedule/export/unirea-csv`, see [WEB_APP.md § 8](WEB_APP.md#8-the-schedule-editor-scheduleviewrazor)). The console does not offer it.

> **The Schedule page downloads the real workbook** (`GET /api/schedule/export/unirea-xlsx` → `UnireaScheduleExporter.BuildWorkbook`, the twin of `BuildZip`: the styled sheets as bytes, no temporary file) — and **only** that one now: the CSV button is unlisted while its endpoint stays live. Reach for the workbook unless something downstream wants plain text — **the centring, the merges and the grid borders cannot survive CSV**, which has no styling at all, and Excel opening a CSV left-aligns text while right-aligning numbers.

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
| `Algorithm/Import/ExcelScheduleDataSchema.cs` | Where things are in the input workbook — sheet names, header labels, header/data rows — shared by the importer and the writer so they cannot drift |
| `Algorithm/Import/ExcelScheduleDataImporter.cs` | What the columns mean: `FindRoomsColumn` header sniffing, all derivation rules, coverage warnings |
| `Algorithm/Import/ExcelScheduleDataWorkbookWriter.cs` | The importer's inverse: a catalog written back out in the same schema for a round trip through Excel (§ 1.4); `SuggestedFileName` |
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
- [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md) — what the grouping labels do inside the model
