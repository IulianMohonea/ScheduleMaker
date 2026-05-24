# ScheduleMaker

ScheduleMaker is a C#/.NET 8 console project for generating a school timetable from class, teacher, subject, and curriculum data. The current version uses hardcoded sample data, creates a basic conflict-aware schedule, validates class/teacher overlaps, and exports formatted Excel workbooks with EPPlus.

## Current Status

- Loads sample data for 24 classes, 60 teachers, 24 subjects, Romanian high-school profiles, and weekly class-subject assignments.
- Generates schedules for all classes, one class, or a selected group of classes.
- Prevents simple class and teacher conflicts at the same day/hour.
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
    |   +-- GetData.cs                  # Loads sample data; CSV import is still a placeholder
    |   +-- ScheduleGenerator.cs        # Builds schedules and avoids basic conflicts
    |   +-- ScheduleExporter.cs         # Exports schedules to Excel
    |   +-- ScheduleExtensions.cs       # Helper methods for schedules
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
  - teacher unavailable days/hours,
  - morning/afternoon shifts,
  - subject distribution preferences,
  - minimum consecutive-hour requirements,
  - room capacity and room availability.
- Add tests for validation, generation, and Excel export behavior.
- Replace console demo flow with a clearer application interface or service layer.
- Add configuration for output paths, school hours, days, and timetable rules.
- Improve validation scoring so the generator can compare schedule quality, not only detect conflicts.
- Clean up placeholder/console symbols in output and documentation.
