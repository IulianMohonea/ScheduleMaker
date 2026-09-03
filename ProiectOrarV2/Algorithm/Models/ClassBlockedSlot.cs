namespace ProiectOrarV2.Algorithm.Models
{
    /// <summary>
    /// One period a class may not be taught in, whatever the subject or teacher — the class-level
    /// counterpart of <see cref="TeacherRestriction"/>. Set by hand (the schedule editor's "block
    /// this hour"), carried in the profile, and enforced as a HARD rule through
    /// <c>TeacherRestrictionHelper</c> — which also means the solver's no-holes rule steps over it
    /// rather than treating it as a gap.
    /// </summary>
    /// <remarks>
    /// <see cref="Period"/> is a <b>class-local, 0-based period index</b> — the same coordinate as
    /// <c>TimeSlot.Hour</c>, not a clock hour. A class sits on one shift, so the period is
    /// unambiguous; the clock hour it lands on is <c>SchoolSettings.GetClockHour(class, period)</c>
    /// and moves with the shift's starting hour. A teacher block, which has to span both shifts, is
    /// stored the other way round — in clock hours (see <see cref="TeacherRestriction"/>).
    /// </remarks>
    public class ClassBlockedSlot
    {
        public DayOfWeek Day { get; set; }

        /// <summary>Class-local, 0-based period index.</summary>
        public int Period { get; set; }

        /// <summary>
        /// Why the hour is blocked, as typed by whoever blocked it. Optional — but it is also what a
        /// <see cref="BlockedHourDisplay.Show"/> block is printed as, so it is worth typing.
        /// </summary>
        public string? Reason { get; set; }

        /// <summary>
        /// Whether the block is printed in the generated timetable. Blocking is unaffected either way;
        /// see <see cref="BlockedHourDisplay"/>. Defaults to <see cref="BlockedHourDisplay.NoShow"/>.
        /// </summary>
        public BlockedHourDisplay Display { get; set; }

        /// <summary>
        /// Whether lifting this block has to be confirmed in the schedule editor. <b>Blocking is
        /// unaffected either way</b> — a block is HARD whatever this says; it only stops one stray
        /// click on the tile's × from undoing a decision somebody meant. Defaults to false.
        /// </summary>
        public bool HardPinned { get; set; }

        public bool Blocks(DayOfWeek day, int period) => Day == day && Period == period;
    }
}
