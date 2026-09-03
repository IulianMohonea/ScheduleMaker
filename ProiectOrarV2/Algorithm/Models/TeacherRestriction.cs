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

        /// <summary>
        /// Why the window is blocked. Optional — and what a <see cref="BlockedHourDisplay.Show"/>
        /// block is printed as.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Whether the block is printed in the generated timetable. Blocking is unaffected either way;
        /// see <see cref="BlockedHourDisplay"/>. Defaults to <see cref="BlockedHourDisplay.NoShow"/>.
        /// </summary>
        public BlockedHourDisplay Display { get; set; }

        /// <summary>
        /// Whether lifting this window has to be confirmed in the schedule editor. <b>Blocking is
        /// unaffected either way</b> — the window is HARD whatever this says; it only stops one stray
        /// click on the tile's × from undoing a decision somebody meant. A window spanning several
        /// hours is pinned whole, the same way the × lifts it whole. Defaults to false.
        /// </summary>
        public bool HardPinned { get; set; }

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
