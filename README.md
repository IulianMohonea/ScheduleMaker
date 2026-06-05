# ScheduleMaker

ScheduleMaker is a C#/.NET console project for generating school timetables from class, teacher, subject, and curriculum data. It imports real data from an Excel workbook (or falls back to built-in sample data), builds a timetable with one of two interchangeable scheduling engines, scores the results, validates timetable rules, and exports formatted Excel workbooks with EPPlus.

## Current Status

- Imports real school data from an Excel workbook (`Date_Reale.xlsx`) covering classes, teachers, subjects, weekly hours, and rooms. When no path is supplied it loads built-in Romanian high-school sample data instead.
- Offers two scheduling engines selectable at startup:
  - **Google OR-Tools (CP-SAT)** - a complete constraint solver that finds an objective-optimal feasible schedule or proves none exists. This is the current primary engine.
  - **Legacy early-first** - the original constraint-based backtracking search.
- Generates a pool of candidate schedules, scores them, and exports the best ones.
- Prevents class and teacher conflicts at the same day/hour.
- Requires every class-subject assignment to receive exactly its required weekly hours.
- Honors teacher restrictions (unavailable days, unavailable hours, day + clock-hour-range rules) as hard constraints.
- Keeps each class day hole-free and matched to a planned daily hour load.
- Co-places genuinely split lessons (`FR/GER`, `MUZ/DES`) in the same hour, while keeping ordinary subjects (including a second teacher on the same subject) in separate hours.
- Minimizes teacher schedule gaps and penalizes hard subjects (Math/Romanian) placed late in the day.
- Exports an overview sheet, one timetable sheet per class, and a teacher schedule sheet, batching the top N schedules into a timestamped folder.

## Code Skeleton

```text
ScheduleMaker/
+-- README.md
+-- ProiectOrarV2.sln
+-- Date_Reale.xlsx                              # Real input workbook (classes + teachers)
+-- ProiectOrarV2/
    +-- Program.cs                               # Entry point, console flow, diagnostic switches
    +-- ProiectOrarV2.csproj
    +-- UnireaSettings.json                      # Settings profile for the Unirea school
    +-- Algorithm/
    |   +-- GetData.cs                           # Loads data from Excel or built-in sample data
    |   +-- IScheduleAlgorithm.cs                # Common engine interface
    |   +-- ScheduleAlgorithmFactory.cs          # Builds the selected engine
    |   +-- ScheduleGenerator.cs                 # Public facade for schedule generation
    |   +-- ScheduleExporter.cs                  # Exports a schedule to an Excel workbook
    |   +-- ScheduleExportBatch.cs               # Writes the top N schedules to a folder
    |   +-- ScheduleExtensions.cs                # Conflict detection and schedule helpers
    |   +-- Import/                              # Excel reading + domain import
    |   |   +-- ExcelScheduleDataReader.cs
    |   |   +-- ExcelScheduleDataImporter.cs
    |   |   +-- ExcelWorkbookSnapshot.cs / ExcelWorksheetSnapshot.cs / ExcelCellSnapshot.cs
    |   |   +-- ExcelScheduleDataImportResult.cs
    |   +-- OrToolsScheduling/                   # Google OR-Tools CP-SAT engine
    |   |   +-- OrToolsScheduleAlgorithm.cs
    |   |   +-- OrToolsModelBuilder.cs
    |   |   +-- OrToolsBlock.cs / OrToolsBlockBuilder.cs
    |   |   +-- OrToolsScheduleModel.cs
    |   |   +-- OrToolsSolutionReader.cs
    |   +-- ConstraintScheduling/                # Legacy early-first engine
    |   |   +-- EarlyFirstScheduleAlgorithm.cs
    |   |   +-- Randomization/ScheduleSearchRandomizer.cs
    |   |   +-- Helpers/
    |   |       +-- ScheduleBlock.cs / ScheduleBlockFactory.cs
    |   |       +-- ClassDailyLoadPlan.cs
    |   |       +-- SchedulePlacement.cs / SchedulePlacementContext.cs
    |   |       +-- ScheduleSearch.cs / SchedulingGrid.cs
    |   +-- ScheduleGrading/                     # Quality scoring
    |   |   +-- ScheduleGrader.cs / ScheduleGrade.cs
    |   |   +-- TeacherScheduleHoleScorer.cs / TeacherDayHoleBreakdown.cs
    |   |   +-- HardSubjectLateScorer.cs
    |   |   +-- ScheduleGradingSettings.cs / ScheduleGradingExtensions.cs
    |   +-- ScheduleSelection/
    |   |   +-- ScheduleCandidateSelector.cs     # Picks the best-scoring schedules
    |   +-- TeacherRestrictions/
    |   |   +-- TeacherRestrictionHelper.cs
    |   +-- Localization/                        # English/Romanian export strings
    |   |   +-- Translations.cs / EnTranslations.cs / RoTranslations.cs / LocalizationProvider.cs
    |   +-- Settings/
    |   |   +-- SchoolSettings.cs / RuntimeSchoolSettings.cs
    |   |   +-- SettingsProfile.cs / SettingsSelector.cs
    |   |   +-- AlgorithmChoice.cs / AlgorithmSelector.cs
    |   |   +-- DataPathResolver.cs
    |   +-- Models/
    |       +-- Class.cs / Teacher.cs / Subject.cs / ClassSubject.cs
    |       +-- TeacherRestriction.cs / TimeSlot.cs / Schedule.cs
    +-- Examples/
        +-- ScheduleExample.cs                   # End-to-end load -> generate -> validate -> export
        +-- ExcelExportExample.cs
```

## Main Models

- `Class` - school class/grade, shift (morning/afternoon), maximum hours per day, assigned subjects.
- `Teacher` - teacher profile, unavailable days/hours, restriction rules, assigned subjects.
- `TeacherRestriction` - a "no teaching" rule for a day and optional clock-hour range.
- `Subject` - curriculum subject with daily and consecutive-hour preferences.
- `ClassSubject` - link between a class, subject, teacher, and required weekly hours. Also carries the grouping keys that drive co-placement:
  - `ParallelGroupId` - lessons that share this id occupy a single class timetable cell (co-taught split groups).
  - `SynchronizedScheduleGroupId` - lessons that must start at the same time (language splits).
  - `SharedLessonGroupId` - lessons that share a room/resource.
- `TimeSlot` - one scheduled lesson for a class on a day/hour.
- `Schedule` - collection of all scheduled lessons plus validation and scoring helpers.

## Settings

At startup the app asks which settings profile to use, then which scheduling engine to run:

```text
Available settings:
  1. DefaultSettings
  2. UnireaSettings

Available algorithms:
  1. Legacy   (early-first backtracking)
  2. Google   (OR-Tools CP-SAT)
```

`DefaultSettings` uses in-code defaults and does not read from JSON. `UnireaSettings` reads from `ProiectOrarV2/UnireaSettings.json`:

```json
{
  "StartingHourMorning": 8,
  "StartingHourAfternoon": 13,
  "Language": "ro-RO",
  "ScheduleExportCount": 10,
  "ScheduleCandidatePoolSize": 15,
  "DataExcelPath": "Date_Reale.xlsx"
}
```

- `StartingHourMorning` / `StartingHourAfternoon` - clock hour each shift begins.
- `Language` - `ro-RO` or `en-US`; controls export labels and day names.
- `ScheduleCandidatePoolSize` - how many candidate schedules to generate.
- `ScheduleExportCount` - how many of the best candidates to export.
- `DataExcelPath` - input workbook. Relative paths are searched in and above the working directory and the app base directory by `DataPathResolver`; an empty value falls back to the built-in sample data.

The scheduler stores `TimeSlot.Hour` as a zero-based period index (`0, 1, 2, ...`). When exporting or printing, the period index is converted into a clock hour:

```text
Morning class:   StartingHourMorning + period index
Afternoon class: StartingHourAfternoon + period index
```

For example, with the current Unirea settings, period `0` is `8:00-9:00` for a morning class and `13:00-14:00` for an afternoon class. Exports show the clock-hour range only (for example `8:00-9:00`), without the raw period index.

## Data Import

`GetData` decides the source from the supplied path:

- `.xlsx` / `.xlsm` / `.xls` -> `ExcelScheduleDataImporter` reads two worksheets:
  - **Clase - rezumat**: per class, the hours per week and rooms for each subject.
  - **Profesori - rezumat**: per teacher, the hours of each subject taught to each class.
- No path -> built-in Romanian high-school sample data (24 classes, 60 teachers, 24 subjects).
- CSV import is not implemented and throws `NotSupportedException`.

The importer cross-references the two sheets to build `ClassSubject` assignments, infers subject defaults (max hours per day, minimum consecutive hours), detects language groups and parallel splits, and records import warnings for inconsistencies.

## Scheduling Engines

Both engines implement `IScheduleAlgorithm` (`Generate`, `GenerateMany`, `GenerateBestMany`) and produce the same `Schedule` shape, so they are drop-in replacements. `ScheduleAlgorithmFactory.Create` builds the one chosen at startup.

### Google OR-Tools (CP-SAT) - primary engine

`OrToolsScheduleAlgorithm` translates the domain into a CP-SAT model (`OrToolsModelBuilder`) and solves it with the OR-Tools solver. Unlike a heuristic search, it is complete: it finds a feasible, objective-optimal schedule whenever one exists, or reports that none does.

```text
OrToolsScheduleAlgorithm.GenerateBestMany(...)
    |
    +-- Build placement "blocks" (runs of consecutive periods)         [OrToolsBlockBuilder]
    +-- Build per-class daily load targets                             [ClassDailyLoadPlan]
    +-- Load teacher restrictions                                      [TeacherRestrictionHelper]
    +-- Build the CP-SAT model                                         [OrToolsModelBuilder]
    |       Variables:   block-start booleans s[block, day, startPeriod]
    |       A block of length L placed at startPeriod occupies L consecutive cells.
    +-- Solve (time limit ~30s, multiple search workers)
    +-- Read the solution back into TimeSlots                          [OrToolsSolutionReader]
    +-- For additional distinct schedules: add a no-good cut and re-solve
    +-- Validate + score each schedule
```

Constraints encoded in the model:

- **Each block placed exactly once** across all (day, startPeriod) choices.
- **Class occupancy per cell**: lessons in the same class that share a `ParallelGroupId` collapse into one "unit", so a co-taught hour counts as a single timetable hour. Because occupancy is boolean, this also enforces class no-double-booking.
- **Exact daily load + no holes**: each class day fills exactly its target hours as a hole-free prefix (Hour 1, 2, 3, ...).
- **Subject daily maximum**: a subject cannot exceed `Subject.MaxHoursPerDay` for a class on one day.
- **Teacher no double-booking**: a teacher occupies at most one cell per period.
- **Teacher restrictions**: any restricted (day, period) is removed from a block's feasible placements, so the solver cannot use it.

Objective (minimized):

- Teacher schedule gaps (free periods sandwiched between lessons on the same day).
- Hard-subject-late penalty for Math/Romanian placed in later periods.

### Legacy early-first engine

`EarlyFirstScheduleAlgorithm` is the original constraint-based backtracking search. It builds the same blocks and daily-load plan, then places blocks earliest-first across a Monday-Friday grid, choosing the most-constrained block first and backtracking when a placement makes the rest infeasible.

```text
Priority order when choosing the next block:
  1. Fewest valid placements available
  2. Longer consecutive block length
  3. Higher weekly hour requirement
  4. Earlier possible placement
  5. Stable class/subject ordering
```

It enforces the same hard rules as the CP-SAT model (class/teacher conflicts, exact weekly hours, daily load, no holes, subject/class daily limits, teacher restrictions, consecutive-hour blocks).

## Parallel / Co-Taught Lessons

Most subjects must never put two teachers of the same class in the same hour - including a subject that lists a main teacher for all hours plus a second teacher for a few extra hours. Those second teachers get their own hours.

The only genuine same-hour splits are subjects the school encodes as **combined codes containing a slash**:

- `FR/GER` - French and German taught to two halves of the class at once.
- `MUZ/DES` - Music and Visual Arts taught to two halves at once.

The importer flags a class-subject as a parallel split only when the subject code is a combined (slash) code and multiple teachers each cover the class hours. Second foreign languages in grades 9-12 are additionally tied together with a `SynchronizedScheduleGroupId` so the split groups start at the same time.

## Teacher Restrictions

`TeacherRestrictionHelper` enforces, as hard constraints:

- `Teacher.UnavailableDays` - whole-day blocks.
- `Teacher.UnavailableHours` - specific period-index blocks.
- `Teacher.Restrictions` - day plus optional clock-hour-range rules (converted to real clock hours per shift before checking).

In the CP-SAT engine, restricted slots are never added to a block's candidate placements, so the solver cannot schedule there. In the legacy engine the same check filters candidate placements. After solving, `Schedule.GetConflicts` re-validates against the restrictions.

## Scoring and Candidate Selection

`ScheduleGrader` assigns each schedule a total score (lower is better):

```text
TotalScore = teacher schedule holes + hard-subject-late penalty
```

- **Teacher schedule holes** (`TeacherScheduleHoleScorer`): free periods between a teacher's lessons on the same day.
- **Hard-subject-late penalty** (`HardSubjectLateScorer`): Math/Romanian placed at or after a configured period (`ScheduleGradingSettings`).

`ScheduleCandidateSelector.SelectForExport` generates `ScheduleCandidatePoolSize` candidates and exports the best `ScheduleExportCount` by score (ties broken by generation order).

## Validation

`Schedule.GetConflicts()` validates a finished schedule by checking:

- teacher overlaps,
- class overlaps,
- missing or extra weekly hours,
- class daily load targets,
- class schedule holes,
- subject daily limits,
- class daily limits,
- teacher unavailable/restricted slots.

The generated `Schedule` stores `RequiredClassSubjects`, so validation can detect even a subject that received zero scheduled lessons.

## Excel Export

`ScheduleExporter` writes one workbook per schedule with:

- an **overview** sheet (metadata, totals, teacher list),
- one **timetable sheet per class** (days as columns, clock-hour ranges as rows, color-coded subjects),
- a **teacher schedule** sheet ("Profesori") listing each teacher's lessons sorted by day and then by actual clock hour.

`ScheduleExportBatch` exports the selected schedules as `Schedule_01.xlsx`, `Schedule_02.xlsx`, ... into a timestamped, per-profile folder under:

```text
C:\Users\IulianMohonea\PersonalStuff\Generated Schedules\<timestamp>_<profile>\
```

## How to Run

```powershell
dotnet run --project ProiectOrarV2
```

The app prompts for a settings profile and a scheduling engine, loads the configured data workbook, generates and scores candidate schedules, validates the best one, and exports the top schedules to the output folder.

Optional arguments:

- `--data-excel <path>` - override the input workbook for this run.
- `--inspect-excel <path>` - print the first rows of each worksheet (raw cell dump).
- `--analyze-excel-data <path>` - import a workbook and print class/subject/teacher counts and warnings.
- `--verify-full-generation` - smoke test the legacy engine on sample data.
- `--verify-best-generation` - smoke test the legacy best-of-N flow with Unirea settings.
- `--verify-ortools-generation [count]` - smoke test the OR-Tools engine and print the best grade.

## Still To Be Done

- Implement real CSV import in `GetData.ReadFromCSV()` (currently throws).
- Make the output directory and other paths configurable instead of hardcoded.
- Add room capacity / room availability constraints.
- Expand the objective (subject distribution preferences, balanced workload weighting).
- Add automated tests for import, generation, scoring, validation, and Excel export.
- Replace the console demo flow with a clearer application interface or service layer.
- Clean up remaining placeholder symbols in console output.
```
