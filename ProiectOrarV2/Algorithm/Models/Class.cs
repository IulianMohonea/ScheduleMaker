namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Represents a class/grade (e.g., "10A", "11B")
    /// </summary>
    public class Class
    {
        public int Id { get; set; }
        public string Name { get; set; }

        // Romanian high-school profile, e.g. "Matematica-Informatica"
        public string Profile { get; set; } = string.Empty;

        // Determines if class attends morning (8-14) or afternoon (14-20) shift
        public bool IsMorningShift { get; set; } = true;

        // Maximum hours per day for this class
        public int MaxHoursPerDay { get; set; } = 6;

        // Periods this class may not be taught in at all, with the reason. HARD under both engines
        // (enforced via TeacherRestrictionHelper); Period is a class-local index, not a clock hour.
        public List<ClassBlockedSlot> BlockedSlots { get; set; } = new List<ClassBlockedSlot>();

        // Navigation property - which subjects this class has
        public List<ClassSubject> ClassSubjects { get; set; } = new List<ClassSubject>();

        // Navigation property - scheduled lessons
        public List<TimeSlot> TimeSlots { get; set; } = new List<TimeSlot>();
    }
}
