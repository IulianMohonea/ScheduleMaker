using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;

namespace ProiectOrarV2.Algorithm.ScheduleSelection
{
    /// <summary>
    /// Puts candidate schedules in the order they should be handed out: best first. "Best" is
    /// <see cref="ScheduleGrade.TotalScore"/> — the same number the Excel overview sheet prints —
    /// among the candidates that survived validation, because a caller that takes the first one is
    /// asking for a timetable it can use.
    /// </summary>
    /// <remarks>
    /// The solver's own objective already ranks the solutions it finds, but it is not the same
    /// number: it also charges for late day starts, which the grade says nothing about. Ordering
    /// here means the schedule the app calls "best" is the one it then reports a score for.
    /// </remarks>
    public static class ScheduleCandidateSelector
    {
        public static List<Schedule> SelectForExport(IEnumerable<Schedule> generatedSchedules, int maximumSchedules)
        {
            if (maximumSchedules <= 0)
            {
                return new List<Schedule>();
            }

            var grader = new ScheduleGrader();

            return generatedSchedules
                .Select((schedule, originalIndex) => new
                {
                    Schedule = schedule,
                    Grade = grader.Grade(schedule),
                    schedule.IsValid,
                    OriginalIndex = originalIndex,
                })
                // Invalid candidates sort last but are kept: when nothing is valid, the caller still
                // needs one to read the conflicts off.
                .OrderByDescending(candidate => candidate.IsValid)
                .ThenBy(candidate => candidate.Grade.TotalScore)
                .ThenBy(candidate => candidate.OriginalIndex)
                .Take(maximumSchedules)
                .Select(candidate => candidate.Schedule)
                .ToList();
        }
    }
}
