using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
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
        private readonly SchoolSettings _settings;

        /// <param name="settings">
        /// Needed for the day's length: a class's own daily limit is optional now, so the ceiling on
        /// a day's target comes from the school day when the class states none.
        /// </param>
        public ClassDailyLoadPlan(
            IEnumerable<Class> classes, IEnumerable<ClassSubject> classSubjects, SchoolSettings settings)
        {
            _settings = settings;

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

        private void AddClassTargets(Class classEntity, int weeklyHours)
        {
            int baseHours = weeklyHours / SchoolDays.Length;
            int extraHours = weeklyHours % SchoolDays.Length;

            for (int dayIndex = 0; dayIndex < SchoolDays.Length; dayIndex++)
            {
                int targetHours = baseHours + (dayIndex < extraHours ? 1 : 0);
                // The class's own limit when it set one; the school day either way, since a target
                // longer than the day has no legal placement.
                targetHours = Math.Min(targetHours, _settings.GetScheduleWindowPeriods(classEntity));
                _targetHoursByClassDay[BuildKey(classEntity.Id, SchoolDays[dayIndex])] = targetHours;
            }
        }

        private static int CountTimetableHours(IEnumerable<ClassSubject> classSubjects)
        {
            return classSubjects
                .GroupBy(classSubject => string.IsNullOrWhiteSpace(classSubject.ParallelGroupId)
                    ? $"ClassSubject:{classSubject.Id}"
                    : $"Parallel:{classSubject.ParallelGroupId}")
                .Sum(group => group.Max(classSubject => classSubject.NumberOfHoursPerWeek));
        }

        private static string BuildKey(int classId, DayOfWeek day)
        {
            return $"{classId}:{day}";
        }
    }
}
