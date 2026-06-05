using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// A resolved "HARD" pin read from OrarFix.xlsx: a specific lesson the solver must
    /// place at an exact cell. <see cref="Period"/> is the class-LOCAL period index
    /// (0 = the class's first lesson of the day), already converted from the clock hour
    /// the user typed using the class's shift start.
    /// </summary>
    public sealed class FixedAssignment
    {
        public FixedAssignment(ClassSubject classSubject, DayOfWeek day, int period, int clockHour)
        {
            ClassSubject = classSubject;
            Day = day;
            Period = period;
            ClockHour = clockHour;
        }

        public ClassSubject ClassSubject { get; }

        public DayOfWeek Day { get; }

        // Class-local period index (0-based), as used by TimeSlot.Hour and the solver.
        public int Period { get; }

        // The wall-clock hour the user typed; kept only for human-readable messages.
        public int ClockHour { get; }
    }
}
