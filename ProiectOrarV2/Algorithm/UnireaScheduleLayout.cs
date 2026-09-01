using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProiectOrarV2.Algorithm.Localization;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// What a laid-out row is, so a writer can present it without re-deriving the layout. The class
    /// day sheets and the teacher day sheets share the enum; only <see cref="Lesson"/>/
    /// <see cref="TeacherRow"/> and the two header kinds are format-specific.
    /// </summary>
    public enum UnireaRowKind
    {
        /// <summary>The day name, spanning the whole sheet.</summary>
        Title,

        /// <summary>The <c>SALA</c> row: a header across every column, label column included.</summary>
        RoomHeader,

        /// <summary>A class-name row: a header across the lesson columns only, label column blank.</summary>
        ClassHeader,

        /// <summary>The teacher sheet's <c>Nr. | Profesor | hours…</c> row.</summary>
        ColumnHeader,

        /// <summary>One lesson row of a shift block; the label column carries the ringing time.</summary>
        Lesson,

        /// <summary>One teacher's day; the label column carries the row number.</summary>
        TeacherRow,

        /// <summary>The gap between the two shift blocks — inside the grid, deliberately empty.</summary>
        Blank,

        /// <summary>The <c>Obs:</c> label.</summary>
        NotesLabel,

        /// <summary>One observation, spanning the whole sheet.</summary>
        Note,
    }

    /// <summary>
    /// One row of a laid-out sheet. <see cref="Cells"/> is always <see cref="UnireaLayoutSheet.ColumnCount"/>
    /// long — padded with empty strings — so a writer never has to bounds-check, and a CSV line never
    /// comes out with fewer fields than its neighbours.
    /// </summary>
    public sealed record UnireaLayoutRow(UnireaRowKind Kind, IReadOnlyList<string> Cells);

    /// <summary>
    /// One sheet of the "Orar Unirea" model as plain text plus presentation hints: the row kinds, the
    /// column widths the printed workbook uses, and which rows form the bordered grid box.
    /// </summary>
    public sealed class UnireaLayoutSheet
    {
        public UnireaLayoutSheet(
            string name,
            IReadOnlyList<UnireaLayoutRow> rows,
            int columnCount,
            IReadOnlyList<double> columnWidths,
            int gridFirstRow,
            int gridLastRow)
        {
            Name = name;
            Rows = rows;
            ColumnCount = columnCount;
            ColumnWidths = columnWidths;
            GridFirstRow = gridFirstRow;
            GridLastRow = gridLastRow;
        }

        /// <summary>Worksheet name, e.g. <c>Clase LUNI</c>. Doubles as the CSV file's base name.</summary>
        public string Name { get; }

        public IReadOnlyList<UnireaLayoutRow> Rows { get; }

        public int ColumnCount { get; }

        /// <summary>Excel column widths, one per column. A CSV writer ignores them.</summary>
        public IReadOnlyList<double> ColumnWidths { get; }

        /// <summary>1-based row number where the bordered grid starts (0 when there is none).</summary>
        public int GridFirstRow { get; }

        /// <summary>1-based row number where the bordered grid ends (0 when there is none).</summary>
        public int GridLastRow { get; }
    }

    /// <summary>
    /// The "Orar Unirea" layout itself, computed once and handed to whichever writer wants it:
    /// <see cref="UnireaScheduleExporter"/> styles it into a workbook, <see cref="UnireaCsvExporter"/>
    /// serialises it as one CSV per sheet. Ten sheets — <c>Clase LUNI…VINERI</c> then
    /// <c>Profesori LUNI…VINERI</c> — mirroring the printed Unirea schedules.
    ///
    /// Class sheets are room-centric: every column is a room used by a morning class (shown in the
    /// top header) and the afternoon class that shares that room (shown in the bottom header), with
    /// morning lessons stacked above afternoon lessons. Teacher sheets list the teachers as rows and
    /// the clock hours as columns.
    /// </summary>
    /// <remarks>
    /// This class exists so the two writers cannot drift: the room pairing, the home-room derivation
    /// and what a cell reads are decided here once, exactly as <c>TeacherRestrictionHelper</c> is the
    /// one place a slot-level rule lives.
    /// </remarks>
    public sealed class UnireaScheduleLayout
    {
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
        private readonly bool _markBlockedHours;

        /// <param name="settings">
        /// The settings the schedule was built with — the period-to-clock-hour mapping and the export
        /// language. Passed in rather than read from <see cref="RuntimeSchoolSettings"/> so a caller
        /// that already holds the right settings (the web app's schedule view) needn't mutate a
        /// process-wide static to lay out a sheet.
        /// </param>
        /// <param name="markBlockedHours">
        /// <c>true</c> to print the blocked-hour marker in the grid and list the reasons under it;
        /// <c>false</c> to treat a blocked hour exactly like a free one, which is what the CSV export
        /// wants (see <see cref="UnireaCsvExporter"/>).
        /// </param>
        public UnireaScheduleLayout(SchoolSettings settings, bool markBlockedHours = true)
        {
            _settings = settings;
            _translations = LocalizationProvider.Load(settings.Language);
            _culture = CultureInfo.GetCultureInfo(settings.Language ?? "en-US");
            _markBlockedHours = markBlockedHours;
        }

        public IReadOnlyList<UnireaLayoutSheet> Build(Schedule schedule, List<Class> classes)
        {
            var columns = BuildClassColumns(schedule, classes);
            var teachers = BuildTeacherOrder(schedule, classes);
            var (firstClockHour, lastClockHour) = GetClockHourRange(schedule);

            var sheets = new List<UnireaLayoutSheet>();

            foreach (var day in SchoolDays)
            {
                sheets.Add(BuildClassDaySheet(schedule, day, columns));
            }

            foreach (var day in SchoolDays)
            {
                sheets.Add(BuildTeacherDaySheet(schedule, day, teachers, firstClockHour, lastClockHour));
            }

            return sheets;
        }

        // ---- Class day sheets --------------------------------------------------------

        private UnireaLayoutSheet BuildClassDaySheet(
            Schedule schedule, DayOfWeek day, IReadOnlyList<ClassColumn> columns)
        {
            int columnCount = columns.Count + 1; // + label column
            int morningPeriods = GetMorningPeriodCount(schedule);
            int afternoonPeriods = GetAfternoonPeriodCount(schedule);

            var builder = new SheetBuilder(columnCount);
            builder.Add(UnireaRowKind.Title, GetDayName(day));

            // The bordered box runs from the top SALA row to the mirrored bottom one, gap row included.
            builder.OpenGrid();
            AddRoomRow(builder, columns);
            AddClassNameRow(builder, columns, column => column.MorningClass);

            AddShiftBlock(
                builder, schedule, day, columns, morningPeriods,
                _settings.StartingHourMorning, _settings.StartingMinuteMorning,
                column => column.MorningClass);

            // Visual gap between the two shifts.
            builder.Add(UnireaRowKind.Blank);

            AddShiftBlock(
                builder, schedule, day, columns, afternoonPeriods,
                _settings.StartingHourAfternoon, _settings.StartingMinuteAfternoon,
                column => column.AfternoonClass);

            AddClassNameRow(builder, columns, column => column.AfternoonClass);
            AddRoomRow(builder, columns);
            builder.CloseGrid();

            builder.Add(UnireaRowKind.Blank);
            builder.Add(UnireaRowKind.NotesLabel, _translations.ObservationsLabel);
            foreach (var note in BuildObservationNotes(schedule, columns, day))
            {
                builder.Add(UnireaRowKind.Note, note);
            }

            // The label column holds a time; the lesson columns are narrow because this is printed.
            var widths = new List<double> { 9 };
            widths.AddRange(Enumerable.Repeat(6.5, columnCount - 1));

            return builder.ToSheet($"{_translations.ClassesGridSheetPrefix} {GetDayName(day)}", widths);
        }

        private void AddShiftBlock(
            SheetBuilder builder,
            Schedule schedule,
            DayOfWeek day,
            IReadOnlyList<ClassColumn> columns,
            int periods,
            int startingHour,
            int startingMinute,
            Func<ClassColumn, Class?> classSelector)
        {
            for (int period = 0; period < periods; period++)
            {
                var cells = new string[columns.Count + 1];
                // Each shift's block carries its own shift's ringing minute — a shift can start at 07:30.
                cells[0] = SchoolSettings.FormatTime(startingHour + period, startingMinute);

                for (int index = 0; index < columns.Count; index++)
                {
                    var classEntity = classSelector(columns[index]);
                    cells[index + 1] = classEntity is null
                        ? string.Empty
                        : GetClassCellText(schedule, classEntity, day, period);
                }

                builder.Add(UnireaRowKind.Lesson, cells);
            }
        }

        private void AddRoomRow(SheetBuilder builder, IReadOnlyList<ClassColumn> columns)
        {
            var cells = new string[columns.Count + 1];
            cells[0] = _translations.RoomHeader;
            for (int index = 0; index < columns.Count; index++)
            {
                cells[index + 1] = columns[index].Room;
            }

            builder.Add(UnireaRowKind.RoomHeader, cells);
        }

        private void AddClassNameRow(
            SheetBuilder builder, IReadOnlyList<ClassColumn> columns, Func<ClassColumn, Class?> classSelector)
        {
            var cells = new string[columns.Count + 1];
            for (int index = 0; index < columns.Count; index++)
            {
                cells[index + 1] = classSelector(columns[index])?.Name ?? string.Empty;
            }

            builder.Add(UnireaRowKind.ClassHeader, cells);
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
            if (!_markBlockedHours)
            {
                // No markers in the grid, so there is nothing for these lines to explain.
                yield break;
            }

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

        private UnireaLayoutSheet BuildTeacherDaySheet(
            Schedule schedule,
            DayOfWeek day,
            IReadOnlyList<Teacher> teachers,
            int firstClockHour,
            int lastClockHour)
        {
            int clockHourCount = Math.Max(0, lastClockHour - firstClockHour + 1);
            int columnCount = 2 + clockHourCount;

            var builder = new SheetBuilder(columnCount);
            builder.Add(UnireaRowKind.Title, GetDayName(day));

            var header = new string[columnCount];
            header[0] = _translations.TeacherNumberHeader;
            header[1] = _translations.TeacherNameHeader;
            for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
            {
                header[hourIndex + 2] = FormatClockHour(firstClockHour + hourIndex);
            }

            builder.OpenGrid();
            builder.Add(UnireaRowKind.ColumnHeader, header);

            for (int teacherIndex = 0; teacherIndex < teachers.Count; teacherIndex++)
            {
                var teacher = teachers[teacherIndex];
                var cells = new string[columnCount];
                cells[0] = (teacherIndex + 1).ToString(CultureInfo.InvariantCulture);
                cells[1] = teacher.Name;

                for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
                {
                    cells[hourIndex + 2] = GetTeacherCellText(
                        schedule, teacher, day, firstClockHour + hourIndex);
                }

                builder.Add(UnireaRowKind.TeacherRow, cells);
            }

            builder.CloseGrid();

            var widths = new List<double> { 4, 26 };
            widths.AddRange(Enumerable.Repeat(7.0, clockHourCount));

            return builder.ToSheet($"{_translations.TeachersGridSheetPrefix} {GetDayName(day)}", widths);
        }

        /// <summary>
        /// Rows of the teacher day sheets: every teacher holding a lesson, plus any teacher whose
        /// only entry is a blocked hour — without that second group a teacher blocked all week would
        /// be absent from the sheet, and their X marks would have nowhere to appear. With blocked
        /// hours printed as empty cells there are no such marks, so that second group is left out
        /// rather than added as an all-empty row.
        /// </summary>
        private IReadOnlyList<Teacher> BuildTeacherOrder(Schedule schedule, List<Class> classes)
        {
            var teachers = schedule.TimeSlots
                .Select(timeSlot => timeSlot.ClassSubject.Teacher)
                .ToList();

            if (_markBlockedHours)
            {
                teachers.AddRange(BlockedHourExport.CollectTeachers(classes)
                    .Where(teacher => teacher.Restrictions.Count > 0));
            }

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

            return _markBlockedHours && teacher.Restrictions.Any(rule => rule.Blocks(day, clockHour))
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

            return _markBlockedHours && classEntity.BlockedSlots.Any(blocked => blocked.Blocks(day, period))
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

        /// <summary>
        /// Each class's home room: the room most of its lessons are in. Derived from the schedule,
        /// falling back to the catalog for a class that has nothing scheduled yet.
        /// </summary>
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

                // A class with no hours placed yet still has rooms in the catalog: the workbook's
                // `Sali` column lands on every assignment as PreferredClassroom, and that is exactly
                // what GetClassroom stamps on a TimeSlot once the hour *is* placed — so the column
                // this class gets now is the column it will keep. Without the fallback every hourless
                // class collapsed into one blank room, which cost them their pairing: a morning class
                // could not meet the afternoon class it shares a room with, and both drifted out of
                // line with the rest of the grid.
                if (roomCounts.Count == 0)
                {
                    foreach (var assignment in classEntity.ClassSubjects)
                    {
                        foreach (var room in SplitRooms(assignment.PreferredClassroom))
                        {
                            roomCounts[room] = roomCounts.GetValueOrDefault(room) + 1;
                        }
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
        // ringing minute; the cross-shift header row on the teacher sheet has to fall back to the axis
        // label, which is a bare hour unless both shifts ring on the same minute.
        private string FormatClockHour(int clockHour)
        {
            return _settings.FormatAxisHour(clockHour);
        }

        private string GetDayName(DayOfWeek day)
        {
            return _culture.DateTimeFormat.GetDayName(day).ToUpper(_culture);
        }

        private sealed record ClassColumn(Class? MorningClass, Class? AfternoonClass, string Room);

        /// <summary>
        /// Accumulates rows of a fixed width and remembers where the bordered grid box begins and
        /// ends, so the row arithmetic lives here instead of being recomputed by every writer.
        /// </summary>
        private sealed class SheetBuilder
        {
            private readonly int _columnCount;
            private readonly List<UnireaLayoutRow> _rows = new();
            private int _gridFirstRow;
            private int _gridLastRow;

            public SheetBuilder(int columnCount)
            {
                _columnCount = columnCount;
            }

            public void Add(UnireaRowKind kind, params string[] cells)
            {
                var padded = new string[_columnCount];
                for (int index = 0; index < padded.Length; index++)
                {
                    padded[index] = index < cells.Length ? cells[index] ?? string.Empty : string.Empty;
                }

                _rows.Add(new UnireaLayoutRow(kind, padded));
            }

            /// <summary>The next row added starts the bordered box.</summary>
            public void OpenGrid() => _gridFirstRow = _rows.Count + 1;

            /// <summary>The last row added ends the bordered box.</summary>
            public void CloseGrid() => _gridLastRow = _rows.Count;

            public UnireaLayoutSheet ToSheet(string name, IReadOnlyList<double> columnWidths) =>
                new(name, _rows, _columnCount, columnWidths, _gridFirstRow, _gridLastRow);
        }
    }
}
