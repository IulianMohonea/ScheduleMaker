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

            // Check if all required hours are scheduled
            var classSubjects = TimeSlots
                .GroupBy(ts => ts.ClassSubjectId)
                .Select(g => new { 
                    ClassSubjectId = g.Key, 
                    ScheduledCount = g.Count(),
                    Required = g.First().ClassSubject.NumberOfHoursPerWeek
                })
                .Where(cs => cs.ScheduledCount != cs.Required)
                .ToList();

            foreach (var cs in classSubjects)
            {
                conflicts.Add($"ClassSubject {cs.ClassSubjectId} has {cs.ScheduledCount} hours scheduled but requires {cs.Required}");
            }

            IsValid = conflicts.Count == 0;
            return conflicts;
        }
    }
}
