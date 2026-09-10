using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProiectOrarV2.Algorithm.Classrooms;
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
            int dayNumber,
            IReadOnlyList<UnireaLayoutRow> rows,
            int columnCount,
            IReadOnlyList<double> columnWidths,
            int gridFirstRow,
            int gridLastRow)
        {
            Name = name;
            DayNumber = dayNumber;
            Rows = rows;
            ColumnCount = columnCount;
            ColumnWidths = columnWidths;
            GridFirstRow = gridFirstRow;
            GridLastRow = gridLastRow;
        }

        /// <summary>Worksheet name, e.g. <c>Elevi_Luni</c>. Doubles as the CSV file's base name.</summary>
        public string Name { get; }

        /// <summary>
        /// The day's position in the school week, 1-5. A workbook keeps its sheets in the order
        /// they were added, so nothing in the .xlsx needs this — it is here for the one
        /// output whose only order is its names: the CSV files prefix it (<c>1_Elevi_Luni.csv</c>),
        /// because <c>Luni</c>…<c>Vineri</c> do not sort chronologically and a folder or
        /// a zip listing is read in name order.
        /// </summary>
        public int DayNumber { get; }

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
    /// serialises it as one CSV per sheet. Ten sheets — <c>Elevi_Luni…Vineri</c> then
    /// <c>Profesori_Luni…Vineri</c> — mirroring the printed Unirea schedules.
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

        /// <summary>
        /// Day names for the sheet/file names, in Romanian and without diacritics.
        /// </summary>
        /// <remarks>
        /// Deliberately <b>not</b> the export language's day names: these strings are how the school
        /// files the exported sheets (<c>Elevi_Luni</c> … <c>Profesori_Vineri</c>), so they are a
        /// naming convention rather than UI text and must not change when the language does. The day
        /// heading printed *inside* a sheet still follows the export language. Plain ASCII keeps the
        /// names safe as file names and inside a zip.
        /// <para>
        /// The names carry <b>no leading day number</b>. They used to (<c>1_Elevi_Luni</c>), so
        /// that anything reading them in name order got the week in order — but a workbook
        /// keeps its tabs in the order the writer adds them, so on a tab the number was only clutter.
        /// Where name order really is the only order, the CSV files, the writer adds it back from
        /// <see cref="UnireaLayoutSheet.DayNumber"/>.
        /// </para>
        /// </remarks>
        private static readonly Dictionary<DayOfWeek, string> RomanianDayNames = new()
        {
            [DayOfWeek.Monday] = "Luni",
            [DayOfWeek.Tuesday] = "Marti",
            [DayOfWeek.Wednesday] = "Miercuri",
            [DayOfWeek.Thursday] = "Joi",
            [DayOfWeek.Friday] = "Vineri",
        };

        /// <summary>
        /// The day's position in the school week, 1-5, stamped on every sheet as
        /// <see cref="UnireaLayoutSheet.DayNumber"/> for a writer whose output is ordered by name.
        /// Taken from <see cref="SchoolDays"/> so the week is stated once.
        /// </summary>
        private static int DayNumber(DayOfWeek day) => Array.IndexOf(SchoolDays, day) + 1;

        private readonly SchoolSettings _settings;
        private readonly Translations _translations;
        private readonly CultureInfo _culture;

        /// <param name="settings">
        /// The settings the schedule was built with — the period-to-clock-hour mapping and the export
        /// language. Passed in rather than read from <see cref="RuntimeSchoolSettings"/> so a caller
        /// that already holds the right settings (the web app's schedule view) needn't mutate a
        /// process-wide static to lay out a sheet.
        /// </param>
        public UnireaScheduleLayout(SchoolSettings settings)
        {
            _settings = settings;
            _translations = LocalizationProvider.Load(settings.Language);
            _culture = LocalizationProvider.CultureFor(settings.Language);
        }

        public IReadOnlyList<UnireaLayoutSheet> Build(Schedule schedule, List<Class> classes)
        {
            var columns = BuildClassColumns(schedule, classes);
            var teachers = BuildTeacherOrder(schedule, classes);
            var (firstClockHour, lastClockHour) = GetClockHourRange();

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

            // The two shifts still get their own block, stacked as the printed sheet stacks them —
            // but the hours a block covers are read off the schedule now, not off a configured shift
            // start, because there is no longer one: every class shares the 07:30 timeline and the
            // solver decides where its day sits. An afternoon class that has to begin at 09:30 simply
            // makes the lower block start at 09:30, which a fixed shift boundary could not express.
            var morningRange = GetShiftPeriodRange(schedule, columns, morningShift: true);
            var afternoonRange = GetShiftPeriodRange(schedule, columns, morningShift: false);

            var builder = new SheetBuilder(columnCount);
            builder.Add(UnireaRowKind.Title, GetDayName(day));

            // The bordered box runs from the top SALA row to the mirrored bottom one, gap row included.
            builder.OpenGrid();
            AddRoomRow(builder, columns);
            AddClassNameRow(builder, columns, column => column.MorningClass);

            AddShiftBlock(builder, schedule, day, columns, morningRange, column => column.MorningClass);

            // Visual gap between the two shifts.
            builder.Add(UnireaRowKind.Blank);

            AddShiftBlock(builder, schedule, day, columns, afternoonRange, column => column.AfternoonClass);

            AddClassNameRow(builder, columns, column => column.AfternoonClass);
            AddRoomRow(builder, columns);
            builder.CloseGrid();

            // The Obs: heading only earns its row when something is filed under it. It used to be
            // unconditional, which was harmless while blocked hours were always listed there; now that
            // a shown block carries its reason in its own cell, most days have nothing to observe.
            var notes = BuildObservationNotes(schedule, columns, day).ToList();
            if (notes.Count > 0)
            {
                builder.Add(UnireaRowKind.Blank);
                builder.Add(UnireaRowKind.NotesLabel, _translations.ObservationsLabel);
                foreach (var note in notes)
                {
                    builder.Add(UnireaRowKind.Note, note);
                }
            }

            // The label column holds a time; the lesson columns are narrow because this is printed.
            var widths = new List<double> { 9 };
            widths.AddRange(Enumerable.Repeat(6.5, columnCount - 1));

            return builder.ToSheet($"Elevi_{RomanianDayNames[day]}", DayNumber(day), widths);
        }

        private void AddShiftBlock(
            SheetBuilder builder,
            Schedule schedule,
            DayOfWeek day,
            IReadOnlyList<ClassColumn> columns,
            (int FirstPeriod, int LastPeriod) range,
            Func<ClassColumn, Class?> classSelector)
        {
            for (int period = range.FirstPeriod; period <= range.LastPeriod; period++)
            {
                var cells = new string[columns.Count + 1];
                cells[0] = FormatClockHour(_settings.StartingHour + period);

                for (int index = 0; index < columns.Count; index++)
                {
                    var classEntity = classSelector(columns[index]);
                    cells[index + 1] = classEntity is null
                        ? string.Empty
                        : GetClassCellText(schedule, classEntity, columns[index].Room, day, period);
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

            // Blocked hours used to be listed here, because the grid could only afford an X and the
            // reason needed somewhere to live. A shown block now carries its reason in the cell
            // itself and a no-show block is deliberately invisible, so neither wants a note.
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
            header[0] = _translations.TeacherExternalIdHeader;
            header[1] = _translations.TeacherNameHeader;
            for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
            {
                header[hourIndex + 2] = FormatClockHour(firstClockHour + hourIndex);
            }

            builder.OpenGrid();
            builder.Add(UnireaRowKind.ColumnHeader, header);

            foreach (var teacher in teachers)
            {
                var cells = new string[columnCount];
                // The school's own number, not a row counter: it is what the rows are sorted by, so
                // a reader can find a teacher by the number they are known by. 0 = unnumbered.
                cells[0] = teacher.ExternalId;
                cells[1] = teacher.Name;

                for (int hourIndex = 0; hourIndex < clockHourCount; hourIndex++)
                {
                    cells[hourIndex + 2] = GetTeacherCellText(
                        schedule, teacher, day, firstClockHour + hourIndex);
                }

                builder.Add(UnireaRowKind.TeacherRow, cells);
            }

            builder.CloseGrid();

            // 6, not the 4 a two-digit row counter needed: the first column now prints the
            // school's own teacher number, which can run to several digits.
            var widths = new List<double> { 6, 26 };
            widths.AddRange(Enumerable.Repeat(7.0, clockHourCount));

            return builder.ToSheet($"Profesori_{RomanianDayNames[day]}", DayNumber(day), widths);
        }

        /// <summary>
        /// Rows of the teacher day sheets: every teacher holding a lesson, plus any teacher whose only
        /// entry is a <see cref="BlockedHourDisplay.Show"/> block — without that second group a teacher
        /// whose week is entirely meetings would be absent from the sheet and those meetings would have
        /// nowhere to be printed. A teacher with only no-show blocks is left out: their row would be
        /// empty by design.
        /// <para>
        /// The rows are ordered by <see cref="Teacher.ByExternalIdThenName"/> — the school's own
        /// number first, the name within one number — which is the order the web app lists teachers
        /// in, so a printed sheet and the screen agree. It used to be the domain id, i.e. whatever
        /// order the catalog happened to be built in. The first column prints that same number
        /// (<c>Id</c>); it used to be a bare row counter.
        /// </para>
        /// </summary>
        private IReadOnlyList<Teacher> BuildTeacherOrder(Schedule schedule, List<Class> classes)
        {
            var teachers = schedule.TimeSlots
                .Select(timeSlot => timeSlot.ClassSubject.Teacher)
                .ToList();

            teachers.AddRange(BlockedHourExport.CollectTeachers(classes)
                .Where(teacher => teacher.Restrictions.Any(
                    rule => rule.Display == BlockedHourDisplay.Show)));

            return teachers
                .DistinctBy(teacher => teacher.Id)
                .OrderBy(teacher => teacher, Teacher.ByExternalIdThenName)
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

            var shownBlock = teacher.Restrictions.FirstOrDefault(rule =>
                rule.Display == BlockedHourDisplay.Show && rule.Blocks(day, clockHour));

            return shownBlock is null
                ? string.Empty
                : BlockedHourExport.FormatBlockName(shownBlock.Reason, _translations);
        }

        // ---- Shared helpers ----------------------------------------------------------

        /// <summary>
        /// What one class/period cell of the day grid reads: the lessons placed there, or a blocked
        /// hour's own name when one is <see cref="BlockedHourDisplay.Show"/>. A
        /// <see cref="BlockedHourDisplay.NoShow"/> block reads as an empty cell, exactly like a free
        /// hour — which is the whole of the difference between the two kinds.
        /// </summary>
        /// <param name="columnRoom">
        /// The room this column stands for, i.e. the home room of the class being rendered. A lesson
        /// taught somewhere else says so in the cell — see <see cref="GetLessonLabels"/>.
        /// </param>
        private string GetClassCellText(
            Schedule schedule, Class classEntity, string columnRoom, DayOfWeek day, int period)
        {
            string lessons = GetLessonCellText(schedule, classEntity.Id, columnRoom, day, period);
            if (lessons.Length > 0)
            {
                return lessons;
            }

            var shownBlock = classEntity.BlockedSlots.FirstOrDefault(blocked =>
                blocked.Display == BlockedHourDisplay.Show && blocked.Blocks(day, period));

            return shownBlock is null
                ? string.Empty
                : BlockedHourExport.FormatBlockName(shownBlock.Reason, _translations);
        }

        private string GetLessonCellText(
            Schedule schedule, int classId, string columnRoom, DayOfWeek day, int period)
        {
            var labels = schedule.TimeSlots
                .Where(timeSlot => timeSlot.ClassId == classId && timeSlot.Day == day && timeSlot.Hour == period)
                .SelectMany(timeSlot => GetLessonLabels(timeSlot, columnRoom))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return string.Join(" / ", labels);
        }

        /// <summary>
        /// What one lesson reads as in its class's column: the subject code, and <b>the room stuck
        /// straight onto it</b> when the lesson is not taught in the room the column stands for —
        /// <c>IST</c> in the class's own room, <c>ISTsport</c> when that hour is in <c>sport</c>. The
        /// grid is keyed by class, so a lesson held elsewhere would otherwise be indistinguishable
        /// from one held in the column's room, and only the <c>Obs:</c> note under the grid hinted at
        /// it (and only for the German groups).
        /// <para>
        /// A room is a <b>string</b>, never a number: <c>sport</c>, <c>L2</c> and <c>25</c> are all
        /// just room names, and nothing here parses or sorts them numerically. The rooms are the ones
        /// <see cref="ClassroomHelper.GetOccupiedRooms(TimeSlot)"/> says this <b>placed</b> hour takes
        /// up, so an assignment the workbook gives no <c>Sali</c> entry marks nothing rather than
        /// printing the synthetic <c>"Room …"</c> label a placed lesson is stamped with.
        /// </para>
        /// <para>
        /// ⚠️ It has to be the placed hour's room, not the assignment's <c>Sali</c> list. A row
        /// naming several rooms (<c>"30, labC"</c>) is taught in <b>one</b> of them per hour — the
        /// solver picks, and the choice is stamped on the slot — so reading the list marked every one
        /// of those hours <c>CHIlabC</c>, including the ones held in the class's own room 30. That
        /// made the suffix noise instead of a signal: it said "this subject is sometimes in the lab",
        /// which is a catalog fact, where the cell is asking "is <i>this hour</i> somewhere else".
        /// An hour whose stamp does not resolve to one declared room (a schedule saved before the
        /// solver stamped a single choice) still lists every room it could be in, which is what
        /// <c>GetOccupiedRooms</c> answers for every other caller too.
        /// </para>
        /// </summary>
        private static IEnumerable<string> GetLessonLabels(TimeSlot timeSlot, string columnRoom)
        {
            string subject = timeSlot.ClassSubject.Subject.Name;
            var awayRooms = ClassroomHelper
                .GetOccupiedRooms(timeSlot)
                .Where(room => !ClassroomHelper.RoomEquals(room, columnRoom))
                .ToList();

            if (awayRooms.Count == 0)
            {
                yield return subject;
                yield break;
            }

            foreach (string room in awayRooms)
            {
                yield return subject + room;
            }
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

        /// <summary>
        /// The hour columns of the teacher sheets: the whole school day, every day. This used to be
        /// whatever range the schedule happened to use, which on a half-built timetable printed a grid
        /// a few hours wide; the day has fixed ends now
        /// (<see cref="SchoolSettings.StartingHour"/>..<see cref="SchoolSettings.LastStartingHour"/>),
        /// so those are the honest columns.
        /// </summary>
        private (int FirstClockHour, int LastClockHour) GetClockHourRange()
        {
            return (_settings.StartingHour, _settings.LastStartingHour);
        }

        /// <summary>
        /// The periods one shift's classes actually occupy, as an inclusive range. A shift with
        /// nothing to show falls back to the whole school day, so the sheet keeps its shape while a
        /// timetable is still being built.
        /// </summary>
        /// <remarks>
        /// A <see cref="BlockedHourDisplay.Show"/> block widens the range the same way a lesson does:
        /// one on an hour past the last lesson has to have a row to be printed in, or it silently
        /// vanishes from the sheet. A <see cref="BlockedHourDisplay.NoShow"/> block widens nothing —
        /// it would only add an empty row for an hour it is trying to hide.
        /// </remarks>
        private (int FirstPeriod, int LastPeriod) GetShiftPeriodRange(
            Schedule schedule, IReadOnlyList<ClassColumn> columns, bool morningShift)
        {
            var periods = schedule.TimeSlots
                .Where(timeSlot => timeSlot.Class.IsMorningShift == morningShift)
                .Select(timeSlot => timeSlot.Hour)
                .ToList();

            periods.AddRange(columns
                .Select(column => morningShift ? column.MorningClass : column.AfternoonClass)
                .Where(classEntity => classEntity != null)
                .SelectMany(classEntity => classEntity!.BlockedSlots)
                .Where(blocked => blocked.Display == BlockedHourDisplay.Show)
                .Select(blocked => blocked.Period));

            return periods.Count == 0
                ? (0, _settings.PeriodsPerDay - 1)
                : (periods.Min(), periods.Max());
        }

        // Rooms are read exactly as the scheduler books them, so the printed columns and the
        // occupancy the engines enforce cannot drift apart.
        private static IEnumerable<string> SplitRooms(string? rooms) => ClassroomHelper.SplitRooms(rooms);

        private static bool RoomEquals(string room, string? other) => ClassroomHelper.RoomEquals(room, other);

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

        private string FormatClockHour(int clockHour)
        {
            return _settings.FormatClockHour(clockHour);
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

            public UnireaLayoutSheet ToSheet(string name, int dayNumber, IReadOnlyList<double> columnWidths) =>
                new(name, dayNumber, _rows, _columnCount, columnWidths, _gridFirstRow, _gridLastRow);
        }
    }
}
