namespace ProiectOrarV2.Algorithm.Models
{
    public class Teacher
    {
        public int Id { get; set; }
        public string Name { get; set; }

        // Tracks if teacher is assigned to specific time slots (locked schedule)
        public bool IsLocked { get; set; } = false;

        // Days when teacher is unavailable (optional constraint)
        public List<DayOfWeek> UnavailableDays { get; set; } = new List<DayOfWeek>();

        // Time slots when teacher is unavailable (optional constraint)
        public List<int> UnavailableHours { get; set; } = new List<int>();

        // Granular blocked teaching windows. By default all days and hours are available.
        public List<TeacherRestriction> Restrictions { get; set; } = new List<TeacherRestriction>();

        // Navigation property - which subjects this teacher teaches
        public List<ClassSubject> ClassSubjects { get; set; } = new List<ClassSubject>();
    }
}
