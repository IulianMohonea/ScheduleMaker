using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// Chops the weekly hours of every assignment into the consecutive runs the solver places. One
    /// assignment, one set of blocks: nothing ties two assignments together any more.
    /// </summary>
    /// <remarks>
    /// This used to group assignments by <c>SynchronizedScheduleGroupId</c> into blocks placed as
    /// one — the grade-wide language hour — while <c>ParallelGroupId</c> and
    /// <c>SharedLessonGroupId</c> were honoured by the model as occupancy exemptions. All three were
    /// retired together: every lesson is now an ordinary lesson that takes one class cell, one
    /// teacher hour and one room, and the labels the import used to derive are neither written nor
    /// read (ORTOOLS_ALGORITHM § 3.2).
    /// </remarks>
    internal static class ScheduleBlockFactory
    {
        /// <summary>
        /// The blocks for these assignments. <paramref name="errors"/> is kept for the caller's
        /// sake and is always empty: with no grouping there is nothing a catalog can disagree about.
        /// </summary>
        public static List<ScheduleBlock> Build(
            IEnumerable<ClassSubject> classSubjects, ClassDayWindows windows, out List<string> errors)
        {
            errors = new List<string>();
            var blocks = new List<ScheduleBlock>();

            foreach (var classSubject in classSubjects
                .OrderBy(classSubject => classSubject.ClassId)
                .ThenBy(classSubject => classSubject.SubjectId)
                .ThenBy(classSubject => classSubject.Id))
            {
                var members = new List<ClassSubject> { classSubject };
                var window = windows.For(classSubject.Class);
                int blockLength = Math.Max(1, classSubject.Subject.MinConsecutiveHours);

                int remainingHours = classSubject.NumberOfHoursPerWeek;
                int sequence = 1;

                while (remainingHours > 0)
                {
                    // The last run takes whatever is left, so an odd weekly total still fits a
                    // subject that asks for doubles.
                    int length = Math.Min(remainingHours, blockLength);
                    blocks.Add(new ScheduleBlock(members, length, sequence++, window));
                    remainingHours -= length;
                }
            }

            return blocks;
        }
    }
}
