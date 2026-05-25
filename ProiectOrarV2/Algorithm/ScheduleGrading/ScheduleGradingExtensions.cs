using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public static class ScheduleGradingExtensions
    {
        public static ScheduleGrade Grade(this Schedule schedule)
        {
            return new ScheduleGrader().Grade(schedule);
        }

        public static int CountTeacherScheduleHoles(this Schedule schedule)
        {
            return new TeacherScheduleHoleScorer().Score(schedule);
        }
    }
}
