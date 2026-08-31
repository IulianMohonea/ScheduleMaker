using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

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
        /// <returns>
        /// On failure, <c>Error</c> is a <see cref="UiStrings"/> key rather than a sentence — this
        /// service is a singleton shared by every tab, so the language belongs to the page.
        /// </returns>
        public (bool Ok, string? Error) CanPlace(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings)
        {
            int period = clockHour - settings.GetStartingHour(classSubject.Class);
            if (period < 0 || period >= settings.GetScheduleWindowPeriods(classSubject.Class))
            {
                return (false, "place.err.outsideShift");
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
                    return (false, "place.err.teacherBusy");
                }

                bool classBusy = slots.Any(ts =>
                    ts.ClassId == classSubject.ClassId && ts.Day == day && ts.Hour == period);
                if (classBusy)
                {
                    return (false, "place.err.classBusy");
                }
            }

            return (true, null);
        }

        public (bool Ok, string? Error) Place(
            ClassSubject classSubject, DayOfWeek day, int clockHour, SchoolSettings settings)
        {
            if (Current is null)
            {
                return (false, "place.err.noSchedule");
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

            _dataService.PersistSchedule(Current, Settings, Label);
            return (true, null);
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
