using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class ScheduleGrader
    {
        private readonly TeacherScheduleHoleScorer _teacherScheduleHoleScorer;
        private readonly HardSubjectLateScorer _hardSubjectLateScorer;

        public ScheduleGrader()
            : this(new TeacherScheduleHoleScorer(), new HardSubjectLateScorer())
        {
        }

        public ScheduleGrader(
            TeacherScheduleHoleScorer teacherScheduleHoleScorer,
            HardSubjectLateScorer hardSubjectLateScorer)
        {
            _teacherScheduleHoleScorer = teacherScheduleHoleScorer;
            _hardSubjectLateScorer = hardSubjectLateScorer;
        }

        public ScheduleGrade Grade(Schedule schedule)
        {
            var teacherDayBreakdowns = _teacherScheduleHoleScorer.GetBreakdown(schedule);
            int teacherScheduleHoleCount = teacherDayBreakdowns.Sum(breakdown => breakdown.HoleCount);
            int hardSubjectLatePenalty = _hardSubjectLateScorer.Score(schedule);

            return new ScheduleGrade(
                totalScore: teacherScheduleHoleCount + hardSubjectLatePenalty,
                teacherScheduleHoleCount: teacherScheduleHoleCount,
                hardSubjectLatePenalty: hardSubjectLatePenalty,
                teacherDayBreakdowns: teacherDayBreakdowns);
        }
    }
}
