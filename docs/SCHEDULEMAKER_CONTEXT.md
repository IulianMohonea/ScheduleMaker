# ScheduleMaker Project Context

> **Purpose**: This document provides comprehensive context for understanding ScheduleMaker's domain, architecture, and implementation patterns — enough to work on any part of the codebase without re-deriving it from the source. Start here for broad understanding; per-feature docs are linked from [README.md](README.md).

---

## 1. Product Overview

### 1.1 What is ScheduleMaker?

**ScheduleMaker** generates weekly timetables ("orar" in Romanian) for a Romanian high school: given classes, teachers, subjects, weekly-hour requirements and teacher restrictions, it produces a Monday–Friday schedule with no class or teacher double-bookings, exact weekly hours per assignment, balanced daily loads, and no holes in a class's day — then grades candidate schedules and exports the best ones to Excel.

The real dataset is **Colegiul Național Unirea**-shaped: grades 5–12, two waves of classes sharing the same classrooms across one 07:30–18:30 day, split second-language groups (French/German), and pinned "fixed hours" (OrarFix).

### 1.2 The two applications

| Project | Role |
|---|---|
| **`ProiectOrarV2`** (console, .NET 8) | The scheduling engine **and** a CLI front end. Everything under `ProiectOrarV2/Algorithm/` is effectively a domain/algorithm library; `Program.cs` + `Examples/ScheduleExample.cs` are the interactive console app plus a set of `--verify-*` self-test modes. |
| **`ScheduleMaker.Web`** (Blazor Server, .NET 8) | A browser UI over the same engine (direct `ProjectReference`, no DTO layer): profile-based data management in SQLite, a drag-and-drop schedule editor, snapshots, and portable profile files. See [WEB_APP.md](WEB_APP.md). |

Both live in `ProiectOrarV2.sln`.

### 1.3 What "generate" means end to end

```
Input (Date_Reale.xlsx | hardcoded sample | web profile)
    → GetData (Classes, Teachers, Subjects, ClassSubjects)
    → optional FixedScheduleReader (OrarFix pins) + manual pins from the web editor
    → ScheduleAlgorithmFactory → engine (Legacy early-first search | Google OR-Tools CP-SAT)
    → engine.GenerateBestMany(ScheduleExportCount=10, ScheduleCandidatePoolSize=15)
    → Schedule.GetConflicts() validation + ScheduleGrader scoring
    → ScheduleExportBatch → Excel files (Legacy or "Orar Unirea" format)
```

---

## 2. Domain Model

All models live in `ProiectOrarV2/Algorithm/Models/`. **The week is Monday–Friday everywhere** — hardcoded in at least six places (`ClassDailyLoadPlan.SchoolDays`, `SchedulingGrid.SchoolDays`, `Schedule.GetSchoolDays`, `TeacherRestrictionHelper`, `UnireaScheduleLayout.SchoolDays`, `ScheduleExporter.DaysInWeek`).

### 2.1 Core entities

#### Class
```
Class
├── Id: int
├── Name: string ("10A")
├── Profile: string (academic track, e.g. "Matematica-Informatica"; Excel import sets "Import Excel")
├── IsMorningShift: bool (default true)
├── MaxHoursPerDay: int? (NULL = no limit, the default and what Excel import sets; § 2.2.1)
├── BlockedSlots: List<ClassBlockedSlot>  ← expressed in PERIOD indices (note the asymmetry with Teacher)
└── ClassSubjects: List<ClassSubject>
```

`ClassBlockedSlot` = one period this class may not be taught in, whatever the subject: `Day`,
`Period` (class-local index), `Reason?`. Set by hand from the web schedule editor; **HARD under both
engines**, enforced through `TeacherRestrictionHelper.GetClassBlockViolation`. See
[FIXED_HOURS.md § 5](FIXED_HOURS.md#5-blocked-hours--the-inverse-of-a-pin).

#### Subject
```
Subject
├── Id: int
├── Name: string (full Romanian name in sample data; a CODE like "MAT" from Excel import)
├── MaxHoursPerDay: int? (NULL = no limit, the default and what Excel import sets; § 2.2.1)
├── MinConsecutiveHours: int (default 1; drives block length, e.g. 2 for EDF/sport)
└── PreferDistributedSchedule: bool (informational only — read nowhere but console printing)
```

#### Teacher
```
Teacher
├── Id: int
├── Name: string
├── IsLocked: bool (printed only)
├── UnavailableDays: List<DayOfWeek>
├── UnavailableHours: List<int>        ← PERIOD indices, not clock hours
├── Restrictions: List<TeacherRestriction>  ← expressed in CLOCK hours (note the asymmetry)
└── ClassSubjects: List<ClassSubject>
```

`TeacherRestriction` = one blocked window: `Day`, `StartClockHour?`, `EndClockHourExclusive?`, `Reason?`; both bounds null = whole day. Authored via `TeacherRestrictionHelper.NoTeachingIn(day)` / `NoTeachingIn(day, 8, 12)`, or `NoTeachingAt(day, 12)` for the single hour the web editor's "block this hour" writes — that one alone leaves a blank `Reason` blank instead of substituting a generated sentence, because the reason is the user's own optional note.

#### ClassSubject (the junction, and the search unit)
```
ClassSubject
├── Id, ClassId/Class, SubjectId/Subject, TeacherId/Teacher
├── NumberOfHoursPerWeek: int
├── ParallelGroupId: string?              ← see § 2.3
├── SharedLessonGroupId: string?          ← see § 2.3
├── SynchronizedScheduleGroupId: string?  ← see § 2.3
├── DisplayAlias: string? ("Limba moderna 2")
├── PreferredClassroom: string? (comma-joined room list from Excel "Sali") — the rooms this
│                                lesson OCCUPIES; see § 2.5
└── ScheduledHours: int (+ IsFullyScheduled) — MUTABLE search state on a shared domain object
```

> ⚠️ `ScheduledHours` is mutated in place by the legacy search (`Place`/`Undo`/`ResetScheduledHours`), making a `GetData` graph non-reentrant across engines/threads. The OR-Tools engine never touches it.

#### TimeSlot
```
TimeSlot
├── Id, ClassId/Class, ClassSubjectId/ClassSubject
├── Day: DayOfWeek
├── Hour: int   ← zero-based CLASS-LOCAL PERIOD INDEX (0 = the class's first lesson)
└── Classroom: string   ← DISPLAY/export stamp (`ClassroomHelper.ResolveLabel`), never the
                            occupancy fact — that is read off the assignment; see § 2.5
```

#### Schedule
```
Schedule
├── TimeSlots: List<TimeSlot>
├── RequiredClassSubjects: List<ClassSubject> (so a zero-scheduled subject is still caught)
├── GenerationErrors: List<string>
├── CreatedAt, IsValid
└── Score: int (default int.MaxValue; the engines set it to the CONFLICT COUNT — not the grader score)
```

### 2.2 The school day — one timeline with fixed ends

- **`TimeSlot.Hour` is a 0-based period index.** Period 0 is the day's first lesson.
- **Clock hour** = `SchoolSettings.GetClockHour(class, period)` = `StartingHour + period`. **Every class shares the same first hour**, so the two axes differ by a constant and comparing either is equivalent.
- **The day's ends are hardcoded in `UnireaSettings.json`**: `StartingHour` 7 + `StartingMinute` 30 (07:30) and `LastStartingHour` 18 — nothing may start after 18:30. `PeriodsPerDay` = `LastStartingHour − StartingHour + 1` = **12**, and it is the hard bound on every class's day.
- `Teacher.UnavailableHours` are **periods**; `Teacher.Restrictions` are **clock hours**; `Class.BlockedSlots` are **periods**. Each still says what it means — a restriction belongs to no class, so a clock hour is the only thing it can be stated in — and `GetClockHour` remains the only conversion.
- **Wall-clock labels are a separate, purely cosmetic timeline.** `StartingMinute` lets the day ring at :30, and the `Format*` helpers turn a period into `07:30-08:30`. They feed **no constraint**: the minute offset moves every period equally, so it cannot change which placements are legal.

> **This used to be two timelines, and that was the codebase's most load-bearing convention.** A morning shift started at 07:00 and an afternoon one at 11:00, so the same period index was a different time for different classes: class-level checks compared periods while **teacher-level checks had to compare clock hours**, and code that compared raw `Hour` across shifts was subtly wrong for any teacher working both. That split is gone — one first hour for everyone — which is why `TimeSlot.ConflictsWith`, `ScheduleExtensions.WouldCreateConflict` and `TeacherScheduleHoleScorer` (§ 12) are no longer wrong to compare periods directly.
>
> **Why it went:** the school has classes that must start at 09:30 despite being afternoon classes, and a configured shift start hour cannot express that. `Class.IsMorningShift` survives as a **label** — it groups the printed Unirea sheets and comes off the grade rule at import — but it decides nothing about when a class is taught. Under OR-Tools every class now gets the floating day start that used to be the afternoon-only rule, and which classes end up late is decided by the shared classrooms.

### 2.2.1 Daily hour limits are optional

`Class.MaxHoursPerDay` and `Subject.MaxHoursPerDay` are **`int?`, null by default = no limit**. Null means the school day above is the only bound; a number narrows both the cap and the scheduling window. The Excel importer sets **neither** — it states what is taught and how much, not how it must be spread. `Subject.MinConsecutiveHours` is unaffected (it is a shape, not a limit), so EDF still asks for its double hour.

> ⚠️ **A nullable limit compiles into a silent no-op if compared directly.** `count > subject.MaxHoursPerDay` is a *lifted* comparison: it is `false` whenever the limit is null, so a check written that way stops enforcing and stops complaining. Every enforcement site matches with `is int limit` instead — and `TeacherRestrictionHelper.ClassDailySlots` was the near-miss worth remembering, where `period < classEntity.MaxHoursPerDay` would have yielded **zero** available slots per class rather than a full day.

### 2.3 Grouping labels — three distinct semantics

These make the language-split ("FR/GER") and combined-lesson ("MUZ/DES") cases work; they are set only by the Excel importer:

| Label | Meaning | Enforced by |
|---|---|---|
| `ParallelGroupId` | Two assignments occupy **one timetable cell of the same class** (the class splits into two groups) | `GetConflicts` tolerates the class double-booking; OR-Tools counts the cell once via occupancy "units" |
| `SharedLessonGroupId` | Several class assignments are **one combined lesson** with the same teacher/room | `GetConflicts` tolerates the teacher double-booking **and the shared classroom**; capacity checks count the group once |
| `SynchronizedScheduleGroupId` | "Place all of these at the same time" | **The only label `ScheduleBlockFactory` groups on** — it is what actually forces co-placement. Mismatched weekly hours inside a group throw. |

### 2.4 Validation — `Schedule.GetConflicts`

The single validation authority (used by both engines and the web app). Checks: teacher double-booking (by **clock hour**, exempting shared-lesson groups), class double-booking (by period, exempting parallel groups), **classroom double-booking** (by clock hour — see § 2.5), exact weekly hours per required assignment, subject daily limit, class daily limit (distinct cells, so a parallel split counts once), and teacher restrictions — which, since `TeacherRestrictionHelper.GetRestrictionViolation` checks the
class's `BlockedSlots` first, also covers a lesson sitting on a blocked class period. Sets `IsValid`
as a side effect.

Two `internal` extras used by the engines: `GetDailyLoadConflicts` (actual vs planned hours per class/day) and `GetClassScheduleHoleConflicts` (lessons must form **one contiguous run** — which need *not* start at period 0, so a class may begin late while another still holds the shared room).

> ⚠️ The parameterless `GetConflicts()` reads the global `RuntimeSchoolSettings.Current` — validation results depend on ambient state.

### 2.5 Classrooms — a booked resource, `ClassroomHelper`

A classroom is the third resource a lesson consumes, after the class and the teacher, and
`Algorithm/Classrooms/ClassroomHelper.cs` is its single authority — the room twin of
`TeacherRestrictionHelper`. Both engines, `Schedule.GetConflicts` and the web editor's `CanPlace` ask
it, so they cannot disagree.

- **Which rooms a lesson occupies** = every room in its `ClassSubject.PreferredClassroom` list
  (`GetOccupiedRooms`). A room list is a conjunction, not a choice: `"14, 16"` is a lesson whose
  groups run in both rooms at once. A lesson the catalog gives **no** room occupies **nothing** — the
  synthetic `"Room …"` labels `ResolveLabel` prints are display only, and treating one as a claim
  would refuse placements over a room nobody named.
- **Rooms are booked on the clock timeline**, like teachers and unlike classes: a room belongs to no
  class, so one class's period index means nothing to it. (With one shared first hour the two axes
  differ only by `StartingHour` — see § 2.2.)
- **Who may share a room at one hour**: lessons of the same class (its parallel groups are one
  timetable cell) and the classes of one combined lesson (`SharedLessonGroupId` *means* same teacher,
  same room). Anything else in the same room at the same clock hour is a conflict.
- `TimeSlot.Classroom` is the **display/export stamp** of the same fact (`ResolveLabel`), written by
  the legacy engine, the OR-Tools reader and the web editor's `Place` alike. Occupancy never reads
  it, so the rule also answers for a lesson that is only being *considered* for a cell — which is
  what the editor's red shading asks about.

---

## 3. Technical Architecture

### 3.1 Solution structure

```
ScheduleMaker/
├── ProiectOrarV2.sln
├── Date_Reale.xlsx              ← the real input workbook (+ *_Expired*.xlsx older snapshots)
├── OrarFix.xlsx / OrarFix_Example.xlsx ← fixed-hours workbooks
├── docs/                        ← this documentation
├── ProiectOrarV2/
│   ├── Program.cs               ← CLI entry: interactive flow + --verify-* modes
│   ├── UnireaSettings.json      ← the Unirea settings profile (copied to output)
│   ├── Algorithm/
│   │   ├── Models/              ← domain model (§ 2)
│   │   ├── Import/              ← Excel reader/snapshots + Date_Reale importer
│   │   ├── Settings/            ← SchoolSettings, profiles, selectors, DataPathResolver
│   │   ├── ConstraintScheduling/ ← Legacy early-first search engine
│   │   ├── OrToolsScheduling/   ← Google OR-Tools CP-SAT engine
│   │   ├── FixedSchedule/       ← OrarFix pins (reader, template writer, selector)
│   │   ├── ScheduleGrading/     ← grader + scorers
│   │   ├── ScheduleSelection/   ← candidate selector (currently unused)
│   │   ├── TeacherRestrictions/ ← TeacherRestrictionHelper
│   │   ├── Localization/        ← ro/en label tables for exports
│   │   ├── GetData.cs           ← data source (hardcoded | Excel | CSV=throws)
│   │   ├── ScheduleGenerator.cs ← facade
│   │   ├── Schedule*Exporter*.cs / ScheduleExportBatch.cs
│   │   └── I*.cs / *Factory.cs
│   └── Examples/ScheduleExample.cs ← the real console workflow (despite the folder name)
└── ScheduleMaker.Web/           ← Blazor Server UI (see WEB_APP.md)
```

### 3.2 Technology stack

| Component | Technology | Notes |
|---|---|---|
| Runtime | .NET 8 (`net8.0`), nullable + implicit usings | |
| Excel | **EPPlus 5.8.14** | Last major version under the Polyform Noncommercial license; `ExcelPackage.LicenseContext = LicenseContext.NonCommercial` is set in 5+ places. `epplus.json` in the project folder is empty and unused. |
| Solver | **Google.OrTools 9.15.6755** | CP-SAT; pulls native runtime assets |
| Web | Blazor Server (classic `AddServerSideBlazor`) | |
| Persistence (web) | EF Core 8 + SQLite | `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`, `EnsureCreated()` — no migrations |

### 3.3 Global mutable state

Two static holders configure the whole pipeline; several classes read them **at construction time**, so assignment order in `Program.cs` matters:

```csharp
RuntimeSchoolSettings.Current          // SchoolSettings (the active settings)
RuntimeSchoolSettings.CurrentProfile   // SettingsProfile (names the export folder)
RuntimeSchoolSettings.CurrentAlgorithm // AlgorithmChoice
RuntimeSchoolSettings.CurrentExcelFormat // ExcelFormat

ScheduleGradingSettings.*              // grading knobs (§ 5.3)
```

Read by `Schedule.GetConflicts`, both exporters' constructors, `EarlyFirstScheduleAlgorithm`'s field initializer, `OrToolsScheduleAlgorithm`, `ScheduleExample`, and the web's `ScheduleGenerationService`. This is why the web app is single-user by design and concurrent generations would race.

---

## 4. Data Input

### 4.1 `GetData` — the three sources

`new GetData(string? path)`:

- `.xlsx`/`.xlsm`/`.xls` → the `Date_Reale.xlsx` importer (see [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) for the full schema and derivation rules).
- Any other non-empty path → `ReadFromCSV`, which **throws `NotSupportedException`** — CSV import was never implemented.
- `null`/empty → **hardcoded sample data**: 24 Romanian subjects, 60 teachers (a couple with restrictions, more kept commented out as knobs), 24 classes (grades 9–12 × sections A–F, `MaxHoursPerDay = 7`, morning **label** = grade 9 or 12 or section ≤ C), and a per-track curriculum builder where sections D/F take German and the rest French. It is the one dataset that still sets daily hour limits — hand-authored, and so a live exercise of the optional path (§ 2.2.1).

Exposes `Classes`, `Teachers`, `Subjects`, `ClassSubjects`, `SourceWorkbook`, `ImportWarnings`.

### 4.2 Teacher restrictions have no import path

Restrictions exist only as hardcoded C# in `GetData.LoadTeachers()` or via the web app's database — there is no Excel/JSON import for them.

---

## 5. Schedule Generation

### 5.1 Orchestration

- `IScheduleAlgorithm` — `Generate`, `GenerateMany(n)`, `GenerateBestMany(n, candidatePoolSize)`.
- `ScheduleAlgorithmFactory.Create(AlgorithmChoice)` — `Google → OrToolsScheduleAlgorithm`, else `EarlyFirstScheduleAlgorithm`.
- `ScheduleGenerator` — thin facade over `GetData` + an engine, with all-classes / one-class / class-set variants. The per-class overloads pass the full `ClassSubjects` list; the engines filter by selected class ids.

### 5.2 The two engines

Documented in depth in [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md). In one line each:

- **Legacy (early-first search)** — MRV depth-first search with chronological backtracking over `ScheduleBlock`s on an earliest-slot-first grid; hard constraints live in `SchedulePlacementContext.CanPlace` (class, teacher **and classroom** occupancy); budget 10 M visited states. The "no holes" rule is **validated post-hoc, not enforced during search** (the enforcement is commented out), and its randomization is effectively inert.
- **Google (OR-Tools CP-SAT)** — block-start boolean variables, structural constraints for everything (exactly-once, occupancy units, exact daily load, a floating contiguous day start **for every class**, shared-classroom timeline — home rooms *and* the labs/language rooms lessons declare, teacher timeline), an objective (teacher gaps + hard-subject-late + late day start), 30 s × 8 workers per solve, no-good cuts between solves. The only engine that honours **HARD fixed pins**.

### 5.3 Grading and selection

`ScheduleGrader` → `ScheduleGrade.TotalScore = TeacherScheduleHoleCount + HardSubjectLatePenalty` (lower is better). Knobs in `ScheduleGradingSettings` (mutable statics): `HardSubjectNameParts = {"Matematica", "Romana"}`, `HardSubjectLateStartHour = 4` (**a period index despite the name**), `HardSubjectLatePenaltyPerPeriod = 1`, `AfternoonLateStartPenaltyPerPeriod = 10` (used only inside the CP-SAT objective).

> ⚠️ Imported Unirea data uses subject **codes** (`MAT`, `ROM`), which never contain `"Matematica"`/`"Romana"` — so the hard-subject-late term is **always 0 for real data** and only fires on the hardcoded sample dataset.

Note the two different numbers: `Schedule.Score` = conflict count (validity), `ScheduleGrade.TotalScore` = quality. The exporter's overview sheet shows the latter. `ScheduleSelection/ScheduleCandidateSelector` implements best-N selection but is **referenced nowhere** — the legacy engine inlines the logic and CP-SAT relies on its objective.

### 5.4 Fixed hours

OrarFix workbooks and web-editor manual placements become `FixedAssignment` HARD pins — **enforced only by the OR-Tools engine**. See [FIXED_HOURS.md](FIXED_HOURS.md).

---

## 6. Settings & Configuration

### 6.1 `SchoolSettings` (JSON-deserializable POCO)

```csharp
StartingHour = 7;  StartingMinute = 30;   // 07:30; the minute is label-only, see § 2.2
LastStartingHour = 18;                    // nothing starts after 18:30
// PeriodsPerDay => LastStartingHour - StartingHour + 1  (12) — derived, not stored
Language = "ro-RO";                       // EXPORT labels, not the UI — see § 10
ScheduleExportCount = 10;  ScheduleCandidatePoolSize = 15;
DataExcelPath = null;      OrarFixExcelPath = null;
```

Label helpers (**no constraint reads these**): `FormatTime(hour, minute)`, `FormatClockHour(clockHour)` and `FormatPeriodStart/Range(class, period)`. One first hour for everyone means one honest label per row of the shared axis, so there is no bare-hour fallback any more (`ShiftMinutesAligned` / `FormatAxisHour` / `FormatClassClockHour` are gone, as is `ScheduleView.ShiftCovers`, which existed only to work out which shift a row belonged to). `OrarFixLayout.FormatClockHour` is deliberately **not** routed through these: its labels are parsed back, so they stay on whole hours.

Key methods: `GetStartingHour(class)` (the same hour for every class — it keeps the parameter because a class is still what is being asked about), `GetClockHour(class, period)`, and `GetScheduleWindowPeriods(class)` = `MaxHoursPerDay ?? PeriodsPerDay`, **clamped to `PeriodsPerDay`** so no per-class limit can reach past 18:30.

> Both engines bound by `GetScheduleWindowPeriods` now — the legacy grid and the pre-flight capacity checks included, which used to bound by `MaxHoursPerDay` directly and so could not see the wider afternoon window. `SchedulingGrid` and `ClassDailyLoadPlan` take `SchoolSettings` for exactly this reason.

### 6.2 Profiles and selectors

`SettingsProfile` enum: `DefaultSettings = 1` (in-code defaults), `UnireaSettings = 2` → `UnireaSettings.json`:

```json
{ "StartingHour": 7, "StartingMinute": 30, "LastStartingHour": 18, "Language": "ro-RO",
  "ScheduleExportCount": 10, "ScheduleCandidatePoolSize": 15, "DataExcelPath": "Date_Reale.xlsx" }
```

**This file is where the school day is stated** — 07:30 to 18:30 — and it is not editable from the web app. The in-code defaults match it, so `DefaultSettings` describes the same day and the two presets now differ only in workbook path and candidate counts (both are Romanian: the in-code default changed from `en-US`, since nothing in the app offers a choice and the sheets are printed for a Romanian school). A stored profile written by an older build carries the dropped `StartingHour*Morning`/`*Afternoon` keys; they deserialise to nothing and the defaults above apply.

`SettingsSelector` / `AlgorithmSelector` / `ExcelFormatSelector` / `OrarFixSelector` are copy-paste console-prompt siblings, each defaulting to option 1 on empty/redirected stdin.

### 6.3 `DataPathResolver`

Relative paths are resolved by walking **upward** from the current directory and then from `AppContext.BaseDirectory`, checking each ancestor — this is why `"Date_Reale.xlsx"` resolves from `bin/Debug/net8.0` up to the repo root, and why a stray copy higher in the tree can win.

---

## 7. Console Application

### 7.1 Interactive flow (default)

Four numbered prompts (settings profile → algorithm → Excel format → fixed schedule), then `ScheduleExample.DemonstrateUsage`: load data → read OrarFix pins → print the dataset → generate best schedules → validate → print the best schedule and teacher-hole count → export the batch.

> Cosmetic gotcha: the final message claims the Excel file was created "on your Desktop" — output actually goes to the hardcoded `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` (§ 12.1).

### 7.2 CLI modes

| Flag | Behaviour |
|---|---|
| `--inspect-excel <path>` | Dump each sheet's used range and first rows as `A1=text` pairs |
| `--analyze-excel-data <path>` | Import and print counts, per-class hours, warnings |
| `--generate-orarfix [out]` | Write a blank OrarFix template from Unirea data |
| `--generate-orarfix-example [out]` | Same, plus 4 example pinned lessons |
| `--verify-orarfix-selftest` | End-to-end pin → solve → assert proof (`RESULT: PASS/FAIL`) |
| `--verify-language-groups` | Dump French/German slot placement on sample data |
| `--verify-full-generation` | One full generation on sample data + timing |
| `--verify-best-generation` | `GenerateBestMany` on the real workbook |
| `--verify-ortools-generation [n]` | OR-Tools generation (n defaults to 2) + grade |
| `--verify-unirea-export` | Generate once and export in the Unirea format to `%TEMP%` |
| `--data-excel <path>` | Override the data workbook (interactive path only) |

> The `--verify-*` modes mostly set `RuntimeSchoolSettings.Current` but not `CurrentProfile` — so export folder naming can say `DefaultSettings` even when Unirea settings are loaded.

> ⚠️ **Do not run the generation modes** (`--verify-full-generation`, `--verify-best-generation`, `--verify-ortools-generation`, `--verify-orarfix-selftest`, `--verify-language-groups`, `--verify-unirea-export`). They take far too long and almost always crash — a run that dies proves nothing about the change under test, and several of them write export files to the hardcoded output folder. `--inspect-excel` and `--analyze-excel-data` are the safe, fast ones. See § 11.

---

## 8. Web Application

See [WEB_APP.md](WEB_APP.md) — hosting, the SQLite profile store, run state & snapshots, portable profile files, the generation bridge (**it runs on a copy of the active profile's catalog — the imported-and-edited data — not on a workbook re-read from disk**), and the drag-and-drop editor.

## 9. Export

See [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) — the Legacy format (overview + per-class + teachers sheets), the room-centric "Orar Unirea" format (one sheet per day, computed by `UnireaScheduleLayout` and written either as a workbook or, from the web app's Schedule page, as one CSV per sheet in a zip), `ScheduleExportBatch`, and the hardcoded output folder.

## 10. Localization

`Algorithm/Localization/`: `Translations` (a settable property bag of ~33 export labels, English defaults in the POCO), `LocalizationProvider.Load(language)` → `RoTranslations`/`EnTranslations` (each `Instance` **constructs a new object per access** — not singletons). Romanian labels are deliberately diacritic-free (`Prezentare`, `Dupa-amiaza`). Day names come from a `CultureInfo`, not these tables — so day names are accented while labels are not.

**Romanian is the export language unless English is asked for.** `SchoolSettings.Language` defaults to `ro-RO`, and `LocalizationProvider` falls back to Romanian for an empty or unrecognised tag — only an explicit `en-*` selects `EnTranslations`. The provider owns both halves of that decision, so the labels and the day names cannot disagree:

- `LocalizationProvider.CultureFor(language)` — the culture the exporters read day names from (`ro-RO` when unset). Both exporters and `UnireaScheduleLayout` call it; the old `CultureInfo.GetCultureInfo(settings.Language ?? "en-US")` inline is what printed `Monday` for a profile that never chose a language.
- `LocalizationProvider.DayName(culture, day)` — the day name **capitalised**, because Romanian culture spells it `luni` and a sheet header reading `luni` looks like a typo. The Unirea format upper-cases its own day title (`LUNI`) and its sheet names were always fixed Romanian ASCII.
- A profile saved by an older build still carries `"en-US"` in its run-state blob; `ProfileRunState.Repaired()` drops it on load, so those exports come out Romanian too (see [WEB_APP.md § 4](WEB_APP.md#4-run-state--snapshots)).

## 11. Testing

**`ScheduleMaker.Tests` (xUnit) is the check to run:** `dotnet test ScheduleMaker.Tests/ScheduleMaker.Tests.csproj`, about ten seconds.

| File | What it pins down |
|---|---|
| `ExcelImportTests` | The two required sheets, header row 4 / data row 5, the rooms column found by header (so both the 3- and 4-column layouts import), shift **label** by grade, subject defaults (and that **no** daily limit is derived), parallel splits for `/`-codes only, the language chunk boundaries and label set, both coverage warnings |
| `ExcelReaderTests` | `ExcelScheduleDataReader` against a real .xlsx: non-blank trimmed cells, used range, addresses; `GetData`'s file entry point |
| `SchoolSettingsTests` | The one-timeline day and its fixed ends, the scheduling window with and without a per-class limit (never past the last hour), and that the ringing-minute label moves no constraint |
| `ScheduleConflictTests` | `Schedule.GetConflicts` — teacher clashes on the **clock** timeline, class clashes on the **period** timeline, **classroom clashes** (room lists, combined lessons, a lesson with no room), the group exemptions, required hours, daily limits, restrictions vs `UnavailableHours` |
| `FixedScheduleReaderTests` | OrarFix cells → pins at the class-local period, and every warn-and-skip path |
| `ProfileRepositoryTests`, `SchoolDataServiceTests`, `ProfileBundleTests` | The web store: round-tripping the catalog (grouping fields included), write-through edits, `CloneDataForGeneration`'s isolation, bundle round trip and its typed refusals, and the **stale `en-US` export language repaired on load** (run state *and* snapshots) |
| `UnireaCsvExportTests` | The "Orar Unirea" layout both writers share: the room-centric class grid, a lesson **outside its column's room marked on the subject code** (`ISTsport`, `FR14 / FR16`, nothing when the workbook named no room), blocked hours in both writers, the CSV rectangle and its BOM |
| `ExcelExportTests` | The legacy format's class-sheet cell — the room **leads** it (`Sala: 12⏎MAT⏎POP ANA`), a lesson with no room starts at its subject — that the sheets are **labelled in Romanian with no language asked** (`Clasa 9A`, `Ora`, `Luni`… and `LUNI` in the Unirea title) while an explicit `en-US` still exports English, and that **every written value of every sheet is centred both ways** in both workbook formats, numbers included — including the bytes the web app's workbook download streams |
| `ScheduleStateServiceTests` | The manual editor's **classroom rule** — a room held by another class refuses the drop (naming the room and that class), the same room an hour later does not, a move is refused without disturbing the lesson, a lesson never blocks itself out of its own room, and a hand-placed lesson is stamped with the room the engines would give it |
| `ScheduleGenerationServiceTests` | Only the empty-catalog guard — the one branch that returns before an engine is touched |

**No test runs a scheduling engine, and none should be added that does.** The suite exists so a change can be checked without solving; a solve takes minutes and fails for unrelated reasons. The assembly runs sequentially (`DisableTestParallelization`) because `RuntimeSchoolSettings` is process-wide statics.

**The generation CLI modes are still not usable as a check, and must not be run as one:** they take far too long and almost always crash, so their output says nothing about the change being tested. Running one is the operator's decision.

Still useful alongside the suite:

| Check | Command |
|---|---|
| It compiles (keep it warning-clean) | `dotnet build ProiectOrarV2/ProiectOrarV2.csproj` |
| Import still yields the same model on the real workbook | `dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx` |
| Raw workbook contents | `dotnet run --project ProiectOrarV2 -- --inspect-excel Date_Reale.xlsx` |

---

## 12. Known Issues & Dead Code

### 12.1 Hardcoded machine-specific paths

`C:\Users\IulianMohonea\PersonalStuff\Generated Schedules` is the default output folder in **three places**: `ScheduleExporter`, `UnireaScheduleExporter`, `ScheduleExportBatch`. On any other machine, export fails or writes into a stranger's profile path.

### 12.2 Behavior gotchas

1. The legacy engine's **no-holes/compactness enforcement is commented out** in `SchedulePlacementContext.CanPlace` ("Temporarily relaxed for real-data schedulability testing") — holey candidates are only caught by post-hoc validation, flipping `IsValid` to false.
2. The legacy engine's **randomization is effectively inert** on the live search path (placement scores are unique ⇒ `ShuffleWithinPriority` has no ties to break), so `GenerateMany(n>1)` / `GenerateBestMany` typically return **one** schedule after paying for up to `8n` / `2·pool` full searches.
3. The **hard-subject-late grading term is dead for imported data** (codes vs full names, § 5.3).
4. **CSV import throws**; the only real input format is the two-sheet workbook.
5. Excel subject colors use `string.GetHashCode()` — **not stable across processes** (per-run color assignment).
6. OR-Tools worst case is `ScheduleExportCount × 30 s` (5 min with defaults); the legacy budget is 10 M placement states.
7. Mangled `?` glyphs where ✓/✗ were intended, in `ScheduleExporter` and `ScheduleExample` console/Excel output.

### 12.3 Dead-but-instructive code inventory

The alternative "class-by-class, cell-by-cell" legacy search strategy is never entered from the live path: `ScheduleSearch.TryPlaceClassGroup`/`TryPlaceClassBlocks`/`TryPlaceNextClassCell`/`GetCandidateSubjects`/`GetPlacementQualityScore`/`CandidatePriority`, plus `SchedulePlacementContext.GetNextClassCell`/`CreateCheckpoint`/`Restore`/`KeepsClassDayCompact`/`KeepsSplitLessonAtDayBoundary`/`GetTeacherHoleDelta` (the `teacherHoleDelta × 1000` heuristic lives there). Also unused: `EarlyFirstScheduleAlgorithm.TryPrePlaceSynchronizedGroups`, `ScheduleSearch.TryPlaceAllBlocks`, `ScheduleCandidateSelector`, `TeacherRestrictionHelper.CanTeachBlock`, `Examples/ExcelExportExample`, `Class.TimeSlots`, `Subject.PreferDistributedSchedule`, `Teacher.IsLocked`.

---

## 13. Glossary (Romanian terms)

| Term | Meaning |
|---|---|
| Orar | Timetable / schedule |
| OrarFix | Fixed timetable (pinned lessons) |
| Clase - rezumat / Profesori - rezumat | "Classes summary" / "Teachers summary" (the two input sheets) |
| Clasa / Materie / Profesor | Class / subject / teacher |
| Ore_pe_saptamana | Hours per week |
| Sala / Sali | Room / rooms |
| Tura | Shift (morning `Dimineata` / afternoon `Dupa-amiaza`) — a grouping label now, not a start time (§ 2.2) |
| Fereastra ("window") | A hole in a teacher's day — a free period between two lessons |
| Luni / Marti / Miercuri / Joi / Vineri | Monday–Friday (OrarFix sheet names) |
| Limba moderna 2 | Second modern language (the FR/GER split) |
| Subject codes | MAT, ROM, ENG, FR, GER, INF, TIC/TEH, FIZ, CHI, BIO, IST, GEO, EDF (sport), REL, MUZ, DES, LOG, SOC, LAT, DIR (form tutor) |

## 14. Quick Reference

### Common file locations

| What | Where |
|---|---|
| CLI entry + modes | `ProiectOrarV2/Program.cs` |
| The real console workflow | `ProiectOrarV2/Examples/ScheduleExample.cs` |
| Domain model | `ProiectOrarV2/Algorithm/Models/` |
| Validation authority | `Algorithm/Models/Schedule.cs` (`GetConflicts`) |
| Availability authority | `Algorithm/TeacherRestrictions/TeacherRestrictionHelper.cs` |
| Classroom authority | `Algorithm/Classrooms/ClassroomHelper.cs` (§ 2.5) |
| Legacy engine | `Algorithm/ConstraintScheduling/` |
| CP-SAT engine | `Algorithm/OrToolsScheduling/` |
| Fixed hours | `Algorithm/FixedSchedule/` |
| Input importer | `Algorithm/Import/ExcelScheduleDataImporter.cs` |
| Settings + global state | `Algorithm/Settings/` (`RuntimeSchoolSettings`) |
| Grading | `Algorithm/ScheduleGrading/` |
| Exporters | `Algorithm/ScheduleExporter.cs`, `UnireaScheduleLayout.cs` (+ `UnireaScheduleExporter.cs`, `UnireaCsvExporter.cs`), `ScheduleExportBatch.cs` |
| Web DB | `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db` |
| Generated Excel output | `C:\Users\IulianMohonea\PersonalStuff\Generated Schedules\` (hardcoded) |

### Run commands

```powershell
dotnet run --project ProiectOrarV2            # interactive console
dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx   # fast import check
dotnet run --project ScheduleMaker.Web        # web UI at https://localhost:62666
# generation modes (--verify-full-generation & friends): operator-only, see § 11
```

## 15. See Also

- [README.md](README.md) — documentation index
- [SCHEDULING_ALGORITHMS.md](SCHEDULING_ALGORITHMS.md) · [FIXED_HOURS.md](FIXED_HOURS.md) · [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) · [WEB_APP.md](WEB_APP.md)
