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
            return CollectSchedules(blocks, context, 1).Count > 0;
        }

        public List<List<TimeSlot>> CollectSchedules(List<ScheduleBlock> blocks, SchedulePlacementContext context, int maximumSchedules)
        {
            _failureReasons.Clear();

            var schedules = new List<List<TimeSlot>>();
            var scheduleFingerprints = new HashSet<string>();
            if (maximumSchedules <= 0)
            {
                return schedules;
            }

            var classGroups = blocks
                .GroupBy(block => block.ClassId)
                .OrderByDescending(group => group.Sum(block => block.Length))
                .ThenBy(group => group.First().Class.Name)
                .Select(group => group.ToList())
                .ToList();

            var trackedClassSubjects = blocks
                .Select(block => block.ClassSubject)
                .DistinctBy(classSubject => classSubject.Id)
                .ToList();

            TryPlaceClassGroup(classGroups, 0, context, trackedClassSubjects, maximumSchedules, schedules, scheduleFingerprints);
            return schedules;
        }

        private bool TryPlaceClassGroup(
            List<List<ScheduleBlock>> classGroups,
            int classGroupIndex,
            SchedulePlacementContext context,
            List<ClassSubject> trackedClassSubjects,
            int maximumSchedules,
            List<List<TimeSlot>> schedules,
            HashSet<string> scheduleFingerprints)
        {
            if (schedules.Count >= maximumSchedules)
            {
                return true;
            }

            if (classGroupIndex >= classGroups.Count)
            {
                string fingerprint = BuildScheduleFingerprint(context.TimeSlots);
                if (scheduleFingerprints.Add(fingerprint))
                {
                    schedules.Add(context.TimeSlots.ToList());
                }

                return schedules.Count >= maximumSchedules;
            }

            var classGroup = classGroups[classGroupIndex];
            var checkpoint = context.CreateCheckpoint(trackedClassSubjects);

            bool foundAnyPlacement = false;
            bool reachedLimit = TryPlaceClassBlocks(
                classGroup,
                context,
                () =>
                {
                    foundAnyPlacement = true;
                    return TryPlaceClassGroup(
                        classGroups,
                        classGroupIndex + 1,
                        context,
                        trackedClassSubjects,
                        maximumSchedules,
                        schedules,
                        scheduleFingerprints);
                });

            if (!foundAnyPlacement)
            {
                AddFailureReason(classGroup.First());
                context.Restore(checkpoint, trackedClassSubjects);
                return false;
            }

            context.Restore(checkpoint, trackedClassSubjects);
            return reachedLimit;
        }

        private bool TryPlaceClassBlocks(List<ScheduleBlock> classBlocks, SchedulePlacementContext context)
        {
            return TryPlaceClassBlocks(classBlocks, context, () => true);
        }

        private bool TryPlaceClassBlocks(
            List<ScheduleBlock> classBlocks,
            SchedulePlacementContext context,
            Func<bool> onClassPlaced)
        {
            var remainingHoursByClassSubject = classBlocks
                .GroupBy(block => block.ClassSubject.Id)
                .ToDictionary(
                    group => group.Key,
                    group => new ClassSubjectState(
                        group.First().ClassSubject,
                        group.Sum(block => block.Length)));

            return TryPlaceNextClassCell(classBlocks.First().Class, remainingHoursByClassSubject, context, onClassPlaced);
        }

        private bool TryPlaceNextClassCell(
            Class classEntity,
            Dictionary<int, ClassSubjectState> remainingHoursByClassSubject,
            SchedulePlacementContext context,
            Func<bool> onClassPlaced)
        {
            var nextCell = context.GetNextClassCell(classEntity.Id);
            if (nextCell == null)
            {
                return remainingHoursByClassSubject.Values.All(state => state.RemainingHours == 0) && onClassPlaced();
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

                if (TryPlaceNextClassCell(classEntity, remainingHoursByClassSubject, context, onClassPlaced))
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

        private static string BuildScheduleFingerprint(IEnumerable<TimeSlot> timeSlots)
        {
            return string.Join(
                "|",
                timeSlots
                    .OrderBy(timeSlot => timeSlot.ClassId)
                    .ThenBy(timeSlot => timeSlot.Day)
                    .ThenBy(timeSlot => timeSlot.Hour)
                    .ThenBy(timeSlot => timeSlot.ClassSubjectId)
                    .Select(timeSlot => $"{timeSlot.ClassId}:{timeSlot.Day}:{timeSlot.Hour}:{timeSlot.ClassSubjectId}:{timeSlot.ClassSubject.TeacherId}:{timeSlot.Classroom}"));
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
