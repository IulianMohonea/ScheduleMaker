using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelScheduleDataImporter
    {
        private const string ClassesSheetName = "Clase - rezumat";
        private const string TeachersSheetName = "Profesori - rezumat";
        private const string RoomsHeaderLabel = "Sali";
        private const int HeaderRow = 4;
        private const int FirstDataRow = 5;
        private const int RoomsColumn = 3;
        private const int ClassDailyCapacityDays = 5;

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
            // The class summary no longer restates weekly hours, so a subject's busiest week comes
            // from the teacher rows. It feeds nothing but Subject.MaxHoursPerDay, which both engines
            // enforce per assignment per day, so the aggregation only has to be sane:
            // GetClassWeeklyHours reproduces the figures the school's own class summary carried.
            var maxHoursBySubject = teacherRows
                .GroupBy(row => row.SubjectCode, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group
                        .GroupBy(row => row.ClassName, StringComparer.OrdinalIgnoreCase)
                        .Max(GetClassWeeklyHours),
                    StringComparer.OrdinalIgnoreCase);

            result.Classes = classNames
                .Select((name, index) => new Class
                {
                    Id = index + 1,
                    Name = name,
                    Profile = "Import Excel",
                    IsMorningShift = IsMorningShiftClass(name),
                    MaxHoursPerDay = 8
                })
                .ToList();

            result.Subjects = subjectCodes
                .Select((code, index) => new Subject
                {
                    Id = index + 1,
                    Name = code,
                    MaxHoursPerDay = GetDefaultMaxHoursPerDay(code, maxHoursBySubject.TryGetValue(code, out int maxHours) ? maxHours : 1),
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
            var teacherRowsByClassSubject = teacherRows
                .GroupBy(row => BuildClassSubjectKey(row.ClassName, row.SubjectCode), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => group.ToList(),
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
                string key = BuildClassSubjectKey(row.ClassName, row.SubjectCode);
                bool isParallelSplit = IsParallelSplit(row, teacherRowsByClassSubject);
                var languageGroup = GetLanguageGroup(row.ClassName, row.SubjectCode, row.HoursPerWeek, teacher.Id);

                var classSubject = new ClassSubject
                {
                    Id = classSubjectId++,
                    ClassId = classEntity.Id,
                    SubjectId = subject.Id,
                    TeacherId = teacher.Id,
                    NumberOfHoursPerWeek = row.HoursPerWeek,
                    ParallelGroupId = languageGroup != null ? $"LANG_CLASS_{row.ClassName}" : isParallelSplit ? key : null,
                    SharedLessonGroupId = languageGroup?.SharedLessonGroupId,
                    SynchronizedScheduleGroupId = languageGroup?.SynchronizedScheduleGroupId,
                    DisplayAlias = languageGroup != null ? "Limba moderna 2" : null,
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

        // A class's weekly hours for one subject, read off its teacher rows: one teacher's hours, or
        // the largest when several share the subject (either groups taught in the same hour, or an
        // auxiliary teacher covering part of the same allowance). This reproduces the numbers the
        // class summary used to carry before its Ore_pe_saptamana column was dropped as redundant.
        private static int GetClassWeeklyHours(IEnumerable<TeacherSummaryRow> rows)
        {
            int total = 0;
            int largest = 0;
            int count = 0;

            foreach (var row in rows)
            {
                total += row.HoursPerWeek;
                largest = Math.Max(largest, row.HoursPerWeek);
                count++;
            }

            return count > 1 ? largest : total;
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

        private static bool IsParallelSplit(
            TeacherSummaryRow row,
            IReadOnlyDictionary<string, List<TeacherSummaryRow>> teacherRowsByClassSubject)
        {
            // Only genuinely split subjects are co-taught in the same hour: the school
            // encodes these as combined codes ("FR/GER", "MUZ/DES"), one group per code.
            // Single-code subjects such as MAT/INF/IST/ROM never run two teachers in parallel —
            // when they list a second teacher it is an extra/auxiliary assignment that must
            // occupy its own hour.
            if (!IsCombinedSplitSubject(row.SubjectCode))
            {
                return false;
            }

            // This also used to require sum(teacherHours) > classHours && max(teacherHours) ==
            // classHours, read off the class summary. With the weekly hours now derived from these
            // very rows that comparison is vacuous, so a combined code taught by more than one
            // teacher is the whole rule.
            return teacherRowsByClassSubject.TryGetValue(BuildClassSubjectKey(row.ClassName, row.SubjectCode), out var rows) &&
                rows.Count > 1;
        }

        private static LanguageGroup? GetLanguageGroup(string className, string subjectCode, int hoursPerWeek, int teacherId)
        {
            if (!IsSecondForeignLanguageSubject(subjectCode) ||
                !TryParseClassName(className, out int grade, out char section) ||
                !TryGetLanguageChunk(grade, section, out int chunk))
            {
                return null;
            }

            return new LanguageGroup(
                $"LANG_SYNC_{grade}_{chunk}_{hoursPerWeek}H",
                $"LANG_SHARED_T{teacherId}_{grade}_{chunk}_{hoursPerWeek}H");
        }

        // Combined codes ("FR/GER", "MUZ/DES") denote a class that splits into groups taught
        // different subjects in the same hour — the only case where two teachers may overlap.
        private static bool IsCombinedSplitSubject(string subjectCode)
        {
            return subjectCode.Contains('/');
        }

        private static bool IsSecondForeignLanguageSubject(string subjectCode)
        {
            return subjectCode.Equals("FR", StringComparison.OrdinalIgnoreCase) ||
                subjectCode.Equals("GER", StringComparison.OrdinalIgnoreCase) ||
                subjectCode.Equals("FR/GER", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryGetLanguageChunk(int grade, char section, out int chunk)
        {
            char normalizedSection = char.ToUpperInvariant(section);
            chunk = 0;

            char lastSectionInFirstChunk = grade switch
            {
                9 => 'B',
                10 => 'C',
                11 => 'D',
                12 => 'D',
                _ => '\0'
            };

            if (lastSectionInFirstChunk == '\0')
            {
                return false;
            }

            chunk = normalizedSection <= lastSectionInFirstChunk ? 1 : 2;
            return true;
        }

        private static bool TryParseClassName(string className, out int grade, out char section)
        {
            grade = 0;
            section = '\0';

            string trimmedClassName = className.Trim();
            string digits = new string(trimmedClassName.TakeWhile(char.IsDigit).ToArray());
            if (!int.TryParse(digits, out grade) || digits.Length >= trimmedClassName.Length)
            {
                return false;
            }

            section = trimmedClassName[digits.Length];
            return char.IsLetter(section);
        }

        private static bool IsMorningShiftClass(string className)
        {
            if (!TryParseClassName(className, out int grade, out _))
            {
                return true;
            }

            return (grade >= 5 && grade <= 8) || grade >= 11;
        }

        private static int GetDefaultMaxHoursPerDay(string subjectCode, int maxWeeklyHours)
        {
            int minimumPossibleDailyLimit = Math.Max(1, (int)Math.Ceiling(maxWeeklyHours / (double)ClassDailyCapacityDays));

            if (subjectCode.Equals("EDF", StringComparison.OrdinalIgnoreCase))
            {
                return Math.Max(2, minimumPossibleDailyLimit);
            }

            return minimumPossibleDailyLimit;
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
        private readonly record struct LanguageGroup(string SynchronizedScheduleGroupId, string SharedLessonGroupId);
    }
}
