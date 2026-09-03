# Code Map — which file to open, and when

> **For Claude / LLMs. Read this instead of walking the tree.** Every source file in the solution is
> listed once, with what it holds, its public surface and the moment you actually need to open it.
> Pick your task in § 1, open only the files in that route, and grep for the **anchors** named here
> (method or section names) rather than reading a file top to bottom. `~N` is the file's size in
> lines at the time of writing — a token budget hint, not a contract.

Conventions used below: `ProiectOrarV2/Algorithm/…` is shortened to `Alg/…`; `ScheduleMaker.Web/…`
to `Web/…`; `ScheduleMaker.Tests/…` to `Tests/…`. "Authority" means the one class that decides a
rule for the engine, the validator and the web editor at once — add rules there, never beside it.

---

## 1. Task routes — open these files, in this order

| Task | Open (in order) | Verify with | Background |
|---|---|---|---|
| Add / change a **slot-availability rule** (blocked hours, teacher unavailability, class window) | `Alg/TeacherRestrictions/TeacherRestrictionHelper.cs` — its three callers follow automatically: `OrToolsModelBuilder.IsPlacementFeasible`, `Schedule.GetConflicts`, `ScheduleStateService.CanPlace` | `Tests/ScheduleConflictTests.cs`, `Tests/ScheduleStateServiceTests.cs` | FIXED_HOURS § 5.2 |
| Add / change a **classroom rule** (who occupies which room, who may share) | `Alg/Classrooms/ClassroomHelper.cs` — same three callers | same two test files | SCHEDULEMAKER_CONTEXT § 2.5 |
| Add a **new kind of conflict** to validation | `Alg/Models/Schedule.cs` → anchor `GetConflicts(` (three overloads) | `Tests/ScheduleConflictTests.cs` | SCHEDULEMAKER_CONTEXT § 2.4 |
| Change a **CP-SAT constraint or the objective** | `Alg/OrToolsScheduling/OrToolsModelBuilder.cs` (numbered `// --- 1.` … `// --- 5.` sections); block shape / window → `Alg/Scheduling/ScheduleBlockFactory.cs`; solve loop, time budget, no-good cuts → `OrToolsScheduleAlgorithm.cs` | build only (`dotnet build ProiectOrarV2/ProiectOrarV2.csproj`) — no engine test exists, by design | ORTOOLS_ALGORITHM § 3 |
| Change **the shifts, blocking, the daily load plan, or the pre-flight checks** | `Alg/Settings/SchoolSettings.cs` (`GetDayWindow`, `AfternoonGrades`) → `Alg/Scheduling/ClassDayWindows.cs` (a pin widens a shift) → `ScheduleBlockFactory.cs` + `ScheduleBlock.cs` (run lengths, window, unit keys) → `ClassDailyLoadPlan.cs` (exact daily targets) → `ScheduleFeasibilityChecker.cs` (the "what ran out" messages) | `Tests/SchoolSettingsTests.cs`, `Tests/ScheduleFeasibilityTests.cs` | ORTOOLS_ALGORITHM § 1 |
| Change **grading / candidate ranking** | `Alg/ScheduleGrading/ScheduleGrader.cs` → the two `*Scorer.cs` → `ScheduleGradingSettings.cs` (`IsHardSubject`, shared with the objective) → order handed out: `Alg/ScheduleSelection/ScheduleCandidateSelector.cs` | build only | ORTOOLS_ALGORITHM § 4 |
| Change the **input workbook schema or a derivation rule** | `Alg/Import/ExcelScheduleDataImporter.cs` only (the reader is format-agnostic) | `Tests/ExcelImportTests.cs` + `Tests/Builders.cs`; then `dotnet run --project ProiectOrarV2 -- --analyze-excel-data Date_Reale.xlsx` | EXCEL_IMPORT_EXPORT § 1 |
| Change **what an "Orar Unirea" cell reads / the sheet layout** | `Alg/UnireaScheduleLayout.cs` → styling only: `Alg/UnireaScheduleExporter.cs` → CSV only: `Alg/UnireaCsvExporter.cs` | `Tests/UnireaCsvExportTests.cs`, `Tests/ExcelExportTests.cs` | EXCEL_IMPORT_EXPORT § 2.3–2.4 |
| Change the **legacy 3-part Excel export** | `Alg/ScheduleExporter.cs` | `Tests/ExcelExportTests.cs` | EXCEL_IMPORT_EXPORT § 2.2 |
| **Blocked hours** — model, enforcement, printing, UI | `Alg/Models/TeacherRestriction.cs`, `Alg/Models/ClassBlockedSlot.cs`, `Alg/Models/BlockedHourDisplay.cs` → enforce: `TeacherRestrictionHelper.cs` → print: `Alg/BlockedHourExport.cs` + `UnireaScheduleLayout.cs` → web: `Web/Services/SchoolDataService.cs` anchors `BlockTeacherHour` / `BlockClassPeriod`, `Web/Pages/ScheduleView.razor` anchor `ConfirmBlock` | `ScheduleConflictTests`, `ScheduleStateServiceTests`, `UnireaCsvExportTests` | FIXED_HOURS § 5 |
| **OrarFix pins** (workbook → HARD pins) | `Alg/FixedSchedule/OrarFixLayout.cs` → `FixedScheduleReader.cs` → where they bind: `OrToolsModelBuilder.cs` section 1 | `Tests/FixedScheduleReaderTests.cs` | FIXED_HOURS § 1–2 |
| **School day / settings** (hours, counts, language, paths) | `Alg/Settings/SchoolSettings.cs` → `ProiectOrarV2/UnireaSettings.json` → `Alg/Settings/SettingsSelector.cs` | `Tests/SchoolSettingsTests.cs` | SCHEDULEMAKER_CONTEXT § 2.2, § 6 |
| Add / change a **console mode** | `ProiectOrarV2/Program.cs` (one `if (args.Contains("--…"))` block per mode); the default run is `ProiectOrarV2/Examples/ScheduleExample.cs` | build; never run a `--verify-*generation` mode | SCHEDULEMAKER_CONTEXT § 7 |
| Web: **any visible text** | `Web/Services/UiStrings.cs` (both languages, grouped by `// ---- Section ----` comments) → render with `Prefs.T("key")`; the component must `@inherits LocalizedComponentBase` | build | WEB_APP § 6.4 |
| Web: **new page / nav entry** | `Web/Pages/<Name>.razor` → `Web/Shared/MainLayout.razor` (`<nav class="top-nav">`, `WideRoutes`, `DataSectionRoutes`) → `Web/Shared/DataSubNav.razor` if it belongs to the data section → `UiStrings.cs` | build | WEB_APP § 7 |
| Web: **new stored field on a catalog entity** | `Web/Data/Entities.cs` → `Web/Data/SchemaUpgrade.cs` (`AddedColumns`) → `Web/Data/ProfileRepository.cs` (`LoadProfile` ↔ `SaveProfileData`, `DuplicateProfile`) → `Web/Data/ProfileBundle.cs` only if the portable file must carry it → the `Web/Pages/*.razor` that edits it | `Tests/SchemaUpgradeTests.cs`, `Tests/ProfileRepositoryTests.cs`, `Tests/ProfileBundleTests.cs` | WEB_APP § 2–3, § 5 |
| Web: **editor placement rule** | `Web/Services/ScheduleStateService.cs` anchor `CanPlace(` — but an engine-wide rule belongs in the helper (row 1/2), not here → `Web/Pages/ScheduleView.razor` anchors `Place(`, `MoveSlot(`, `OnDrop(` and the `place.err.*` keys in `UiStrings.cs` | `Tests/ScheduleStateServiceTests.cs` | WEB_APP § 6.3, § 8 |
| Web: **generation flow** | `Web/Pages/Generate.razor` anchor `GenerateAsync` → `Web/Services/ScheduleGenerationService.cs` (`Generate`, `BuildManualPins`) → `Alg/ScheduleGenerator.cs` → engine | `Tests/ScheduleGenerationServiceTests.cs` (guard path only) | WEB_APP § 6.2 |
| Web: **profiles, Excel upload, profile files, snapshots, run state** | `Web/Services/SchoolDataService.cs` → `Web/Data/ProfileRepository.cs` → `Web/Data/ProfileBundle.cs` / `Web/Data/ProfileRunState.cs` | `Tests/SchoolDataServiceTests.cs`, `ProfileRepositoryTests.cs`, `ProfileBundleTests.cs` | WEB_APP § 3–6.1 |
| Web: **styling / theme** | `Web/wwwroot/css/site.css` — tokens in `:root` and `[data-theme="dark"]` only | run the app | WEB_APP § 6.4 |
| Web: **a download endpoint** | `Web/Program.cs` (`app.MapGet("/api/…")`) → the exporter's `Build*` method | run the app | WEB_APP § 2 |
| **Export label language** (ro / en words in workbooks) | `Alg/Localization/RoTranslations.cs`, `EnTranslations.cs` → `LocalizationProvider.cs` | `ExcelExportTests`, `UnireaCsvExportTests` | SCHEDULEMAKER_CONTEXT § 10 |

---

## 2. Repository root

| Path | What it is | Open when |
|---|---|---|
| `ProiectOrarV2.sln` | Three projects: `ProiectOrarV2` (engine + console), `ScheduleMaker.Web` (Blazor Server, references the console project), `ScheduleMaker.Tests` (xUnit, references both). All `net8.0`. | never — build with the project paths below |
| `CLAUDE.md` | The standing rules for agents (authorities, statics, tests, forbidden modes). | already loaded each session |
| `README.md` | Human-facing overview and quick start. | never for code work |
| `docs/` | `README.md` (index) · `CODE_MAP.md` (this) · `SCHEDULEMAKER_CONTEXT.md` · `ORTOOLS_ALGORITHM.md` · `FIXED_HOURS.md` · `EXCEL_IMPORT_EXPORT.md` · `WEB_APP.md` | the section a route points at |
| `Date_Reale_v2.xlsx` | **The newest input workbook** (two summary sheets, see EXCEL_IMPORT_EXPORT § 1) and the one that imports with **no warnings**. `Date_Reale.xlsx` is the older snapshot `UnireaSettings.json` still points `DataExcelPath` at; `*_Expired*.xlsx` are older still. | only through `--analyze-excel-data` / `--inspect-excel` |
| `OrarFix.xlsx`, `OrarFix_Example.xlsx` | Fixed-hours (pin) workbooks. | only through the pin reader |
| `orarfix_wip_backup.patch`, `.~lock.OrarFix_Example.xlsx#`, `.claude/scheduled_tasks.lock` | Clutter (a UTF-16 git patch, a LibreOffice lock file, a tool lock). | never |
| `.gitignore` | Standard .NET ignores (`bin/`, `obj/`, IDE folders). | never |

Package pins that matter: **EPPlus 5.8.14** (noncommercial; every entry point sets `LicenseContext`), **Google.OrTools 9.15.6755**, EF Core 8.0.11 + SQLite, xUnit 2.9.2.

---

## 3. `ProiectOrarV2` — engine library + console

`Algorithm/` is the library both apps use; the rest is the console. Namespaces follow folders (`ProiectOrarV2.Algorithm.*`).

### 3.1 Console entry

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `Program.cs` | 470 | Top-level statements. `--analyze-excel-data` also prints the **room table** (visited vs own hours per room — counted the way the room is booked, so a class's split groups and a combined lesson count once — and how many shared hours each based-here pair implies), the **shift table** (each class's window and its slack) and the **pre-flight verdict** from `ScheduleFeasibilityChecker` — the safe way to see whether generation would refuse, since it solves nothing. One `if (args.Contains("--mode"))` block per CLI mode, then the interactive default: `SettingsSelector` → `ExcelFormatSelector` → `OrarFixSelector` → `ScheduleExample.DemonstrateUsage`. Modes: `--inspect-excel <path>`, `--analyze-excel-data <path>`, `--generate-orarfix <out>`, `--generate-orarfix-example <out>`, `--verify-orarfix-selftest`, `--verify-language-groups`, `--verify-full-generation`, `--verify-best-generation`, `--verify-ortools-generation [n]`, `--verify-unirea-export`, `--data-excel <path>` (modifier). | adding a mode; reading how statics are set before a run |
| `Examples/ScheduleExample.cs` | 184 | `DemonstrateUsage(dataPath)` — the real end-to-end console run: `GetData` → `FixedScheduleReader.Read` → `new OrToolsScheduleAlgorithm { FixedAssignments = … }` → `ScheduleGenerator.GenerateBestSchedules` → `GetConflicts` / `Grade()` → `ScheduleExporterFactory` + `ScheduleExportBatch.Export`. | changing the console run's steps or its printout |
| `Examples/ExcelExportExample.cs` | 69 | Dead demo (`ExportScheduleExample`, `QuickExport`). | never |
| `UnireaSettings.json` | 11 | The Unirea settings profile: `StartingHour` 7, `StartingMinute` 30, `LastStartingHour` 18, **`AfternoonStartingHour` 11**, **`AfternoonGrades` [9, 10]**, `Language` ro-RO, `ScheduleExportCount` 10, `ScheduleCandidatePoolSize` 15, `DataExcelPath`. Copied to output; loaded by `SettingsSelector.Load(UnireaSettings)`. | changing the school day, the shifts or default counts |
| `epplus.json` | 0 | Empty, unused. | never |
| `ProiectOrarV2.csproj` | | EPPlus + OR-Tools references, copies the JSON. | adding a package |

### 3.2 Orchestration & contracts (`Alg/*.cs`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `GetData.cs` | 450 | The catalog graph: `Classes`, `Teachers`, `Subjects`, `ClassSubjects`, `SourceWorkbook`, `ImportWarnings`. `new GetData(path?, settings?)` — the settings only reach the importer's shift rule: `.xls*` → Excel importer; other path → `ReadFromCSV` **throws**; null → `LoadHardcodedData()` (24 subjects, 60 teachers, 24 classes 9A–12F, `MaxHoursPerDay = 7`, FR/GER curricula). | changing the sample dataset; understanding the graph shape |
| `ScheduleGenerator.cs` | 97 | Facade over the one engine: `GenerateSchedule(s)` / `GenerateBestSchedules(n, pool)` for all classes, one class, or a class set — always passes the full `ClassSubjects` list; `Algorithm` / `FixedAssignments` expose the engine. There is no `IScheduleAlgorithm` seam any more (one engine, and every caller had to downcast to hand over pins). | rarely; it only forwards |
| `IScheduleExporter.cs` / `ScheduleExporterFactory.cs` | 20 / 19 | `ExportToExcel(schedule, classes, filePath?)`; `Create(ExcelFormat)`: `OrarUnirea` → Unirea, else legacy. | adding a format |
| `ScheduleExportBatch.cs` | 51 | `Export(schedules, classes, customerName)` → timestamped folder under the **hardcoded** root, `Schedule_NN.xlsx`. | changing output naming/location |
| `ScheduleExtensions.cs` | 157 | Convenience: `ExportToExcel`, `ExportAndOpen`, `GetSummary`, `GetLessonsForClass/Teacher/Day`, `WouldCreateConflict`, `TryAddTimeSlot`. | console printouts |
| `BlockedHourExport.cs` | 66 | Shared printing of blocks: `CollectTeachers`, `FormatHours`, `FormatReasonSuffix`, `FormatBlockName` (the reason as a lesson name when `Show`). | how a block prints |

### 3.3 Domain model (`Alg/Models/`)

| File | ~ | Members | Notes |
|---|---|---|---|
| `Class.cs` | 33 | `Id`, `Name`, `Profile` (track), `IsMorningShift` (a **label**), `MaxHoursPerDay` (`int?`, null = no limit), `BlockedSlots`, `ClassSubjects`, `TimeSlots` (unused) | |
| `Subject.cs` | 25 | `Id`, `Name`, `MaxHoursPerDay` (`int?`), `MinConsecutiveHours` (block length), `PreferDistributedSchedule` (unused) | |
| `Teacher.cs` | 23 | `Id`, `Name`, `IsLocked` (unused), `UnavailableDays`, `UnavailableHours` (clock), `Restrictions`, `ClassSubjects` | |
| `ClassSubject.cs` | 46 | The assignment = search unit: ids + `Class`/`Subject`/`Teacher` refs, `NumberOfHoursPerWeek`, `ParallelGroupId`, `SharedLessonGroupId`, `SynchronizedScheduleGroupId`, `DisplayAlias`, `PreferredClassroom` (room list string, null = books nothing), `ScheduledHours` (**dead**: nothing writes it now, it is only persisted and round-tripped), `IsFullyScheduled` | grouping labels: CONTEXT § 2.3 |
| `TimeSlot.cs` | 38 | One scheduled lesson: `Id`, `ClassId`/`Class`, `ClassSubjectId`/`ClassSubject`, `Day`, `Hour` (**0-based period index**), `Classroom` (label); `ConflictsWith` | |
| `Schedule.cs` | 249 | `TimeSlots`, `RequiredClassSubjects`, `GenerationErrors`, `IsValid`, `Score` (= conflict count). **`GetConflicts()` is the validation authority** (double-booking, hours, restrictions via helper, rooms via helper, daily load, class holes; `IsAllowedParallelLesson` / `IsAllowedSharedLesson`). | any validation change |
| `TeacherRestriction.cs` | 50 | Teacher block in **clock hours**: `Day`, `StartClockHour?`, `EndClockHourExclusive?` (null = whole day), `Reason`, `Display`; `Blocks(day, clockHour)` | |
| `ClassBlockedSlot.cs` | 37 | Class block in **periods**: `Day`, `Period`, `Reason`, `Display`; `Blocks(day, period)` | |
| `BlockedHourDisplay.cs` | 27 | `NoShow` (default, hour reads as absent) / `Show` (reason printed as the cell's name). Both block. | |

### 3.4 Settings (`Alg/Settings/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `SchoolSettings.cs` | 175 | JSON POCO: `StartingHour`, `StartingMinute`, `LastStartingHour`, derived `PeriodsPerDay`, **`AfternoonStartingHour`**, **`AfternoonGrades`**, `Language`, `ScheduleExportCount`, `ScheduleCandidatePoolSize`, `DataExcelPath`, `OrarFixExcelPath`. **The only period↔clock conversion**: `GetClockHour(class, period)` (one origin for every class); the shift as a window: `GetDayWindow(class)` → `ClassDayWindow`, `GetScheduleWindowPeriods(class)` = its length, `IsMorningShiftClass(name)` = the grade rule; label-only `Format*` helpers. | any time-axis or shift logic |
| `ClassDayWindow.cs` | 37 | `readonly record struct ClassDayWindow(FirstPeriod, EndPeriodExclusive)` + `PeriodCount`, `Contains`, `Periods()`, `Widened(period)`. **A shift is this** — a window on the one axis, not a second origin. | shift semantics |
| `RuntimeSchoolSettings.cs` | 19 | **Mutable statics**: `Current`, `CurrentProfile` (+`CurrentProfileName`), `CurrentExcelFormat`. Read at construction by the engine, the exporters and `GetConflicts`. (No `CurrentAlgorithm`: one engine.) | tracing who reads a static |
| `SettingsProfile.cs` / `ExcelFormat.cs` | 8 / 15 | Enums: `DefaultSettings`/`UnireaSettings`; `Legacy`/`OrarUnirea` (**export layouts**, unrelated to any engine). | |
| `SettingsSelector.cs` | 82 | `SelectFromConsole()`, `Load(profile)` (reads `UnireaSettings.json` for Unirea). | preset loading |
| `ExcelFormatSelector.cs` | 64 | Console prompt for the export layout. | console only |
| `DataPathResolver.cs` | 53 | `Resolve(configuredPath)` — finds the workbook relative to cwd / repo. | path resolution bugs |

### 3.5 Excel import (`Alg/Import/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `ExcelScheduleDataReader.cs` | 76 | `ReadWorkbook(path)` → `ExcelWorkbookSnapshot`; format-agnostic, non-blank trimmed cells only. | never for schema work |
| `ExcelWorkbookSnapshot.cs` / `ExcelWorksheetSnapshot.cs` / `ExcelCellSnapshot.cs` | 8 / 19 / 10 | Snapshot DTOs (`GetRow(row)`). | |
| `ExcelScheduleDataImporter.cs` | 355 | `new ExcelScheduleDataImporter(settings?)` then `Import(snapshot)` → `ExcelScheduleDataImportResult`. The schema (`Clase - rezumat`, `Profesori - rezumat`, headers row 4) and **every derivation rule**: `FindRoomsColumn`, `IsParallelSplit`, `GetLanguageGroup` / `TryGetLanguageChunk`, `GetDefaultMinConsecutiveHours`, `AddConsistencyWarnings`. The shift comes from `SchoolSettings.IsMorningShiftClass` — the one thing here that reads settings. | any import change |
| `ExcelScheduleDataImportResult.cs` | 13 | `Classes`, `Teachers`, `Subjects`, `ClassSubjects`, `Warnings`. | |

### 3.6 Authorities (`Alg/TeacherRestrictions/`, `Alg/Classrooms/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `TeacherRestrictions/TeacherRestrictionHelper.cs` | 205 | **Availability authority.** `CanTeach(cs, day, period)`, `GetRestrictionViolation(...)`, `GetClassBlockViolation(...)`, capacity counters (`CountAvailable*`), restriction factories `NoTeachingIn` / `NoTeachingAt`. Compares teacher rules on the clock axis, class blocks on the period axis. | any "may this lesson go here" rule |
| `Classrooms/ClassroomHelper.cs` | 300 | **Classroom authority.** `ResolveLabel(cs)` (the stamped label), `SplitRooms`, `GetOccupiedRooms` (the rooms the assignment declares; a lesson with none occupies nothing), `RoomEquals`, `MayShareRoom` (same class or one `SharedLessonGroupId`), **`ComputeBaseRooms` / `IsBaseRoom` / `GetVisitedRooms`** (only **two visitors** in one room is a hard clash; an owner's claim is priced, never enforced — read the type remarks before touching this), `FindOccupant`, `GetRoomClashes` (hard: visitors only) / **`GetSharedRoomHours`** (every collision, for reporting the priced ones) over one private `FindRoomCollisions` scan (+ records `RoomOccupant`, `RoomClash`). | any room rule |

### 3.7 Scheduling building blocks (`Alg/Scheduling/`)

Engine-agnostic pieces the CP-SAT model consumes. They lived under `Alg/ConstraintScheduling/Helpers/`
while there were two engines; the legacy search that owned that folder is gone
(ORTOOLS_ALGORITHM § 7).

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `ScheduleBlock.cs` | 118 | One placement unit: `ClassSubjects`, `Length`, `Sequence`, `ClassIds`, `TeacherIds`, `Window` (the intersection of its member classes' day windows) with `MinPeriodInclusive`/`MaxPeriodExclusive`, and the two exemption keys `ParallelKeyForClass(classId)` / `SharedKeyForTeacher(teacherId)`. | block shape, occupancy units |
| `ScheduleBlockFactory.cs` | 75 | `Build(classSubjects, settings, out errors)` — groups by `SynchronizedScheduleGroupId` only, splits weekly hours into runs of `max(MinConsecutiveHours)`, computes the window bound; a synchronized group with mismatched hours is an error, not an exception. | block shape |
| `ClassDayWindows.cs` | 78 | `Build(classes, settings, pins)` → each class's window: its shift's, widened to reach any hour a pin claims for it; `For(class)`. The shift's first hour is a hard floor, staying at it is a price (not an equality). Built once at the top of a run; the factory, the plan, the model and the checks all read it. | shifts, pins vs shifts |
| `ClassDailyLoadPlan.cs` | 103 | Even daily spread per class: `GetTargetHours(classId, day)` (**exact** in the model), `GetWeeklyTargetHours`, `CountTimetableHours` (parallel groups counted once); canonical `SchoolDays`. | daily-load rules |
| `ScheduleFeasibilityChecker.cs` | 232 | `FindBlockingProblems(classes, classSubjects, settings)` — the five pigeonhole proofs (teacher hours, assignment hours, class week, class day vs blocked hours, **visited**-classroom week) that name what ran out before a solve. Was the legacy engine's pre-flight pass. | a generation failure that needs explaining |

### 3.8 OR-Tools CP-SAT engine (`Alg/OrToolsScheduling/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `OrToolsScheduleAlgorithm.cs` | 230 | **The engine** (no interface — it is the only one) + `FixedAssignments`, `TimeLimitSeconds` (30, per solve), `TotalTimeLimitSeconds` (120, per call), `SearchWorkers`. Pipeline: `ScheduleFeasibilityChecker` → `ScheduleBlockFactory` → `OrToolsModelBuilder` → `CpSolver` → `OrToolsSolutionReader` → `BuildSchedule` (re-validates) → no-good cut → repeat within budget → `ScheduleCandidateSelector`. `DescribeFailedSolve` tells `Infeasible` (proved) from a timeout. Never touches `ScheduledHours`. | solve loop, budget, failure messages |
| `OrToolsModelBuilder.cs` | 610 | `Build(...)` → `OrToolsScheduleModel`. Sections: **1** block-start booleans, coverage, exactly-once, `IsPlacementFeasible` (helper-driven), `DescribeEmptyDomain`, **1b** pins; **2** class occupancy units, exact daily load, `AddFloatingDayStart` (contiguity along the class's *unblocked* periods), **2b** room `≤ 1`; **3** subject daily max; **4** teacher occupancy + `AddTeacherGapTerms`; **5** objective (gaps + `HardSubjectLatePenalty` + late start). `BindUnitSum` is the shared parallel/shared-lesson exemption; rooms via `GetRoomClaim` / `RoomOwnerKey` claim only what `ClassroomHelper.GetOccupiedRooms` declares. | any constraint/objective |
| `OrToolsScheduleModel.cs` | 42 | Model container (`BlockPlacement` list, vars). | |
| `OrToolsSolutionReader.cs` | 54 | `ReadTimeSlots(solver, model)` → `TimeSlot`s (labels via `ClassroomHelper.ResolveLabel`). | |

### 3.9 Fixed hours — OrarFix (`Alg/FixedSchedule/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `FixedAssignment.cs` | 31 | A HARD pin: `ClassSubject`, `Day`, `Period`, `ClockHour`. | |
| `FixedScheduleResult.cs` | 13 | `Assignments` + `Warnings`. | |
| `OrarFixLayout.cs` | 64 | Sheet names `Luni…Vineri` (`TryGetDay`), `Profesor` column, hour header parsing (`TryParseClockHour`, `FormatClockHour`). Single source of layout truth. | layout change |
| `OrarFixTemplateWriter.cs` | 69 | `Write(teachers, settings, path)` — blank template. | |
| `FixedScheduleReader.cs` | 203 | `Read(path, data, settings)` — warn-and-skip parsing (`ResolveCell`, `SplitCell` for `Class[:SUBJECT]`, `WarnOnTeacherClashes`). | pin parsing rules |
| `OrarFixChoice.cs` / `OrarFixSelector.cs` | 12 / 132 | Console prompt; sets `OrarFixExcelPath`. | console only |

### 3.10 Grading & selection (`Alg/ScheduleGrading/`, `Alg/ScheduleSelection/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `ScheduleGrader.cs` → `ScheduleGrade.cs` | 36 / 23 | `Grade(schedule)` → `TotalScore = TeacherScheduleHoleCount + HardSubjectLatePenalty` (lower is better). | |
| `TeacherScheduleHoleScorer.cs` / `TeacherDayHoleBreakdown.cs` | 47 / 18 | Gaps in a teacher's day (`Score`, `GetBreakdown`). | |
| `HardSubjectLateScorer.cs` | 26 | Late MAT/ROM penalty — **dead for imported data** (codes vs names). | |
| `ScheduleGradingSettings.cs` | 60 | **Statics**: `HardSubjectNameParts`, `HardSubjectLateStartHour` (a period index), `HardSubjectLatePenaltyPerPeriod`, and the CP-SAT-objective-only pair `SharedRoomOverlapPenaltyPerHour` (100) / `LateDayStartPenaltyPerPeriod` (1000) — an order apart on purpose, so lateness is never traded for room comfort; plus `IsHardSubject(name)`, the one test both the scorer and the objective call. | tuning |
| `ScheduleGradingExtensions.cs` | 17 | `schedule.Grade()`, `CountTeacherScheduleHoles()`. | |
| `ScheduleSelection/ScheduleCandidateSelector.cs` | 47 | `SelectForExport(schedules, n)` — valid first, then `TotalScore`, then discovery order. **The selection authority**: what the engine returns, so `First()` is the best usable timetable. | candidate ranking |

### 3.11 Export & localization

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `ScheduleExporter.cs` | 482 | Legacy 3-part workbook: `CreateOverviewSheet`, `CreateClassScheduleSheet`, `CreateTeacherScheduleSheet`, `GetSubjectColor` (unstable hash colours), `ResolveOutputFilePath` (**hardcoded root**). | legacy format |
| `UnireaScheduleLayout.cs` | 747 | The room-centric "Orar Unirea" layout as data: `Build(schedule, classes)` → `UnireaLayoutSheet`s (`Elevi_Luni…`, `Profesori_Vineri`). Sections `// ---- Class day sheets`, `// ---- Teacher day sheets`, `// ---- Shared helpers` (`GetLessonCellText`, `GetLessonLabels` — off-home-room suffixing, `ComputeHomeRooms`, blocked-hour rendering, morning/afternoon column split). | any Unirea cell/row content |
| `UnireaScheduleExporter.cs` | 237 | The layout as a styled workbook: `ExportToExcel` (to disk, **hardcoded root**) and `BuildWorkbook` (bytes, used by the web endpoint); `SuggestedFileName`. | styling / merges only |
| `UnireaCsvExporter.cs` | 123 | The layout as CSVs: `BuildFiles`, `BuildZip`, `SuggestedZipFileName`; record `UnireaCsvFile`. No styling. | CSV only |
| `Localization/Translations.cs` / `RoTranslations.cs` / `EnTranslations.cs` / `LocalizationProvider.cs` | 49 / 48 / 48 / 43 | Export label tables (`Ora`, `Sala:`, day names); `Load(language)`, `CultureFor`, `DayName`. Romanian unless `en-*`. | export wording |

---

## 4. `ScheduleMaker.Web` — Blazor Server UI

Runs at `https://localhost:62666`. DI (in `Program.cs`): `ProfileRepository`, `ScheduleGenerationService`, `SchoolDataService`, `ScheduleStateService` are **singletons**; `UiPreferences` is **scoped** (per circuit). Database: `%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db`, `EnsureCreated()` + `SchemaUpgrade.Apply`.

### 4.1 Host

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `Program.cs` | 112 | Hosting, SQLite path, DI, schema bootstrap, three plain-GET downloads: `/api/profile/export?includeSchedule=`, `/api/schedule/export/unirea-csv`, `/api/schedule/export/unirea-xlsx` (each `Cache-Control: no-store`, 404 without a schedule). | endpoints / DI |
| `App.razor` | 23 | Router; adopts the language/theme cookie into `UiPreferences` (`Prefs.Adopt`). | |
| `Pages/_Host.cshtml` | 37 | Host page: reads the prefs cookie, stamps `<html data-theme lang>`, loads `site.css`, `dragdrop.js`, `prefs.js`. | adding a static asset |
| `_Imports.razor` | 8 | Usings. | |
| `appsettings.json` / `Properties/launchSettings.json` | 10 / 11 | Logging; URLs 62666/62667. | |

### 4.2 Persistence (`Web/Data/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `Entities.cs` | 82 | `DataProfileEntity` (`Id`, `Name`, `Description`, timestamps, `RunStateJson`); per-profile rows keyed `(ProfileId, Id)`: `TeacherEntity` (`IsLocked`, `UnavailableDaysJson`, `UnavailableHoursJson`, `RestrictionsJson`), `ClassEntity` (`Profile`, `IsMorningShift`, `MaxHoursPerDay?`, `BlockedSlotsJson`), `SubjectEntity` (`MaxHoursPerDay?`, `MinConsecutiveHours`, `PreferDistributedSchedule`), `ClassSubjectEntity` (ids, hours, the three group ids, `DisplayAlias`, `PreferredClassroom`, `ScheduledHours`). | adding a column (then `SchemaUpgrade`) |
| `SchoolMakerDbContext.cs` | 53 | DbSets + composite keys. | new table (needs a DB reset) |
| `SchemaUpgrade.cs` | 151 | `Apply(db)`: `AddedColumns` (`ALTER TABLE … ADD COLUMN`, currently `Classes.BlockedSlotsJson`) and `NullableColumns` (rebuild NOT NULL → NULL, values dropped: both `MaxHoursPerDay`). Idempotent. | every entity change |
| `ProfileRepository.cs` | 550 | Rows ↔ `GetData`: `ListProfiles`, `CreateProfile`, `CreateProfileWithUniqueName`, `RenameProfile`, `DeleteProfile`, `DuplicateProfile`, `ExportProfile` / `ImportProfileAsNew` / `ImportProfileInto` (bundles; `StampProfileId`, `UniqueName`), `LoadProfile`, `LoadRunState`, `SaveProfileData` (delete-and-reinsert), `SaveRunState`, targeted `SaveTeacherConstraints` / `SaveClassBlocks`. | any mapping change |
| `ProfileRunState.cs` | 98 | The JSON blob: `Settings`, `ImportWarnings`, `SettingsProfile`/`ExcelFormat` selections (an older build's `Algorithm` is ignored on load), schedule metadata (`ScheduleLabel`, `ScheduleScore`, `ScheduleIsValid`, `ScheduleErrors`), `Slots` (`SlotState`: `Id`, `ClassId`, `ClassSubjectId`, `Day`, `Hour`, `Classroom`), `Snapshots` (`ScheduleSnapshot`); `Repaired()` normalises stale values. | run-state shape |
| `ProfileBundle.cs` / `ProfileBundleException.cs` | 129 / 33 | Portable profile file v1: `ReadAsync` (validation ladder → exception carrying a `UiStrings` key), `ToBytes`, `SuggestedFileName`, `Counts()`, `Normalize`. | file format |

### 4.3 Services (`Web/Services/`)

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `SchoolDataService.cs` | 1165 | **The hub.** Owns the active profile's `Data` (`GetData`), `Settings`, run state; `event ActiveProfileChanged`; one lock. Groups (grep the anchor): profiles (`SwitchProfile`, `CreateProfile`, `RenameProfile`, `DuplicateProfile`, `DeleteProfile`), bundles (`ExportActiveProfile`, `ImportProfileFromBundle`, `ReplaceActiveProfileFromBundle`), schedule + snapshots (`PersistSchedule`, `SaveSnapshot`, `RestoreSnapshot`, `DeleteSnapshot`, `RebuildActiveSchedule`, `PruneScheduleForData`), settings (`CloneSettings`, `PresetSettings`, `SaveSettings`, `SaveGenerateSelections`), sources (`ImportFromExcelAsync` → new profile named after the file unless the active one is empty; `Clean`), catalog write-through mutators (`AddTeacher`/`RemoveTeacher`, `AddClass`/`RemoveClass`, `AddSubject`/`RemoveSubject`, `AddAssignment`/`RemoveAssignment` → `PersistData`, which also **drops the profile's stale import warnings** — the import itself passes `catalogEdited: false`), blocked hours (`BlockTeacherHour`/`UnblockTeacherHour`, `BlockClassPeriod`/`UnblockClassPeriod` — row-only saves, no event), **`CloneDataForGeneration()`** (fresh `LoadProfile` copy for a generation run, so a later catalog edit cannot rewrite a produced timetable; it carries **no** import warnings), `ImportWarnings` (the import's own frozen record, for the Data page). | anything the pages do to data |
| `ScheduleGenerationService.cs` | 190 | `Generate(data, settings, profile, format, export)` → `ScheduleGenerationResult`: sets `RuntimeSchoolSettings`, refuses an empty catalog (`gen.error.noData`), reads OrarFix pins + `BuildManualPins` (**hand-placed** slots only, `Id != 0`, matched by **name**, all HARD), runs `ScheduleGenerator.GenerateBestSchedules`, optional `ScheduleExportBatch`; `FindCatalogWarnings` (live: no hours / no room / no assignments), `BuildSharedRoomRows`, `BuildSlotRows`. | generation behaviour |
| `ScheduleGenerationResult.cs` | 75 | DTO: counts, `Schedule`, `Settings`, `CatalogWarnings` (recomputed per run — **not** the profile's stored import warnings), `SharedRoomHours` (`ScheduleSharedRoomRow` — the priced room collisions this timetable settled for), `FixedLessonWarnings`, `Conflicts`, `Slots` (`ScheduleSlotRow`), `ExportedPaths`, `ExportError`. | |
| `ScheduleStateService.cs` | 246 | The viewed/edited schedule: `Current`, `Settings`, `Label`, `Set`, `Clear`, `ReloadFromActiveProfile`, `EnsureEditable`, `PlacedHours`, **`CanPlace(cs, day, clockHour, settings, ignoreTimeSlotId?)`** (window → blocks via `TeacherRestrictionHelper` → teacher/class busy → room via `ClassroomHelper`), `Place`, `MoveSlot`, `RemoveSlot` (both stamp a non-zero `Id` — the marker that makes a lesson a pin), `NextSlotId`. `CanPlace` bounds by the **school day**, not the class's shift. Errors are `place.err.*` keys + args. | editor rules |
| `UiPreferences.cs` | 150 | Scoped viewer state: `Language`, `Theme`, `T(key, args)`, `TOrSelf`, `Day`, `Adopt`, `SetLanguage`/`SetTheme`/`Toggle*` (cookie via `prefs.js`), `event Changed`. | |
| `UiStrings.cs` | 495 | `UiLanguage` + the whole text table, both languages, grouped by `// ---- … ----`: App shell, Header tools, Navigation, Shared labels, Days, Menu, Data Management, Data source, Profile files, Teachers, Classes, Subjects, Profiles, Generate, Schedule view & editor, Blocked hours, Placement rules. `Get`, `Has`, `CultureFor`, `TagFor`, `ParseLanguage`. | every new string |
| `DataSourceInfo.cs` / `ExcelImportOutcome.cs` | 23 / 13 | "Where the data came from" as key + args; `(CreatedProfile, ProfileName)`. | |

### 4.4 Pages (`Web/Pages/`) — all `@inherits LocalizedComponentBase`

| Route | File | ~ | What it does (anchors) |
|---|---|---|---|
| `/` | `Index.razor` | 33 | Menu cards + data-source line. |
| `/data` | `DataManagement.razor` | 248 | Counts; Excel upload (`ImportFromExcel`), profile-file import/export (`ImportProfileFile`, `Describe`), `Clean`, `Reset`. |
| `/teachers` | `Teachers.razor` | 172 | Teacher CRUD; **the only place assignments are created** (`AddAssignment` with class, subject, optional room, hours; `AssignmentDraft`). |
| `/classes` | `Classes.razor` | 126 | Class CRUD (`AddClass`: name, track, **shift** — it sets the class's earliest hour, optional max/day); read-only assignment list with rooms. |
| `/subjects` | `Subjects.razor` | 94 | Subject CRUD (`AddSubject`). |
| `/profiles` | `Profiles.razor` | 118 | Create/switch/duplicate/rename/delete (no confirm). |
| `/generate` | `Generate.razor` | 275 | Preset/format pickers (saved per profile), `GenerateAsync` on `Task.Run`, results tables. No engine picker — there is one engine. |
| `/schedule` | `ScheduleView.razor` | 1455 | Markup in order: controls panel (perspective Teacher/Class/Classroom, edit-board dropdowns, Fresh schedule, **Export Excel** link); Snapshots panel (folded, `_snapshotsOpen`); teacher edit board (`---- Teacher edit board`); class edit board (`---- Class edit board`); read-only master grid (`---- Read-only master grid`). `@code` anchors: `OpenBoard`/`BackToOverview`, `OnDragStart`/`OnSlotDragStart`/`OnDragEnd`/`OnDrop`/`OnCellClick`, `Place`/`MoveSlot`/`RemoveSlot`, `PendingPlacement`/`IsRefused` (red shading), block editor (`ConfirmBlock`, `UnblockTeacherHour`, `UnblockClassPeriod`, `BlockTileText`), snapshots (`SaveSnapshot`/`RestoreSnapshot`/`DeleteSnapshot`), grid rows (`GetRows`, `SlotsAt`, `CellLines`, `ClassBoardHours`); room choice (`---- Room choice`: `RoomOptions`, `ChosenRoom`, `OnRoomChoice`, `OnSlotRoom`, and the `roomPicker` / `placedRoomPicker` / `roomLabel` fragments at the top of the file). |

### 4.5 Shared & static assets

| File | ~ | What it holds | Open when |
|---|---|---|---|
| `Shared/MainLayout.razor` | 149 | Top nav (tab order Menu → Data Management → Schedule → Profiles → Generate), profile switcher, page zoom, corner language/theme toggles; `WideRoutes` (full-width pages), `DataSectionRoutes` (which routes light the Data tab). | nav / layout |
| `Shared/DataSubNav.razor` | 8 | Sub-nav of the data section. | adding a data page |
| `Shared/LocalizedComponentBase.cs` | 52 | Base class: injects `Prefs`, re-renders on `Changed`; hooks `OnInitializedCore` / `DisposeCore`. | never — inherit it |
| `wwwroot/css/site.css` | 1374 | All styling. Colour tokens in `:root` (light) and `[data-theme="dark"]`; board/post-it classes (`pi-main`, `pi-alt`, `pi-room` / `pi-room-one` + `.has-room`, `.for-class`), `.page.wide`, sticky grid heads, `--cols`/`--col-min` fit rule. | any visual change |
| `wwwroot/js/dragdrop.js` | 61 | Browser half of drag-and-drop: `dragover` preventDefault + `dataTransfer.setData`. No rules live here. | drag glitches |
| `wwwroot/js/prefs.js` | 19 | `scheduleMakerPrefs.save` — writes the cookie, flips `<html data-theme lang>`. | |

---

## 5. `ScheduleMaker.Tests` — xUnit, sequential, **no engine ever runs**

Run: `dotnet test ScheduleMaker.Tests/ScheduleMaker.Tests.csproj` (~10 s). Keep new tests engine-free (scope note in `TestSetup.cs`).

| File | ~ | Facts | Covers |
|---|---|---|---|
| `TestSetup.cs` | 18 | — | Disables parallelization (statics); the scope rule. |
| `Builders.cs` | 189 | — | Hand-built `ExcelWorkbookSnapshot`s (`Workbooks.*`) for importer tests — no fixture files. |
| `TempWorkbook.cs` | 94 | — | Writes throwaway real `.xlsx` files (reader, pin reader, upload path). |
| `SqliteTestHost.cs` | 67 | — | The web singletons over a throwaway SQLite file. |
| `ExcelReaderTests.cs` | 156 | 7 | `ExcelScheduleDataReader` + `GetData` entry. |
| `ExcelImportTests.cs` | 361 | 24 | Schema + every derivation rule of the importer. |
| `SchoolSettingsTests.cs` | 215 | 17 | The school day, the two shift windows, the `AfternoonGrades` rule, a pin widening a window, label-only formatting. |
| `ScheduleConflictTests.cs` | 500 | 25 | `Schedule.GetConflicts` incl. rooms and blocks, and the visitor-vs-owner line: what is a conflict, what is only a reported shared-room hour. |
| `ScheduleFeasibilityTests.cs` | 280 | 13 | `ScheduleFeasibilityChecker`'s five counts (incl. visited-vs-base rooms), `ClassDayWindows` (shift window, pin widening) and `IsHardSubject`. |
| `FixedScheduleReaderTests.cs` | 230 | 12 | OrarFix parsing + warnings, incl. a pin before an afternoon class's shift. |
| `ExcelExportTests.cs` | 271 | 8 | Both workbook writers' cell text, blocked-hour rendering. |
| `UnireaCsvExportTests.cs` | 478 | 19 | `UnireaScheduleLayout` via the CSV exporter. |
| `ProfileRepositoryTests.cs` | 227 | 10 | Row ↔ `GetData` round trips. |
| `ProfileBundleTests.cs` | 130 | 9 | Portable file round trip + refusals. |
| `SchemaUpgradeTests.cs` | 214 | 6 | Old-shape databases keep working. |
| `SchoolDataServiceTests.cs` | 334 | 19 | Upload path, write-through edits, generation copy. |
| `ScheduleStateServiceTests.cs` | 215 | 9 | Editor placement rules — the classroom rule especially, visited (refused) vs base room (allowed) — and the id that marks a lesson hand-placed. |
| `ScheduleGenerationServiceTests.cs` | 65 | 3 | The empty-catalog guard only. |

---

## 6. Call chains — follow these instead of searching

```
CONSOLE default run
  Program.cs: SettingsSelector → ExcelFormatSelector → OrarFixSelector   (all into RuntimeSchoolSettings)
  → ScheduleExample.DemonstrateUsage
      GetData(path) → FixedScheduleReader.Read → new OrToolsScheduleAlgorithm → ScheduleGenerator.GenerateBestSchedules(10, 15)
      → schedule.GetConflicts() / schedule.Grade() → ScheduleExporterFactory.Create → ScheduleExportBatch.Export

WEB generate
  Generate.razor.GenerateAsync → DataService.CloneDataForGeneration() + CloneSettings()
  → ScheduleGenerationService.Generate   (sets RuntimeSchoolSettings; FixedScheduleReader + BuildManualPins → engine.FixedAssignments)
      → ScheduleGenerator.GenerateBestSchedules → GetConflicts → [ScheduleExportBatch]
  → ScheduleState.Set → SchoolDataService.PersistSchedule → ProfileRepository.SaveRunState

WEB Excel upload
  DataManagement.ImportFromExcel → SchoolDataService.ImportFromExcelAsync (temp file → GetData)
  → ProfileRepository.CreateProfileWithUniqueName + SaveProfileData → LoadActive → ActiveProfileChanged

WEB editor drop / click
  dragdrop.js (browser) → ScheduleView.OnDrop → Place | MoveSlot
  → ScheduleStateService.CanPlace (TeacherRestrictionHelper → busy checks → ClassroomHelper) → Place
  → SchoolDataService.PersistSchedule → ProfileRepository.SaveRunState
  ScheduleView.OnCellClick (empty cell, nothing selected) → ConfirmBlock
  → SchoolDataService.BlockTeacherHour | BlockClassPeriod → ProfileRepository.SaveTeacherConstraints | SaveClassBlocks

WEB export download
  <a href="/api/schedule/export/unirea-xlsx"> → Program.cs MapGet → UnireaScheduleExporter.BuildWorkbook(ScheduleState.Current, Data.Classes)
  <a href="/api/profile/export">             → Program.cs MapGet → SchoolDataService.ExportActiveProfile → ProfileBundle.ToBytes

ENGINE internals
  OrToolsScheduleAlgorithm.GenerateBestMany
  → ClassDayWindows.Build            (shift windows, widened by the pins)
  → ScheduleFeasibilityChecker.FindBlockingProblems      (stops here with a "what ran out" message)
  → ScheduleBlockFactory.Build → OrToolsModelBuilder.Build (sections 1–5, built once)
  → CpSolver.Solve (≤30 s each, ≤120 s total) → OrToolsSolutionReader.ReadTimeSlots
  → BuildSchedule ( GetConflicts + GetDailyLoadConflicts + GetClassScheduleHoleConflicts )
  → no-good cut → next solve → ScheduleCandidateSelector.SelectForExport
```

---

## 7. Cross-file rules to keep in mind (details in CLAUDE.md)

- **Authorities:** availability → `TeacherRestrictionHelper`; rooms → `ClassroomHelper`; validity → `Schedule.GetConflicts`; candidate order → `ScheduleCandidateSelector`. Never add a parallel check in the engine or the editor — the CP-SAT model is meant to be the validator's structural twin (ORTOOLS_ALGORITHM § 5).
- **Statics read at construction:** `RuntimeSchoolSettings.*`, `ScheduleGradingSettings.*`. Set them before `new`-ing the engine or an exporter.
- **Period vs clock:** `TimeSlot.Hour` and `ClassBlockedSlot.Period` are 0-based periods; `TeacherRestriction` and room bookings are clock hours; convert only through `SchoolSettings.GetClockHour`.
- **Nullable limits:** `Class.MaxHoursPerDay`, `Subject.MaxHoursPerDay` are `int?`; test with `is int limit`, never `>`.
- **Monday–Friday is hardcoded** in ~6 places (list: SCHEDULEMAKER_CONTEXT § 2).
- **Hardcoded export root** in `ScheduleExporter`, `UnireaScheduleExporter`, `ScheduleExportBatch` — known issue, leave alone unless asked.
- **Web strings** only in `UiStrings.cs`; **web colours** only as `site.css` tokens; **new entity columns** only with a `SchemaUpgrade` row.
- **Generation input in the web app** is `CloneDataForGeneration()`, never `Data` and never a workbook re-read.

## 8. Do not read (dead or clutter)

`Examples/ExcelExportExample.cs`, `ClassSubject.ScheduledHours` (persisted, written by nothing), `Class.TimeSlots`, `Subject.PreferDistributedSchedule`, `Teacher.IsLocked`, `TeacherRestrictionHelper.CanTeachBlock`, `epplus.json`, `orarfix_wip_backup.patch`, the `*_Expired*.xlsx` workbooks. Full inventory: SCHEDULEMAKER_CONTEXT § 12.3.

## Keeping this map current

A file added, removed, renamed or re-purposed → update its row here (and the route in § 1 if one changes) in the same commit. Sizes may drift; responsibilities must not.
