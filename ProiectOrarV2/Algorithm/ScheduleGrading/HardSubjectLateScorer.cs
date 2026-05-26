using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public class HardSubjectLateScorer
    {
        public int Score(Schedule schedule)
        {
            return schedule.TimeSlots
                .Where(IsLateHardSubject)
                .Sum(timeSlot =>
                    (timeSlot.Hour - ScheduleGradingSettings.HardSubjectLateStartHour + 1) *
                    ScheduleGradingSettings.HardSubjectLatePenaltyPerPeriod);
        }

        private static bool IsLateHardSubject(TimeSlot timeSlot)
        {
            return timeSlot.Hour >= ScheduleGradingSettings.HardSubjectLateStartHour &&
                ScheduleGradingSettings.HardSubjectNameParts.Any(namePart =>
                    timeSlot.ClassSubject.Subject.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase));
        }
    }
}
