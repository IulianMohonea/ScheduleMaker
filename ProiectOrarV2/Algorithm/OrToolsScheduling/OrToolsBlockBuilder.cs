using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// Produces the consecutive-run blocks the CP-SAT model places. This reuses the
    /// legacy <see cref="ScheduleBlockFactory"/> so blocking is identical to the
    /// early-first engine: assignments are grouped only by SynchronizedScheduleGroupId
    /// (language splits taught at the same time) and each group is split into runs of
    /// length max(MinConsecutiveHours).
    ///
    /// ParallelGroupId (team-teaching splits with possibly unequal hours) and
    /// SharedLessonGroupId are deliberately NOT merged here — they are handled in the
    /// model as per-class occupancy "units" so a co-taught cell counts once.
    /// </summary>
    internal static class OrToolsBlockBuilder
    {
        public static List<OrToolsBlock> Build(List<ClassSubject> classSubjects, SchoolSettings settings, out List<string> errors)
        {
            errors = new List<string>();
            var blocks = new List<OrToolsBlock>();

            try
            {
                var factory = new ScheduleBlockFactory();
                foreach (var block in factory.BuildBlocks(classSubjects))
                {
                    // The tightest member's scheduling window bounds where the block may be placed.
                    int maxPeriodExclusive = block.ClassSubjects.Min(classSubject => settings.GetScheduleWindowPeriods(classSubject.Class));
                    blocks.Add(new OrToolsBlock(block.ClassSubjects, block.Length, block.Sequence, maxPeriodExclusive));
                }
            }
            catch (InvalidOperationException exception)
            {
                // Raised when a synchronized group mixes weekly-hour counts.
                errors.Add(exception.Message);
            }

            return blocks;
        }
    }
}
