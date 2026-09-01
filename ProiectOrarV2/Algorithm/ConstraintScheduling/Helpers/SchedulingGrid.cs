using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class SchedulingGrid
    {
        private readonly SchoolSettings _settings;

        /// <param name="settings">
        /// Handed in rather than read from <c>RuntimeSchoolSettings</c>: the day's length lives here
        /// now that a class's own limit is optional, and the engine already holds the settings.
        /// </param>
        public SchedulingGrid(SchoolSettings settings)
        {
            _settings = settings;
        }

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
                // The tightest window across the block's classes — a parallel block occupies a cell
                // in each of them, so it has to fit the shortest day of the lot.
                int windowPeriods = block.ClassSubjects
                    .Min(classSubject => _settings.GetScheduleWindowPeriods(classSubject.Class));

                for (int hour = 0; hour <= windowPeriods - block.Length; hour++)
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
