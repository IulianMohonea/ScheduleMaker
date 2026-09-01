using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OfficeOpenXml;
using OfficeOpenXml.Style;
using ProiectOrarV2.Algorithm.Localization;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using System.Drawing;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Exports a schedule in the "Orar Unirea" layout: one worksheet per weekday for the
    /// class timetables and one worksheet per weekday for the teacher timetables, mirroring
    /// the printed Unirea schedules.
    ///
    /// Class sheets are room-centric: every column is a room used by a morning class (shown
    /// in the top header) and the afternoon class that shares that room (shown in the bottom
    /// header), with morning lessons stacked above afternoon lessons. Teacher sheets list the
    /// teachers as rows and the clock hours as columns.
    /// </summary>
    public class UnireaScheduleExporter : IScheduleExporter
    {
        private const string DefaultOutputFolder = @"C:\Users\IulianMohonea\PersonalStuff\Generated Schedules";

        private static readonly DayOfWeek[] SchoolDays =
        {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday
        };

        private readonly SchoolSettings _settings;
        private readonly Translations _translations;
        private readonly CultureInfo _culture;

        public UnireaScheduleExporter()
        {
            _settings = RuntimeSchoolSettings.Current;
            _translations = LocalizationProvider.Load(_settings.Language);
            _culture = CultureInfo.GetCultureInfo(_settings.Language ?? "en-US");
        }

        public string ExportToExcel(Schedule schedule, List<Class> classes, string? filePath = null)
        {
            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;
            filePath = ResolveOutputFilePath(filePath);

            var columns = BuildClassColumns(schedule, classes);
            var teachers = BuildTeacherOrder(schedule, classes);
            var (firstClockHour, lastClockHour) = GetClockHourRange(schedule);

            using (var package = new ExcelPackage())
            {
                foreach (var day in SchoolDays)
                {
                    CreateClassDaySheet(package, schedule, day, columns);
                }

                foreach (var day in SchoolDays)
                {
                    CreateTeacherDaySheet(package, schedule, day, teachers, firstClockHour, lastClockHour);
                }

                package.SaveAs(new FileInfo(filePath));
            }

            return filePath;
        }

        // ---- Class day sheets --------------------------------------------------------

        private void CreateClassDaySheet(ExcelPackage package, Schedule schedule, DayOfWeek day, IReadOnlyList<ClassColumn> columns)
        {
            var worksheet = package.Workbook.Worksheets.Add($"{_translations.ClassesGridSheetPrefix} {GetDayName(day)}");

            int columnCount = columns.Count;
            int totalColumns = columnCount + 1; // + label column
            int lastColumn = totalColumns;

            int morningPeriods = GetMorningPeriodCount(schedule);
            int afternoonPeriods = GetAfternoonPeriodCount(schedule);

            // Title
            worksheet.Cells[1, 1, 1, lastColumn].Merge = true;
            worksheet.Cells[1, 1].Value = GetDayName(day);
            worksheet.Cells[1, 1].Style.Font.Size = 14;
            worksheet.Cells[1, 1].Style.Font.Bold = true;
            worksheet.Cells[1, 1].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            int roomHeaderRow = 2;
            int morningClassRow = 3;
            int firstMorningRow = 4;

            // Top room + morning class header rows.
            WriteRoomRow(worksheet, roomHeaderRow, columns);
            WriteClassNameRow(worksheet, morningClassRow, columns, column => column.MorningClass);

            // Morning lesson block.
            for (int period = 0; period < morningPeriods; period++)
            {
                int row = firstMorningRow + period;
                worksheet.Cells[row, 1].Value = FormatShiftHour(
                    _settings.StartingHourMorning + period, _settings.StartingMinuteMorning);
                worksheet.Cells[row, 1].Style.Font.Bold = true;

                for (int index = 0; index < columnCount; index++)
                {
                    var morningClass = columns[index].MorningClass;
                    if (morningClass != null)
                    {
                        worksheet.Cells[row, index + 2].Value = GetClassCellText(schedule, morningClass, day, period);
                    }
                }
            }

            int afternoonHeaderGapRow = firstMorningRow + morningPeriods; // visual gap between the two shifts
            int firstAfternoonRow = afternoonHeaderGapRow + 1;

            // Afternoon lesson block.
            for (int period = 0; period < afternoonPeriods; period++)
            {
                int row = firstAfternoonRow + period;
                worksheet.Cells[row, 1].Value = FormatShiftHour(
                    _settings.StartingHourAfternoon + period, _settings.StartingMinuteAfternoon);
                worksheet.Cells[row, 1].Style.Font.Bold = true;

                for (int index = 0; index < columnCount; index++)
                {
                    var afternoonClass = columns[index].AfternoonClass;
                    if (afternoonClass != null)
                    {
                        worksheet.Cells[row, index + 2].Value = GetClassCellText(schedule, afternoonClass, day, period);
                    }
                }
            }

            int afternoonClassRow = firstAfternoonRow + afternoonPeriods;
            int bottomRoomRow = afternoonClassRow + 1;

            // Bottom afternoon class + room header rows.
            WriteClassNameRow(worksheet, afternoonClassRow, columns, column => column.AfternoonClass);
            WriteRoomRow(worksheet, bottomRoomRow, columns);

            ApplyGridBorders(worksheet, roomHeaderRow, 1, bottomRoomRow, lastColumn);

            // Observations.
            int notesRow = bottomRoomRow + 2;
            worksheet.Cells[notesRow, 1].Value = _translations.ObservationsLabel;
            worksheet.Cells[notesRow, 1].Style.Font.Bold = true;

            foreach (var note in BuildObservationNotes(schedule, columns, day))
            {
                notesRow++;
                worksheet.Cells[notesRow, 1].Value = note;
                worksheet.Cells[notesRow, 1, notesRow, lastColumn].Merge = true;
            }

            // Column widths.
            worksheet.Column(1).Width = 9;
            for (int column = 2; column <= lastColumn; column++)
            {
                worksheet.Column(column).Width = 6.5;
            }
        }

        private void WriteRoomRow(ExcelWorksheet worksheet, int row, IReadOnlyList<ClassColumn> columns)
        {
            worksheet.Cells[row, 1].Value = _translations.RoomHeader;
            for (int index = 0; index < columns.Count; index++)
            {
                worksheet.Cells[row, index + 2].Value = columns[index].Room;
            }

            using var range = worksheet.Cells[row, 1, row, columns.Count + 1];
            StyleHeaderRange(range);
        }

        private void WriteClassNameRow(ExcelWorksheet worksheet, int row, IReadOnlyList<ClassColumn> columns, Func<ClassColumn, Class?> classSelector)
        {
            for (int index = 0; index < columns.Count; index++)
            {
                worksheet.Cells[row, index + 2].Value = classSelector(columns[index])?.Name ?? string.Empty;
            }

            using var range = worksheet.Cells[row, 2, row, columns.Count + 1];
            StyleHeaderRange(range);
        }

        /// <summary>
        /// Builds the room columns: one per morning-shift class (sorted by grade then section),
        /// each paired with the afternoon-shift class that shares the same home room. Afternoon
        /// classes with no morning partner are appended as their own columns so nothing is lost.
        /// </summary>
        private IReadOnlyList<ClassColumn> BuildClassColumns(Schedule schedule, List<Class> classes)
        {
            var homeRooms = ComputeHomeRooms(schedule, classes);

            var morningClasses = classes
                .Where(classEntity => classEntity.IsMorningShift)
                .OrderBy(classEntity => GetClassSortKey(classEntity.Name))
                .ThenBy(classEntity => classEntity.Name)
                .ToList();

            var afternoonClasses = classes
                .Where(classEntity => !classEntity.IsMorningShift)
                .OrderBy(classEntity => GetClassSortKey(classEntity.Name))
                .ThenBy(classEntity => classEntity.Name)
                .ToList();

            var afternoonByRoom = new Dictionary<string, Queue<Class>>(StringComparer.OrdinalIgnoreCase);
            foreach (var afternoonClass in afternoonClasses)
            {
                string room = homeRooms.TryGetValue(afternoonClass.Id, out string? value) ? value : string.Empty;
                if (!afternoonByRoom.TryGetValue(room, out var queue))
                {
                    queue = new Queue<Class>();
                    afternoonByRoom[room] = queue;
                }

                queue.Enqueue(afternoonClass);
            }

            var columns = new List<ClassColumn>();
            foreach (var morningClass in morningClasses)
            {
                string room = homeRooms.TryGetValue(morningClass.Id, out string? value) ? value : string.Empty;
                Class? afternoonClass = null;
                if (!string.IsNullOrEmpty(room) && afternoonByRoom.TryGetValue(room, out var queue) && queue.Count > 0)
                {
                    afternoonClass = queue.Dequeue();
                }

                columns.Add(new ClassColumn(morningClass, afternoonClass, room));
            }

            // Any afternoon class that did not match a morning room gets its own column.
            foreach (var queue in afternoonByRoom.Values)
            {
                while (queue.Count > 0)
                {
                    var afternoonClass = queue.Dequeue();
                    string room = homeRooms.TryGetValue(afternoonClass.Id, out string? value) ? value : string.Empty;
                    columns.Add(new ClassColumn(null, afternoonClass, room));
                }
            }

            return columns;
        }

        private IEnumerable<string> BuildObservationNotes(
            Schedule schedule, IReadOnlyList<ClassColumn> columns, DayOfWeek day)
        {
            var columnClassIds = columns
                .SelectMany(column => new[] { column.MorningClass?.Id, column.AfternoonClass?.Id })
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToHashSet();

            var homeRoomByClassId = columns
                .SelectMany(column => new[]
                {
                    column.MorningClass != null ? (column.MorningClass.Id, column.Room) : ((int, string)?)null,
                    column.AfternoonClass != null ? (column.AfternoonClass.Id, column.Room) : ((int, string)?)null
                })
                .Where(pair => pair.HasValue)
                .ToDictionary(pair => pair!.Value.Item1, pair => pair!.Value.Item2);

            // German groups are taught in a dedicated room that differs from the class home room.
            var germanRooms = schedule.TimeSlots
                .Where(timeSlot => columnClassIds.Contains(timeSlot.ClassId) &&
                    IsGermanSubject(timeSlot.ClassSubject.Subject.Name))
                .SelectMany(timeSlot => SplitRooms(timeSlot.Classroom)
                    .Where(room => !RoomEquals(room, homeRoomByClassId.GetValueOrDefault(timeSlot.ClassId))))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(room => room)
                .ToList();

            if (germanRooms.Count > 0)
            {
                yield return $"{_translations.GermanGroupsNote} {string.Join(", ", germanRooms)}";
            }

            // What every X in this day's grid means. The marker keeps the printed columns narrow;
            // the reason belongs here, where there is room for a sentence.
            foreach (var note in BuildBlockedNotes(columns, day))
            {
                yield return note;
            }
        }

        private IEnumerable<string> BuildBlockedNotes(IReadOnlyList<ClassColumn> columns, DayOfWeek day)
        {
            var classes = columns
                .SelectMany(column => new[] { column.MorningClass, column.AfternoonClass })
                .Where(classEntity => classEntity != null)
                .Select(classEntity => classEntity!)
                .DistinctBy(classEntity => classEntity.Id);

            foreach (var classEntity in classes)
            {
                foreach (var blocked in classEntity.BlockedSlots
                    .Where(blocked => blocked.Day == day)
                    .OrderBy(blocked => blocked.Period))
                {
                    int clockHour = _settings.GetClockHour(classEntity, blocked.Period);
                    yield return $"{_translations.BlockedNotesLabel} {classEntity.Name} " +
                        $"{FormatClockHour(clockHour)}{BlockedHourExport.FormatReasonSuffix(blocked.Reason)}";
                }
            }
        }

        // ---- Teacher day sheets ------------------------------------------------------

        private void CreateTeacherDaySheet(
            ExcelPackage package,
            Schedule schedule,
            DayOfWeek day,
            IReadOnlyList<Teacher> teachers,
            int firstClockHour,
            int lastClockHour)
        {
            var worksheet = package.Workbook.Worksheets.Add($"{_translations.TeachersGridSheetPrefix} {GetDayName(day)}");

            int clockHourCount = Math.Max(0, lastClockHour - firstClockHour + 1);
            int lastColumn = 2 + clockHourCount;

            // Title
            worksheet.Cells[1, 1, 1, lastColumn].Merge = true;
            worksheet.Cells[1, 1].Value = GetDayName(day);
            worksheet.Cells[1, 1].Style.Font.Size = 14;
            worksheet.Cells[1, 1].Style.Font.Bold = true;
            worksheet.Cells[1, 1].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;

            int headerRow = 2;
            worksheet.Cells[headerRow, 1].Value = _translations.TeacherNumberHeader;
            worksheet.Cells[headerRow, 2].Value = _translations.TeacherNameHeader;
            for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
            {
                worksheet.Cells[headerRow, hourIndex + 3].Value = FormatClockHour(firstClockHour + hourIndex);
            }

            using (var range = worksheet.Cells[headerRow, 1, headerRow, lastColumn])
            {
                StyleHeaderRange(range);
            }

            for (int teacherIndex = 0; teacherIndex < teachers.Count; teacherIndex++)
            {
                int row = headerRow + 1 + teacherIndex;
                var teacher = teachers[teacherIndex];

                worksheet.Cells[row, 1].Value = teacherIndex + 1;
                worksheet.Cells[row, 1].Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
                worksheet.Cells[row, 2].Value = teacher.Name;
                worksheet.Cells[row, 2].Style.HorizontalAlignment = ExcelHorizontalAlignment.Left;

                for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
                {
                    int clockHour = firstClockHour + hourIndex;
                    worksheet.Cells[row, hourIndex + 3].Value = GetTeacherCellText(schedule, teacher, day, clockHour);
                }
            }

            int lastRow = headerRow + teachers.Count;
            ApplyGridBorders(worksheet, headerRow, 1, lastRow, lastColumn);

            worksheet.Column(1).Width = 4;
            worksheet.Column(2).Width = 26;
            for (int column = 3; column <= lastColumn; column++)
            {
                worksheet.Column(column).Width = 7;
            }
        }

        /// <summary>
        /// Rows of the teacher day sheets: every teacher holding a lesson, plus any teacher whose
        /// only entry is a blocked hour — without that second group a teacher blocked all week would
        /// be absent from the sheet, and their X marks would have nowhere to appear.
        /// </summary>
        private IReadOnlyList<Teacher> BuildTeacherOrder(Schedule schedule, List<Class> classes)
        {
            var teachers = schedule.TimeSlots
                .Select(timeSlot => timeSlot.ClassSubject.Teacher)
                .ToList();

            teachers.AddRange(BlockedHourExport.CollectTeachers(classes)
                .Where(teacher => teacher.Restrictions.Count > 0));

            return teachers
                .DistinctBy(teacher => teacher.Id)
                .OrderBy(teacher => teacher.Id)
                .ToList();
        }

        private string GetTeacherCellText(
            Schedule schedule, Teacher teacher, DayOfWeek day, int clockHour)
        {
            var classNames = schedule.TimeSlots
                .Where(timeSlot => timeSlot.ClassSubject.TeacherId == teacher.Id &&
                    timeSlot.Day == day &&
                    _settings.GetClockHour(timeSlot.Class, timeSlot.Hour) == clockHour)
                .Select(timeSlot => timeSlot.Class.Name)
                .Distinct()
                .OrderBy(name => name)
                .ToList();

            if (classNames.Count > 0)
            {
                return string.Join(" ", classNames);
            }

            return teacher.Restrictions.Any(rule => rule.Blocks(day, clockHour))
                ? _translations.BlockedMark
                : string.Empty;
        }

        // ---- Shared helpers ----------------------------------------------------------

        /// <summary>
        /// What one class/period cell of the day grid reads. A blocked period gets a short marker
        /// rather than the reason: these columns are 6.5 characters wide and this sheet is meant to
        /// be printed, so the reasons go in the Observations block at the bottom instead.
        /// </summary>
        private string GetClassCellText(Schedule schedule, Class classEntity, DayOfWeek day, int period)
        {
            string lessons = GetLessonCellText(schedule, classEntity.Id, day, period);
            if (lessons.Length > 0)
            {
                return lessons;
            }

            return classEntity.BlockedSlots.Any(blocked => blocked.Blocks(day, period))
                ? _translations.BlockedMark
                : string.Empty;
        }

        private string GetLessonCellText(Schedule schedule, int classId, DayOfWeek day, int period)
        {
            var subjectCodes = schedule.TimeSlots
                .Where(timeSlot => timeSlot.ClassId == classId && timeSlot.Day == day && timeSlot.Hour == period)
                .Select(timeSlot => timeSlot.ClassSubject.Subject.Name)
                .Distinct()
                .OrderBy(name => name)
                .ToList();

            return string.Join(" / ", subjectCodes);
        }

        private Dictionary<int, string> ComputeHomeRooms(Schedule schedule, List<Class> classes)
        {
            var homeRooms = new Dictionary<int, string>();

            foreach (var classEntity in classes)
            {
                var roomCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var timeSlot in schedule.TimeSlots.Where(timeSlot => timeSlot.ClassId == classEntity.Id))
                {
                    foreach (var room in SplitRooms(timeSlot.Classroom))
                    {
                        roomCounts[room] = roomCounts.GetValueOrDefault(room) + 1;
                    }
                }

                homeRooms[classEntity.Id] = roomCounts.Count == 0
                    ? string.Empty
                    : roomCounts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
            }

            return homeRooms;
        }

        private (int FirstClockHour, int LastClockHour) GetClockHourRange(Schedule schedule)
        {
            if (schedule.TimeSlots.Count == 0)
            {
                return (_settings.StartingHourMorning, _settings.StartingHourMorning + 7);
            }

            int min = int.MaxValue;
            int max = int.MinValue;
            foreach (var timeSlot in schedule.TimeSlots)
            {
                int clockHour = _settings.GetClockHour(timeSlot.Class, timeSlot.Hour);
                min = Math.Min(min, clockHour);
                max = Math.Max(max, clockHour);
            }

            return (min, max);
        }

        private int GetMorningPeriodCount(Schedule schedule)
        {
            return GetPeriodCount(schedule, morningShift: true, fallback: _settings.StartingHourAfternoon - _settings.StartingHourMorning);
        }

        private int GetAfternoonPeriodCount(Schedule schedule)
        {
            return GetPeriodCount(schedule, morningShift: false, fallback: 8);
        }

        private int GetPeriodCount(Schedule schedule, bool morningShift, int fallback)
        {
            var periods = schedule.TimeSlots
                .Where(timeSlot => timeSlot.Class.IsMorningShift == morningShift)
                .Select(timeSlot => timeSlot.Hour)
                .ToList();

            int derived = periods.Count == 0 ? 0 : periods.Max() + 1;
            return Math.Max(derived, Math.Max(1, fallback));
        }

        private static IEnumerable<string> SplitRooms(string? rooms)
        {
            if (string.IsNullOrWhiteSpace(rooms))
            {
                yield break;
            }

            foreach (var part in rooms.Split(new[] { ',', ';', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                {
                    yield return trimmed;
                }
            }
        }

        private static bool RoomEquals(string room, string? other)
        {
            return !string.IsNullOrEmpty(other) && string.Equals(room, other, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGermanSubject(string subjectCode)
        {
            return subjectCode.Contains("GER", StringComparison.OrdinalIgnoreCase);
        }

        private static (int Grade, string Section) GetClassSortKey(string className)
        {
            string digits = new string(className.TakeWhile(char.IsDigit).ToArray());
            int grade = int.TryParse(digits, out int parsedGrade) ? parsedGrade : int.MaxValue;
            string section = className.Substring(Math.Min(digits.Length, className.Length));
            return (grade, section);
        }

        // The per-day sheets label each shift's block separately, so each can carry its own shift's
        // ringing minute; the cross-shift header row on the room sheet has to fall back to the axis
        // label, which is a bare hour unless both shifts ring on the same minute.
        private string FormatShiftHour(int clockHour, int startingMinute)
        {
            return SchoolSettings.FormatTime(clockHour, startingMinute);
        }

        private string FormatClockHour(int clockHour)
        {
            return _settings.FormatAxisHour(clockHour);
        }

        private string GetDayName(DayOfWeek day)
        {
            return _culture.DateTimeFormat.GetDayName(day).ToUpper(_culture);
        }

        private static void StyleHeaderRange(ExcelRange range)
        {
            range.Style.Font.Bold = true;
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        }

        private static void ApplyGridBorders(ExcelWorksheet worksheet, int fromRow, int fromColumn, int toRow, int toColumn)
        {
            if (toRow < fromRow || toColumn < fromColumn)
            {
                return;
            }

            using var range = worksheet.Cells[fromRow, fromColumn, toRow, toColumn];
            range.Style.Border.Top.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Bottom.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Left.Style = ExcelBorderStyle.Thin;
            range.Style.Border.Right.Style = ExcelBorderStyle.Thin;
            range.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
            range.Style.VerticalAlignment = ExcelVerticalAlignment.Center;
        }

        private string ResolveOutputFilePath(string? filePath)
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

            if (string.IsNullOrWhiteSpace(filePath))
            {
                Directory.CreateDirectory(DefaultOutputFolder);
                return Path.Combine(DefaultOutputFolder, $"Orar_Unirea_{timestamp}.xlsx");
            }

            if (Directory.Exists(filePath) || string.IsNullOrEmpty(Path.GetExtension(filePath)))
            {
                Directory.CreateDirectory(filePath);
                return Path.Combine(filePath, $"Orar_Unirea_{timestamp}.xlsx");
            }

            string? directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            return filePath;
        }

        private sealed record ClassColumn(Class? MorningClass, Class? AfternoonClass, string Room);
    }
}
