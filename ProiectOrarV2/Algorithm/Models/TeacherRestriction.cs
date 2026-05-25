namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// Describes one blocked teaching window for a teacher.
    /// If no clock-hour interval is provided, the full day is blocked.
    /// </summary>
    public class TeacherRestriction
    {
        public DayOfWeek Day { get; set; }
        public int? StartClockHour { get; set; }
        public int? EndClockHourExclusive { get; set; }
        public string? Reason { get; set; }

        public bool Blocks(DayOfWeek day, int clockHour)
        {
            if (Day != day)
            {
                return false;
            }

            if (StartClockHour == null && EndClockHourExclusive == null)
            {
                return true;
            }

            if (StartClockHour != null && clockHour < StartClockHour)
            {
                return false;
            }

            if (EndClockHourExclusive != null && clockHour >= EndClockHourExclusive)
            {
                return false;
            }

            return true;
        }
    }
}
