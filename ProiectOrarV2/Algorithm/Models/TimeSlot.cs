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

        /// <summary>
        /// Whether this hour is a HARD pin: a cell somebody nailed down, which the next generation
        /// must keep exactly where it is. It is what
        /// <c>ScheduleGenerationService.BuildBoardPins</c> reads to tell a promise from a placement
        /// the solver merely happened to make — a pin the catalog has outgrown refuses the run and
        /// names the lesson, while an unpinned hour is released with a warning and re-placed.
        /// </summary>
        /// <remarks>
        /// <see cref="Id"/> used to stand in for this (0 = the solution reader's, anything else
        /// hand-placed). That made the flag invisible on the board, impossible to lift once a lesson
        /// had been placed by hand, and impossible to set on an hour the solver had got right. The id
        /// is now nothing but an id.
        /// </remarks>
        public bool HardPinned { get; set; }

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
