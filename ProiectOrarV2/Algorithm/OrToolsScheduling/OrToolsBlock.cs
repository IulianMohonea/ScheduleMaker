using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// One atomic placement unit for the CP-SAT model: a run of <see cref="Length"/>
    /// consecutive periods that must be placed together on a single day. A block may
    /// carry several <see cref="ClassSubject"/>s when they are co-placed at the same
    /// time (language splits sharing a ParallelGroupId, combined lessons sharing a
    /// SharedLessonGroupId, or assignments sharing a SynchronizedScheduleGroupId). Every
    /// member is taught in every covered cell of the block.
    /// </summary>
    internal sealed class OrToolsBlock
    {
        private readonly Dictionary<int, string?> _parallelKeyByClass = new Dictionary<int, string?>();

        public OrToolsBlock(IReadOnlyList<ClassSubject> classSubjects, int length, int sequence, int maxPeriodExclusive)
        {
            ClassSubjects = classSubjects;
            Length = length;
            Sequence = sequence;
            ClassIds = classSubjects.Select(classSubject => classSubject.ClassId).Distinct().ToArray();
            TeacherIds = classSubjects.Select(classSubject => classSubject.TeacherId).Distinct().ToArray();
            MaxPeriodExclusive = maxPeriodExclusive;

            foreach (var classSubject in classSubjects)
            {
                string? parallelKey = string.IsNullOrWhiteSpace(classSubject.ParallelGroupId)
                    ? null
                    : classSubject.ParallelGroupId;

                if (!_parallelKeyByClass.TryGetValue(classSubject.ClassId, out var existing))
                {
                    _parallelKeyByClass[classSubject.ClassId] = parallelKey;
                }
                else if (existing == null && parallelKey != null)
                {
                    _parallelKeyByClass[classSubject.ClassId] = parallelKey;
                }
            }
        }

        public IReadOnlyList<ClassSubject> ClassSubjects { get; }

        public int Length { get; }

        public int Sequence { get; }

        // Distinct classes this block occupies (one timetable cell each per covered period).
        public int[] ClassIds { get; }

        // Distinct teachers this block keeps busy (one each per covered period).
        public int[] TeacherIds { get; }

        // A placement's covered periods must all be < this value: the tightest scheduling window
        // among the member classes, which is the school day unless a class set its own daily limit.
        public int MaxPeriodExclusive { get; }

        /// <summary>
        /// The ParallelGroupId of this block's lesson for the given class, or null when the
        /// lesson is not part of a parallel (co-teaching) group. Cells sharing a parallel
        /// key count as a single class timetable hour.
        /// </summary>
        public string? ParallelKeyForClass(int classId)
        {
            return _parallelKeyByClass.TryGetValue(classId, out var key) ? key : null;
        }
    }
}
