using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class ScheduleBlockFactory
    {
        public List<ScheduleBlock> BuildBlocks(IEnumerable<ClassSubject> classSubjects)
        {
            var blocks = new List<ScheduleBlock>();

            foreach (var classSubject in classSubjects)
            {
                int remainingHours = classSubject.NumberOfHoursPerWeek;
                int blockLength = Math.Max(1, classSubject.Subject.MinConsecutiveHours);
                int sequence = 1;

                while (remainingHours > 0)
                {
                    int length = remainingHours >= blockLength ? blockLength : remainingHours;
                    blocks.Add(new ScheduleBlock(classSubject, length, sequence++));
                    remainingHours -= length;
                }
            }

            return blocks;
        }
    }
}
