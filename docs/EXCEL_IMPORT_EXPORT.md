# Excel Import & Export

> **Purpose**: The input workbook schema (`Date_Reale.xlsx`) and every derivation rule the importer applies — including how the FR/GER language groups get their grouping labels — plus the two export formats, the batch exporter, and EPPlus licensing. Code lives in `ProiectOrarV2/Algorithm/Import/` and the `Schedule*Exporter*` files.

---

## 1. Import — the `Date_Reale.xlsx` schema

### 1.1 Reader infrastructure

`ExcelScheduleDataReader` is a pure, format-agnostic EPPlus reader: it walks every worksheet's used range and records only **non-blank trimmed cell text** into snapshot DTOs (`ExcelWorkbookSnapshot` → `ExcelWorksheetSnapshot` → `ExcelCellSnapshot`). All schema knowledge lives in `ExcelScheduleDataImporter`.

Two CLI helpers use the raw reader: `--inspect-excel <path>` (dump used ranges + first rows) and `--analyze-excel-data <path>` (import + print counts and warnings).

### 1.2 The two required sheets

Both sheets are required (`InvalidOperationException` otherwise). Header labels sit in **row 4**; data rows are read from **row ≥ 5**. Rows with blank keys or non-positive hours are dropped.

**`Clase - rezumat`** ("Classes summary"):

| Col | Header | Meaning |
|---|---|---|
| A | `Clasa` | Class name (`5A` … `12F`) |
| B | `Materie` | Subject **code** (`MAT`, `ROM`, `FR/GER`, …) |
| C | `Ore_pe_saptamana` | Hours per week |
| D | `Sali` | Room list, e.g. `"15, 21"` |

**`Profesori - rezumat`** ("Teachers summary"):

| Col | Header | Meaning |
|---|---|---|
| A | `Profesor` | Teacher name (uppercase Romanian, with diacritics) |
| B | `Clasa` | Class name |
| C | `Materie` | Subject code |
| D | `Ore_pe_saptamana` | Hours per week |

### 1.3 Derivation rules

- **Classes**: union of class names from both sheets, ordered by numeric grade then name. `Profile = "Import Excel"`, `MaxHoursPerDay = 8`, and the shift rule: **grades 5–8 and 11–12 are morning; grades 9–10 are afternoon**.
- **Subjects**: `Name` = the raw code. `MaxHoursPerDay = max(1, ceil(maxWeeklyAcrossClasses / 5))`, with `EDF` (sport) floored at 2 and the only `MinConsecutiveHours = 2`; `PreferDistributedSchedule = (MinConsecutiveHours == 1)`.
- **Teachers**: distinct names from the teacher sheet, alphabetical, sequential ids. (Teacher restrictions are *not* importable — see the context doc.)
- **ClassSubjects**: one per teacher-summary row — a subject taught to one class by two teachers yields two assignments. `PreferredClassroom` = comma-joined distinct `Sali` for that (class, subject).
- **Parallel splits (`IsParallelSplit`)** — only for combined codes containing `/` (`FR/GER`, `MUZ/DES`): requires more than one teacher row and `sum(teacherHours) > classHours && max(teacherHours) == classHours`. The load-bearing comment: single-code subjects (MAT/INF/IST/ROM…) never run two teachers in parallel — a second teacher there is an extra assignment occupying its own hour.
- **Language groups (`GetLanguageGroup`)** — for `FR`, `GER`, `FR/GER`: classes are split into two chunks per grade by section (chunk 1 ends at `B` for grade 9, `C` for 10, `D` for 11–12) and each assignment gets the full label set that drives co-placement and conflict exemptions:
  - `SynchronizedScheduleGroupId = "LANG_SYNC_{grade}_{chunk}_{hours}H"` (forces same-time placement)
  - `SharedLessonGroupId = "LANG_SHARED_T{teacherId}_{grade}_{chunk}_{hours}H"` (one teacher booking)
  - `ParallelGroupId = "LANG_CLASS_{className}"` (one class cell holds both groups)
  - `DisplayAlias = "Limba moderna 2"`
- **Consistency warnings** (`AddConsistencyWarnings`): class-summary hours vs teacher-summary hours per (class, subject) → warnings like `"9A - MAT: class summary has 4h, teacher summary has 5h."`, surfaced as `GetData.ImportWarnings` (shown by the console and the web Generate page — the web app copies them onto the profile's run state at import time, because generation never re-reads the workbook; see [WEB_APP.md § 4](WEB_APP.md#4-run-state-schedule-storage--snapshots-dataprofilerunstatecs)).

> Note: `Date_Reale_Expired.xlsx` / `Date_Reale_Expired2.xlsx` at the repo root are older snapshots of the same format, kept for reference.

---

## 2. Export

### 2.1 The contract

`IScheduleExporter.ExportToExcel(Schedule, List<Class>, string? filePath = null)`; `ScheduleExporterFactory.Create(ExcelFormat)` → `OrarUnirea → UnireaScheduleExporter`, else `ScheduleExporter`. Both exporters read `RuntimeSchoolSettings.Current` at construction (clock hours, language) and share `ResolveOutputFilePath`:

> ⚠️ **The default output folder is hardcoded**: `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` (in `ScheduleExporter`, `UnireaScheduleExporter` *and* `ScheduleExportBatch`). Pass an explicit path, or fix this before running on another machine. (The console's closing message claiming the file is "on your Desktop" is wrong for the same reason.)

### 2.2 Legacy format — `ScheduleExporter`

1. **Overview sheet** (`Prezentare`/`Overview`) — title, timestamp, green/red validity status, statistics (total classes, scheduled lessons, **`TotalScore` and `HardSubjectLatePenalty` from the grader**, active teachers), then the full `GetConflicts()` list in red or "No conflicts found!".
2. **One sheet per class** (`Clasa 9A`) — track/shift line, localized day-name headers, rows labelled via `settings.FormatPeriodRange(class, period)` so they follow the shift's start time to the minute (`07:30-08:30` when that shift begins at 07:30), cells = `Subject⏎Teacher⏎Sala Room` (parallel lessons stacked), pastel background per subject.
3. **Teachers sheet** — per teacher a name banner and `Zi | Ora | Clasa | Materie` rows ordered by day then **clock hour** (deliberately, because period order misorders mixed-shift teachers).

Cosmetic notes: subject colors are indexed by `name.GetHashCode() % 8` — **not stable across runs** (string hashing is randomized in .NET); some intended ✓/✗ glyphs render as `?`.

### 2.3 "Orar Unirea" format — `UnireaScheduleExporter`

Ten sheets: `Clase LUNI…VINERI` then `Profesori LUNI…VINERI`.

- **Class day sheets are room-centric** — one column per room: a `SALA` row of room numbers, the morning class names, morning period rows (labels `StartingHourMorning + period`), a gap row, the afternoon block (labels `StartingHourAfternoon + period`), afternoon class names, and a mirrored bottom `SALA` row. Cells show distinct subject codes joined by `" / "`. Below the grid, an `Obs:` note lists German-group rooms that differ from the class home room (`"Grupele de germana la sala 12, 27"`).
- `BuildClassColumns` computes each class's home room from the *scheduled* `Classroom` values (most frequent) and pairs each morning class with an afternoon class sharing that room; unmatched afternoon classes get their own column.
- **Teacher day sheets**: `Nr. | Profesor |` + one column per clock hour across the schedule's actual range; cells = space-joined class names taught at that hour; only teachers appearing in the schedule.

> **Time labels follow the shift start times, to the minute.** Each shift's own block on the per-day sheets is labelled with that shift's ringing minute; the cross-shift header row goes through `settings.FormatAxisHour`, which drops to a bare hour when the two shifts ring on different minutes, because one row there serves both. The **OrarFix** workbook is the exception — its `7:00`-style labels are parsed back on read, so they stay on whole hours (`OrarFixLayout`).

### 2.4 Batch export — `ScheduleExportBatch`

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
| `Algorithm/Import/ExcelScheduleDataImporter.cs` | The schema, all derivation rules, language groups, warnings |
| `Algorithm/Import/ExcelScheduleDataImportResult.cs` | Import result container |
| `Algorithm/ScheduleExporter.cs` | Legacy 3-part format |
| `Algorithm/UnireaScheduleExporter.cs` | Room-centric per-day format |
| `Algorithm/ScheduleExporterFactory.cs` / `IScheduleExporter.cs` | Format selection |
| `Algorithm/ScheduleExportBatch.cs` | Timestamped run folder, `Schedule_NN.xlsx` |
| `Algorithm/Localization/*` | Export label tables (ro/en) |

## See also

- [SCHEDULEMAKER_CONTEXT.md](SCHEDULEMAKER_CONTEXT.md) — domain model the import feeds; glossary of the Romanian terms and subject codes
- [FIXED_HOURS.md](FIXED_HOURS.md) — the other workbook format (OrarFix)
- [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) — what the grouping labels do inside the engines
