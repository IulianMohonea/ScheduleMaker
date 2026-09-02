using ProiectOrarV2.Algorithm.Import;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Reads a hand-filled OrarFix.xlsx and resolves every non-empty cell into a
    /// <see cref="FixedAssignment"/> against already-loaded <see cref="GetData"/>. A cell
    /// gives teacher (its row), clock hour (its column header) and day (the sheet); the
    /// class is the cell text. The (teacher, class) pair determines the ClassSubject.
    ///
    /// Cells that cannot be attributed (unknown teacher/class, teacher does not teach the
    /// class, ambiguous subject, hour outside the class's day) are reported as warnings and
    /// skipped rather than failing the whole import. A missing or empty file yields no pins,
    /// so the solver falls back to fully automatic generation.
    /// </summary>
    public class FixedScheduleReader
    {
        public FixedScheduleResult Read(string? filePath, GetData data, SchoolSettings settings)
        {
            var result = new FixedScheduleResult();

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return result;
            }

            var workbook = new ExcelScheduleDataReader().ReadWorkbook(filePath);

            var teachersByName = BuildLookup(data.Teachers, teacher => teacher.Name);
            var classesByName = BuildLookup(data.Classes, classEntity => classEntity.Name);
            var classSubjectsByTeacherClass = data.ClassSubjects
                .GroupBy(classSubject => (classSubject.TeacherId, classSubject.ClassId))
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var worksheet in workbook.Worksheets)
            {
                if (!OrarFixLayout.TryGetDay(worksheet.Name, out var day))
                {
                    if (worksheet.Cells.Count > 0)
                    {
                        result.Warnings.Add($"Sheet '{worksheet.Name}' is not a recognised weekday and was ignored.");
                    }

                    continue;
                }

                var clockHourByColumn = new Dictionary<int, int>();
                var teacherNameByRow = new Dictionary<int, string>();

                foreach (var cell in worksheet.Cells)
                {
                    if (cell.Row == OrarFixLayout.HeaderRow && cell.Column >= OrarFixLayout.FirstHourColumn &&
                        OrarFixLayout.TryParseClockHour(cell.Text, out int clockHour))
                    {
                        clockHourByColumn[cell.Column] = clockHour;
                    }
                    else if (cell.Row > OrarFixLayout.HeaderRow && cell.Column == OrarFixLayout.TeacherColumn)
                    {
                        teacherNameByRow[cell.Row] = cell.Text;
                    }
                }

                foreach (var cell in worksheet.Cells)
                {
                    if (cell.Row <= OrarFixLayout.HeaderRow || cell.Column < OrarFixLayout.FirstHourColumn)
                    {
                        continue;
                    }

                    if (!clockHourByColumn.TryGetValue(cell.Column, out int clockHour) ||
                        !teacherNameByRow.TryGetValue(cell.Row, out string? teacherName))
                    {
                        continue;
                    }

                    ResolveCell(worksheet.Name, day, clockHour, teacherName, cell.Text,
                        teachersByName, classesByName, classSubjectsByTeacherClass, settings, result);
                }
            }

            WarnOnTeacherClashes(result);

            return result;
        }

        private static void ResolveCell(
            string sheetName,
            DayOfWeek day,
            int clockHour,
            string teacherName,
            string cellText,
            IReadOnlyDictionary<string, Teacher> teachersByName,
            IReadOnlyDictionary<string, Class> classesByName,
            IReadOnlyDictionary<(int, int), List<ClassSubject>> classSubjectsByTeacherClass,
            SchoolSettings settings,
            FixedScheduleResult result)
        {
            string location = $"{sheetName} {OrarFixLayout.FormatClockHour(clockHour)}, {teacherName}";

            (string className, string? subjectToken) = SplitCell(cellText);

            if (!teachersByName.TryGetValue(teacherName, out var teacher))
            {
                result.Warnings.Add($"{location}: teacher '{teacherName}' is not in the loaded data; cell '{cellText}' ignored.");
                return;
            }

            if (!classesByName.TryGetValue(className, out var classEntity))
            {
                result.Warnings.Add($"{location}: class '{className}' is not in the loaded data; cell ignored.");
                return;
            }

            if (!classSubjectsByTeacherClass.TryGetValue((teacher.Id, classEntity.Id), out var candidates) ||
                candidates.Count == 0)
            {
                result.Warnings.Add($"{location}: {teacher.Name} does not teach class {classEntity.Name}; cell ignored.");
                return;
            }

            ClassSubject? match;
            if (candidates.Count == 1)
            {
                match = candidates[0];
            }
            else if (subjectToken != null)
            {
                match = candidates.FirstOrDefault(candidate =>
                    candidate.Subject.Name.Equals(subjectToken, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    result.Warnings.Add($"{location}: '{teacher.Name}' teaches {classEntity.Name} but not subject '{subjectToken}'; cell ignored.");
                    return;
                }
            }
            else
            {
                string subjects = string.Join(", ", candidates.Select(candidate => candidate.Subject.Name));
                result.Warnings.Add($"{location}: '{teacher.Name}' teaches {classEntity.Name} for several subjects ({subjects}). Disambiguate with '{className}:SUBJECT'; cell ignored.");
                return;
            }

            // Bounded by the school day, not by the class's shift: a pin outranks the shift, and
            // ClassDayWindows lets the pinned class's day begin (or end) where the pin is. Refusing
            // an early pin here would make "this lesson happens at 08:30" impossible to state.
            int localPeriod = clockHour - settings.GetStartingHour(classEntity);
            if (localPeriod < 0 || localPeriod >= settings.PeriodsPerDay)
            {
                result.Warnings.Add(
                    $"{location}: {clockHour}:00 is outside the school day " +
                    $"({settings.FormatClockHour(settings.StartingHour)}–{settings.FormatClockHour(settings.LastStartingHour)}); cell ignored.");
                return;
            }

            result.Assignments.Add(new FixedAssignment(match, day, localPeriod, clockHour));
        }

        // Flags the same teacher pinned to two different classes at the same clock hour, which
        // would make the model infeasible. Reported as a warning so the user sees the cause
        // before the solver simply returns "no feasible schedule".
        private static void WarnOnTeacherClashes(FixedScheduleResult result)
        {
            var clashes = result.Assignments
                .GroupBy(pin => (pin.ClassSubject.TeacherId, pin.Day, pin.ClockHour))
                .Where(group => group.Select(pin => pin.ClassSubject.ClassId).Distinct().Count() > 1);

            foreach (var clash in clashes)
            {
                var pin = clash.First();
                string classes = string.Join(", ", clash.Select(item => item.ClassSubject.Class.Name).Distinct());
                result.Warnings.Add($"{pin.Day} {OrarFixLayout.FormatClockHour(pin.ClockHour)}: {pin.ClassSubject.Teacher.Name} is pinned to multiple classes ({classes}) at once; the schedule will be infeasible.");
            }
        }

        private static (string ClassName, string? SubjectToken) SplitCell(string cellText)
        {
            string text = cellText.Trim();
            int separator = text.IndexOf(':');
            if (separator < 0)
            {
                return (text, null);
            }

            string className = text.Substring(0, separator).Trim();
            string subjectToken = text.Substring(separator + 1).Trim();
            return (className, string.IsNullOrWhiteSpace(subjectToken) ? null : subjectToken);
        }

        private static Dictionary<string, T> BuildLookup<T>(IEnumerable<T> items, Func<T, string> nameSelector)
        {
            var lookup = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                string name = nameSelector(item).Trim();
                if (!string.IsNullOrEmpty(name))
                {
                    lookup[name] = item;
                }
            }

            return lookup;
        }
    }
}
