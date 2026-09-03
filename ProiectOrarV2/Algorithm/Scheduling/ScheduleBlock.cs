using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// One atomic placement unit for the CP-SAT model: a run of <see cref="Length"/> consecutive
    /// periods of one assignment, placed together on a single day. <see cref="ClassSubjects"/> is a
    /// list of one — the shape is kept from the days when a synchronized language group was placed
    /// as a single block — and every member is taught in every covered cell.
    /// </summary>
    /// <remarks>
    /// This used to be two types: a <c>ScheduleBlock</c> the legacy early-first search consumed and
    /// an <c>OrToolsBlock</c> the model builder converted it into. With one engine left there is one
    /// block, and the window bound the model needs lives on it directly. The exemption keys it also
    /// carried (parallel group per class, combined lesson per teacher) went with the exemptions.
    /// </remarks>
    internal sealed class ScheduleBlock
    {
        public ScheduleBlock(
            IReadOnlyList<ClassSubject> classSubjects, int length, int sequence, ClassDayWindow window)
        {
            if (classSubjects.Count == 0)
            {
                throw new ArgumentException("A schedule block needs at least one class-subject assignment.", nameof(classSubjects));
            }

            ClassSubjects = classSubjects;
            Length = length;
            Sequence = sequence;
            Window = window;
            ClassIds = classSubjects.Select(classSubject => classSubject.ClassId).Distinct().ToArray();
            TeacherIds = classSubjects.Select(classSubject => classSubject.TeacherId).Distinct().ToArray();
        }

        public IReadOnlyList<ClassSubject> ClassSubjects { get; }

        /// <summary>Consecutive periods this block occupies, from its start period.</summary>
        public int Length { get; }

        /// <summary>Which run of the group's weekly hours this is (1-based), for names and ordering.</summary>
        public int Sequence { get; }

        /// <summary>Distinct classes this block occupies — one timetable cell each per covered period.</summary>
        public int[] ClassIds { get; }

        /// <summary>Distinct teachers this block keeps busy — one each per covered period.</summary>
        public int[] TeacherIds { get; }

        /// <summary>
        /// The periods a placement may cover: the <b>intersection</b> of its member classes' day
        /// windows — the latest shift floor among them, up to the earliest day end. For one class
        /// that is its own window (<see cref="Settings.SchoolSettings.GetDayWindow"/>, widened by any
        /// pin); for a block spanning two classes it is what both can do.
        /// </summary>
        public ClassDayWindow Window { get; }

        /// <summary>First period a placement of this block may start at.</summary>
        public int MinPeriodInclusive => Window.FirstPeriod;

        /// <summary>One past the last period a placement of this block may cover.</summary>
        public int MaxPeriodExclusive => Window.EndPeriodExclusive;
    }
}
