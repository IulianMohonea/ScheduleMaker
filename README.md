# ScheduleMaker

ScheduleMaker is a C#/.NET 8 console project for generating a school timetable from class, teacher, subject, and curriculum data. The current version uses hardcoded sample data, creates a constraint-based early-first schedule, validates timetable rules, and exports formatted Excel workbooks with EPPlus.

## Current Status

- Loads sample data for 24 classes, 60 teachers, 24 subjects, Romanian high-school profiles, and weekly class-subject assignments.
- Generates schedules for all classes, one class, or a selected group of classes using a constraint-based early-first algorithm.
- Prioritizes placing lessons as early as possible in the week.
- Prevents class and teacher conflicts at the same day/hour.
- Requires every class-subject assignment to receive exactly its required weekly hours.
- Tracks scheduled lessons as `TimeSlot` objects.
- Exports an Excel file with an overview sheet, one timetable sheet per class, and a teacher schedule sheet.
- Includes console examples that demonstrate data loading, schedule generation, validation, and export.

## Code Skeleton

```text
ScheduleMaker/
+-- README.md
+-- ProiectOrarV2.sln
+-- ProiectOrarV2/
    +-- Program.cs
    +-- ProiectOrarV2.csproj
    +-- UnireaSettings.json
    +-- Algorithm/
    |   +-- GetData.cs                       # Loads sample data; CSV import is still a placeholder
    |   +-- ScheduleGenerator.cs             # Public facade for schedule generation
    |   +-- ScheduleExporter.cs              # Exports schedules to Excel
    |   +-- ScheduleExtensions.cs            # Helper methods for schedules
    |   +-- Settings/
    |   |   +-- RuntimeSchoolSettings.cs
    |   |   +-- SchoolSettings.cs
    |   |   +-- SettingsProfile.cs
    |   |   +-- SettingsSelector.cs
    |   +-- ConstraintScheduling/
    |   |   +-- EarlyFirstScheduleAlgorithm.cs
    |   |   +-- Helpers/
    |   |       +-- ScheduleBlock.cs
    |   |       +-- ScheduleBlockFactory.cs
    |   |       +-- ClassDailyLoadPlan.cs
    |   |       +-- SchedulePlacement.cs
    |   |       +-- SchedulePlacementContext.cs
    |   |       +-- ScheduleSearch.cs
    |   |       +-- SchedulingGrid.cs
    |   +-- Models/
    |       +-- Class.cs
    |       +-- Teacher.cs
    |       +-- Subject.cs
    |       +-- ClassSubject.cs
    |       +-- Schedule.cs
    |       +-- TimeSlot.cs
    +-- Examples/
        +-- ScheduleExample.cs
        +-- ExcelExportExample.cs
```

## Main Models

- `Class` - school class/grade, shift, maximum hours per day, assigned subjects.
- `Teacher` - teacher profile, unavailable days/hours, assigned subjects.
- `Subject` - curriculum subject with daily and consecutive-hour preferences.
- `ClassSubject` - link between a class, subject, teacher, and required weekly hours.
- `TimeSlot` - one scheduled lesson for a class on a day/hour.
- `Schedule` - collection of all scheduled lessons plus validation helpers.

## Settings

At startup, the app enumerates the available settings profiles and asks which one to use:

```text
1. DefaultSettings
2. UnireaSettings
```

`DefaultSettings` uses in-code defaults and does not read from JSON. `UnireaSettings` reads from `ProiectOrarV2/UnireaSettings.json`:

```json
{
  "StartingHourMorning": 8,
  "StartingHourAfternoon": 14,
  "Language": "ro-RO"
}
```

The scheduler stores `TimeSlot.Hour` as a zero-based period index:

```text
0, 1, 2, 3, 4, ...
```

When exporting or printing a timetable, the period index is converted into a clock hour:

```text
Morning class:   StartingHourMorning + period index
Afternoon class: StartingHourAfternoon + period index
```

For example, with the current Unirea settings, period `0` is `8:00-9:00` for a morning class and `14:00-15:00` for an afternoon class.

## Scheduling Algorithm Scheme

The scheduling flow is intentionally split into a small public facade, a readable algorithm class, and focused helper classes.

```text
ScheduleGenerator
    |
    v
EarlyFirstScheduleAlgorithm.Generate(...)
    |
    +-- Select class-subject requirements
    |
    +-- Reset previous ScheduledHours counters
    |
    +-- Build schedule blocks
    |       Example:
    |       9A + Mathematics + Teacher X = 4h/week
    |       becomes several ScheduleBlock items.
    |
    +-- Build class daily load targets
    |       Example:
    |       31h/week becomes Monday 7h,
    |       Tuesday-Friday 6h.
    |
    +-- Search for valid placements
    |       Uses Monday-Friday, Hour 1..MaxHoursPerDay.
    |       Candidate slots are always tried earliest first.
    |
    +-- Place blocks into SchedulePlacementContext
    |       Tracks occupied classes, occupied teachers,
    |       subject hours per day, class hours per day,
    |       daily load targets, compact class days,
    |       and total scheduled hours.
    |
    +-- Backtrack when blocked
    |       If a later requirement cannot be placed,
    |       undo the previous placement and try the next slot.
    |
    +-- Build and validate final Schedule
```

### Hard Rules

The algorithm treats these as mandatory constraints:

- A class cannot have two lessons in the same day/hour.
- A teacher cannot teach two classes in the same day/hour.
- Every `ClassSubject` must be scheduled for exactly `NumberOfHoursPerWeek`.
- Each class must match its planned daily hour load.
- Each class day must have no holes: if a class has 6 hours that day, they must be Hours 1-6.
- A subject cannot exceed `Subject.MaxHoursPerDay` for the same class.
- A class cannot exceed `Class.MaxHoursPerDay`.
- Teacher unavailable days and unavailable hours are respected.
- Subjects with `MinConsecutiveHours` are scheduled as consecutive blocks when possible.

### Early-First Priority

The grid is ordered like this:

```text
Monday Hour 1
Monday Hour 2
Monday Hour 3
...
Tuesday Hour 1
Tuesday Hour 2
...
Friday Hour N
```

For each scheduling block, valid placements are tried in this order. This means the algorithm naturally fills earlier hours before later ones, while still respecting teacher and class conflicts.

### Daily Load Priority

Each class receives a planned number of hours for each school day. The weekly total is divided as evenly as possible across Monday-Friday, and any remainder is assigned to earlier days.

Examples:

```text
30 hours/week -> Monday 6, Tuesday 6, Wednesday 6, Thursday 6, Friday 6
31 hours/week -> Monday 7, Tuesday 6, Wednesday 6, Thursday 6, Friday 6
33 hours/week -> Monday 7, Tuesday 7, Wednesday 7, Thursday 6, Friday 6
```

This keeps Friday at a normal load instead of allowing the schedule to overfill earlier days and leave Friday too short.

### No Class Holes

Class schedules are compact from the first hour of the day. If a class has lessons on a day, they must start at Hour 1 and continue without empty periods until that day's planned load is complete.

Valid:

```text
Hour 1, Hour 2, Hour 3, Hour 4, Hour 5, Hour 6
```

Invalid:

```text
Hour 1, Hour 2, Hour 4, Hour 5, Hour 6
```

The placement context enforces this while generating, and final validation checks it again.

### Search Strategy

The search chooses the most constrained unscheduled block first. This reduces dead ends because difficult lessons are placed before easy ones.

Priority order:

```text
1. Fewest valid placements available
2. Longer consecutive block length
3. Higher weekly hour requirement
4. Earlier possible placement
5. Stable class/subject ordering
```

If a chosen placement makes the remaining schedule impossible, the algorithm backtracks:

```text
place block
try to schedule the rest
if the rest fails:
    undo block
    try the next valid placement
```

### Validation

`Schedule.GetConflicts()` validates the final schedule by checking:

- teacher overlaps,
- class overlaps,
- missing or extra weekly hours,
- class daily load targets,
- class schedule holes,
- subject daily limits,
- class daily limits,
- teacher unavailable slots.

The generated `Schedule` stores `RequiredClassSubjects`, so validation can detect even a subject that received zero scheduled lessons.

## How to Run

```powershell
dotnet run --project ProiectOrarV2
```

The app prints the sample data, generates a timetable, validates it, and exports an `.xlsx` file. By default, Excel files are created under:

```text
C:\Users\IulianMohonea\PersonalStuff\Generated Schedules
```

## Still To Be Done

- Implement real input loading in `GetData.ReadFromCSV()` or another structured source.
- Improve the scheduling algorithm to handle richer constraints:
  - morning/afternoon shifts,
  - subject distribution preferences,
  - room capacity and room availability,
  - teacher gap minimization,
  - balanced daily workload.
- Add tests for validation, generation, and Excel export behavior.
- Replace console demo flow with a clearer application interface or service layer.
- Add configuration for output paths, school hours, days, and timetable rules.
- Improve scoring so the generator can compare schedule quality, not only detect hard conflicts.
- Clean up placeholder/console symbols in output and documentation.
