namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Represents the assignment of a subject to a class with a specific teacher
    /// This is the many-to-many relationship between Class, Subject, and Teacher
    /// </summary>
    public class ClassSubject
    {
        public int Id { get; set; }

        // Foreign keys
        public int ClassId { get; set; }
        public int SubjectId { get; set; }
        public int TeacherId { get; set; }

        // Navigation properties
        public Class Class { get; set; }
        public Subject Subject { get; set; }
        public Teacher Teacher { get; set; }

        // How many hours per week this subject needs for this class
        public int NumberOfHoursPerWeek { get; set; }

        // Track if this assignment has been fully scheduled
        public int ScheduledHours { get; set; } = 0;

        public bool IsFullyScheduled => ScheduledHours >= NumberOfHoursPerWeek;
    }
}
