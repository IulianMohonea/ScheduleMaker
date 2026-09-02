using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.Models;

namespace ScheduleMaker.Tests;

/// <summary>
/// Builds <see cref="ExcelWorkbookSnapshot"/> inputs by hand, so importer tests state a workbook's
/// shape in the test itself instead of shipping fixture .xlsx files. The snapshots mirror what
/// <c>ExcelScheduleDataReader</c> produces: only non-blank, trimmed cells are recorded.
/// </summary>
internal static class Workbooks
{
    public const string ClassesSheetName = "Clase - rezumat";
    public const string TeachersSheetName = "Profesori - rezumat";

    public static ExcelWorkbookSnapshot Of(params ExcelWorksheetSnapshot[] sheets) =>
        new() { FilePath = "in-memory.xlsx", Worksheets = sheets.ToList() };

    /// <summary>The classes summary as it is written today: <c>Clasa | Materie | Sali</c>.</summary>
    public static ExcelWorksheetSnapshot ClassesSheet(params (string Class, string Subject, string Rooms)[] rows)
    {
        var grid = new List<string?[]>
        {
            new[] { "Pentru fiecare clasa: in ce sali apar orele" },
            null!,
            null!,
            new[] { "Clasa", "Materie", "Sali" },
        };
        grid.AddRange(rows.Select(row => new[] { row.Class, row.Subject, row.Rooms })!);
        return Sheet(ClassesSheetName, grid.ToArray());
    }

    /// <summary>
    /// The older four-column classes summary that still carries <c>Ore_pe_saptamana</c> before
    /// <c>Sali</c>. Kept because the importer locates the rooms column by header text precisely so
    /// these workbooks keep importing.
    /// </summary>
    public static ExcelWorksheetSnapshot LegacyClassesSheet(
        params (string Class, string Subject, int Hours, string Rooms)[] rows)
    {
        var grid = new List<string?[]>
        {
            new[] { "Pentru fiecare clasa: cate ore are pe saptamana si in ce sali" },
            null!,
            null!,
            new[] { "Clasa", "Materie", "Ore_pe_saptamana", "Sali" },
        };
        grid.AddRange(rows.Select(row =>
            new[] { row.Class, row.Subject, row.Hours.ToString(), row.Rooms })!);
        return Sheet(ClassesSheetName, grid.ToArray());
    }

    /// <summary>The teachers summary: <c>Profesor | Clasa | Materie | Ore_pe_saptamana</c>.</summary>
    public static ExcelWorksheetSnapshot TeachersSheet(
        params (string Teacher, string Class, string Subject, int Hours)[] rows)
    {
        var grid = new List<string?[]>
        {
            new[] { "Pentru fiecare profesor: cate ore are la fiecare clasa" },
            null!,
            null!,
            new[] { "Profesor", "Clasa", "Materie", "Ore_pe_saptamana" },
        };
        grid.AddRange(rows.Select(row =>
            new[] { row.Teacher, row.Class, row.Subject, row.Hours.ToString() })!);
        return Sheet(TeachersSheetName, grid.ToArray());
    }

    /// <summary>
    /// A worksheet from a rectangular grid, <c>grid[0]</c> being worksheet row 1. Null or blank
    /// cells are skipped, as the real reader skips them; a null row is an empty row.
    /// </summary>
    public static ExcelWorksheetSnapshot Sheet(string name, params string?[]?[] grid)
    {
        var sheet = new ExcelWorksheetSnapshot { Name = name };

        for (int rowIndex = 0; rowIndex < grid.Length; rowIndex++)
        {
            var row = grid[rowIndex];
            if (row is null)
            {
                continue;
            }

            for (int columnIndex = 0; columnIndex < row.Length; columnIndex++)
            {
                string? text = row[columnIndex];
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                int excelRow = rowIndex + 1;
                int excelColumn = columnIndex + 1;
                sheet.Cells.Add(new ExcelCellSnapshot
                {
                    Row = excelRow,
                    Column = excelColumn,
                    Address = $"{ColumnName(excelColumn)}{excelRow}",
                    Text = text.Trim(),
                });
            }
        }

        sheet.StartRow = sheet.Cells.Count == 0 ? 0 : sheet.Cells.Min(cell => cell.Row);
        sheet.StartColumn = sheet.Cells.Count == 0 ? 0 : sheet.Cells.Min(cell => cell.Column);
        sheet.EndRow = sheet.Cells.Count == 0 ? 0 : sheet.Cells.Max(cell => cell.Row);
        sheet.EndColumn = sheet.Cells.Count == 0 ? 0 : sheet.Cells.Max(cell => cell.Column);
        return sheet;
    }

    private static string ColumnName(int column)
    {
        string name = string.Empty;
        while (column > 0)
        {
            int remainder = (column - 1) % 26;
            name = (char)('A' + remainder) + name;
            column = (column - 1) / 26;
        }

        return name;
    }
}

/// <summary>Small hand-built domain graphs for the validator and pin-reader tests.</summary>
internal static class Domain
{
    /// <param name="maxHoursPerDay">Null (the default) means no daily limit, as an import gives.</param>
    public static Class Class(int id, string name, bool morningShift = true, int? maxHoursPerDay = null) =>
        new() { Id = id, Name = name, Profile = "Test", IsMorningShift = morningShift, MaxHoursPerDay = maxHoursPerDay };

    /// <param name="maxHoursPerDay">Null means no daily limit; a number caps one class's day.</param>
    public static Subject Subject(int id, string name, int? maxHoursPerDay = null, int minConsecutiveHours = 1) =>
        new()
        {
            Id = id,
            Name = name,
            MaxHoursPerDay = maxHoursPerDay,
            MinConsecutiveHours = minConsecutiveHours,
            PreferDistributedSchedule = minConsecutiveHours == 1,
        };

    public static Teacher Teacher(int id, string name) => new() { Id = id, Name = name };

    public static ClassSubject Assignment(
        int id,
        Class classEntity,
        Subject subject,
        Teacher teacher,
        int hoursPerWeek = 1,
        string? parallelGroupId = null,
        string? sharedLessonGroupId = null,
        string? preferredClassroom = null)
    {
        var assignment = new ClassSubject
        {
            Id = id,
            ClassId = classEntity.Id,
            SubjectId = subject.Id,
            TeacherId = teacher.Id,
            Class = classEntity,
            Subject = subject,
            Teacher = teacher,
            NumberOfHoursPerWeek = hoursPerWeek,
            ParallelGroupId = parallelGroupId,
            SharedLessonGroupId = sharedLessonGroupId,
            PreferredClassroom = preferredClassroom,
        };

        classEntity.ClassSubjects.Add(assignment);
        teacher.ClassSubjects.Add(assignment);
        return assignment;
    }

    /// <param name="period">Class-local period index — never a clock hour.</param>
    public static TimeSlot Slot(int id, ClassSubject assignment, DayOfWeek day, int period, string classroom = "1") =>
        new()
        {
            Id = id,
            ClassId = assignment.ClassId,
            Class = assignment.Class,
            ClassSubjectId = assignment.Id,
            ClassSubject = assignment,
            Day = day,
            Hour = period,
            Classroom = classroom,
        };
}
