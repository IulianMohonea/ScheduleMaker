using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Holds the schedule currently being viewed/edited so it is shared across pages (the
    /// Generate page produces it; the Schedule view renders it). The schedule belongs to the active
    /// profile's run state: it is reloaded from <see cref="SchoolDataService"/> when the profile
    /// changes, and every manual/generated edit is written back through
    /// <see cref="SchoolDataService.PersistSchedule"/>.
    /// </summary>
    public class ScheduleStateService
    {
        private readonly SchoolDataService _dataService;

        public ScheduleStateService(SchoolDataService dataService)
        {
            _dataService = dataService;
            // Mirror the active profile's saved schedule, and re-mirror whenever it changes.
            _dataService.ActiveProfileChanged += ReloadFromActiveProfile;
            ReloadFromActiveProfile();
        }

        public Schedule? Current { get; private set; }

        // The settings the schedule was built with — needed to map period indices to clock hours.
        public SchoolSettings? Settings { get; private set; }

        public string? Label { get; private set; }

        public bool HasSchedule => Current is { } schedule && schedule.TimeSlots.Count > 0;

        public void Set(Schedule schedule, SchoolSettings settings, string? label = null)
        {
            Current = schedule;
            Settings = settings;
            Label = label;
            _dataService.PersistSchedule(schedule, settings, label);
        }

        public void Clear()
        {
            Current = null;
            Settings = null;
            Label = null;
            _dataService.PersistSchedule(null, null, null);
        }

        /// <summary>Point at the active profile's saved schedule. Does not write to the database.</summary>
        public void ReloadFromActiveProfile()
        {
            Current = _dataService.ActiveSchedule;
            Label = _dataService.ActiveScheduleLabel;
            // Fall back to the profile's settings via DataService.Settings when there is no schedule.
            Settings = Current is null ? null : _dataService.Settings;
        }

        // --- Manual editing ---------------------------------------------------------------

        /// <summary>
        /// Ensure there is a schedule to edit, creating an empty one if needed. The caller supplies
        /// the label because it is stored with the schedule and shown as-is, so it has to be written
        /// in the language the editor was using.
        /// </summary>
        public Schedule EnsureEditable(
            SchoolSettings settings, IEnumerable<ClassSubject> required, string newScheduleLabel)
        {
            if (Current is null)
            {
                Current = new Schedule { RequiredClassSubjects = required.ToList() };
                Label ??= newScheduleLabel;
            }

            Settings ??= settings;
            return Current;
        }

        /// <summary>How many hours of a given class-subject are already placed.</summary>
        public int PlacedHours(int classSubjectId) =>
            Current?.TimeSlots.Count(ts => ts.ClassSubjectId == classSubjectId) ?? 0;

        /// <summary>
        /// Non-mutating check of the same rules <see cref="Place"/> enforces, so the UI can flag
        /// cells before the user drops/clicks. Works even before a schedule exists (only the
        /// shift rule applies then).
        /// </summary>
        /// <param name="ignoreTimeSlotId">
        /// A slot to leave out of the busy checks — the lesson being moved, so the cell it is
        /// currently sitting in doesn't read as occupied by itself.
        /// </param>
        /// <param name="room">
        /// The room the lesson is to go in, when a person picked one of the several its assignment
        /// names. The room rule is then asked about <i>that</i> room instead of "any of them", so a
        /// cell whose other room is free still refuses it — which is the point of picking. Null (the
        /// default) keeps the looser question, and is what the shading uses when nothing was picked.
        /// </param>
        /// <returns>
        /// On failure, <c>Error</c> is a <see cref="UiStrings"/> key rather than a sentence — this
        /// service is a singleton shared by every tab, so the language belongs to the page — and
        /// <c>ErrorArgs</c> are the names to format into it (<c>{0}</c>, <c>{1}</c>, …) for the
        /// refusals that have something to point at, such as the room and the class holding it.
        /// </returns>
        public (bool Ok, string? Error, string[]? ErrorArgs) CanPlace(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings,
            int? ignoreTimeSlotId = null, string? room = null)
        {
            // The whole school day, deliberately — not the class's shift window. A shift is the
            // solver's default (an afternoon class starts at 11:30 unless told otherwise), and a
            // lesson placed here by hand IS the telling otherwise: it becomes a HARD pin, and
            // ClassDayWindows lets the class's day begin where the pin is. Refusing the drop would
            // make that impossible to express.
            int period = clockHour - settings.GetStartingHour(classSubject.Class);
            if (period < 0 || period >= settings.PeriodsPerDay)
            {
                return (false, "place.err.outsideShift", null);
            }

            // Hours somebody blocked. Checked here as well as in the solver, so a blocked cell
            // refuses the lesson as it is dropped rather than only at the next generation.
            // GetRestrictionViolation already covers class blocks, so the class check has to come
            // first to tell the two apart: which of the two keys the cell reports is the whole
            // difference between "the class is blocked" and "the teacher is".
            var restrictions = new TeacherRestrictionHelper(settings);
            if (restrictions.GetClassBlockViolation(classSubject.Class, day, period) != null)
            {
                return (false, "place.err.classBlocked", null);
            }

            if (restrictions.GetRestrictionViolation(classSubject, day, period) != null)
            {
                return (false, "place.err.teacherBlocked", null);
            }

            // A room only means something if the catalog names it for this assignment: those are the
            // rooms the hour may be in, and the solver would refuse to book any other one too.
            if (!string.IsNullOrWhiteSpace(room) && !ClassroomHelper.Declares(classSubject, room))
            {
                return (false, "place.err.roomUnknown", new[] { room });
            }

            var slots = Current?.TimeSlots;
            if (slots is not null)
            {
                bool teacherBusy = slots.Any(ts =>
                    ts.Id != ignoreTimeSlotId &&
                    ts.ClassSubject.TeacherId == classSubject.TeacherId &&
                    ts.Day == day &&
                    settings.GetClockHour(ts.Class, ts.Hour) == clockHour);
                if (teacherBusy)
                {
                    return (false, "place.err.teacherBusy", null);
                }

                bool classBusy = slots.Any(ts =>
                    ts.Id != ignoreTimeSlotId &&
                    ts.ClassId == classSubject.ClassId && ts.Day == day && ts.Hour == period);
                if (classBusy)
                {
                    return (false, "place.err.classBusy", null);
                }

                // A classroom is a resource like the teacher: whichever board the lesson is being
                // placed from, another class already in the room it is taught in refuses it. Rooms
                // come from the catalog (the workbook's Sali column) via the same authority the
                // solver books them with, and a lesson taught to several classes at once shares its
                // room with itself. A lesson with several rooms is refused only when every one of
                // them is taken — one free room is all it needs — unless a specific room was asked
                // for, when that one being taken is the refusal.
                var occupant = ClassroomHelper.FindOccupant(
                    slots, classSubject, day, clockHour, settings, ignoreTimeSlotId, room);
                if (occupant is not null)
                {
                    return (false, "place.err.classroomBusy", new[]
                    {
                        occupant.Room,
                        occupant.TimeSlot.Class.Name,
                    });
                }
            }

            return (true, null, null);
        }

        /// <param name="room">
        /// Which of the assignment's rooms to put this hour in, when it names several and a person
        /// chose. Null lets <see cref="ClassroomHelper.ChooseFreeRoom"/> take the first free one, the
        /// way the solver would.
        /// </param>
        public (bool Ok, string? Error, string[]? ErrorArgs) Place(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings,
            string? room = null)
        {
            if (Current is null)
            {
                return (false, "place.err.noSchedule", null);
            }

            var check = CanPlace(classSubject, day, clockHour, settings, null, room);
            if (!check.Ok)
            {
                return check;
            }

            int period = clockHour - settings.GetStartingHour(classSubject.Class);
            Current.TimeSlots.Add(new TimeSlot
            {
                Id = NextSlotId(),
                ClassId = classSubject.ClassId,
                Class = classSubject.Class,
                ClassSubjectId = classSubject.Id,
                ClassSubject = classSubject,
                Day = day,
                Hour = period,
                // One concrete room, the way the solver stamps the claim it chose — so a hand-placed
                // lesson lands in the classroom perspective and the room-centric exports exactly like
                // a generated one, and occupies one room rather than every room it might have used.
                Classroom = RoomStamp(classSubject, day, clockHour, settings, null, room),
            });

            _dataService.PersistSchedule(Current, Settings, Label);
            return (true, null, null);
        }

        /// <summary>
        /// Move a lesson already on the board to another day/hour. Hours left never changes, so this
        /// is not <see cref="Place"/> plus <see cref="RemoveSlot"/>: it goes through the same
        /// <see cref="CanPlace"/> rules but excludes the slot itself, and leaves the schedule
        /// untouched when the move is refused.
        /// <para>
        /// The room travels with the lesson when it can. A move is checked the way the board shades
        /// it — any one of the assignment's rooms free — so a lesson whose room is taken at the new
        /// cell moves into one that is free and is re-stamped with it, rather than a cell shown as
        /// green turning the drop down. The tile names the room it ended up in.
        /// </para>
        /// </summary>
        public (bool Ok, string? Error, string[]? ErrorArgs) MoveSlot(
            int timeSlotId, DayOfWeek day, int clockHour, SchoolSettings settings)
        {
            var slot = Current?.TimeSlots.FirstOrDefault(ts => ts.Id == timeSlotId);
            if (slot is null)
            {
                return (false, "place.err.noSchedule", null);
            }

            int period = clockHour - settings.GetStartingHour(slot.Class);
            if (slot.Day == day && slot.Hour == period)
            {
                // Dropped back where it already was.
                return (true, null, null);
            }

            var check = CanPlace(slot.ClassSubject, day, clockHour, settings, timeSlotId);
            if (!check.Ok)
            {
                return check;
            }

            slot.Day = day;
            slot.Hour = period;
            slot.Classroom = RoomStamp(
                slot.ClassSubject, day, clockHour, settings, timeSlotId, PlacedRoom(slot));

            // Dragging a generated lesson somewhere is placing it by hand, so it earns an id and
            // becomes a pin the next generation keeps (see ScheduleGenerationService.BuildManualPins).
            if (slot.Id == 0)
            {
                slot.Id = NextSlotId();
            }

            _dataService.PersistSchedule(Current, Settings, Label);
            return (true, null, null);
        }

        /// <summary>
        /// Put a lesson that is already on the board in a different one of its rooms, without moving
        /// it. Refused for a room the assignment does not name and for a room another class holds at
        /// that hour — the same rule, asked about that one room.
        /// </summary>
        /// <remarks>
        /// The slot's id is left alone: changing a room is not placing a lesson, so this does not turn
        /// a generated lesson into a pin. A pin carries no room into the next generation either way
        /// (<c>FixedAssignment</c> fixes the cell, and the solver re-picks the room), so a choice made
        /// here holds for the timetable being edited, not for the next one generated.
        /// </remarks>
        public (bool Ok, string? Error, string[]? ErrorArgs) SetSlotRoom(
            int timeSlotId, string room, SchoolSettings settings)
        {
            var slot = Current?.TimeSlots.FirstOrDefault(ts => ts.Id == timeSlotId);
            if (slot is null)
            {
                return (false, "place.err.noSchedule", null);
            }

            if (!ClassroomHelper.Declares(slot.ClassSubject, room))
            {
                return (false, "place.err.roomUnknown", new[] { room });
            }

            int clockHour = settings.GetClockHour(slot.Class, slot.Hour);
            var occupant = ClassroomHelper.FindOccupant(
                Current!.TimeSlots, slot.ClassSubject, slot.Day, clockHour, settings, timeSlotId, room);
            if (occupant is not null)
            {
                return (false, "place.err.classroomBusy", new[]
                {
                    occupant.Room,
                    occupant.TimeSlot.Class.Name,
                });
            }

            slot.Classroom = room;
            _dataService.PersistSchedule(Current, Settings, Label);
            return (true, null, null);
        }

        /// <summary>
        /// The one room a placed lesson is in, or null when its stamp does not name a single one of
        /// its assignment's rooms — a lesson the catalog gives no room, or one saved by an older build
        /// that stamped the whole list. Callers use it as the room to keep, so null means "no
        /// preference", not "no room".
        /// </summary>
        public static string? PlacedRoom(TimeSlot slot)
        {
            var rooms = ClassroomHelper.GetOccupiedRooms(slot);
            return rooms.Count == 1 ? rooms[0] : null;
        }

        // The room label to stamp on a lesson: the room asked for or the first free one, and only for
        // an assignment the catalog gives no room at all the synthetic ResolveLabel fallback. Stamping
        // the whole "38, labC" list instead (which is what ResolveLabel returns for it) made the
        // lesson occupy every room it might have used, so a drop the room rule had just allowed came
        // back as a conflict from Schedule.GetConflicts.
        private string RoomStamp(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings,
            int? ignoreTimeSlotId, string? preferred)
        {
            var slots = Current?.TimeSlots ?? (IEnumerable<TimeSlot>)Array.Empty<TimeSlot>();
            return ClassroomHelper.ChooseFreeRoom(
                    slots, classSubject, day, clockHour, settings, ignoreTimeSlotId, preferred)
                ?? ClassroomHelper.ResolveLabel(classSubject);
        }

        // Ids mark a lesson as hand-placed; a generated one carries 0. Max()+1 over a generated
        // schedule therefore starts at 1, which is what tells the two apart on the next run.
        private int NextSlotId()
        {
            return Current is null || Current.TimeSlots.Count == 0
                ? 1
                : Current.TimeSlots.Max(timeSlot => timeSlot.Id) + 1;
        }

        public void RemoveSlot(int timeSlotId)
        {
            if (Current is null)
            {
                return;
            }

            Current.TimeSlots.RemoveAll(ts => ts.Id == timeSlotId);
            _dataService.PersistSchedule(Current, Settings, Label);
        }
    }
}
