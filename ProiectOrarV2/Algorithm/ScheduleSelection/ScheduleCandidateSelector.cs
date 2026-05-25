using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;

namespace ProiectOrarV2.Algorithm.ScheduleSelection
{
    public class ScheduleCandidateSelector
    {
        private readonly ScheduleGrader _scheduleGrader;

        public ScheduleCandidateSelector()
            : this(new ScheduleGrader())
        {
        }

        public ScheduleCandidateSelector(ScheduleGrader scheduleGrader)
        {
            _scheduleGrader = scheduleGrader;
        }

        public List<Schedule> SelectForExport(IEnumerable<Schedule> generatedSchedules, int maximumSchedules)
        {
            if (maximumSchedules <= 0)
            {
                return new List<Schedule>();
            }

            return generatedSchedules
                .Select((schedule, originalIndex) => new
                {
                    Schedule = schedule,
                    Grade = _scheduleGrader.Grade(schedule),
                    OriginalIndex = originalIndex
                })
                .OrderBy(candidate => candidate.Grade.TotalScore)
                .ThenBy(candidate => candidate.OriginalIndex)
                .Take(maximumSchedules)
                .Select(candidate => candidate.Schedule)
                .ToList();
        }
    }
}
