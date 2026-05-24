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
    +-- Algorithm/
    |   +-- GetData.cs                       # Loads sample data; CSV import is still a placeholder
    |   +-- ScheduleGenerator.cs             # Public facade for schedule generation
    |   +-- ScheduleExporter.cs              # Exports schedules to Excel
    |   +-- ScheduleExtensions.cs            # Helper methods for schedules
    |   +-- ConstraintScheduling/
    |   |   +-- EarlyFirstScheduleAlgorithm.cs
    |   |   +-- Helpers/
    |   |       +-- ScheduleBlock.cs
    |   |       +-- ScheduleBlockFactory.cs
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
    +-- Search for valid placements
    |       Uses Monday-Friday, Hour 1..MaxHoursPerDay.
    |       Candidate slots are always tried earliest first.
    |
    +-- Place blocks into SchedulePlacementContext
    |       Tracks occupied classes, occupied teachers,
    |       subject hours per day, class hours per day,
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
C:\Users\alexa\Desktop\ExampleofSchedules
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
