using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class SchedulingGrid
    {
        private static readonly DayOfWeek[] SchoolDays =
        {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday
        };

        public IEnumerable<SchedulePlacement> GetEarlyFirstPlacements(ScheduleBlock block)
        {
            foreach (var day in SchoolDays)
            {
                for (int hour = 1; hour <= block.Class.MaxHoursPerDay - block.Length + 1; hour++)
                {
                    yield return new SchedulePlacement(block, day, hour);
                }
            }
        }

        public static int GetPlacementScore(SchedulePlacement placement)
        {
            int dayScore = Array.IndexOf(SchoolDays, placement.Day);
            return (dayScore * 100) + placement.StartHour;
        }
    }
}
