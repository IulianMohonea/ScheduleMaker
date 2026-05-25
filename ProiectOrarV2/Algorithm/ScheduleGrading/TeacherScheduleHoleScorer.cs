using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class TeacherScheduleHoleScorer
    {
        public IReadOnlyList<TeacherDayHoleBreakdown> GetBreakdown(Schedule schedule)
        {
            return schedule.TimeSlots
                .GroupBy(timeSlot => new
                {
                    TeacherId = timeSlot.ClassSubject.TeacherId,
                    timeSlot.ClassSubject.Teacher,
                    timeSlot.Day
                })
                .Select(group => new TeacherDayHoleBreakdown(
                    group.Key.Teacher,
                    group.Key.Day,
                    CountHoles(group.Select(timeSlot => timeSlot.Hour))))
                .Where(breakdown => breakdown.HoleCount > 0)
                .OrderBy(breakdown => breakdown.Teacher.Name)
                .ThenBy(breakdown => breakdown.Day)
                .ToList();
        }

        public int Score(Schedule schedule)
        {
            return GetBreakdown(schedule).Sum(breakdown => breakdown.HoleCount);
        }

        private static int CountHoles(IEnumerable<int> hours)
        {
            var orderedHours = hours
                .Distinct()
                .OrderBy(hour => hour)
                .ToList();

            int holes = 0;
            for (int index = 1; index < orderedHours.Count; index++)
            {
                holes += Math.Max(0, orderedHours[index] - orderedHours[index - 1] - 1);
            }

            return holes;
        }
    }
}
