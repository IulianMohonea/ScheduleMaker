namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class ScheduleSearch
    {
        private readonly SchedulingGrid _grid = new SchedulingGrid();
        private readonly Func<ScheduleBlock, string> _classroomResolver;
        private readonly List<string> _failureReasons = new List<string>();

        public ScheduleSearch(Func<ScheduleBlock, string> classroomResolver)
        {
            _classroomResolver = classroomResolver;
        }

        public IReadOnlyList<string> FailureReasons => _failureReasons;

        public bool TryPlaceAllBlocks(List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            _failureReasons.Clear();
            return TryPlaceRemainingBlocks(blocks, context);
        }

        private bool TryPlaceRemainingBlocks(List<ScheduleBlock> remainingBlocks, SchedulePlacementContext context)
        {
            if (remainingBlocks.Count == 0)
            {
                return true;
            }

            var nextBlock = SelectMostConstrainedBlock(remainingBlocks, context);
            var nextRemainingBlocks = remainingBlocks
                .Where(block => !ReferenceEquals(block, nextBlock))
                .ToList();

            var validPlacements = GetValidPlacements(nextBlock, context).ToList();
            if (validPlacements.Count == 0)
            {
                AddFailureReason(nextBlock);
                return false;
            }

            foreach (var placement in validPlacements)
            {
                var addedSlots = context.Place(placement, _classroomResolver(nextBlock));

                if (TryPlaceRemainingBlocks(nextRemainingBlocks, context))
                {
                    return true;
                }

                context.Undo(placement, addedSlots);
            }

            return false;
        }

        private ScheduleBlock SelectMostConstrainedBlock(List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            return blocks
                .Select(block => new
                {
                    Block = block,
                    ValidPlacementCount = GetValidPlacements(block, context).Count(),
                    FirstPlacementScore = GetValidPlacements(block, context)
                        .Select(SchedulingGrid.GetPlacementScore)
                        .DefaultIfEmpty(int.MaxValue)
                        .Min()
                })
                .OrderBy(item => item.ValidPlacementCount)
                .ThenByDescending(item => item.Block.Length)
                .ThenByDescending(item => item.Block.RequiredHoursPerWeek)
                .ThenBy(item => item.FirstPlacementScore)
                .ThenBy(item => item.Block.ClassId)
                .ThenBy(item => item.Block.ClassSubject.SubjectId)
                .ThenBy(item => item.Block.Sequence)
                .Select(item => item.Block)
                .First();
        }

        private IEnumerable<SchedulePlacement> GetValidPlacements(ScheduleBlock block, SchedulePlacementContext context)
        {
            return _grid
                .GetEarlyFirstPlacements(block)
                .Where(context.CanPlace)
                .OrderBy(SchedulingGrid.GetPlacementScore);
        }

        private void AddFailureReason(ScheduleBlock block)
        {
            string reason = $"Could not place {block.Length} hour(s) for {block.Class.Name} - {block.Subject.Name} with {block.ClassSubject.Teacher.Name}.";

            if (!_failureReasons.Contains(reason))
            {
                _failureReasons.Add(reason);
            }
        }
    }
}
