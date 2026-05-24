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
        
        // Hour of the day (e.g., 1 = 8:00-9:00, 2 = 9:00-10:00, etc.)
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
            return $"{Day} Hour {Hour}: {ClassSubject?.Subject?.Name} - {ClassSubject?.Teacher?.Name}";
        }
    }
}
