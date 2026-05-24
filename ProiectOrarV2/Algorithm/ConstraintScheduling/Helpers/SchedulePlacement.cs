using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class SchedulePlacement
    {
        public SchedulePlacement(ScheduleBlock block, DayOfWeek day, int startHour)
        {
            Block = block;
            Day = day;
            StartHour = startHour;
        }

        public ScheduleBlock Block { get; }
        public DayOfWeek Day { get; }
        public int StartHour { get; }

        public IEnumerable<int> Hours => Enumerable.Range(StartHour, Block.Length);
    }
}
