using ProiectOrarV2.Algorithm.Models;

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
            return TryPlaceClassesInOrder(blocks, context);
        }

        private bool TryPlaceClassesInOrder(List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            var classGroups = blocks
                .GroupBy(block => block.ClassId)
                .OrderByDescending(group => group.Sum(block => block.Length))
                .ThenBy(group => group.First().Class.Name)
                .ToList();

            foreach (var classGroup in classGroups)
            {
                if (!TryPlaceClassBlocks(classGroup.ToList(), context))
                {
                    AddFailureReason(classGroup.First());
                    return false;
                }
            }

            return true;
        }

        private bool TryPlaceClassBlocks(List<ScheduleBlock> classBlocks, SchedulePlacementContext context)
        {
            var remainingHoursByClassSubject = classBlocks
                .GroupBy(block => block.ClassSubject.Id)
                .ToDictionary(
                    group => group.Key,
                    group => new ClassSubjectState(
                        group.First().ClassSubject,
                        group.Sum(block => block.Length)));

            return TryPlaceNextClassCell(classBlocks.First().Class, remainingHoursByClassSubject, context);
        }

        private bool TryPlaceNextClassCell(
            Class classEntity,
            Dictionary<int, ClassSubjectState> remainingHoursByClassSubject,
            SchedulePlacementContext context)
        {
            var nextCell = context.GetNextClassCell(classEntity.Id);
            if (nextCell == null)
            {
                return remainingHoursByClassSubject.Values.All(state => state.RemainingHours == 0);
            }

            foreach (var state in GetCandidateSubjects(remainingHoursByClassSubject.Values))
            {
                int blockLength = GetBlockLength(state);
                var block = new ScheduleBlock(state.ClassSubject, blockLength, state.RemainingHours);
                var placement = new SchedulePlacement(block, nextCell.Value.Day, nextCell.Value.Hour);

                if (!context.CanPlace(placement))
                {
                    continue;
                }

                var addedSlots = context.Place(placement, _classroomResolver(block));
                state.RemainingHours -= blockLength;

                if (TryPlaceNextClassCell(classEntity, remainingHoursByClassSubject, context))
                {
                    return true;
                }

                state.RemainingHours += blockLength;
                context.Undo(placement, addedSlots);
            }

            return false;
        }

        private IEnumerable<ClassSubjectState> GetCandidateSubjects(IEnumerable<ClassSubjectState> states)
        {
            return states
                .Where(state => state.RemainingHours > 0)
                .OrderByDescending(state => state.ClassSubject.Subject.MinConsecutiveHours)
                .ThenByDescending(state => state.RemainingHours)
                .ThenBy(state => state.ClassSubject.SubjectId);
        }

        private int GetBlockLength(ClassSubjectState state)
        {
            int minimumLength = Math.Max(1, state.ClassSubject.Subject.MinConsecutiveHours);
            return state.RemainingHours >= minimumLength ? minimumLength : state.RemainingHours;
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

        private class ClassSubjectState
        {
            public ClassSubjectState(ClassSubject classSubject, int remainingHours)
            {
                ClassSubject = classSubject;
                RemainingHours = remainingHours;
            }

            public ClassSubject ClassSubject { get; }
            public int RemainingHours { get; set; }
        }
    }
}
