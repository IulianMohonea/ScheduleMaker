using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class TeacherDayHoleBreakdown
    {
        public TeacherDayHoleBreakdown(Teacher teacher, DayOfWeek day, int holeCount)
        {
            Teacher = teacher;
            Day = day;
            HoleCount = holeCount;
        }

        public Teacher Teacher { get; }
        public DayOfWeek Day { get; }
        public int HoleCount { get; }
    }
}
