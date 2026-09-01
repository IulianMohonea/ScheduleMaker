using ProiectOrarV2.Algorithm.ConstraintScheduling.Randomization;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers
{
    internal class ScheduleSearch
    {
        private const int MaximumVisitedStates = 10000000;
        private readonly SchedulingGrid _grid;
        private readonly Func<ClassSubject, string> _classroomResolver;
        private readonly ScheduleSearchRandomizer _randomizer;
        private readonly List<string> _failureReasons = new List<string>();
        private List<TimeSlot> _lastPartialSchedule = new List<TimeSlot>();
        private List<ClassSubject> _trackedClassSubjects = new List<ClassSubject>();
        private int _visitedStates;
        private bool _searchBudgetExceeded;
        private bool _addedSearchBudgetDetails;

        public ScheduleSearch(
            Func<ClassSubject, string> classroomResolver,
            ScheduleSearchRandomizer randomizer,
            SchoolSettings settings)
        {
            _classroomResolver = classroomResolver;
            _randomizer = randomizer;
            _grid = new SchedulingGrid(settings);
        }

        public IReadOnlyList<string> FailureReasons => _failureReasons;
        public bool SearchBudgetExceeded => _searchBudgetExceeded;

        public bool TryPlaceAllBlocks(List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            _failureReasons.Clear();
            return CollectSchedules(blocks, context, 1).Count > 0;
        }

        public List<List<TimeSlot>> CollectSchedules(List<ScheduleBlock> blocks, SchedulePlacementContext context, int maximumSchedules)
        {
            _failureReasons.Clear();
            _visitedStates = 0;
            _searchBudgetExceeded = false;
            _addedSearchBudgetDetails = false;
            _lastPartialSchedule.Clear();

            var schedules = new List<List<TimeSlot>>();
            var scheduleFingerprints = new HashSet<string>();
            if (maximumSchedules <= 0)
            {
                return schedules;
            }

            var trackedClassSubjects = blocks
                .SelectMany(block => block.ClassSubjects)
                .DistinctBy(classSubject => classSubject.Id)
                .ToList();
            _trackedClassSubjects = trackedClassSubjects;

            TryPlaceRemainingBlocks(
                blocks.ToList(),
                context,
                trackedClassSubjects,
                maximumSchedules,
                schedules,
                scheduleFingerprints);
            if (schedules.Count == 0 && _lastPartialSchedule.Count > 0 && (_searchBudgetExceeded || !_randomizer.Enabled))
            {
                DumpLastPartialSchedule();
            }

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
            if (ExceededSearchBudget())
            {
                CaptureLastPartialSchedule(context);
                return false;
            }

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
                    Console.WriteLine($"Found complete schedule candidate #{schedules.Count} after {_visitedStates} checked placement state(s).");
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
                CaptureLastPartialSchedule(context);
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
                        group.First().ClassSubjects,
                        group.Sum(block => block.Length)));

            return TryPlaceNextClassCell(classBlocks.First().Class, remainingHoursByClassSubject, context, onClassPlaced);
        }

        private bool TryPlaceNextClassCell(
            Class classEntity,
            Dictionary<int, ClassSubjectState> remainingHoursByClassSubject,
            SchedulePlacementContext context,
            Func<bool> onClassPlaced)
        {
            if (ExceededSearchBudget())
            {
                CaptureLastPartialSchedule(context);
                AddRemainingFailureReasons(classEntity, remainingHoursByClassSubject.Values);
                return false;
            }

            if (remainingHoursByClassSubject.Values.All(state => state.RemainingHours == 0))
            {
                return onClassPlaced();
            }

            var nextCell = context.GetNextClassCell(classEntity.Id);
            if (nextCell == null)
            {
                return false;
            }

            foreach (var state in GetCandidateSubjects(remainingHoursByClassSubject.Values, context, nextCell.Value))
            {
                int blockLength = GetBlockLength(state);
                var block = new ScheduleBlock(state.ClassSubjects, blockLength, state.RemainingHours);
                var placement = new SchedulePlacement(block, nextCell.Value.Day, nextCell.Value.Hour);

                if (!context.CanPlace(placement))
                {
                    continue;
                }

                var addedSlots = context.Place(placement, _classroomResolver);
                state.RemainingHours -= blockLength;

                if (TryPlaceNextClassCell(classEntity, remainingHoursByClassSubject, context, onClassPlaced))
                {
                    return true;
                }

                state.RemainingHours += blockLength;
                context.Undo(placement, addedSlots);
            }

            CaptureLastPartialSchedule(context);
            return false;
        }

        private void CaptureLastPartialSchedule(SchedulePlacementContext context)
        {
            if (context.TimeSlots.Count >= _lastPartialSchedule.Count)
            {
                _lastPartialSchedule = context.TimeSlots.ToList();
            }
        }

        private void DumpLastPartialSchedule()
        {
            Console.WriteLine();
            Console.WriteLine("=== LAST PARTIAL SCHEDULE DEBUG DUMP ===");
            Console.WriteLine($"Placed slots: {_lastPartialSchedule.Count}");
            Console.WriteLine($"Checked placement states: {_visitedStates}");
            DumpMissingRequirements();

            foreach (var group in _lastPartialSchedule
                .OrderBy(timeSlot => timeSlot.Class.Name)
                .ThenBy(timeSlot => timeSlot.Day)
                .ThenBy(timeSlot => timeSlot.Hour)
                .ThenBy(timeSlot => timeSlot.ClassSubject.Subject.Name)
                .GroupBy(timeSlot => timeSlot.Class.Name))
            {
                Console.WriteLine($"Class {group.Key}");
                foreach (var slot in group)
                {
                    Console.WriteLine($"  {slot.Day} H{slot.Hour}: {slot.ClassSubject.Subject.Name} | {slot.ClassSubject.Teacher.Name} | {slot.Classroom}");
                }
            }

            Console.WriteLine("=== END LAST PARTIAL SCHEDULE DEBUG DUMP ===");
            Console.WriteLine();
        }

        private void DumpMissingRequirements()
        {
            var scheduledHoursByClassSubject = _lastPartialSchedule
                .GroupBy(timeSlot => timeSlot.ClassSubjectId)
                .ToDictionary(group => group.Key, group => group.Count());

            var missingRequirements = _trackedClassSubjects
                .Select(classSubject => new
                {
                    ClassSubject = classSubject,
                    Scheduled = scheduledHoursByClassSubject.TryGetValue(classSubject.Id, out int scheduled) ? scheduled : 0
                })
                .Where(item => item.Scheduled < item.ClassSubject.NumberOfHoursPerWeek)
                .OrderBy(item => item.ClassSubject.Class.Name)
                .ThenBy(item => item.ClassSubject.Subject.Name)
                .ThenBy(item => item.ClassSubject.Teacher.Name)
                .ToList();

            Console.WriteLine($"Missing requirements in this partial schedule: {missingRequirements.Count}");
            foreach (var item in missingRequirements.Take(80))
            {
                var classSubject = item.ClassSubject;
                int missing = classSubject.NumberOfHoursPerWeek - item.Scheduled;
                Console.WriteLine($"  {classSubject.Class.Name}: {classSubject.Subject.Name} | {classSubject.Teacher.Name} | scheduled {item.Scheduled}/{classSubject.NumberOfHoursPerWeek}, missing {missing}");
            }

            if (missingRequirements.Count > 80)
            {
                Console.WriteLine($"  ... {missingRequirements.Count - 80} more missing requirement(s)");
            }
        }

        private IEnumerable<ClassSubjectState> GetCandidateSubjects(
            IEnumerable<ClassSubjectState> states,
            SchedulePlacementContext context,
            (DayOfWeek Day, int Hour) nextCell)
        {
            var candidateGroups = states
                .Where(state => state.RemainingHours > 0)
                .GroupBy(GetCandidatePriority)
                .OrderByDescending(group => group.Key.HasTeacherRestrictions)
                .ThenByDescending(group => group.Key.SynchronizedAssignmentCount)
                .ThenByDescending(group => group.Key.RestrictionCount)
                .ThenByDescending(group => group.Key.UnavailableDayCount)
                .ThenByDescending(group => group.Key.UnavailableHourCount)
                .ThenByDescending(group => group.Key.MinimumConsecutiveHours)
                .ThenByDescending(group => group.Key.RemainingHours);

            foreach (var group in candidateGroups)
            {
                var candidates = _randomizer.Enabled
                    ? _randomizer.ShuffleWithinPriority(group, state => GetPlacementQualityScore(state, context, nextCell))
                    : group
                        .OrderBy(state => GetPlacementQualityScore(state, context, nextCell))
                        .ThenBy(state => state.ClassSubject.SubjectId);

                foreach (var candidate in candidates)
                {
                    yield return candidate;
                }
            }
        }

        private int GetPlacementQualityScore(
            ClassSubjectState state,
            SchedulePlacementContext context,
            (DayOfWeek Day, int Hour) nextCell)
        {
            int blockLength = GetBlockLength(state);
            var hours = Enumerable.Range(nextCell.Hour, blockLength);
            int teacherHoleDelta = context.GetTeacherHoleDelta(state.ClassSubject, nextCell.Day, hours);

            return teacherHoleDelta * 1000;
        }

        private static CandidatePriority GetCandidatePriority(ClassSubjectState state)
        {
            var teacher = state.ClassSubject.Teacher;
            return new CandidatePriority(
                HasTeacherRestrictions(state.ClassSubject),
                state.ClassSubjects.Count,
                teacher.Restrictions.Count,
                teacher.UnavailableDays.Count,
                teacher.UnavailableHours.Count,
                state.ClassSubject.Subject.MinConsecutiveHours,
                state.RemainingHours);
        }

        private static bool HasTeacherRestrictions(ClassSubject classSubject)
        {
            var teacher = classSubject.Teacher;
            return teacher.Restrictions.Count > 0 ||
                teacher.UnavailableDays.Count > 0 ||
                teacher.UnavailableHours.Count > 0;
        }

        private int GetBlockLength(ClassSubjectState state)
        {
            int minimumLength = Math.Max(1, state.ClassSubject.Subject.MinConsecutiveHours);
            return state.RemainingHours >= minimumLength ? minimumLength : state.RemainingHours;
        }

        private bool TryPlaceRemainingBlocks(
            List<ScheduleBlock> remainingBlocks,
            SchedulePlacementContext context,
            List<ClassSubject> trackedClassSubjects,
            int maximumSchedules,
            List<List<TimeSlot>> schedules,
            HashSet<string> scheduleFingerprints)
        {
            if (ExceededSearchBudget())
            {
                CaptureLastPartialSchedule(context);
                return false;
            }

            if (schedules.Count >= maximumSchedules)
            {
                return true;
            }

            if (remainingBlocks.Count == 0)
            {
                string fingerprint = BuildScheduleFingerprint(context.TimeSlots);
                if (scheduleFingerprints.Add(fingerprint))
                {
                    schedules.Add(context.TimeSlots.ToList());
                    Console.WriteLine($"Found complete schedule candidate #{schedules.Count} after {_visitedStates} checked placement state(s).");
                }

                return schedules.Count >= maximumSchedules;
            }

            var nextOption = SelectMostConstrainedBlock(remainingBlocks, context);
            if (nextOption == null)
            {
                CaptureLastPartialSchedule(context);
                return false;
            }

            var nextBlock = nextOption.Block;
            var nextRemainingBlocks = remainingBlocks
                .Where(block => !ReferenceEquals(block, nextBlock))
                .ToList();

            var validPlacements = OrderPlacements(nextOption.ValidPlacements).ToList();
            if (validPlacements.Count == 0)
            {
                CaptureLastPartialSchedule(context);
                AddFailureReason(nextBlock);
                return false;
            }

            foreach (var placement in validPlacements)
            {
                var addedSlots = context.Place(placement, _classroomResolver);

                if (TryPlaceRemainingBlocks(
                    nextRemainingBlocks,
                    context,
                    trackedClassSubjects,
                    maximumSchedules,
                    schedules,
                    scheduleFingerprints))
                {
                    return true;
                }

                context.Undo(placement, addedSlots);
            }

            return false;
        }

        private BlockPlacementOptions? SelectMostConstrainedBlock(List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            var options = blocks
                .Select(block => new
                {
                    Block = block,
                    ValidPlacements = GetValidPlacements(block, context).ToList()
                })
                .Select(item => new BlockPlacementOptions(item.Block, item.ValidPlacements))
                .ToList();

            var impossibleOption = options.FirstOrDefault(item => item.ValidPlacements.Count == 0);
            if (impossibleOption != null)
            {
                AddFailureReason(impossibleOption.Block);
                return null;
            }

            return options
                .OrderBy(item => item.ValidPlacementCount)
                .ThenByDescending(item => item.Block.Length)
                .ThenByDescending(item => item.Block.ClassSubjects.Count)
                .ThenByDescending(item => item.Block.RequiredHoursPerWeek)
                .ThenBy(item => item.FirstPlacementScore)
                .ThenBy(item => item.Block.ClassId)
                .ThenBy(item => item.Block.ClassSubject.SubjectId)
                .ThenBy(item => item.Block.Sequence)
                .First();
        }

        private IEnumerable<SchedulePlacement> GetValidPlacements(ScheduleBlock block, SchedulePlacementContext context)
        {
            return _grid
                .GetEarlyFirstPlacements(block)
                .Where(context.CanPlace)
                .OrderBy(SchedulingGrid.GetPlacementScore);
        }

        private IEnumerable<SchedulePlacement> OrderPlacements(IReadOnlyList<SchedulePlacement> placements)
        {
            return _randomizer.Enabled
                ? _randomizer.ShuffleWithinPriority(placements, SchedulingGrid.GetPlacementScore)
                : placements.OrderBy(SchedulingGrid.GetPlacementScore).ToList();
        }

        private void AddFailureReason(ScheduleBlock block)
        {
            string reason = $"Could not place {block.Length} hour(s) for {block.Class.Name} - {block.Subject.Name} with {block.ClassSubject.Teacher.Name}.";

            if (!_failureReasons.Contains(reason))
            {
                _failureReasons.Add(reason);
            }
        }

        private void AddRemainingFailureReasons(Class classEntity, IEnumerable<ClassSubjectState> remainingStates)
        {
            if (_addedSearchBudgetDetails)
            {
                return;
            }

            _addedSearchBudgetDetails = true;

            var remainingItems = remainingStates
                .Where(state => state.RemainingHours > 0)
                .OrderByDescending(state => state.RemainingHours)
                .ThenBy(state => state.ClassSubject.Teacher.Name)
                .ThenBy(state => state.ClassSubject.Subject.Name)
                .Take(10)
                .ToList();

            if (remainingItems.Count == 0)
            {
                return;
            }

            string header = $"Generation stopped while scheduling {classEntity.Name}. Largest remaining teacher/subject/class requirements:";
            if (!_failureReasons.Contains(header))
            {
                _failureReasons.Add(header);
            }

            foreach (var state in remainingItems)
            {
                var classSubject = state.ClassSubject;
                string reason =
                    $"  {classSubject.Teacher.Name} - {classSubject.Subject.Name} - {classSubject.Class.Name}: {state.RemainingHours} hour(s) remaining.";

                if (!_failureReasons.Contains(reason))
                {
                    _failureReasons.Add(reason);
                }
            }
        }

        private bool ExceededSearchBudget()
        {
            if (_searchBudgetExceeded)
            {
                return true;
            }

            _visitedStates++;
            if (_visitedStates <= MaximumVisitedStates)
            {
                return false;
            }

            _searchBudgetExceeded = true;
            string reason = $"Schedule generation stopped after checking {MaximumVisitedStates} placement states. The active restrictions are likely too tight or require a different placement strategy.";

            if (!_failureReasons.Contains(reason))
            {
                _failureReasons.Add(reason);
            }

            return true;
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
                : this(new[] { classSubject }, remainingHours)
            {
            }

            public ClassSubjectState(IReadOnlyList<ClassSubject> classSubjects, int remainingHours)
            {
                ClassSubjects = classSubjects;
                ClassSubject = classSubjects[0];
                RemainingHours = remainingHours;
            }

            public IReadOnlyList<ClassSubject> ClassSubjects { get; }
            public ClassSubject ClassSubject { get; }
            public int RemainingHours { get; set; }
        }

        private class BlockPlacementOptions
        {
            public BlockPlacementOptions(ScheduleBlock block, IReadOnlyList<SchedulePlacement> validPlacements)
            {
                Block = block;
                ValidPlacements = validPlacements;
                ValidPlacementCount = validPlacements.Count;
                FirstPlacementScore = validPlacements
                    .Select(SchedulingGrid.GetPlacementScore)
                    .DefaultIfEmpty(int.MaxValue)
                    .Min();
            }

            public ScheduleBlock Block { get; }
            public IReadOnlyList<SchedulePlacement> ValidPlacements { get; }
            public int ValidPlacementCount { get; }
            public int FirstPlacementScore { get; }
        }

        private readonly record struct CandidatePriority(
            bool HasTeacherRestrictions,
            int SynchronizedAssignmentCount,
            int RestrictionCount,
            int UnavailableDayCount,
            int UnavailableHourCount,
            int MinimumConsecutiveHours,
            int RemainingHours);
    }
}
