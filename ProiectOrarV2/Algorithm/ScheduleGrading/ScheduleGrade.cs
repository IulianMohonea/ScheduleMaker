namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class ScheduleGrade
    {
        public ScheduleGrade(
            int totalScore,
            int teacherScheduleHoleCount,
            IReadOnlyList<TeacherDayHoleBreakdown> teacherDayBreakdowns)
        {
            TotalScore = totalScore;
            TeacherScheduleHoleCount = teacherScheduleHoleCount;
            TeacherDayBreakdowns = teacherDayBreakdowns;
        }

        // Lower is better.
        public int TotalScore { get; }
        public int TeacherScheduleHoleCount { get; }
        public IReadOnlyList<TeacherDayHoleBreakdown> TeacherDayBreakdowns { get; }
    }
}
