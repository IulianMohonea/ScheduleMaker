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

        // A label, not a time: every class starts at SchoolSettings.StartingHour. It still groups
        // the printed Unirea sheets (morning classes head a room column, afternoon ones foot it) and
        // is set from the grade rule at import, but it decides nothing about when a class is taught.
        public bool IsMorningShift { get; set; } = true;

        // Most hours this class may be taught in one day. NULL = no limit, which is the default:
        // the only bound is then the school day itself (SchoolSettings.LastStartingHour).
        public int? MaxHoursPerDay { get; set; }

        // Periods this class may not be taught in at all, with the reason. HARD under both engines
        // (enforced via TeacherRestrictionHelper); Period is a class-local index, not a clock hour.
        public List<ClassBlockedSlot> BlockedSlots { get; set; } = new List<ClassBlockedSlot>();

        // Navigation property - which subjects this class has
        public List<ClassSubject> ClassSubjects { get; set; } = new List<ClassSubject>();

        // Navigation property - scheduled lessons
        public List<TimeSlot> TimeSlots { get; set; } = new List<TimeSlot>();
    }
}
