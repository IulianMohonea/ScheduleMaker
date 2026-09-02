using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class SchedulePlacementContext
    {
        private readonly ClassDailyLoadPlan _dailyLoadPlan;
        private readonly TeacherRestrictionHelper _teacherRestrictions;
        private readonly IReadOnlyList<DayOfWeek> _daySearchOrder;
        private readonly HashSet<string> _occupiedClasses = new HashSet<string>();
        private readonly HashSet<string> _occupiedTeachers = new HashSet<string>();
        // Rooms are booked like teachers, on the clock timeline: a classroom belongs to no class, so
        // a second class may not be in it at the same time (ClassroomHelper decides which rooms a
        // lesson takes up and who is allowed to share one).
        private readonly HashSet<string> _occupiedRooms = new HashSet<string>();
        private readonly Dictionary<string, int> _classHoursPerDay = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _subjectHoursPerDay = new Dictionary<string, int>();
        private readonly Dictionary<int, int> _scheduledHours = new Dictionary<int, int>();
        private readonly List<TimeSlot> _timeSlots = new List<TimeSlot>();
        private int _timeSlotIdCounter = 1;

        public SchedulePlacementContext(
            ClassDailyLoadPlan dailyLoadPlan,
            TeacherRestrictionHelper teacherRestrictions,
            IReadOnlyList<DayOfWeek>? daySearchOrder = null)
        {
            _dailyLoadPlan = dailyLoadPlan;
            _teacherRestrictions = teacherRestrictions;
            _daySearchOrder = daySearchOrder ?? ClassDailyLoadPlan.SchoolDays;
        }

        public IReadOnlyList<TimeSlot> TimeSlots => _timeSlots;

        public int GetTeacherHoleDelta(ClassSubject classSubject, DayOfWeek day, IEnumerable<int> newHours)
        {
            var existingHours = _timeSlots
                .Where(timeSlot =>
                    timeSlot.ClassSubject.TeacherId == classSubject.TeacherId &&
                    timeSlot.Day == day)
                .Select(timeSlot => timeSlot.Hour)
                .ToList();

            int before = CountHoles(existingHours);
            int after = CountHoles(existingHours.Concat(newHours));

            return after - before;
        }

        public SchedulePlacementCheckpoint CreateCheckpoint(IEnumerable<ClassSubject> trackedClassSubjects)
        {
            return new SchedulePlacementCheckpoint(
                _occupiedClasses.ToHashSet(),
                _occupiedTeachers.ToHashSet(),
                _occupiedRooms.ToHashSet(),
                new Dictionary<string, int>(_classHoursPerDay),
                new Dictionary<string, int>(_subjectHoursPerDay),
                new Dictionary<int, int>(_scheduledHours),
                _timeSlots.Count,
                _timeSlotIdCounter,
                trackedClassSubjects.ToDictionary(classSubject => classSubject.Id, classSubject => classSubject.ScheduledHours));
        }

        public void Restore(SchedulePlacementCheckpoint checkpoint, IEnumerable<ClassSubject> trackedClassSubjects)
        {
            _occupiedClasses.Clear();
            _occupiedClasses.UnionWith(checkpoint.OccupiedClasses);

            _occupiedTeachers.Clear();
            _occupiedTeachers.UnionWith(checkpoint.OccupiedTeachers);

            _occupiedRooms.Clear();
            _occupiedRooms.UnionWith(checkpoint.OccupiedRooms);

            ReplaceValues(_classHoursPerDay, checkpoint.ClassHoursPerDay);
            ReplaceValues(_subjectHoursPerDay, checkpoint.SubjectHoursPerDay);
            ReplaceValues(_scheduledHours, checkpoint.ScheduledHours);

            if (_timeSlots.Count > checkpoint.TimeSlotCount)
            {
                _timeSlots.RemoveRange(checkpoint.TimeSlotCount, _timeSlots.Count - checkpoint.TimeSlotCount);
            }

            _timeSlotIdCounter = checkpoint.TimeSlotIdCounter;

            foreach (var classSubject in trackedClassSubjects)
            {
                classSubject.ScheduledHours = checkpoint.ClassSubjectScheduledHours.TryGetValue(classSubject.Id, out int scheduledHours)
                    ? scheduledHours
                    : 0;
            }
        }

        public (DayOfWeek Day, int Hour)? GetNextClassCell(int classId)
        {
            foreach (var day in _daySearchOrder)
            {
                int scheduledHours = GetClassHoursForDay(classId, day);
                int targetHours = _dailyLoadPlan.GetTargetHours(classId, day);

                if (scheduledHours < targetHours)
                {
                    return (day, scheduledHours);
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
            foreach (var classSubject in placement.Block.ClassSubjects)
            {
                if (GetScheduledHours(classSubject.Id) + placement.Block.Length > classSubject.NumberOfHoursPerWeek)
                {
                    return false;
                }

                if (classSubject.Subject.MaxHoursPerDay is int subjectDailyLimit &&
                    GetSubjectHoursForDay(classSubject.Id, placement.Day) + placement.Block.Length > subjectDailyLimit)
                {
                    return false;
                }
            }

            foreach (var classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
            {
                int plannedClassHours = _dailyLoadPlan.GetTargetHours(classId, placement.Day);
                if (GetClassHoursForDay(classId, placement.Day) + placement.Block.Length > plannedClassHours)
                {
                    return false;
                }

                // Temporarily relaxed for real-data schedulability testing.
                // if (!KeepsClassDayCompact(classId, placement.Day, placement.StartHour))
                // {
                //     return false;
                // }

                // if (!KeepsSplitLessonAtDayBoundary(classId, placement))
                // {
                //     return false;
                // }
            }

            foreach (int hour in placement.Hours)
            {
                foreach (var classSubject in placement.Block.ClassSubjects)
                {
                    if (!_teacherRestrictions.CanTeach(classSubject, placement.Day, hour))
                    {
                        return false;
                    }
                }

                foreach (int classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
                {
                    if (_occupiedClasses.Contains(BuildSlotKey(classId, placement.Day, hour)))
                    {
                        return false;
                    }
                }

                foreach (var teacherGroup in placement.Block.ClassSubjects.GroupBy(classSubject => classSubject.TeacherId))
                {
                    if (_occupiedTeachers.Contains(BuildTeacherSlotKey(teacherGroup.Key, teacherGroup.First().Class, placement.Day, hour)))
                    {
                        return false;
                    }
                }

                // Rooms claimed by this block's own members are not checked against each other:
                // everything in one block is placed as one lesson, which is exactly the combined
                // lesson / parallel group case that is allowed to share a room.
                foreach (string roomKey in GetRoomSlotKeys(placement, hour))
                {
                    if (_occupiedRooms.Contains(roomKey))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public List<TimeSlot> Place(SchedulePlacement placement, Func<ClassSubject, string> classroomResolver)
        {
            var addedSlots = new List<TimeSlot>();

            foreach (int hour in placement.Hours)
            {
                foreach (var classSubject in placement.Block.ClassSubjects)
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
                        Classroom = classroomResolver(classSubject)
                    };

                    _timeSlots.Add(timeSlot);
                    addedSlots.Add(timeSlot);
                }

                foreach (int classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
                {
                    _occupiedClasses.Add(BuildSlotKey(classId, placement.Day, hour));
                }

                foreach (var teacherGroup in placement.Block.ClassSubjects.GroupBy(classSubject => classSubject.TeacherId))
                {
                    _occupiedTeachers.Add(BuildTeacherSlotKey(teacherGroup.Key, teacherGroup.First().Class, placement.Day, hour));
                }

                foreach (string roomKey in GetRoomSlotKeys(placement, hour))
                {
                    _occupiedRooms.Add(roomKey);
                }
            }

            foreach (var classSubject in placement.Block.ClassSubjects)
            {
                AddHours(_scheduledHours, classSubject.Id, placement.Block.Length);
                AddHours(_subjectHoursPerDay, BuildDayKey(classSubject.Id, placement.Day), placement.Block.Length);
                classSubject.ScheduledHours += placement.Block.Length;
            }

            foreach (int classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
            {
                AddHours(_classHoursPerDay, BuildDayKey(classId, placement.Day), placement.Block.Length);
            }

            return addedSlots;
        }

        public void Undo(SchedulePlacement placement, List<TimeSlot> addedSlots)
        {
            foreach (var timeSlot in addedSlots)
            {
                _timeSlots.Remove(timeSlot);
            }

            foreach (int hour in placement.Hours)
            {
                foreach (int classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
                {
                    _occupiedClasses.Remove(BuildSlotKey(classId, placement.Day, hour));
                }

                foreach (var teacherGroup in placement.Block.ClassSubjects.GroupBy(classSubject => classSubject.TeacherId))
                {
                    _occupiedTeachers.Remove(BuildTeacherSlotKey(teacherGroup.Key, teacherGroup.First().Class, placement.Day, hour));
                }

                foreach (string roomKey in GetRoomSlotKeys(placement, hour))
                {
                    _occupiedRooms.Remove(roomKey);
                }
            }

            foreach (var classSubject in placement.Block.ClassSubjects)
            {
                AddHours(_scheduledHours, classSubject.Id, -placement.Block.Length);
                AddHours(_subjectHoursPerDay, BuildDayKey(classSubject.Id, placement.Day), -placement.Block.Length);
                classSubject.ScheduledHours -= placement.Block.Length;
            }

            foreach (int classId in placement.Block.ClassSubjects.Select(classSubject => classSubject.ClassId).Distinct())
            {
                AddHours(_classHoursPerDay, BuildDayKey(classId, placement.Day), -placement.Block.Length);
            }
        }

        private int GetClassHoursForDay(int classId, DayOfWeek day)
        {
            return _classHoursPerDay.TryGetValue(BuildDayKey(classId, day), out int hours) ? hours : 0;
        }

        private bool KeepsClassDayCompact(int classId, DayOfWeek day, int startHour)
        {
            int existingHours = GetClassHoursForDay(classId, day);
            return startHour == existingHours;
        }

        private bool KeepsSplitLessonAtDayBoundary(int classId, SchedulePlacement placement)
        {
            bool isSplitLesson = placement.Block.ClassSubjects.Any(classSubject =>
                classSubject.ClassId == classId &&
                !string.IsNullOrWhiteSpace(classSubject.ParallelGroupId));

            if (!isSplitLesson)
            {
                return true;
            }

            int targetHours = _dailyLoadPlan.GetTargetHours(classId, placement.Day);
            int lastStartHour = Math.Max(0, targetHours - placement.Block.Length);

            return placement.StartHour == 0 || placement.StartHour == lastStartHour;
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

        private static void ReplaceValues<TKey, TValue>(Dictionary<TKey, TValue> target, IReadOnlyDictionary<TKey, TValue> source)
            where TKey : notnull
        {
            target.Clear();

            foreach (var item in source)
            {
                target[item.Key] = item.Value;
            }
        }

        private static string BuildSlotKey(int ownerId, DayOfWeek day, int hour)
        {
            return $"{ownerId}:{day}:{hour}";
        }

        // Teachers are booked against wall-clock time so a morning and an afternoon class that
        // overlap (e.g. both at 13:00) collide even though their local period indices differ.
        private string BuildTeacherSlotKey(int teacherId, Class classEntity, DayOfWeek day, int hour)
        {
            return BuildSlotKey(teacherId, day, _teacherRestrictions.GetClockHour(classEntity, hour));
        }

        // Every (room, clock hour) this placement would take up at the given class period, deduped:
        // one key per room, however many of the block's members name it.
        private IEnumerable<string> GetRoomSlotKeys(SchedulePlacement placement, int hour)
        {
            return placement.Block.ClassSubjects
                .SelectMany(classSubject => ClassroomHelper
                    .GetOccupiedRooms(classSubject)
                    .Select(room => BuildRoomSlotKey(room, classSubject.Class, placement.Day, hour)))
                .Distinct();
        }

        private string BuildRoomSlotKey(string room, Class classEntity, DayOfWeek day, int hour)
        {
            return $"{room.ToUpperInvariant()}:{day}:{_teacherRestrictions.GetClockHour(classEntity, hour)}";
        }

        private static string BuildDayKey(int ownerId, DayOfWeek day)
        {
            return $"{ownerId}:{day}";
        }

        private static int CountHoles(IEnumerable<int> hours)
        {
            var orderedHours = hours
                .Distinct()
                .OrderBy(hour => hour)
                .ToList();

            int holes = 0;
            for (int index = 1; index < orderedHours.Count; index++)
            {
                holes += Math.Max(0, orderedHours[index] - orderedHours[index - 1] - 1);
            }

            return holes;
        }

        public class SchedulePlacementCheckpoint
        {
            public SchedulePlacementCheckpoint(
                HashSet<string> occupiedClasses,
                HashSet<string> occupiedTeachers,
                HashSet<string> occupiedRooms,
                Dictionary<string, int> classHoursPerDay,
                Dictionary<string, int> subjectHoursPerDay,
                Dictionary<int, int> scheduledHours,
                int timeSlotCount,
                int timeSlotIdCounter,
                Dictionary<int, int> classSubjectScheduledHours)
            {
                OccupiedClasses = occupiedClasses;
                OccupiedTeachers = occupiedTeachers;
                OccupiedRooms = occupiedRooms;
                ClassHoursPerDay = classHoursPerDay;
                SubjectHoursPerDay = subjectHoursPerDay;
                ScheduledHours = scheduledHours;
                TimeSlotCount = timeSlotCount;
                TimeSlotIdCounter = timeSlotIdCounter;
                ClassSubjectScheduledHours = classSubjectScheduledHours;
            }

            public HashSet<string> OccupiedClasses { get; }
            public HashSet<string> OccupiedTeachers { get; }
            public HashSet<string> OccupiedRooms { get; }
            public Dictionary<string, int> ClassHoursPerDay { get; }
            public Dictionary<string, int> SubjectHoursPerDay { get; }
            public Dictionary<int, int> ScheduledHours { get; }
            public int TimeSlotCount { get; }
            public int TimeSlotIdCounter { get; }
            public Dictionary<int, int> ClassSubjectScheduledHours { get; }
        }
    }
}
