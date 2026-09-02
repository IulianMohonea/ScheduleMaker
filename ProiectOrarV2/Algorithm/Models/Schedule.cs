using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.Scheduling;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Represents the complete schedule for the school
    /// </summary>
    public class Schedule
    {
        public int Id { get; set; }
        
        // All scheduled lessons
        public List<TimeSlot> TimeSlots { get; set; } = new List<TimeSlot>();

        // Expected class-subject assignments used for complete validation
        public List<ClassSubject> RequiredClassSubjects { get; set; } = new List<ClassSubject>();

        // Errors that stopped or blocked the generation search.
        public List<string> GenerationErrors { get; set; } = new List<string>();

        // Metadata
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public bool IsValid { get; set; } = false;

        // Validation score (lower is better - counts conflicts and violations)
        public int Score { get; set; } = int.MaxValue;

        /// <summary>
        /// Validates the schedule for conflicts
        /// </summary>
        public List<string> GetConflicts()
        {
            var requiredClassSubjects = RequiredClassSubjects.Any()
                ? RequiredClassSubjects
                : TimeSlots.Select(ts => ts.ClassSubject).DistinctBy(cs => cs.Id);

            return GetConflicts(requiredClassSubjects);
        }

        /// <summary>
        /// Validates the schedule for conflicts and checks every required class-subject assignment.
        /// </summary>
        public List<string> GetConflicts(IEnumerable<ClassSubject> requiredClassSubjects)
        {
            return GetConflicts(requiredClassSubjects, new TeacherRestrictionHelper(RuntimeSchoolSettings.Current));
        }

        public List<string> GetConflicts(
            IEnumerable<ClassSubject> requiredClassSubjects,
            TeacherRestrictionHelper teacherRestrictions)
        {
            var conflicts = GenerationErrors.ToList();
            var settings = RuntimeSchoolSettings.Current;
            // Enumerated more than once below (room ownership, then the per-assignment hour check).
            var requiredList = requiredClassSubjects.ToList();

            // Check for teacher conflicts (same teacher, same time). Time is compared by
            // wall-clock hour rather than the per-class local period index: morning and
            // afternoon shifts start at different hours, so the same local period maps to
            // different clock hours (and different local periods can map to the same clock
            // hour). Comparing clock hours catches a teacher booked across overlapping shifts.
            var teacherConflicts = TimeSlots
                .GroupBy(ts => new { ts.ClassSubject.TeacherId, ts.Day, ClockHour = settings.GetClockHour(ts.Class, ts.Hour) })
                .Where(g => g.Count() > 1 && !IsAllowedSharedLesson(g.Select(timeSlot => timeSlot.ClassSubject)))
                .ToList();

            foreach (var conflict in teacherConflicts)
            {
                var teacher = conflict.First().ClassSubject.Teacher.Name;
                conflicts.Add($"Teacher {teacher} has multiple classes at {conflict.Key.Day} {conflict.Key.ClockHour}:00");
            }

            // Check for class conflicts (same class, same time)
            var classConflicts = TimeSlots
                .GroupBy(ts => new { ts.ClassId, ts.Day, ts.Hour })
                .Where(g => g.Count() > 1 && !IsAllowedParallelLesson(g.Select(timeSlot => timeSlot.ClassSubject)))
                .ToList();

            foreach (var conflict in classConflicts)
            {
                var className = conflict.First().Class.Name;
                conflicts.Add($"Class {className} has multiple subjects at {conflict.Key.Day} Hour {conflict.Key.Hour}");
            }

            // Check for classroom conflicts (two classes in one room at one time). A room belongs to
            // no class, so — like a teacher — it is booked on the clock timeline. Which rooms a
            // lesson takes up comes from the catalog, and a combined lesson taught to several
            // classes at once counts as the one lesson it is: see ClassroomHelper.
            //
            // One room, one class: any two lessons that may not share it (see
            // ClassroomHelper.MayShareRoom) are a conflict, whether it is either one's usual room or
            // one they have both come to. A lesson with several rooms uses the one it was placed in.
            foreach (var clash in ClassroomHelper.GetRoomClashes(TimeSlots, settings))
            {
                string classNames = string.Join(
                    ", ",
                    clash.TimeSlots
                        .Select(timeSlot => timeSlot.Class.Name)
                        .Distinct()
                        .OrderBy(name => name));

                conflicts.Add(
                    $"Classroom {clash.Room} has multiple classes at {clash.Day} {clash.ClockHour}:00: {classNames}");
            }

            foreach (var classSubject in requiredList.OrderBy(cs => cs.Class.Name).ThenBy(cs => cs.Subject.Name))
            {
                int scheduledCount = TimeSlots.Count(ts => ts.ClassSubjectId == classSubject.Id);
                if (scheduledCount != classSubject.NumberOfHoursPerWeek)
                {
                    conflicts.Add($"{classSubject.Class.Name} - {classSubject.Subject.Name} has {scheduledCount} hours scheduled but requires {classSubject.NumberOfHoursPerWeek}");
                }
            }

            // Both daily limits are optional (null = no limit), so an unset one is skipped rather
            // than compared against — a `> null` comparison is false in C#, but saying so out loud
            // keeps the next reader from thinking the check silently stopped working.
            var subjectDailyLimitViolations = TimeSlots
                .GroupBy(ts => new { ts.ClassSubjectId, ts.Day })
                .Where(g => g.First().ClassSubject.Subject.MaxHoursPerDay is int limit && g.Count() > limit)
                .ToList();

            foreach (var violation in subjectDailyLimitViolations)
            {
                var classSubject = violation.First().ClassSubject;
                conflicts.Add($"{classSubject.Class.Name} - {classSubject.Subject.Name} has {violation.Count()} hours on {violation.Key.Day} but allows {classSubject.Subject.MaxHoursPerDay}");
            }

            var classDailyLimitViolations = TimeSlots
                .GroupBy(ts => new { ts.ClassId, ts.Day })
                .Where(g => g.First().Class.MaxHoursPerDay is int limit && CountTimetableHours(g) > limit)
                .ToList();

            foreach (var violation in classDailyLimitViolations)
            {
                var classEntity = violation.First().Class;
                conflicts.Add($"Class {classEntity.Name} has {CountTimetableHours(violation)} hours on {violation.Key.Day} but allows {classEntity.MaxHoursPerDay}");
            }

            var teacherUnavailableViolations = TimeSlots
                .Select(ts => new
                {
                    TimeSlot = ts,
                    Violation = teacherRestrictions.GetRestrictionViolation(ts.ClassSubject, ts.Day, ts.Hour)
                })
                .Where(item => item.Violation != null)
                .ToList();

            foreach (var violation in teacherUnavailableViolations)
            {
                conflicts.Add($"Teacher {violation.TimeSlot.ClassSubject.Teacher.Name} is unavailable at {violation.TimeSlot.Day} Hour {violation.TimeSlot.Hour}: {violation.Violation}");
            }

            IsValid = conflicts.Count == 0;
            return conflicts;
        }

        internal List<string> GetDailyLoadConflicts(ClassDailyLoadPlan dailyLoadPlan)
        {
            var conflicts = new List<string>();
            var classes = RequiredClassSubjects
                .Select(classSubject => classSubject.Class)
                .DistinctBy(classEntity => classEntity.Id)
                .OrderBy(classEntity => classEntity.Name)
                .ToList();

            foreach (var classEntity in classes)
            {
                foreach (var day in GetSchoolDays())
                {
                    int scheduledHours = CountTimetableHours(TimeSlots.Where(timeSlot => timeSlot.ClassId == classEntity.Id && timeSlot.Day == day));
                    int targetHours = dailyLoadPlan.GetTargetHours(classEntity.Id, day);

                    if (scheduledHours != targetHours)
                    {
                        conflicts.Add($"Class {classEntity.Name} has {scheduledHours} hours on {day} but should have {targetHours}");
                    }
                }
            }

            return conflicts;
        }

        internal List<string> GetClassScheduleHoleConflicts()
        {
            var conflicts = new List<string>();
            var classDays = TimeSlots
                .GroupBy(timeSlot => new { timeSlot.ClassId, timeSlot.Class.Name, timeSlot.Day })
                .OrderBy(group => group.Key.Name)
                .ThenBy(group => group.Key.Day);

            foreach (var classDay in classDays)
            {
                var scheduledHours = classDay
                    .Select(timeSlot => timeSlot.Hour)
                    .Distinct()
                    .OrderBy(hour => hour)
                    .ToList();

                var blockedHours = classDay.First().Class.BlockedSlots
                    .Where(slot => slot.Day == classDay.Key.Day)
                    .Select(slot => slot.Period)
                    .ToHashSet();

                // Lessons must form one contiguous run with no internal gaps. The run need not
                // start at the first period: a class may begin later when a shared classroom is
                // still occupied by another class. Hours somebody blocked for the class are not
                // gaps — nothing may be scheduled into them, so the run legitimately steps over
                // them, and the solver's contiguity rule skips them the same way.
                for (int index = 1; index < scheduledHours.Count; index++)
                {
                    bool isContiguous = Enumerable
                        .Range(scheduledHours[index - 1] + 1, scheduledHours[index] - scheduledHours[index - 1] - 1)
                        .All(blockedHours.Contains);

                    if (!isContiguous)
                    {
                        conflicts.Add($"Class {classDay.Key.Name} has a hole on {classDay.Key.Day}: gap between Hour {scheduledHours[index - 1]} and Hour {scheduledHours[index]}");
                        break;
                    }
                }
            }

            return conflicts;
        }

        private static IEnumerable<DayOfWeek> GetSchoolDays()
        {
            yield return DayOfWeek.Monday;
            yield return DayOfWeek.Tuesday;
            yield return DayOfWeek.Wednesday;
            yield return DayOfWeek.Thursday;
            yield return DayOfWeek.Friday;
        }

        private static bool IsAllowedParallelLesson(IEnumerable<ClassSubject> classSubjects)
        {
            var groups = classSubjects
                .Select(classSubject => classSubject.ParallelGroupId)
                .Distinct()
                .ToList();

            return groups.Count == 1 && !string.IsNullOrWhiteSpace(groups[0]);
        }

        private static bool IsAllowedSharedLesson(IEnumerable<ClassSubject> classSubjects)
        {
            var groups = classSubjects
                .Select(classSubject => classSubject.SharedLessonGroupId)
                .Distinct()
                .ToList();

            return groups.Count == 1 && !string.IsNullOrWhiteSpace(groups[0]);
        }

        private static int CountTimetableHours(IEnumerable<TimeSlot> timeSlots)
        {
            return timeSlots
                .GroupBy(timeSlot => new { timeSlot.ClassId, timeSlot.Day, timeSlot.Hour })
                .Count();
        }
    }
}
