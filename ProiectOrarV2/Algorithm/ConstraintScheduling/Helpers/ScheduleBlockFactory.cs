using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class ScheduleBlockFactory
    {
        public List<ScheduleBlock> BuildBlocks(IEnumerable<ClassSubject> classSubjects)
        {
            var blocks = new List<ScheduleBlock>();

            foreach (var group in classSubjects.GroupBy(GetSchedulingKey))
            {
                var groupedClassSubjects = group
                    .OrderBy(classSubject => classSubject.ClassId)
                    .ThenBy(classSubject => classSubject.SubjectId)
                    .ToList();

                int requiredHours = groupedClassSubjects[0].NumberOfHoursPerWeek;
                if (groupedClassSubjects.Any(classSubject => classSubject.NumberOfHoursPerWeek != requiredHours))
                {
                    throw new InvalidOperationException($"Synchronized group '{group.Key}' must use the same weekly hours for every assignment.");
                }

                int remainingHours = requiredHours;
                int blockLength = Math.Max(1, groupedClassSubjects.Max(classSubject => classSubject.Subject.MinConsecutiveHours));
                int sequence = 1;

                while (remainingHours > 0)
                {
                    int length = remainingHours >= blockLength ? blockLength : remainingHours;
                    blocks.Add(new ScheduleBlock(groupedClassSubjects, length, sequence++));
                    remainingHours -= length;
                }
            }

            return blocks;
        }

        private static string GetSchedulingKey(ClassSubject classSubject)
        {
            return string.IsNullOrWhiteSpace(classSubject.SynchronizedScheduleGroupId)
                ? $"ClassSubject:{classSubject.Id}"
                : $"Synchronized:{classSubject.SynchronizedScheduleGroupId}";
        }
    }
}
