using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Classrooms
{
    /// <summary>
    /// The single authority on classrooms — the room twin of
    /// <see cref="TeacherRestrictions.TeacherRestrictionHelper"/>. It answers three questions, and
    /// the engine, the validator, every exporter and the editor ask it rather than deriving their
    /// own answer:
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
    /// <para>
    /// <b>One room, one class — always.</b> Two classes may never hold the same room at the same clock
    /// hour, whether it is either one's usual room or a room they have both come to. The only
    /// exceptions are the two <see cref="MayShareRoom"/> states: lessons of the same class, and the
    /// classes of one combined lesson. It is a <b>hard</b> rule in the model, a conflict in
    /// <see cref="GetRoomClashes"/> and a refused drop in the editor.
    /// </para>
    /// <para>
    /// <b>The way out is a different room.</b> An assignment whose <c>Sali</c> lists several rooms
    /// (<c>"32, 35"</c>) is taught in <b>one of them</b> per hour — the solver picks which, and a
    /// lesson only needs <i>a</i> free room, not all of them. That is how a class whose usual room is
    /// taken still gets its hour: the catalog has to name the alternative.
    /// </para>
    /// <para>
    /// ⚠️ <b>Which room an hour is in is therefore load-bearing data.</b> In `Date_Reale_v2.xlsx` every
    /// subject of a class — sport, IT, the science labs included — is recorded in that class's own
    /// room, so nine of the fourteen rooms two classes share are asked for 13–14 hours of a 12-period
    /// day and no timetable can exist. `ScheduleFeasibilityChecker` says which rooms and by how much;
    /// the remedy is in the workbook (name the gym for EDF, the lab for INF), not in the solver.
    /// </para>
    /// </summary>
    public static class ClassroomHelper
    {
        /// <summary>
        /// The room label for a lesson: the classroom(s) the catalog declares, else the shared
        /// lesson's own room, else a synthetic per-assignment label so a timetable cell always
        /// prints something. The solution reader and the web editor's <c>Place</c> both stamp a
        /// lesson with this, so a generated and a hand-placed lesson export identically.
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

        /// <summary>
        /// The rooms a <b>placed</b> lesson takes up. A multi-room assignment is taught in one of its
        /// rooms per hour, and the room it was placed in is stamped on the slot — so that stamp is
        /// the answer when it names one of the assignment's rooms. Otherwise (a hand-placed lesson
        /// carrying the whole list, an older schedule) every declared room counts, which is the
        /// conservative reading.
        /// </summary>
        public static IReadOnlyList<string> GetOccupiedRooms(TimeSlot timeSlot)
        {
            var declared = GetOccupiedRooms(timeSlot.ClassSubject);
            if (declared.Count <= 1)
            {
                return declared;
            }

            var stamped = SplitRooms(timeSlot.Classroom)
                .Where(room => declared.Any(candidate => RoomEquals(candidate, room)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return stamped.Count == 1 ? stamped : declared;
        }

        public static bool RoomEquals(string? room, string? other)
        {
            return !string.IsNullOrWhiteSpace(room)
                && !string.IsNullOrWhiteSpace(other)
                && string.Equals(room, other, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Each class's <b>base room</b> — the room its assignments name most, weighted by weekly
        /// hours — keyed by class id. Read from the catalog only, so it is the same answer before and
        /// after a timetable exists, and the same answer for every caller.
        /// </summary>
        /// <remarks>
        /// This is the room the printed sheets give a class a column for, and (see the type remarks)
        /// the one room booking the data is <i>not</i> precise enough to enforce. Classes that name no
        /// room at all are absent from the dictionary.
        /// </remarks>
        public static IReadOnlyDictionary<int, string> ComputeBaseRooms(IEnumerable<ClassSubject> classSubjects)
        {
            var weightByClassRoom = new Dictionary<int, Dictionary<string, int>>();

            foreach (var classSubject in classSubjects)
            {
                if (!weightByClassRoom.TryGetValue(classSubject.ClassId, out var weights))
                {
                    weights = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    weightByClassRoom[classSubject.ClassId] = weights;
                }

                foreach (string room in GetOccupiedRooms(classSubject))
                {
                    weights[room] = weights.GetValueOrDefault(room) + Math.Max(1, classSubject.NumberOfHoursPerWeek);
                }
            }

            var baseRooms = new Dictionary<int, string>();
            foreach (var entry in weightByClassRoom)
            {
                if (entry.Value.Count == 0)
                {
                    continue;
                }

                // Ties broken by name so the answer never depends on catalog order.
                baseRooms[entry.Key] = entry.Value
                    .OrderByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                    .First().Key;
            }

            return baseRooms;
        }

        /// <summary>Whether <paramref name="room"/> is this lesson's class's base room.</summary>
        public static bool IsBaseRoom(
            ClassSubject classSubject, string room, IReadOnlyDictionary<int, string> baseRooms)
        {
            return baseRooms.TryGetValue(classSubject.ClassId, out string? baseRoom)
                && RoomEquals(room, baseRoom);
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
        /// <remarks>
        /// A lesson with several rooms needs only <b>one</b> of them free, so this reports an occupant
        /// only when every room the lesson could use is taken — and then names one of them, the way
        /// the solver would have had nowhere to put it.
        /// </remarks>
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

            RoomOccupant? firstTaken = null;
            var takenRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var timeSlot in placed)
            {
                if (timeSlot.Id == ignoreTimeSlotId ||
                    timeSlot.Day != day ||
                    settings.GetClockHour(timeSlot.Class, timeSlot.Hour) != clockHour ||
                    MayShareRoom(candidate, timeSlot.ClassSubject))
                {
                    continue;
                }

                foreach (string room in GetOccupiedRooms(timeSlot))
                {
                    string? mine = rooms.FirstOrDefault(candidateRoom => RoomEquals(candidateRoom, room));
                    if (mine is null)
                    {
                        continue;
                    }

                    takenRooms.Add(mine);
                    firstTaken ??= new RoomOccupant(room, timeSlot);
                }
            }

            // Every room this lesson could use is occupied: only then is there nowhere to put it.
            return takenRooms.Count >= rooms.Count ? firstTaken : null;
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

                foreach (string room in GetOccupiedRooms(timeSlot))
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
