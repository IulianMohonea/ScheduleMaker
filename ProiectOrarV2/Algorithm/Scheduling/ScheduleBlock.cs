using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// One atomic placement unit for the CP-SAT model: a run of <see cref="Length"/> consecutive
    /// periods placed together on a single day. A block may carry several
    /// <see cref="ClassSubject"/>s when they must be taught at the same time — assignments sharing a
    /// <see cref="ClassSubject.SynchronizedScheduleGroupId"/>, which is how the import marks the
    /// language groups of a grade. Every member is taught in every covered cell of the block.
    /// </summary>
    /// <remarks>
    /// This used to be two types: a <c>ScheduleBlock</c> the legacy early-first search consumed and
    /// an <c>OrToolsBlock</c> the model builder converted it into. With one engine left there is one
    /// block, and the window bound and the grouping keys the model needs live on it directly.
    /// </remarks>
    internal sealed class ScheduleBlock
    {
        private readonly Dictionary<int, string?> _parallelKeyByClass = new Dictionary<int, string?>();
        private readonly Dictionary<int, string?> _sharedKeyByTeacher = new Dictionary<int, string?>();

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

            foreach (int classId in ClassIds)
            {
                _parallelKeyByClass[classId] = SingleGroupId(
                    classSubjects
                        .Where(classSubject => classSubject.ClassId == classId)
                        .Select(classSubject => classSubject.ParallelGroupId));
            }

            foreach (int teacherId in TeacherIds)
            {
                _sharedKeyByTeacher[teacherId] = SingleGroupId(
                    classSubjects
                        .Where(classSubject => classSubject.TeacherId == teacherId)
                        .Select(classSubject => classSubject.SharedLessonGroupId));
            }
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

        /// <summary>
        /// The <see cref="ClassSubject.ParallelGroupId"/> this block's lesson has for the given
        /// class, or null when it is not part of a parallel (split-group) lesson. Cells sharing a
        /// parallel key count as a single class timetable hour — the same exemption
        /// <c>Schedule.GetConflicts</c> makes for a class booked twice in one cell.
        /// </summary>
        public string? ParallelKeyForClass(int classId)
        {
            return _parallelKeyByClass.TryGetValue(classId, out var key) ? key : null;
        }

        /// <summary>
        /// The <see cref="ClassSubject.SharedLessonGroupId"/> this block's lesson has for the given
        /// teacher, or null when it is not part of a combined lesson. Cells sharing a shared key are
        /// one lesson for that teacher — the exemption <c>Schedule.GetConflicts</c> makes for a
        /// teacher booked twice at one clock hour.
        /// </summary>
        public string? SharedKeyForTeacher(int teacherId)
        {
            return _sharedKeyByTeacher.TryGetValue(teacherId, out var key) ? key : null;
        }

        // The one group id shared by every candidate, or null when they disagree or name none. A
        // block whose members disagree gets no exemption, which is the safe direction: they are then
        // counted separately, exactly as two unrelated lessons would be.
        private static string? SingleGroupId(IEnumerable<string?> groupIds)
        {
            var distinct = groupIds
                .Select(groupId => string.IsNullOrWhiteSpace(groupId) ? null : groupId)
                .Distinct()
                .ToList();

            return distinct.Count == 1 ? distinct[0] : null;
        }
    }
}
