using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class ScheduleGrader
    {
        private readonly TeacherScheduleHoleScorer _teacherScheduleHoleScorer;

        public ScheduleGrader()
            : this(new TeacherScheduleHoleScorer())
        {
        }

        public ScheduleGrader(TeacherScheduleHoleScorer teacherScheduleHoleScorer)
        {
            _teacherScheduleHoleScorer = teacherScheduleHoleScorer;
        }

        public ScheduleGrade Grade(Schedule schedule)
        {
            var teacherDayBreakdowns = _teacherScheduleHoleScorer.GetBreakdown(schedule);
            int teacherScheduleHoleCount = teacherDayBreakdowns.Sum(breakdown => breakdown.HoleCount);

            return new ScheduleGrade(
                totalScore: teacherScheduleHoleCount,
                teacherScheduleHoleCount: teacherScheduleHoleCount,
                teacherDayBreakdowns: teacherDayBreakdowns);
        }
    }
}
