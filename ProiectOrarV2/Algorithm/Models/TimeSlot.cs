namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Represents a scheduled lesson (a specific time slot in the timetable)
    /// </summary>
    public class TimeSlot
    {
        public int Id { get; set; }

        // Which class has this lesson
        public int ClassId { get; set; }
        public Class Class { get; set; }

        // Which subject-teacher-class assignment this belongs to
        public int ClassSubjectId { get; set; }
        public ClassSubject ClassSubject { get; set; }

        // When the lesson occurs
        public DayOfWeek Day { get; set; }
        
        // Zero-based period index for the class day (e.g., 0 = first lesson, 1 = second lesson)
        public int Hour { get; set; }

        // Optional: classroom assignment
        public string Classroom { get; set; }

        // Check if this timeslot conflicts with another
        public bool ConflictsWith(TimeSlot other)
        {
            return Day == other.Day && Hour == other.Hour;
        }

        public override string ToString()
        {
            return $"{Day} Period {Hour}: {ClassSubject?.Subject?.Name} - {ClassSubject?.Teacher?.Name}";
        }
    }
}
