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
            var conflicts = new List<string>();

            // Check for teacher conflicts (same teacher, same time)
            var teacherConflicts = TimeSlots
                .GroupBy(ts => new { ts.ClassSubject.TeacherId, ts.Day, ts.Hour })
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var conflict in teacherConflicts)
            {
                var teacher = conflict.First().ClassSubject.Teacher.Name;
                conflicts.Add($"Teacher {teacher} has multiple classes at {conflict.Key.Day} Hour {conflict.Key.Hour}");
            }

            // Check for class conflicts (same class, same time)
            var classConflicts = TimeSlots
                .GroupBy(ts => new { ts.ClassId, ts.Day, ts.Hour })
                .Where(g => g.Count() > 1)
                .ToList();

            foreach (var conflict in classConflicts)
            {
                var className = conflict.First().Class.Name;
                conflicts.Add($"Class {className} has multiple subjects at {conflict.Key.Day} Hour {conflict.Key.Hour}");
            }

            foreach (var classSubject in requiredClassSubjects.OrderBy(cs => cs.Class.Name).ThenBy(cs => cs.Subject.Name))
            {
                int scheduledCount = TimeSlots.Count(ts => ts.ClassSubjectId == classSubject.Id);
                if (scheduledCount != classSubject.NumberOfHoursPerWeek)
                {
                    conflicts.Add($"{classSubject.Class.Name} - {classSubject.Subject.Name} has {scheduledCount} hours scheduled but requires {classSubject.NumberOfHoursPerWeek}");
                }
            }

            var subjectDailyLimitViolations = TimeSlots
                .GroupBy(ts => new { ts.ClassSubjectId, ts.Day })
                .Where(g => g.Count() > g.First().ClassSubject.Subject.MaxHoursPerDay)
                .ToList();

            foreach (var violation in subjectDailyLimitViolations)
            {
                var classSubject = violation.First().ClassSubject;
                conflicts.Add($"{classSubject.Class.Name} - {classSubject.Subject.Name} has {violation.Count()} hours on {violation.Key.Day} but allows {classSubject.Subject.MaxHoursPerDay}");
            }

            var classDailyLimitViolations = TimeSlots
                .GroupBy(ts => new { ts.ClassId, ts.Day })
                .Where(g => g.Count() > g.First().Class.MaxHoursPerDay)
                .ToList();

            foreach (var violation in classDailyLimitViolations)
            {
                var classEntity = violation.First().Class;
                conflicts.Add($"Class {classEntity.Name} has {violation.Count()} hours on {violation.Key.Day} but allows {classEntity.MaxHoursPerDay}");
            }

            var teacherUnavailableViolations = TimeSlots
                .Where(ts =>
                    ts.ClassSubject.Teacher.UnavailableDays.Contains(ts.Day) ||
                    ts.ClassSubject.Teacher.UnavailableHours.Contains(ts.Hour))
                .ToList();

            foreach (var violation in teacherUnavailableViolations)
            {
                conflicts.Add($"Teacher {violation.ClassSubject.Teacher.Name} is unavailable at {violation.Day} Hour {violation.Hour}");
            }

            IsValid = conflicts.Count == 0;
            return conflicts;
        }
    }
}
