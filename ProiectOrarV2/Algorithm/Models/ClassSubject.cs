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

        // LEGACY — the grouping labels of the retired exemptions (a class's split language groups
        // sharing one cell, one teacher's combined lesson for several classes, a grade's synchronized
        // language hour). Written by nothing and read by nothing: the Excel import no longer derives
        // them and the engine, the validator and the pre-flight treat every assignment as an ordinary
        // lesson. Kept only so saved profiles and bundles keep round-tripping (like ScheduledHours).
        public string? ParallelGroupId { get; set; }

        public string? SharedLessonGroupId { get; set; }

        public string? SynchronizedScheduleGroupId { get; set; }

        public string? DisplayAlias { get; set; }

        // Optional preferred classroom or room list from imported data.
        public string? PreferredClassroom { get; set; }

        // Track if this assignment has been fully scheduled
        public int ScheduledHours { get; set; } = 0;

        public bool IsFullyScheduled => ScheduledHours >= NumberOfHoursPerWeek;
    }
}
