using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelScheduleDataImporter
    {
        // Where things are — sheet names, header labels, rows — is ExcelScheduleDataSchema's, shared
        // with the writer that produces this workbook from a catalog, so the two cannot drift apart.
        // What the columns mean and how the model is derived from them stays here.
        private const string ClassesSheetName = ExcelScheduleDataSchema.ClassesSheetName;
        private const string TeachersSheetName = ExcelScheduleDataSchema.TeachersSheetName;
        private const string RoomsHeaderLabel = ExcelScheduleDataSchema.RoomsHeaderLabel;
        private const int HeaderRow = ExcelScheduleDataSchema.HeaderRow;
        private const int FirstDataRow = ExcelScheduleDataSchema.FirstDataRow;
        private const int RoomsColumn = ExcelScheduleDataSchema.ClassesSheetRoomsColumn;
        private const int ClassDailyCapacityDays = 5;

        private readonly SchoolSettings _settings;

        /// <param name="settings">
        /// Only one rule is read from it, and only here: which grades are taught in the afternoon
        /// (<see cref="SchoolSettings.AfternoonGrades"/>), which decides each class's
        /// <see cref="Class.IsMorningShift"/>. Defaults to the active settings, so a caller that has
        /// none behaves as the console does.
        /// </param>
        public ExcelScheduleDataImporter(SchoolSettings? settings = null)
        {
            _settings = settings ?? RuntimeSchoolSettings.Current;
        }

        public ExcelScheduleDataImportResult Import(ExcelWorkbookSnapshot workbook)
        {
            var classesRows = ReadClassesRows(GetRequiredWorksheet(workbook, ClassesSheetName));
            var teacherRows = ReadTeacherRows(GetRequiredWorksheet(workbook, TeachersSheetName));

            var result = new ExcelScheduleDataImportResult();
            var classNames = classesRows
                .Select(row => row.ClassName)
                .Concat(teacherRows.Select(row => row.ClassName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(GetClassSortKey)
                .ThenBy(name => name)
                .ToList();

            var subjectCodes = classesRows
                .Select(row => row.SubjectCode)
                .Concat(teacherRows.Select(row => row.SubjectCode))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(code => code)
                .ToList();

            var teacherNames = teacherRows
                .Select(row => row.TeacherName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name)
                .ToList();
            result.Classes = classNames
                .Select((name, index) => new Class
                {
                    Id = index + 1,
                    Name = name,
                    Profile = "Import Excel",
                    IsMorningShift = _settings.IsMorningShiftClass(name),
                    // No per-class daily limit: the school day is the only bound (see SchoolSettings).
                    MaxHoursPerDay = null
                })
                .ToList();

            result.Subjects = subjectCodes
                .Select((code, index) => new Subject
                {
                    Id = index + 1,
                    Name = code,
                    // No per-subject daily limit either: import states what is taught and how much,
                    // not how it must be spread. MinConsecutiveHours still asks for EDF's double hour.
                    MaxHoursPerDay = null,
                    MinConsecutiveHours = GetDefaultMinConsecutiveHours(code),
                    PreferDistributedSchedule = GetDefaultMinConsecutiveHours(code) == 1
                })
                .ToList();

            result.Teachers = teacherNames
                .Select((name, index) => new Teacher
                {
                    Id = index + 1,
                    Name = name
                })
                .ToList();

            var classesByName = result.Classes.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
            var subjectsByCode = result.Subjects.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
            var teachersByName = result.Teachers.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
            var classRoomByClassSubject = classesRows
                .GroupBy(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => string.Join(", ", group.Select(row => row.Rooms).Where(value => !string.IsNullOrWhiteSpace(value)).Distinct()),
                    StringComparer.OrdinalIgnoreCase);

            int classSubjectId = 1;
            foreach (var row in teacherRows.OrderBy(row => GetClassSortKey(row.ClassName)).ThenBy(row => row.SubjectCode).ThenBy(row => row.TeacherName))
            {
                if (!classesByName.TryGetValue(row.ClassName, out var classEntity) ||
                    !subjectsByCode.TryGetValue(row.SubjectCode, out var subject) ||
                    !teachersByName.TryGetValue(row.TeacherName, out var teacher))
                {
                    continue;
                }

                classRoomByClassSubject.TryGetValue(BuildClassSubjectKey(row.ClassName, row.SubjectCode), out string? rooms);

                // Every teacher row is one ordinary assignment. (This used to label the "/" codes as
                // parallel splits and the second-language rows as synchronized/combined groups; those
                // exemptions are retired and the labels are no longer written.)
                var classSubject = new ClassSubject
                {
                    Id = classSubjectId++,
                    ClassId = classEntity.Id,
                    SubjectId = subject.Id,
                    TeacherId = teacher.Id,
                    NumberOfHoursPerWeek = row.HoursPerWeek,
                    PreferredClassroom = rooms,
                    Class = classEntity,
                    Subject = subject,
                    Teacher = teacher
                };

                result.ClassSubjects.Add(classSubject);
                classEntity.ClassSubjects.Add(classSubject);
                teacher.ClassSubjects.Add(classSubject);
            }

            AddConsistencyWarnings(classesRows, teacherRows, result.Warnings);

            return result;
        }

        private static ExcelWorksheetSnapshot GetRequiredWorksheet(ExcelWorkbookSnapshot workbook, string sheetName)
        {
            return workbook.Worksheets.FirstOrDefault(sheet => string.Equals(sheet.Name, sheetName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Required worksheet '{sheetName}' was not found.");
        }

        private static List<ClassSummaryRow> ReadClassesRows(ExcelWorksheetSnapshot worksheet)
        {
            int roomsColumn = FindRoomsColumn(worksheet);

            return worksheet.Cells
                .Where(cell => cell.Row >= FirstDataRow)
                .GroupBy(cell => cell.Row)
                .Select(group => new ClassSummaryRow(
                    GetCellText(group, 1),
                    GetCellText(group, 2),
                    GetCellText(group, roomsColumn)))
                .Where(row => !string.IsNullOrWhiteSpace(row.ClassName) &&
                    !string.IsNullOrWhiteSpace(row.SubjectCode))
                .ToList();
        }

        // The rooms column sits in C since the redundant Ore_pe_saptamana column was dropped, and in
        // D in older workbooks that still carry it. Locate it by its header so both generations
        // import correctly: a fixed column would silently read hour counts as room numbers.
        private static int FindRoomsColumn(ExcelWorksheetSnapshot worksheet)
        {
            var header = worksheet.Cells.FirstOrDefault(cell =>
                cell.Row == HeaderRow &&
                cell.Text.Trim().Equals(RoomsHeaderLabel, StringComparison.OrdinalIgnoreCase));

            return header?.Column ?? RoomsColumn;
        }

        private static List<TeacherSummaryRow> ReadTeacherRows(ExcelWorksheetSnapshot worksheet)
        {
            return worksheet.Cells
                .Where(cell => cell.Row >= FirstDataRow)
                .GroupBy(cell => cell.Row)
                .Select(group => new TeacherSummaryRow(
                    GetCellText(group, 1),
                    GetCellText(group, 2),
                    GetCellText(group, 3),
                    ParseHours(GetCellText(group, 4))))
                .Where(row => !string.IsNullOrWhiteSpace(row.TeacherName) &&
                    !string.IsNullOrWhiteSpace(row.ClassName) &&
                    !string.IsNullOrWhiteSpace(row.SubjectCode) &&
                    row.HoursPerWeek > 0)
                .ToList();
        }

        // The two summaries no longer restate each other's hours, so what is worth cross-checking is
        // coverage: a room declared for a subject nobody teaches, or a taught subject the class
        // summary never gives a room for.
        private static void AddConsistencyWarnings(
            List<ClassSummaryRow> classesRows,
            List<TeacherSummaryRow> teacherRows,
            List<string> warnings)
        {
            var taughtKeys = teacherRows
                .Select(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var declaredKeys = classesRows
                .Select(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var row in classesRows
                .Where(row => !taughtKeys.Contains(BuildClassSubjectKey(row.ClassName, row.SubjectCode)))
                .DistinctBy(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode), StringComparer.OrdinalIgnoreCase)
                .OrderBy(row => GetClassSortKey(row.ClassName))
                .ThenBy(row => row.SubjectCode))
            {
                warnings.Add($"{row.ClassName} - {row.SubjectCode}: listed in the class summary but no teacher summary row assigns it.");
            }

            foreach (var row in teacherRows
                .Where(row => !declaredKeys.Contains(BuildClassSubjectKey(row.ClassName, row.SubjectCode)))
                .DistinctBy(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode), StringComparer.OrdinalIgnoreCase)
                .OrderBy(row => GetClassSortKey(row.ClassName))
                .ThenBy(row => row.SubjectCode))
            {
                warnings.Add($"{row.ClassName} - {row.SubjectCode}: taught but missing from the class summary, so it has no room.");
            }
        }

        private static string GetCellText(IEnumerable<ExcelCellSnapshot> rowCells, int column)
        {
            return rowCells.FirstOrDefault(cell => cell.Column == column)?.Text.Trim() ?? string.Empty;
        }

        private static int ParseHours(string text)
        {
            return int.TryParse(text, out int hours) ? hours : 0;
        }

        private static string BuildClassSubjectKey(string className, string subjectCode)
        {
            return $"{className.Trim()}|{subjectCode.Trim()}";
        }

        private static int GetDefaultMinConsecutiveHours(string subjectCode)
        {
            return subjectCode.Equals("EDF", StringComparison.OrdinalIgnoreCase) ? 2 : 1;
        }

        private static int GetClassSortKey(string className)
        {
            string digits = new string(className.TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out int grade) ? grade : int.MaxValue;
        }

        private readonly record struct ClassSummaryRow(string ClassName, string SubjectCode, string Rooms);
        private readonly record struct TeacherSummaryRow(string TeacherName, string ClassName, string SubjectCode, int HoursPerWeek);
    }
}
