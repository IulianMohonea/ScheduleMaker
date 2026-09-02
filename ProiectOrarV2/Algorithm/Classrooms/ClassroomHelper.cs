using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Classrooms
{
    /// <summary>
    /// The single authority on classrooms — the room twin of
    /// <see cref="TeacherRestrictions.TeacherRestrictionHelper"/>. It answers three questions, and
    /// every engine, exporter and editor asks it rather than deriving its own answer:
    /// <list type="bullet">
    /// <item><see cref="ResolveLabel"/> — the room label a placed lesson is stamped and printed with.</item>
    /// <item><see cref="GetOccupiedRooms"/> — the physical rooms a lesson actually takes up.</item>
    /// <item><see cref="FindOccupant"/> / <see cref="GetRoomClashes"/> — who is already in them.</item>
    /// </list>
    /// <para>
    /// Occupancy is read off the <b>catalog</b> (<see cref="ClassSubject.PreferredClassroom"/>, the
    /// workbook's <c>Sali</c> column) and never off <see cref="TimeSlot.Classroom"/>: the room a
    /// lesson is taught in is a fact about the assignment, so the answer has to exist for a lesson
    /// that is only being *considered* for a cell, which is exactly what the editor asks about.
    /// <see cref="TimeSlot.Classroom"/> is the display/export stamp of the same fact.
    /// </para>
    /// <para>
    /// A lesson whose assignment declares no room occupies <b>nothing</b>: the catalog does not say
    /// where it is, so the app must not invent a room and refuse placements over it. That is also
    /// why the synthetic <c>"Room …"</c> labels <see cref="ResolveLabel"/> falls back to are display
    /// only — a per-assignment label can collide with another one by arithmetic accident, and a room
    /// clash has to mean a real one.
    /// </para>
    /// </summary>
    public static class ClassroomHelper
    {
        /// <summary>
        /// The room label for a lesson: the classroom(s) the catalog declares, else the shared
        /// lesson's own room, else a synthetic per-assignment label so a timetable cell always
        /// prints something. Was duplicated verbatim between the legacy engine and the OR-Tools
        /// solution reader so their exports matched; both now call this.
        /// </summary>
        public static string ResolveLabel(ClassSubject classSubject)
        {
            if (!string.IsNullOrWhiteSpace(classSubject.PreferredClassroom))
            {
                return classSubject.PreferredClassroom;
            }

            if (!string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId))
            {
                return $"Room {classSubject.SharedLessonGroupId}";
            }

            int roomBase = (classSubject.ClassId * 100) + classSubject.SubjectId;
            return $"Room {roomBase}";
        }

        /// <summary>
        /// The individual rooms in a room list. The <c>Sali</c> column is the distinct rooms a
        /// (class, subject) is taught in joined together — <c>"14, 16"</c> for a subject whose two
        /// groups run at once in two rooms — so a room list means <b>all</b> of these rooms are in
        /// use for that hour, not a choice between them.
        /// </summary>
        public static IEnumerable<string> SplitRooms(string? rooms)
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

        /// <summary>
        /// The rooms one hour of this assignment occupies — empty when the catalog does not say
        /// where it is taught.
        /// </summary>
        public static IReadOnlyList<string> GetOccupiedRooms(ClassSubject classSubject)
        {
            return SplitRooms(classSubject.PreferredClassroom)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static bool RoomEquals(string? room, string? other)
        {
            return !string.IsNullOrWhiteSpace(room)
                && !string.IsNullOrWhiteSpace(other)
                && string.Equals(room, other, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Whether two assignments may hold the same room at the same time. Two of them may when
        /// they are the same class (its own parallel groups are one timetable cell, and a second
        /// lesson for one class is already a class conflict) or when they are one combined lesson
        /// taught to several classes together — the very case
        /// <see cref="ClassSubject.SharedLessonGroupId"/> exists to mark, which is "same teacher,
        /// same classroom" by definition.
        /// </summary>
        public static bool MayShareRoom(ClassSubject first, ClassSubject second)
        {
            if (first.ClassId == second.ClassId)
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(first.SharedLessonGroupId)
                && string.Equals(first.SharedLessonGroupId, second.SharedLessonGroupId, StringComparison.Ordinal);
        }

        /// <summary>
        /// The lesson already sitting in one of <paramref name="candidate"/>'s rooms at that day and
        /// clock hour, or null when the rooms are free. Rooms are booked on the shared clock
        /// timeline, like teachers and unlike classes: a room belongs to no class, so a period index
        /// of one class means nothing to it.
        /// </summary>
        /// <param name="ignoreTimeSlotId">
        /// A slot to leave out — the lesson being moved, so it does not read as blocking itself.
        /// </param>
        public static RoomOccupant? FindOccupant(
            IEnumerable<TimeSlot> placed,
            ClassSubject candidate,
            DayOfWeek day,
            int clockHour,
            SchoolSettings settings,
            int? ignoreTimeSlotId = null)
        {
            var rooms = GetOccupiedRooms(candidate);
            if (rooms.Count == 0)
            {
                return null;
            }

            foreach (var timeSlot in placed)
            {
                if (timeSlot.Id == ignoreTimeSlotId ||
                    timeSlot.Day != day ||
                    settings.GetClockHour(timeSlot.Class, timeSlot.Hour) != clockHour ||
                    MayShareRoom(candidate, timeSlot.ClassSubject))
                {
                    continue;
                }

                // Enumerated rather than materialised: this runs once per cell of the board while
                // the editor shades what a dragged lesson may land on.
                foreach (string room in SplitRooms(timeSlot.ClassSubject.PreferredClassroom))
                {
                    if (rooms.Any(candidateRoom => RoomEquals(candidateRoom, room)))
                    {
                        return new RoomOccupant(room, timeSlot);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Every room double-booking in a finished timetable: one entry per (room, day, clock hour)
        /// two lessons that may not share a room both claim. Used by
        /// <see cref="Schedule.GetConflicts()"/>.
        /// </summary>
        public static List<RoomClash> GetRoomClashes(IEnumerable<TimeSlot> timeSlots, SchoolSettings settings)
        {
            // Keyed case-insensitively, but the room is reported as the catalog first spelled it.
            var cells = new Dictionary<(string Room, DayOfWeek Day, int ClockHour), (string Room, List<TimeSlot> Occupants)>();

            foreach (var timeSlot in timeSlots)
            {
                int clockHour = settings.GetClockHour(timeSlot.Class, timeSlot.Hour);

                foreach (string room in GetOccupiedRooms(timeSlot.ClassSubject))
                {
                    var key = (room.ToUpperInvariant(), timeSlot.Day, clockHour);
                    if (!cells.TryGetValue(key, out var cell))
                    {
                        cell = (room, new List<TimeSlot>());
                        cells[key] = cell;
                    }

                    cell.Occupants.Add(timeSlot);
                }
            }

            var clashes = new List<RoomClash>();

            foreach (var cell in cells.Values)
            {
                var occupants = cell.Occupants
                    .DistinctBy(timeSlot => timeSlot.ClassSubjectId)
                    .ToList();

                bool hasClash = occupants.Any(first =>
                    occupants.Any(second => !MayShareRoom(first.ClassSubject, second.ClassSubject)));

                if (hasClash)
                {
                    var sample = occupants[0];
                    clashes.Add(new RoomClash(
                        cell.Room,
                        sample.Day,
                        settings.GetClockHour(sample.Class, sample.Hour),
                        occupants));
                }
            }

            return clashes
                .OrderBy(clash => clash.Day)
                .ThenBy(clash => clash.ClockHour)
                .ThenBy(clash => clash.Room, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    /// <summary>A room of a candidate lesson, and the lesson already in it.</summary>
    public sealed record RoomOccupant(string Room, TimeSlot TimeSlot);

    /// <summary>One room double-booked at one clock hour, with every lesson claiming it.</summary>
    public sealed record RoomClash(string Room, DayOfWeek Day, int ClockHour, IReadOnlyList<TimeSlot> TimeSlots);
}
