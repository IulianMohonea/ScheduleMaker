using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// Holds the schedule currently being viewed/edited so it is shared across pages (the
    /// Generate page produces it; the Schedule view renders it). Kept separate from the raw
    /// model data in <see cref="SchoolDataService"/> because a schedule is a generated artifact.
    /// </summary>
    public class ScheduleStateService
    {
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
        }

        public void Clear()
        {
            Current = null;
            Settings = null;
            Label = null;
        }

        // --- Manual editing ---------------------------------------------------------------

        /// <summary>Ensure there is a schedule to edit, creating an empty one if needed.</summary>
        public Schedule EnsureEditable(SchoolSettings settings, IEnumerable<ClassSubject> required)
        {
            if (Current is null)
            {
                Current = new Schedule { RequiredClassSubjects = required.ToList() };
                Label ??= "Manual schedule";
            }

            Settings ??= settings;
            return Current;
        }

        /// <summary>How many hours of a given class-subject are already placed.</summary>
        public int PlacedHours(int classSubjectId) =>
            Current?.TimeSlots.Count(ts => ts.ClassSubjectId == classSubjectId) ?? 0;

        /// <summary>
        /// Place one hour of <paramref name="classSubject"/> at the given day and clock hour.
        /// Returns a reason when the placement is rejected (teacher/class already busy, or the
        /// time falls outside the class's shift). Minimal rules for now — the full conflict
        /// checker can plug in here later.
        /// </summary>
        /// <summary>
        /// Non-mutating check of the same rules <see cref="Place"/> enforces, so the UI can flag
        /// cells before the user drops/clicks. Works even before a schedule exists (only the
        /// shift rule applies then).
        /// </summary>
        public (bool Ok, string? Error) CanPlace(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings)
        {
            int period = clockHour - settings.GetStartingHour(classSubject.Class);
            if (period < 0 || period >= settings.GetScheduleWindowPeriods(classSubject.Class))
            {
                return (false, "Outside this class's shift.");
            }

            var slots = Current?.TimeSlots;
            if (slots is not null)
            {
                bool teacherBusy = slots.Any(ts =>
                    ts.ClassSubject.TeacherId == classSubject.TeacherId &&
                    ts.Day == day &&
                    settings.GetClockHour(ts.Class, ts.Hour) == clockHour);
                if (teacherBusy)
                {
                    return (false, "Teacher already booked then.");
                }

                bool classBusy = slots.Any(ts =>
                    ts.ClassId == classSubject.ClassId && ts.Day == day && ts.Hour == period);
                if (classBusy)
                {
                    return (false, "Class already has a lesson then.");
                }
            }

            return (true, null);
        }

        public (bool Ok, string? Error) Place(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings)
        {
            if (Current is null)
            {
                return (false, "No schedule to edit.");
            }

            var check = CanPlace(classSubject, day, clockHour, settings);
            if (!check.Ok)
            {
                return check;
            }

            int period = clockHour - settings.GetStartingHour(classSubject.Class);
            int nextId = Current.TimeSlots.Count == 0 ? 1 : Current.TimeSlots.Max(ts => ts.Id) + 1;
            Current.TimeSlots.Add(new TimeSlot
            {
                Id = nextId,
                ClassId = classSubject.ClassId,
                Class = classSubject.Class,
                ClassSubjectId = classSubject.Id,
                ClassSubject = classSubject,
                Day = day,
                Hour = period,
                Classroom = classSubject.PreferredClassroom ?? string.Empty,
            });

            return (true, null);
        }

        public void RemoveSlot(int timeSlotId) => Current?.TimeSlots.RemoveAll(ts => ts.Id == timeSlotId);
    }
}
