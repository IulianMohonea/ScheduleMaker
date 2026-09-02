namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// The stretch of the shared period axis one class may be taught in: from
    /// <paramref name="FirstPeriod"/> up to (but not including) <paramref name="EndPeriodExclusive"/>.
    /// </summary>
    /// <remarks>
    /// This is what a <b>shift</b> is: a window, not a second origin. Period 4 is 11:30 for every
    /// class alike; a morning class's window simply begins at period 0 and an afternoon class's at
    /// period 4. Keeping one origin is what lets a teacher, a room and a pin be compared on a single
    /// axis — see <see cref="SchoolSettings"/>.
    /// </remarks>
    /// <param name="FirstPeriod">First period the class may be taught in, 0-based.</param>
    /// <param name="EndPeriodExclusive">One past the last period the class may be taught in.</param>
    public readonly record struct ClassDayWindow(int FirstPeriod, int EndPeriodExclusive)
    {
        /// <summary>How many periods the window holds.</summary>
        public int PeriodCount => Math.Max(0, EndPeriodExclusive - FirstPeriod);

        public bool Contains(int period) => period >= FirstPeriod && period < EndPeriodExclusive;

        /// <summary>Every period in the window, in order.</summary>
        public IEnumerable<int> Periods() => Enumerable.Range(FirstPeriod, PeriodCount);

        /// <summary>
        /// The same window widened to hold <paramref name="period"/> — what a pin does to the shift
        /// floor of the class it pins: a human placing a lesson at 08:30 has said that this class is
        /// there at 08:30, whatever its shift would prefer.
        /// </summary>
        public ClassDayWindow Widened(int period)
        {
            return new ClassDayWindow(
                Math.Min(FirstPeriod, period),
                Math.Max(EndPeriodExclusive, period + 1));
        }
    }
}
