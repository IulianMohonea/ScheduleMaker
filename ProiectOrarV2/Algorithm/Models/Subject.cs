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

        // Most hours of this subject one class may have on the same day, e.g. 2 to spread 5 weekly
        // hours of Maths over the week. NULL = no limit, which is the default: nothing then stops a
        // subject's whole weekly load landing on one day. MinConsecutiveHours below is unaffected.
        public int? MaxHoursPerDay { get; set; }

        // Minimum number of hours that must be scheduled consecutively
        // Example: Lab subjects might need 2 consecutive hours
        // Default: 1 (no consecutive requirement)
        public int MinConsecutiveHours { get; set; } = 1;

        // Optional: preferred distribution (e.g., not all hours on same day)
        public bool PreferDistributedSchedule { get; set; } = true;
    }
}
