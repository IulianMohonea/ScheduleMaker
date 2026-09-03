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
    /// <item><see cref="ChooseFreeRoom"/> — which of them to put an hour in, and
    /// <see cref="Declares"/> — whether a room offered from outside is one of them at all.</item>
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
    /// (<c>"32, 35"</c>) is taught in <b>one of them</b> per hour — and a lesson only needs <i>a</i>
    /// free room, not all of them. That is how a class whose usual room is taken still gets its hour:
    /// the catalog has to name the alternative. Who picks depends on how the hour got there — the
    /// solver, through a room claim, for a generated lesson; the person placing it (or
    /// <see cref="ChooseFreeRoom"/> on their behalf) in the editor — but either way <b>one</b>
    /// concrete room is stamped on the slot, and that is the room the hour occupies.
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
        /// The individual rooms in a room list. The <c>Sali</c> column is the set of rooms a
        /// (class, subject) was seen in over the week — <c>"36, labC"</c> for chemistry taught
        /// sometimes in the class's own room and sometimes in the lab — and the workbook records no
        /// per-hour breakdown, so the list is the rooms <b>one</b> hour may be in and not a set of
        /// rooms all held at once (see the type remarks; <see cref="GetOccupiedRooms(TimeSlot)"/>
        /// reads back which one an hour actually took).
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
        /// <param name="room">
        /// One room to ask about, when the lesson is being put somewhere specific: the answer is then
        /// "is <i>this</i> room free", not "is any of them". A room the assignment does not declare
        /// narrows the question to nothing and so reports no occupant — callers that take a room from
        /// a person check <see cref="Declares"/> first and refuse it themselves, which is the only way
        /// to tell "not this room" apart from "no room to book".
        /// </param>
        /// <remarks>
        /// Asked about the whole assignment, a lesson with several rooms needs only <b>one</b> of them
        /// free, so this reports an occupant only when every room the lesson could use is taken — and
        /// then names the first of them, the way the solver would have had nowhere to put it.
        /// </remarks>
        public static RoomOccupant? FindOccupant(
            IEnumerable<TimeSlot> placed,
            ClassSubject candidate,
            DayOfWeek day,
            int clockHour,
            SchoolSettings settings,
            int? ignoreTimeSlotId = null,
            string? room = null)
        {
            var rooms = CandidateRooms(candidate, room);
            if (rooms.Count == 0)
            {
                return null;
            }

            var taken = FindTakenRooms(placed, candidate, rooms, day, clockHour, settings, ignoreTimeSlotId);

            // Every room this lesson could use is occupied: only then is there nowhere to put it.
            if (taken.Count < rooms.Count)
            {
                return null;
            }

            // Reported in the assignment's own room order, so the same cell always names the same
            // room rather than whichever lesson the scan happened to reach first.
            return rooms.Select(candidateRoom => taken[candidateRoom]).First();
        }

        /// <summary>
        /// The room to book one hour of this assignment in: the room asked for when it is free, else
        /// the first of the assignment's rooms that is. Null when the catalog names no room for it
        /// (nothing to book) or when every room it could use is taken — callers place only after
        /// <see cref="FindOccupant"/> has passed, where null therefore means "declares no room".
        /// </summary>
        /// <remarks>
        /// This is the editor's half of the choice the solver makes for a generated lesson (a room
        /// claim, read back by <c>OrToolsSolutionReader</c>): a multi-room lesson ends up stamped with
        /// <b>one</b> concrete room either way, so both kinds occupy one room and export the same.
        /// </remarks>
        public static string? ChooseFreeRoom(
            IEnumerable<TimeSlot> placed,
            ClassSubject candidate,
            DayOfWeek day,
            int clockHour,
            SchoolSettings settings,
            int? ignoreTimeSlotId = null,
            string? preferred = null)
        {
            var rooms = GetOccupiedRooms(candidate);
            if (rooms.Count == 0)
            {
                return null;
            }

            var taken = FindTakenRooms(placed, candidate, rooms, day, clockHour, settings, ignoreTimeSlotId);

            // A room a person picked outranks catalog order — that is the whole point of picking one.
            string? wanted = rooms.FirstOrDefault(candidateRoom => RoomEquals(candidateRoom, preferred));
            if (wanted is not null && !taken.ContainsKey(wanted))
            {
                return wanted;
            }

            return rooms.FirstOrDefault(candidateRoom => !taken.ContainsKey(candidateRoom));
        }

        /// <summary>
        /// Whether the catalog names this room for this assignment. The rooms an hour may be put in
        /// are exactly the ones its <c>Sali</c> entry lists, so this is what a room coming from
        /// outside — a person's choice in the editor, a stale saved value — is checked against.
        /// </summary>
        public static bool Declares(ClassSubject classSubject, string? room)
        {
            return GetOccupiedRooms(classSubject).Any(candidate => RoomEquals(candidate, room));
        }

        // The rooms a question applies to: everything the assignment declares, or just the one asked
        // about. Narrowing here is what lets one scan answer both.
        private static IReadOnlyList<string> CandidateRooms(ClassSubject candidate, string? room)
        {
            var rooms = GetOccupiedRooms(candidate);
            if (string.IsNullOrWhiteSpace(room))
            {
                return rooms;
            }

            return rooms.Where(candidateRoom => RoomEquals(candidateRoom, room)).ToList();
        }

        // Which of these rooms are already held at that cell, and by whom — the one scan behind every
        // room question the editor asks (is this room free, is any of them, which one to book).
        // Keyed by the candidate's spelling of the room; the occupant reports its own.
        private static Dictionary<string, RoomOccupant> FindTakenRooms(
            IEnumerable<TimeSlot> placed,
            ClassSubject candidate,
            IReadOnlyList<string> rooms,
            DayOfWeek day,
            int clockHour,
            SchoolSettings settings,
            int? ignoreTimeSlotId)
        {
            var taken = new Dictionary<string, RoomOccupant>(StringComparer.OrdinalIgnoreCase);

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
                    if (mine is not null && !taken.ContainsKey(mine))
                    {
                        taken[mine] = new RoomOccupant(room, timeSlot);
                    }
                }
            }

            return taken;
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
