namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class ScheduleGrade
    {
        public ScheduleGrade(
            int totalScore,
            int teacherScheduleHoleCount,
            int hardSubjectLatePenalty,
            IReadOnlyList<TeacherDayHoleBreakdown> teacherDayBreakdowns)
        {
            TotalScore = totalScore;
            TeacherScheduleHoleCount = teacherScheduleHoleCount;
            HardSubjectLatePenalty = hardSubjectLatePenalty;
            TeacherDayBreakdowns = teacherDayBreakdowns;
        }

        // Lower is better.
        public int TotalScore { get; }
        public int TeacherScheduleHoleCount { get; }
        public int HardSubjectLatePenalty { get; }
        public IReadOnlyList<TeacherDayHoleBreakdown> TeacherDayBreakdowns { get; }
    }
}
