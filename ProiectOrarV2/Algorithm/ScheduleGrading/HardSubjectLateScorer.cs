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
            // The "is this subject hard?" test lives in the settings so the solver's objective can
            // ask exactly the same question — the two must agree or the solver optimises a score
            // nobody reports.
            return timeSlot.Hour >= ScheduleGradingSettings.HardSubjectLateStartHour &&
                ScheduleGradingSettings.IsHardSubject(timeSlot.ClassSubject.Subject.Name);
        }
    }
}
