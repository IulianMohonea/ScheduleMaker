using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleSelection
{
    public class ScheduleCandidateSelector
    {
        public List<Schedule> SelectForExport(IEnumerable<Schedule> generatedSchedules, int maximumSchedules)
        {
            if (maximumSchedules <= 0)
            {
                return new List<Schedule>();
            }

            return generatedSchedules
                .Take(maximumSchedules)
                .ToList();
        }
    }
}
