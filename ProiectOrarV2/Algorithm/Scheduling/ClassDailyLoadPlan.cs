using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// Spreads each class's weekly hours evenly over Monday–Friday. The solver treats
    /// <see cref="GetTargetHours"/> as an <b>exact</b> daily requirement, which is what keeps Friday
    /// from being left short, and <c>Schedule.GetDailyLoadConflicts</c> validates the same numbers.
    /// </summary>
    internal class ClassDailyLoadPlan
    {
        internal static readonly DayOfWeek[] SchoolDays =
        {
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday
        };

        private readonly Dictionary<string, int> _targetHoursByClassDay = new Dictionary<string, int>();
        private readonly ClassDayWindows _windows;

        /// <param name="windows">
        /// Needed for the day's length: a day's target can never exceed the periods the class's own
        /// window holds — its shift's share of the day, shortened again by its own daily limit.
        /// </param>
        public ClassDailyLoadPlan(
            IEnumerable<Class> classes, IEnumerable<ClassSubject> classSubjects, ClassDayWindows windows)
        {
            _windows = windows;

            var classSubjectsByClass = classSubjects
                .GroupBy(classSubject => classSubject.ClassId)
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var classEntity in classes)
            {
                int weeklyHours = classSubjectsByClass.TryGetValue(classEntity.Id, out var subjects)
                    ? CountTimetableHours(subjects)
                    : 0;

                AddClassTargets(classEntity, weeklyHours);
            }
        }

        public int GetTargetHours(int classId, DayOfWeek day)
        {
            return _targetHoursByClassDay.TryGetValue(BuildKey(classId, day), out int targetHours)
                ? targetHours
                : 0;
        }

        /// <summary>
        /// The hours the week's five targets actually add up to. Equal to the class's weekly total
        /// unless a daily limit clamped a day, in which case the plan cannot hold every hour the
        /// catalog asks for — <see cref="ScheduleFeasibilityChecker"/> reports that as an error
        /// rather than letting the solver return an unexplained INFEASIBLE.
        /// </summary>
        public int GetWeeklyTargetHours(int classId)
        {
            return SchoolDays.Sum(day => GetTargetHours(classId, day));
        }

        /// <summary>
        /// The timetable hours a set of assignments needs — <b>parallel groups counted once</b>,
        /// because a class's split groups share one cell. The same rule
        /// <c>Schedule.GetConflicts</c> counts a class's occupied cells with.
        /// </summary>
        public static int CountTimetableHours(IEnumerable<ClassSubject> classSubjects)
        {
            return classSubjects
                .GroupBy(classSubject => string.IsNullOrWhiteSpace(classSubject.ParallelGroupId)
                    ? $"ClassSubject:{classSubject.Id}"
                    : $"Parallel:{classSubject.ParallelGroupId}")
                .Sum(group => group.Max(classSubject => classSubject.NumberOfHoursPerWeek));
        }

        private void AddClassTargets(Class classEntity, int weeklyHours)
        {
            int baseHours = weeklyHours / SchoolDays.Length;
            int extraHours = weeklyHours % SchoolDays.Length;

            for (int dayIndex = 0; dayIndex < SchoolDays.Length; dayIndex++)
            {
                int targetHours = baseHours + (dayIndex < extraHours ? 1 : 0);
                // Never more than the class's window holds: a target longer than the day it may be
                // taught in has no legal placement.
                targetHours = Math.Min(targetHours, _windows.For(classEntity).PeriodCount);
                _targetHoursByClassDay[BuildKey(classEntity.Id, SchoolDays[dayIndex])] = targetHours;
            }
        }

        private static string BuildKey(int classId, DayOfWeek day)
        {
            return $"{classId}:{day}";
        }
    }
}
