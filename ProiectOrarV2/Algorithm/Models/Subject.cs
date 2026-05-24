namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Represents a subject in the curriculum (e.g., Mathematics, Physics)
    /// This is a catalog entity - the actual teaching assignments are in ClassSubject
    /// </summary>
    public class Subject
    {
        public int Id { get; set; }
        public string Name { get; set; }

        // Maximum number of hours of this subject that can be scheduled on the same day
        // Example: Math with 5 hours/week can have max 2 hours/day to distribute across the week
        // Example: History with 2 hours/week should have max 1 hour/day (value: 1)
        // Default: 1 (prefer distribution)
        public int MaxHoursPerDay { get; set; } = 1;

        // Minimum number of hours that must be scheduled consecutively
        // Example: Lab subjects might need 2 consecutive hours
        // Default: 1 (no consecutive requirement)
        public int MinConsecutiveHours { get; set; } = 1;

        // Optional: preferred distribution (e.g., not all hours on same day)
        public bool PreferDistributedSchedule { get; set; } = true;
    }
}
