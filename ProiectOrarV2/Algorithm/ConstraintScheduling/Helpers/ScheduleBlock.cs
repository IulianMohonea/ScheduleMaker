using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    /// <summary>
    /// Represents one placement unit in the search. A block can be one lesson or multiple consecutive lessons.
    /// </summary>
    internal class ScheduleBlock
    {
        public ScheduleBlock(ClassSubject classSubject, int length, int sequence)
            : this(new[] { classSubject }, length, sequence)
        {
        }

        public ScheduleBlock(IReadOnlyList<ClassSubject> classSubjects, int length, int sequence)
        {
            if (classSubjects.Count == 0)
            {
                throw new ArgumentException("A schedule block needs at least one class-subject assignment.", nameof(classSubjects));
            }

            ClassSubjects = classSubjects;
            ClassSubject = classSubjects[0];
            Length = length;
            Sequence = sequence;
        }

        public IReadOnlyList<ClassSubject> ClassSubjects { get; }
        public ClassSubject ClassSubject { get; }
        public int Length { get; }
        public int Sequence { get; }

        public int ClassId => ClassSubject.ClassId;
        public int TeacherId => ClassSubject.TeacherId;
        public int RequiredHoursPerWeek => ClassSubject.NumberOfHoursPerWeek;
        public Subject Subject => ClassSubject.Subject;
        public Class Class => ClassSubject.Class;
    }
}
