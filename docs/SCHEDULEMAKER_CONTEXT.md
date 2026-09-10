# ScheduleMaker Project Context

> **Purpose**: This document provides comprehensive context for understanding ScheduleMaker's domain, architecture, and implementation patterns — enough to work on any part of the codebase without re-deriving it from the source. Start here for broad understanding; per-feature docs are linked from [README.md](README.md).

---

## 1. Product Overview

### 1.1 What is ScheduleMaker?

**ScheduleMaker** generates weekly timetables ("orar" in Romanian) for a Romanian high school: given classes, teachers, subjects, weekly-hour requirements and teacher restrictions, it produces a Monday–Friday schedule with no class or teacher double-bookings, exact weekly hours per assignment, balanced daily loads, and no holes in a class's day — then grades candidate schedules and exports the best ones to Excel.

The real dataset is **Colegiul Național Unirea**-shaped: grades 5–12, two waves of classes sharing the same classrooms across one 07:30–18:30 day, and pinned "fixed hours" (OrarFix).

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
    → OrToolsScheduleAlgorithm (the one engine: Google OR-Tools CP-SAT)
    → ScheduleFeasibilityChecker → ScheduleBlockFactory → CP-SAT model → solve (+ no-good cuts)
    → Schedule.GetConflicts() validation + ScheduleGrader scoring + ScheduleCandidateSelector
    → ScheduleExportBatch → Excel files (Legacy or "Orar Unirea" format)
```

---

## 2. Domain Model

All models live in `ProiectOrarV2/Algorithm/Models/`. **The week is Monday–Friday everywhere** — hardcoded in at least five places (`ClassDailyLoadPlan.SchoolDays`, `Schedule.GetSchoolDays`, `TeacherRestrictionHelper`, `UnireaScheduleLayout.SchoolDays`, `ScheduleExporter.DaysInWeek`).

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
├── ExternalId: string (the school's own code; "" = none, NOT unique, free text so "07"/"A12" survive — orders every teacher list (Teacher.ByExternalIdThenName: no-id first, plain numbers by value, lettered codes last) and is shown as the leading "Id" column on /schedule and in the exported teacher sheets; no constraint reads it)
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
└── ScheduledHours: int (+ IsFullyScheduled) — DEAD: persisted, but nothing writes it
```

> ⚠️ `ScheduledHours` was the early-first search's scratch state, mutated in place on the shared domain object. That search is gone and the CP-SAT engine never touches it, so the field now only round-trips through the database. Generation is still handed its **own copy** of the catalog — a produced `Schedule` points at these very objects, so sharing them would let a later catalog edit rewrite a finished timetable.

#### TimeSlot
```
TimeSlot
├── Id, ClassId/Class, ClassSubjectId/ClassSubject
│     ← Id is AN ID AND NOTHING MORE. It used to double as the pin marker
│       (0 = the solver's, non-zero = hand-placed); HardPinned does that now.
├── Day: DayOfWeek
├── Hour: int   ← zero-based CLASS-LOCAL PERIOD INDEX (0 = the class's first lesson)
├── Classroom: string   ← DISPLAY/export stamp (`ClassroomHelper.ResolveLabel`), never the
│                           occupancy fact — that is read off the assignment; see § 2.5
└── HardPinned: bool   ← a promise about this cell: the next run must keep the hour
                          exactly here. OPT-IN — the pushpin on a board tile is the only
                          thing that sets it (placing an hour does not, and a move only
                          carries an existing pin along). Read by BuildBoardPins. See
                          FIXED_HOURS § 3.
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

### 2.2 The school day — one period axis, two shift windows on it

- **`TimeSlot.Hour` is a 0-based period index.** Period 0 is the day's first lesson.
- **Clock hour** = `SchoolSettings.GetClockHour(class, period)` = `StartingHour + period`, **for every class whichever shift it is on**, so the two axes differ by a constant and comparing either is equivalent.
- **The day's ends are hardcoded in `UnireaSettings.json`**: `StartingHour` 7 + `StartingMinute` 30 (07:30) and `LastStartingHour` 18 — nothing may start after 18:30. `PeriodsPerDay` = `LastStartingHour − StartingHour + 1` = **12**, and it is the hard bound on every class's day.
- **Two shifts live on that one axis as windows, and they are HARD.** `AfternoonStartingHour` 11 and `AfternoonGrades` `[9, 10]` (both in `UnireaSettings.json`, both mirrored by the in-code defaults) say: grades 5–8 and 11–12 are morning classes whose day **starts** at period 0 (07:30); grades 9–10 are afternoon classes whose day starts at period 4 (11:30) **or later**. Every section of a grade goes the same way. `SchoolSettings.GetDayWindow(class)` answers "which periods may this class use" and `GetLatestStartPeriod(class)` "how late may it begin" — 08:30 for a morning class, the end of its window for an afternoon one. Both are hard, so no class drifts into the other shift. `ClassDayWindows` (§ 5.1) is the only thing that relaxes them — for a class a **human** has placed hours for.
- `Teacher.UnavailableHours` are **periods**; `Teacher.Restrictions` are **clock hours**; `Class.BlockedSlots` are **periods**. Each still says what it means — a restriction belongs to no class, so a clock hour is the only thing it can be stated in — and `GetClockHour` remains the only conversion.
- **Wall-clock labels are a separate, purely cosmetic timeline.** `StartingMinute` lets the day ring at :30, and the `Format*` helpers turn a period into `07:30-08:30`. They feed **no constraint**: the minute offset moves every period equally, so it cannot change which placements are legal.

> **A shift is a window, never a second origin — and that distinction is the codebase's most load-bearing convention.** There *were* two origins once: a morning shift starting at 07:00 and an afternoon one at 11:00, so the same period index was a different time for different classes. Class-level checks compared periods while **teacher-level checks had to compare clock hours**, and any code that compared raw `Hour` across shifts was subtly wrong for a teacher working both (`TimeSlot.ConflictsWith`, `ScheduleExtensions.WouldCreateConflict` and `TeacherScheduleHoleScorer` all were). Expressing the shift as a *window on one axis* keeps the school's two shifts and that whole class of bug stays fixed: period 4 is 11:30 for everybody.
>
> A class's day is therefore one contiguous run of that day's planned hours, inside **both** ends of its shift: a morning class begins at 07:30 or 08:30 and never later (`MorningLatestStartingHour`), an afternoon class at 11:30 or later. Between those the start is free, priced so it sits as early as it can — which is what lets an afternoon class start at 12:30 when a lab it needs is otherwise full, and at 08:30 when a person has pinned a lesson there.

### 2.2.1 Daily hour limits are optional

`Class.MaxHoursPerDay` and `Subject.MaxHoursPerDay` are **`int?`, null by default = no limit**. Null means the school day above is the only bound; a number narrows both the cap and the scheduling window. The Excel importer sets **neither** — it states what is taught and how much, not how it must be spread. `Subject.MinConsecutiveHours` is unaffected (it is a shape, not a limit), so EDF still asks for its double hour.

> ⚠️ **A nullable limit compiles into a silent no-op if compared directly.** `count > subject.MaxHoursPerDay` is a *lifted* comparison: it is `false` whenever the limit is null, so a check written that way stops enforcing and stops complaining. Every enforcement site matches with `is int limit` instead — and `TeacherRestrictionHelper.ClassDailySlots` was the near-miss worth remembering, where `period < classEntity.MaxHoursPerDay` would have yielded **zero** available slots per class rather than a full day.

### 2.3 Grouping labels — three distinct semantics

**Retired.** These three labels (and `DisplayAlias`) used to make the language-split (`FR/GER`) and combined-lesson (`MUZ/DES`) cases work: a parallel group let two assignments occupy one cell of one class, a shared-lesson group let one teacher hold several classes in one hour and share their room, a synchronized group made `ScheduleBlockFactory` place several assignments as one block. All of it was removed from the engine, the validator, the pre-flight, the room helper and the importer in one change — every assignment is now an ordinary lesson that takes one class cell, one teacher hour and one room — after the exemptions proved to hide real errors (a lesson's own hours stacked in one cell, ORTOOLS_ALGORITHM § 3.2) and to make the school's honest timetable unsolvable in practice. The fields stay on `ClassSubject`, the DB entity and the bundle so old profiles keep loading, but **nothing writes them and nothing reads them** — like `ScheduledHours`.

| Label | Was | Now |
|---|---|---|
| `ParallelGroupId` | two assignments in one class cell | inert |
| `SharedLessonGroupId` | one teacher, several classes, one room, one hour | inert |
| `SynchronizedScheduleGroupId` | several assignments placed at once | inert |

### 2.4 Validation — `Schedule.GetConflicts`

The single validation authority (used by the engine and the web app). Checks: teacher double-booking (by **clock hour**, no exemptions), class double-booking (by period, no exemptions — two lessons of one class in one cell are a conflict whatever labels they carry), **classroom double-booking** (by clock hour — see § 2.5), exact weekly hours per required assignment, subject daily limit, class daily limit (distinct cells, so a parallel split counts once), and teacher restrictions — which, since `TeacherRestrictionHelper.GetRestrictionViolation` checks the
class's `BlockedSlots` first, also covers a lesson sitting on a blocked class period. Sets `IsValid`
as a side effect.

Two `internal` extras used by the engine: `GetDailyLoadConflicts` (actual vs planned hours per class/day) and `GetClassScheduleHoleConflicts` (lessons must form **one contiguous run** — which need *not* start at period 0, so a class may begin late while another still holds the shared room, and which **steps over that class's blocked hours**: an hour nothing may be scheduled into is not a gap the timetable could have avoided. The solver's contiguity constraint skips them the same way).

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
- **Who may share a room at one hour**: lessons of the same class, and nobody else. (The
  combined-lesson exemption is retired, § 2.3.) Anything else in the same room at the same clock hour
  is a conflict — with one exception, below.
- **A class's own room is not an enforceable booking** (`ComputeBaseRooms` / `GetVisitedRooms`). The
  `Sali` column names a class's **base room** on nearly every row it has, including the hours the
  class is really in the gym or a lab, so the value records where the cell is *printed* as much as
  where the lesson *is*. Counted literally, the two classes that share each base room in
  `Date_Reale.xlsx` ask for 61–68 hours of a 60-hour week and **no timetable exists** — every one of
  the nine paired rooms is over. So the authority splits a lesson's rooms in two:
  - **one room, one class, hard** — whichever class's usual room it is. The only exceptions are
    `MayShareRoom`'s one (lessons of the same class).
  - **the escape is a different room**: an assignment naming several rooms is taught in one of them
    per hour, the solver picks, and the choice is stamped on the slot. So a room's ceiling is the
    hours of the lessons that name it *and nothing else* — 5 × `PeriodsPerDay` = 60 a week.
  - **which room an hour is in is therefore data that decides feasibility.** When every hour of a
    class named that class's own room, two classes sharing a room needed 13–14 hours of a 12-period
    day and nothing could be built; naming `sport`, `labI` and the science labs brought every shared
    room down to 37–46 of its 60. `ScheduleFeasibilityChecker` proves a room over its week or its
    day, `DescribeRoomPressure` ranks the near-misses onto the INFEASIBLE message, and
    `--analyze-excel-data` prints the whole table.
- `TimeSlot.Classroom` is the **display/export stamp** of the same fact (`ResolveLabel`), written by
  the OR-Tools solution reader and the web editor's `Place` alike. Occupancy never reads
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
│   │   ├── Scheduling/          ← blocks, daily-load plan, pre-flight feasibility checks
│   │   ├── OrToolsScheduling/   ← the engine: Google OR-Tools CP-SAT
│   │   ├── FixedSchedule/       ← OrarFix pins (reader, template writer, selector)
│   │   ├── ScheduleGrading/     ← grader + scorers
│   │   ├── ScheduleSelection/   ← candidate selector (the order schedules are handed out in)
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
RuntimeSchoolSettings.CurrentExcelFormat // ExcelFormat (an export layout, not an engine)

ScheduleGradingSettings.*              // grading knobs (§ 5.3)
```

Read by `Schedule.GetConflicts`, both exporters' constructors, `OrToolsScheduleAlgorithm`, `ScheduleExample`, and the web's `ScheduleGenerationService`. This is why the web app is single-user by design and concurrent generations would race.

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

- `OrToolsScheduleAlgorithm` — `Generate`, `GenerateMany(n)`, `GenerateBestMany(n, candidatePoolSize)`. **The only engine**: there is no `IScheduleAlgorithm` seam and nothing to choose between (`AlgorithmChoice` and `ScheduleAlgorithmFactory` are gone — see [ORTOOLS_ALGORITHM.md § 7](ORTOOLS_ALGORITHM.md#7-what-was-removed-and-where-it-went)).
- `ScheduleGenerator` — thin facade over `GetData` + the engine, with all-classes / one-class / class-set variants. The per-class overloads pass the full `ClassSubjects` list; the engine filters by selected class ids.
- `ClassDayWindows.Build(classes, settings, pins)` — **the first thing a run does**: each class's shift window (§ 2.2), widened to hold any hour a pin has already claimed for that class. The shift's first hour is a hard floor; staying *at* it is a heavy objective term rather than an equality, so a class can still start later when a hard constraint forces it. The block factory, the daily-load plan, the model and the pre-flight checks all read it.

### 5.2 The engine

Documented in depth in [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md). In short:

**Google OR-Tools CP-SAT** — block-start boolean variables bounded by each class's shift window; structural constraints for everything (exactly-once, occupancy *units* for the validator's two exemptions, exact daily load, a floating contiguous day start **within the shift** that steps over blocked hours, a shared-classroom timeline over exactly the rooms the catalog declares, a teacher timeline); an objective (teacher gaps + hard-subject-late + late day start); ≤30 s per solve and ≤120 s per call; no-good cuts between solves. **HARD fixed pins** are honoured. Before the model is built, `ScheduleFeasibilityChecker` proves what is over-subscribed (teacher, assignment, class week, class day vs blocked hours, classroom week) so a failure names the resource that ran out instead of returning a bare `INFEASIBLE`.

### 5.3 Grading and selection

`ScheduleGrader` → `ScheduleGrade.TotalScore = TeacherScheduleHoleCount + HardSubjectLatePenalty` (lower is better). Knobs in `ScheduleGradingSettings` (mutable statics): `HardSubjectNameParts = {"Matematica", "Romana"}`, `HardSubjectLateStartHour = 4` (**a period index despite the name**), `HardSubjectLatePenaltyPerPeriod = 1`, and `LateDayStartPenaltyPerPeriod = 10` (CP-SAT objective only — what makes a day start at its shift's hour rather than merely inside the shift). There is no room penalty: room sharing is a hard constraint, not a cost.

> ⚠️ Imported Unirea data uses subject **codes** (`MAT`, `ROM`), which never contain `"Matematica"`/`"Romana"` — so the hard-subject-late term is **always 0 for real data** and only fires on the hardcoded sample dataset.

Note the two different numbers: `Schedule.Score` = conflict count (validity), `ScheduleGrade.TotalScore` = quality. The exporter's overview sheet shows the latter. `ScheduleSelection/ScheduleCandidateSelector` orders what the engine hands back — **valid first, then `TotalScore`, then discovery order** — so the schedule the app calls "best" is the best *usable* one by the number it then prints.

### 5.4 Fixed hours

OrarFix workbooks and web-editor manual placements become `FixedAssignment` HARD pins, enforced as equality constraints in the model. See [FIXED_HOURS.md](FIXED_HOURS.md).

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

Label helpers (**no constraint reads these**): `FormatTime(hour, minute)`, `FormatClockHour(clockHour)` and `FormatPeriodStart/Range(class, period)`. One period axis for everyone — a shift only picks which part of it a class uses — means one honest label per row of that axis, so there is no bare-hour fallback any more (`ShiftMinutesAligned` / `FormatAxisHour` / `FormatClassClockHour` are gone, as is `ScheduleView.ShiftCovers`, which existed only to work out which shift a row belonged to). `OrarFixLayout.FormatClockHour` is deliberately **not** routed through these: its labels are parsed back, so they stay on whole hours.

Key methods: `GetStartingHour(class)` (the same hour for every class — it keeps the parameter because a class is still what is being asked about), `GetClockHour(class, period)`, and `GetScheduleWindowPeriods(class)` = `MaxHoursPerDay ?? PeriodsPerDay`, **clamped to `PeriodsPerDay`** so no per-class limit can reach past 18:30.

> Everything bounds by the class's **day window** — `SchoolSettings.GetDayWindow(class)` → `ClassDayWindow(FirstPeriod, EndPeriodExclusive)`, whose length is what `GetScheduleWindowPeriods` returns. `FirstPeriod` is the class's **shift floor**: 0 for a morning class, `AfternoonStartingHour − StartingHour` (4 → 11:30) for an afternoon one. A class's own `MaxHoursPerDay` shortens the window **from that floor**, so a limit narrows the window and not merely the count. The block factory, the daily-load plan, the model's occupancy variables, the no-holes rule and the pre-flight checks all read the same windows — computed once per run by `ClassDayWindows` (§ 5.1), which also widens a window to reach any hour a pin has already claimed for that class.

### 6.2 Profiles and selectors

`SettingsProfile` enum: `DefaultSettings = 1` (in-code defaults), `UnireaSettings = 2` → `UnireaSettings.json`:

```json
{ "StartingHour": 7, "StartingMinute": 30, "LastStartingHour": 18, "Language": "ro-RO",
  "ScheduleExportCount": 10, "ScheduleCandidatePoolSize": 15, "DataExcelPath": "Date_Reale.xlsx" }
```

**This file is where the school day is stated** — 07:30 to 18:30 — and it is not editable from the web app. The in-code defaults match it, so `DefaultSettings` describes the same day and the two presets now differ only in workbook path and candidate counts (both are Romanian: the in-code default changed from `en-US`, since nothing in the app offers a choice and the sheets are printed for a Romanian school). A stored profile written by an older build carries the dropped `StartingHour*Morning`/`*Afternoon` keys; they deserialise to nothing and the defaults above apply.

`SettingsSelector` / `ExcelFormatSelector` / `OrarFixSelector` are copy-paste console-prompt siblings, each defaulting to option 1 on empty/redirected stdin. (There was a fourth, `AlgorithmSelector`; it went with the second engine.)

### 6.3 `DataPathResolver`

Relative paths are resolved by walking **upward** from the current directory and then from `AppContext.BaseDirectory`, checking each ancestor — this is why `"Date_Reale.xlsx"` resolves from `bin/Debug/net8.0` up to the repo root, and why a stray copy higher in the tree can win.

---

## 7. Console Application

### 7.1 Interactive flow (default)

Three numbered prompts (settings profile → Excel format → fixed schedule; there is no engine prompt, since there is one engine), then `ScheduleExample.DemonstrateUsage`: load data → read OrarFix pins → print the dataset → generate best schedules → validate → print the best schedule and teacher-hole count → export the batch.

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
| `--verify-ortools-generation [n]` | The same engine on the real workbook, n schedules (default 2) + grade |
| `--verify-unirea-export` | Generate once and export in the Unirea format to `%TEMP%` |
| `--data-excel <path>` | Override the data workbook (interactive path only) |

> Every generation mode now runs the one engine (they used to be split between the two), so `--verify-full-generation`, `--verify-best-generation` and `--verify-ortools-generation` differ only in the settings and workbook they load and how many schedules they ask for.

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
| `ExcelImportTests` | The two required sheets, header row 4 / data row 5, the rooms column found by header (so both the 3- and 4-column layouts import), the **shift** by grade (from `AfternoonGrades`), subject defaults (and that **no** daily limit is derived), that **no grouping label** is written for any code, grade or teacher count, both coverage warnings |
| `ExcelReaderTests` | `ExcelScheduleDataReader` against a real .xlsx: non-blank trimmed cells, used range, addresses; `GetData`'s file entry point |
| `SchoolSettingsTests` | The one-timeline day and its fixed ends, the scheduling window with and without a per-class limit (never past the last hour), and that the ringing-minute label moves no constraint |
| `ScheduleConflictTests` | `Schedule.GetConflicts` — teacher clashes on the **clock** timeline, class clashes on the **period** timeline, **classroom clashes** (room lists, two classes under a combined-lesson label, a lesson with no room), that the retired group labels exempt nothing, required hours, daily limits, restrictions vs `UnavailableHours` |
| `FixedScheduleReaderTests` | OrarFix cells → pins at the class-local period, and every warn-and-skip path |
| `ProfileRepositoryTests`, `SchoolDataServiceTests`, `ProfileBundleTests` | The web store: round-tripping the catalog (grouping fields included), write-through edits, `CloneDataForGeneration`'s isolation, bundle round trip and its typed refusals, and the **stale `en-US` export language repaired on load** (run state *and* snapshots) |
| `UnireaCsvExportTests` | The "Orar Unirea" layout both writers share: the room-centric class grid, a lesson **outside its column's room marked on the subject code** (`ISTsport`; the room the hour was *placed* in, so a two-room row prints `CHI` for its room-15 hour and `CHIlabC` for its lab one; `FR14 / FR16` only when the stamp names no single room; nothing when the workbook named no room), blocked hours in both writers, the CSV rectangle and its BOM |
| `ExcelExportTests` | The legacy format's class-sheet cell — the room **leads** it (`Sala: 12⏎MAT⏎POP ANA`), a lesson with no room starts at its subject — that the sheets are **labelled in Romanian with no language asked** (`Clasa 9A`, `Ora`, `Luni`… and `LUNI` in the Unirea title) while an explicit `en-US` still exports English, and that **every written value of every sheet is centred both ways** in both workbook formats, numbers included — including the bytes the web app's workbook download streams |
| `ScheduleStateServiceTests` | The manual editor's **classroom rule** — a room held by another class refuses the drop (naming the room and that class), the same room an hour later does not, a move is refused without disturbing the lesson, a lesson never blocks itself out of its own room, and a hand-placed lesson is stamped with the room the engines would give it — plus **`HardPinned`**: neither placing nor moving pins an hour, a pin can be set and lifted without the hour leaving its cell, a move carries one along, and it survives a reload from the profile |
| `ScheduleGenerationServiceTests` | The empty-catalog guard (the one branch that returns before an engine is touched), **`BuildBoardPins`** (what the board keeps, what a fresh run keeps, what is released once blocked, what the weekly cap drops) and **`RestoreHardPins`** (a pin is still a pin on the timetable the run produces) |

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

1. The **hard-subject-late grading term is dead for imported data** (codes vs full names, § 5.3).
2. **CSV import throws**; the only real input format is the two-sheet workbook.
3. Excel subject colors use `string.GetHashCode()` — **not stable across processes** (per-run color assignment).
4. `candidatePoolSize` (`ScheduleCandidatePoolSize = 15`) is **accepted and ignored** by the engine: it sized a randomized search's pool, and a complete solver has none. `ScheduleExportCount` still governs how many distinct schedules are asked for.
5. Generation is bounded by `OrToolsScheduleAlgorithm.TotalTimeLimitSeconds` (120 s) rather than `ScheduleExportCount × 30 s`, so asking for ten schedules no longer costs five minutes — the later ones just get smaller slices, and the loop stops when the budget runs out.
6. `Class.MaxHoursPerDay` narrows a class's **window**, not just its daily count (§ 6.1) — a capped class cannot be the one taught late in a shared room. Imports derive no daily limits, so this only bites when someone sets one by hand.
7. Mangled `?` glyphs where ✓/✗ were intended, in `ScheduleExporter` and `ScheduleExample` console/Excel output.

### 12.3 Dead-but-instructive code inventory

Unused: `ClassSubject.ScheduledHours` (persisted and round-tripped, written by nothing since the early-first search was deleted), `TeacherRestrictionHelper.CanTeachBlock`, `Examples/ExcelExportExample`, `Class.TimeSlots`, `Subject.PreferDistributedSchedule`, `Teacher.IsLocked`.

> The old dead-code hoard here was the early-first engine's unreachable second strategy ("class-by-class, cell-by-cell", with a teacher-hole-delta heuristic and the commented-out compactness rules). It went with the engine — see [ORTOOLS_ALGORITHM.md § 7](ORTOOLS_ALGORITHM.md#7-what-was-removed-and-where-it-went). Its one genuinely useful idea, scoring a placement by how many teacher holes it would open, is in the CP-SAT objective instead.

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
| The engine (CP-SAT) | `Algorithm/OrToolsScheduling/` |
| Blocks, daily load, pre-flight checks | `Algorithm/Scheduling/` |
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
- [ORTOOLS_ALGORITHM.md](ORTOOLS_ALGORITHM.md) · [FIXED_HOURS.md](FIXED_HOURS.md) · [EXCEL_IMPORT_EXPORT.md](EXCEL_IMPORT_EXPORT.md) · [WEB_APP.md](WEB_APP.md)
