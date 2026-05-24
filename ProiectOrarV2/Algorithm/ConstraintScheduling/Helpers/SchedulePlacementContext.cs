using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class SchedulePlacementContext
    {
        private readonly ClassDailyLoadPlan _dailyLoadPlan;
        private readonly HashSet<string> _occupiedClasses = new HashSet<string>();
        private readonly HashSet<string> _occupiedTeachers = new HashSet<string>();
        private readonly Dictionary<string, int> _classHoursPerDay = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _subjectHoursPerDay = new Dictionary<string, int>();
        private readonly Dictionary<int, int> _scheduledHours = new Dictionary<int, int>();
        private readonly List<TimeSlot> _timeSlots = new List<TimeSlot>();
        private int _timeSlotIdCounter = 1;

        public SchedulePlacementContext(ClassDailyLoadPlan dailyLoadPlan)
        {
            _dailyLoadPlan = dailyLoadPlan;
        }

        public IReadOnlyList<TimeSlot> TimeSlots => _timeSlots;

        public (DayOfWeek Day, int Hour)? GetNextClassCell(int classId)
        {
            foreach (var day in ClassDailyLoadPlan.SchoolDays)
            {
                int scheduledHours = GetClassHoursForDay(classId, day);
                int targetHours = _dailyLoadPlan.GetTargetHours(classId, day);

                if (scheduledHours < targetHours)
                {
                    return (day, scheduledHours + 1);
                }
            }

            return null;
        }

        public int GetScheduledHours(int classSubjectId)
        {
            return _scheduledHours.TryGetValue(classSubjectId, out int hours) ? hours : 0;
        }

        public bool CanPlace(SchedulePlacement placement)
        {
            var classSubject = placement.Block.ClassSubject;

            if (GetScheduledHours(classSubject.Id) + placement.Block.Length > classSubject.NumberOfHoursPerWeek)
            {
                return false;
            }

            if (GetSubjectHoursForDay(classSubject.Id, placement.Day) + placement.Block.Length > classSubject.Subject.MaxHoursPerDay)
            {
                return false;
            }

            int plannedClassHours = _dailyLoadPlan.GetTargetHours(classSubject.ClassId, placement.Day);
            if (GetClassHoursForDay(classSubject.ClassId, placement.Day) + placement.Block.Length > plannedClassHours)
            {
                return false;
            }

            if (!KeepsClassDayCompact(classSubject.ClassId, placement.Day, placement.StartHour))
            {
                return false;
            }

            if (classSubject.Teacher.UnavailableDays.Contains(placement.Day))
            {
                return false;
            }

            foreach (int hour in placement.Hours)
            {
                if (classSubject.Teacher.UnavailableHours.Contains(hour))
                {
                    return false;
                }

                if (_occupiedClasses.Contains(BuildSlotKey(classSubject.ClassId, placement.Day, hour)))
                {
                    return false;
                }

                if (_occupiedTeachers.Contains(BuildSlotKey(classSubject.TeacherId, placement.Day, hour)))
                {
                    return false;
                }
            }

            return true;
        }

        public List<TimeSlot> Place(SchedulePlacement placement, string classroom)
        {
            var addedSlots = new List<TimeSlot>();
            var classSubject = placement.Block.ClassSubject;

            foreach (int hour in placement.Hours)
            {
                var timeSlot = new TimeSlot
                {
                    Id = _timeSlotIdCounter++,
                    ClassId = classSubject.ClassId,
                    Class = classSubject.Class,
                    ClassSubjectId = classSubject.Id,
                    ClassSubject = classSubject,
                    Day = placement.Day,
                    Hour = hour,
                    Classroom = classroom
                };

                _timeSlots.Add(timeSlot);
                addedSlots.Add(timeSlot);
                _occupiedClasses.Add(BuildSlotKey(classSubject.ClassId, placement.Day, hour));
                _occupiedTeachers.Add(BuildSlotKey(classSubject.TeacherId, placement.Day, hour));
            }

            AddHours(_scheduledHours, classSubject.Id, placement.Block.Length);
            AddHours(_classHoursPerDay, BuildDayKey(classSubject.ClassId, placement.Day), placement.Block.Length);
            AddHours(_subjectHoursPerDay, BuildDayKey(classSubject.Id, placement.Day), placement.Block.Length);
            classSubject.ScheduledHours += placement.Block.Length;

            return addedSlots;
        }

        public void Undo(SchedulePlacement placement, List<TimeSlot> addedSlots)
        {
            var classSubject = placement.Block.ClassSubject;

            foreach (var timeSlot in addedSlots)
            {
                _timeSlots.Remove(timeSlot);
                _occupiedClasses.Remove(BuildSlotKey(classSubject.ClassId, timeSlot.Day, timeSlot.Hour));
                _occupiedTeachers.Remove(BuildSlotKey(classSubject.TeacherId, timeSlot.Day, timeSlot.Hour));
            }

            AddHours(_scheduledHours, classSubject.Id, -placement.Block.Length);
            AddHours(_classHoursPerDay, BuildDayKey(classSubject.ClassId, placement.Day), -placement.Block.Length);
            AddHours(_subjectHoursPerDay, BuildDayKey(classSubject.Id, placement.Day), -placement.Block.Length);
            classSubject.ScheduledHours -= placement.Block.Length;
        }

        private int GetClassHoursForDay(int classId, DayOfWeek day)
        {
            return _classHoursPerDay.TryGetValue(BuildDayKey(classId, day), out int hours) ? hours : 0;
        }

        private bool KeepsClassDayCompact(int classId, DayOfWeek day, int startHour)
        {
            int existingHours = GetClassHoursForDay(classId, day);
            return startHour == existingHours + 1;
        }

        private int GetSubjectHoursForDay(int classSubjectId, DayOfWeek day)
        {
            return _subjectHoursPerDay.TryGetValue(BuildDayKey(classSubjectId, day), out int hours) ? hours : 0;
        }

        private static void AddHours<TKey>(Dictionary<TKey, int> values, TKey key, int amount) where TKey : notnull
        {
            values.TryGetValue(key, out int current);
            int next = current + amount;

            if (next == 0)
            {
                values.Remove(key);
                return;
            }

            values[key] = next;
        }

        private static string BuildSlotKey(int ownerId, DayOfWeek day, int hour)
        {
            return $"{ownerId}:{day}:{hour}";
        }

        private static string BuildDayKey(int ownerId, DayOfWeek day)
        {
            return $"{ownerId}:{day}";
        }
    }
}
