using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// Chops the weekly hours of every assignment into the consecutive runs the solver places.
    ///
    /// Assignments are grouped <b>only</b> by <see cref="ClassSubject.SynchronizedScheduleGroupId"/>
    /// — the label the import puts on a grade's language groups so they land on the same hour.
    /// <see cref="ClassSubject.ParallelGroupId"/> and <see cref="ClassSubject.SharedLessonGroupId"/>
    /// are deliberately <b>not</b> merged into blocks: they are the two exemptions
    /// <c>Schedule.GetConflicts</c> makes (one class cell holding several lessons, one teacher
    /// holding several classes), and the model encodes them as occupancy <i>units</i> instead, so a
    /// co-taught cell counts once without forcing the lessons to be placed as one.
    /// </summary>
    internal static class ScheduleBlockFactory
    {
        /// <summary>
        /// The blocks for these assignments, or an empty list plus <paramref name="errors"/> when the
        /// catalog cannot be blocked at all (a synchronized group whose members disagree on weekly
        /// hours — there is no run length that satisfies both).
        /// </summary>
        public static List<ScheduleBlock> Build(
            IEnumerable<ClassSubject> classSubjects, ClassDayWindows windows, out List<string> errors)
        {
            errors = new List<string>();
            var blocks = new List<ScheduleBlock>();

            foreach (var group in classSubjects.GroupBy(GetSchedulingKey).OrderBy(group => group.Key))
            {
                var groupedClassSubjects = group
                    .OrderBy(classSubject => classSubject.ClassId)
                    .ThenBy(classSubject => classSubject.SubjectId)
                    .ToList();

                int requiredHours = groupedClassSubjects[0].NumberOfHoursPerWeek;
                if (groupedClassSubjects.Any(classSubject => classSubject.NumberOfHoursPerWeek != requiredHours))
                {
                    errors.Add($"Synchronized group '{group.Key}' must use the same weekly hours for every assignment.");
                    continue;
                }

                // Where the block may be placed is what all its member classes can do: no earlier
                // than the latest shift floor among them, no later than the earliest day end.
                var window = new ClassDayWindow(
                    groupedClassSubjects.Max(classSubject => windows.For(classSubject.Class).FirstPeriod),
                    groupedClassSubjects.Min(classSubject => windows.For(classSubject.Class).EndPeriodExclusive));

                int blockLength = Math.Max(
                    1, groupedClassSubjects.Max(classSubject => classSubject.Subject.MinConsecutiveHours));

                int remainingHours = requiredHours;
                int sequence = 1;

                while (remainingHours > 0)
                {
                    // The last run takes whatever is left, so an odd weekly total still fits a
                    // subject that asks for doubles.
                    int length = Math.Min(remainingHours, blockLength);
                    blocks.Add(new ScheduleBlock(groupedClassSubjects, length, sequence++, window));
                    remainingHours -= length;
                }
            }

            return errors.Count > 0 ? new List<ScheduleBlock>() : blocks;
        }

        private static string GetSchedulingKey(ClassSubject classSubject)
        {
            return string.IsNullOrWhiteSpace(classSubject.SynchronizedScheduleGroupId)
                ? $"ClassSubject:{classSubject.Id}"
                : $"Synchronized:{classSubject.SynchronizedScheduleGroupId}";
        }
    }
}
