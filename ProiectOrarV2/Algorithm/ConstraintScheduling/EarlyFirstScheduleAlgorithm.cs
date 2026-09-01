using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Randomization;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling
{
    /// <summary>
    /// Builds complete schedules by trying the earliest valid time slots first.
    /// </summary>
    public class EarlyFirstScheduleAlgorithm : IScheduleAlgorithm
    {
        private readonly ScheduleBlockFactory _blockFactory = new ScheduleBlockFactory();
        private readonly SchoolSettings _settings = RuntimeSchoolSettings.Current;
        private readonly TeacherRestrictionHelper _teacherRestrictions = new TeacherRestrictionHelper(RuntimeSchoolSettings.Current);

        public Schedule Generate(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects)
        {
            return GenerateMany(classes, allClassSubjects, 1).FirstOrDefault() ?? new Schedule();
        }

        public List<Schedule> GenerateMany(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects, int maximumSchedules)
        {
            var selectedClasses = classes.ToList();
            var selectedClassIds = selectedClasses.Select(classEntity => classEntity.Id).ToHashSet();
            var selectedClassSubjects = allClassSubjects
                .Where(classSubject => selectedClassIds.Contains(classSubject.ClassId))
                .ToList();

            ResetScheduledHours(selectedClassSubjects);

            var restrictionCapacityConflicts = GetTeacherRestrictionCapacityConflicts(selectedClassSubjects);
            restrictionCapacityConflicts.AddRange(GetClassSubjectRestrictionCapacityConflicts(selectedClassSubjects));
            if (restrictionCapacityConflicts.Count > 0)
            {
                return new List<Schedule>
                {
                    BuildSchedule(
                        Array.Empty<TimeSlot>(),
                        selectedClassSubjects,
                        BuildDailyLoadPlan(selectedClasses, selectedClassSubjects),
                        restrictionCapacityConflicts,
                        false,
                        includeStructuralValidation: false)
                };
            }

            var dailyLoadPlan = BuildDailyLoadPlan(selectedClasses, selectedClassSubjects);
            var blocks = BuildScheduleBlocks(selectedClassSubjects);
            var prePlacementErrors = new List<string>();
            var searchFailures = new List<string>();
            var scheduledTimeSlots = maximumSchedules > 1
                ? CollectRandomizedScheduledTimeSlots(blocks, dailyLoadPlan, selectedClassSubjects, maximumSchedules, prePlacementErrors, searchFailures)
                : CollectScheduledTimeSlots(CreateSearch(useRandomization: false), blocks, CreatePlacementContext(dailyLoadPlan, selectedClassSubjects, prePlacementErrors), maximumSchedules);

            if (prePlacementErrors.Count > 0)
            {
                return new List<Schedule>
                {
                    BuildSchedule(Array.Empty<TimeSlot>(), selectedClassSubjects, dailyLoadPlan, prePlacementErrors, false)
                };
            }

            if (scheduledTimeSlots.Count == 0)
            {
                if (searchFailures.Count > 0)
                {
                    return new List<Schedule>
                    {
                        BuildSchedule(Array.Empty<TimeSlot>(), selectedClassSubjects, dailyLoadPlan, searchFailures, false)
                    };
                }

                var context = CreatePlacementContext(dailyLoadPlan, selectedClassSubjects, prePlacementErrors);
                var search = CreateSearch(useRandomization: false);
                CollectScheduledTimeSlots(search, blocks, context, 1);

                return new List<Schedule>
                {
                    BuildSchedule(context.TimeSlots, selectedClassSubjects, dailyLoadPlan, search.FailureReasons, false)
                };
            }

            return scheduledTimeSlots
                .Select(timeSlots => BuildSchedule(timeSlots, selectedClassSubjects, dailyLoadPlan, Array.Empty<string>(), true))
                .ToList();
        }

        public List<Schedule> GenerateBestMany(
            IEnumerable<Class> classes,
            IEnumerable<ClassSubject> allClassSubjects,
            int maximumSchedules,
            int candidatePoolSize)
        {
            if (maximumSchedules <= 0)
            {
                return new List<Schedule>();
            }

            var selectedClasses = classes.ToList();
            var selectedClassIds = selectedClasses.Select(classEntity => classEntity.Id).ToHashSet();
            var selectedClassSubjects = allClassSubjects
                .Where(classSubject => selectedClassIds.Contains(classSubject.ClassId))
                .ToList();

            ResetScheduledHours(selectedClassSubjects);

            var dailyLoadPlan = BuildDailyLoadPlan(selectedClasses, selectedClassSubjects);
            var restrictionCapacityConflicts = GetTeacherRestrictionCapacityConflicts(selectedClassSubjects);
            restrictionCapacityConflicts.AddRange(GetClassSubjectRestrictionCapacityConflicts(selectedClassSubjects));
            if (restrictionCapacityConflicts.Count > 0)
            {
                return new List<Schedule>
                {
                    BuildSchedule(
                        Array.Empty<TimeSlot>(),
                        selectedClassSubjects,
                        dailyLoadPlan,
                        restrictionCapacityConflicts,
                        false,
                        includeStructuralValidation: false)
                };
            }

            int resolvedCandidatePoolSize = Math.Max(maximumSchedules, candidatePoolSize);
            var blocks = BuildScheduleBlocks(selectedClassSubjects);
            var prePlacementErrors = new List<string>();
            var searchFailures = new List<string>();
            var scheduledTimeSlots = CollectBestRandomizedScheduledTimeSlots(
                blocks,
                dailyLoadPlan,
                selectedClassSubjects,
                maximumSchedules,
                resolvedCandidatePoolSize,
                prePlacementErrors,
                searchFailures);

            if (prePlacementErrors.Count > 0)
            {
                return new List<Schedule>
                {
                    BuildSchedule(Array.Empty<TimeSlot>(), selectedClassSubjects, dailyLoadPlan, prePlacementErrors, false)
                };
            }

            if (scheduledTimeSlots.Count == 0)
            {
                if (searchFailures.Count > 0)
                {
                    return new List<Schedule>
                    {
                        BuildSchedule(Array.Empty<TimeSlot>(), selectedClassSubjects, dailyLoadPlan, searchFailures, false)
                    };
                }

                var context = CreatePlacementContext(dailyLoadPlan, selectedClassSubjects, prePlacementErrors);
                var search = CreateSearch(useRandomization: false);
                CollectScheduledTimeSlots(search, blocks, context, 1);

                return new List<Schedule>
                {
                    BuildSchedule(context.TimeSlots, selectedClassSubjects, dailyLoadPlan, search.FailureReasons, false)
                };
            }

            return scheduledTimeSlots
                .Select(timeSlots => BuildSchedule(timeSlots, selectedClassSubjects, dailyLoadPlan, Array.Empty<string>(), true))
                .ToList();
        }

        private ClassDailyLoadPlan BuildDailyLoadPlan(List<Class> classes, List<ClassSubject> classSubjects)
        {
            return new ClassDailyLoadPlan(classes, classSubjects, _settings);
        }

        private List<ScheduleBlock> BuildScheduleBlocks(List<ClassSubject> classSubjects)
        {
            return _blockFactory.BuildBlocks(classSubjects);
        }

        private SchedulePlacementContext CreatePlacementContext(
            ClassDailyLoadPlan dailyLoadPlan,
            List<ClassSubject> classSubjects,
            List<string> prePlacementErrors)
        {
            return new SchedulePlacementContext(dailyLoadPlan, _teacherRestrictions);
        }

        private SchedulePlacementContext CreatePlacementContext(
            ClassDailyLoadPlan dailyLoadPlan,
            ScheduleSearchRandomizer randomizer,
            List<ClassSubject> classSubjects,
            List<string> prePlacementErrors)
        {
            return new SchedulePlacementContext(
                dailyLoadPlan,
                _teacherRestrictions,
                randomizer.ShuffleDays(ClassDailyLoadPlan.SchoolDays));
        }

        private ScheduleSearch CreateSearch(bool useRandomization)
        {
            return new ScheduleSearch(GetClassroom, new ScheduleSearchRandomizer(useRandomization), _settings);
        }

        private List<List<TimeSlot>> CollectScheduledTimeSlots(
            ScheduleSearch search,
            List<ScheduleBlock> blocks,
            SchedulePlacementContext context,
            int maximumSchedules)
        {
            return search.CollectSchedules(blocks, context, maximumSchedules);
        }

        private List<List<TimeSlot>> CollectRandomizedScheduledTimeSlots(
            List<ScheduleBlock> blocks,
            ClassDailyLoadPlan dailyLoadPlan,
            List<ClassSubject> classSubjects,
            int maximumSchedules,
            List<string> prePlacementErrors,
            List<string> searchFailures)
        {
            var schedules = new List<List<TimeSlot>>();
            var fingerprints = new HashSet<string>();
            int maximumAttempts = Math.Max(maximumSchedules * 8, maximumSchedules);

            for (int attempt = 0; attempt < maximumAttempts && schedules.Count < maximumSchedules; attempt++)
            {
                ResetScheduledHours(classSubjects);
                var randomizer = new ScheduleSearchRandomizer();
                var context = CreatePlacementContext(dailyLoadPlan, randomizer, classSubjects, prePlacementErrors);
                if (prePlacementErrors.Count > 0)
                {
                    return schedules;
                }

                var search = new ScheduleSearch(GetClassroom, randomizer, _settings);
                var attemptSchedules = CollectScheduledTimeSlots(search, blocks, context, 1);
                if (attemptSchedules.Count == 0 && search.SearchBudgetExceeded)
                {
                    searchFailures.AddRange(search.FailureReasons);
                    return schedules;
                }

                foreach (var schedule in attemptSchedules)
                {
                    if (fingerprints.Add(BuildScheduleFingerprint(schedule)))
                    {
                        schedules.Add(schedule);
                    }

                    if (schedules.Count >= maximumSchedules)
                    {
                        break;
                    }
                }
            }

            return schedules;
        }

        private List<List<TimeSlot>> CollectBestRandomizedScheduledTimeSlots(
            List<ScheduleBlock> blocks,
            ClassDailyLoadPlan dailyLoadPlan,
            List<ClassSubject> classSubjects,
            int maximumSchedules,
            int candidatePoolSize,
            List<string> prePlacementErrors,
            List<string> searchFailures)
        {
            var bestCandidates = new List<ScoredScheduleCandidate>();
            var fingerprints = new HashSet<string>();
            var grader = new ScheduleGrader();
            int maximumAttempts = Math.Max(candidatePoolSize * 2, maximumSchedules);
            int collectedCandidates = 0;

            for (int attempt = 0; attempt < maximumAttempts && collectedCandidates < candidatePoolSize; attempt++)
            {
                ResetScheduledHours(classSubjects);
                var randomizer = new ScheduleSearchRandomizer();
                var context = CreatePlacementContext(dailyLoadPlan, randomizer, classSubjects, prePlacementErrors);
                if (prePlacementErrors.Count > 0)
                {
                    return bestCandidates
                        .OrderBy(candidate => candidate.TotalScore)
                        .ThenBy(candidate => candidate.Sequence)
                        .Select(candidate => candidate.TimeSlots)
                        .ToList();
                }

                var search = new ScheduleSearch(GetClassroom, randomizer, _settings);
                var attemptSchedules = CollectScheduledTimeSlots(search, blocks, context, 1);
                if (attemptSchedules.Count == 0 && search.SearchBudgetExceeded)
                {
                    searchFailures.AddRange(search.FailureReasons);
                    return bestCandidates
                        .OrderBy(candidate => candidate.TotalScore)
                        .ThenBy(candidate => candidate.Sequence)
                        .Select(candidate => candidate.TimeSlots)
                        .ToList();
                }

                foreach (var timeSlots in attemptSchedules)
                {
                    if (!fingerprints.Add(BuildScheduleFingerprint(timeSlots)))
                    {
                        continue;
                    }

                    collectedCandidates++;
                    int totalScore = grader.Grade(new Schedule { TimeSlots = timeSlots }).TotalScore;
                    AddBestCandidate(bestCandidates, new ScoredScheduleCandidate(timeSlots.ToList(), totalScore, collectedCandidates), maximumSchedules);
                }
            }

            return bestCandidates
                .OrderBy(candidate => candidate.TotalScore)
                .ThenBy(candidate => candidate.Sequence)
                .Select(candidate => candidate.TimeSlots)
                .ToList();
        }

        private static void AddBestCandidate(
            List<ScoredScheduleCandidate> bestCandidates,
            ScoredScheduleCandidate candidate,
            int maximumSchedules)
        {
            bestCandidates.Add(candidate);

            if (bestCandidates.Count <= maximumSchedules)
            {
                return;
            }

            var worstCandidate = bestCandidates
                .OrderByDescending(item => item.TotalScore)
                .ThenByDescending(item => item.Sequence)
                .First();

            bestCandidates.Remove(worstCandidate);
        }

        private void TryPrePlaceSynchronizedGroups(
            SchedulePlacementContext context,
            List<ClassSubject> classSubjects,
            List<string> errors)
        {
            if (errors.Count > 0)
            {
                return;
            }

            var groups = classSubjects
                .Where(classSubject => !string.IsNullOrWhiteSpace(classSubject.SynchronizedScheduleGroupId))
                .GroupBy(classSubject => classSubject.SynchronizedScheduleGroupId!)
                .OrderBy(group => group.Key)
                .Select(group => group
                    .OrderBy(classSubject => classSubject.ClassId)
                    .ThenBy(classSubject => classSubject.SubjectId)
                    .ToList())
                .ToList();

            if (groups.Count == 0)
            {
                return;
            }

            int maximumRequiredHours = groups.Max(group => group.Max(classSubject => classSubject.NumberOfHoursPerWeek));
            for (int sequence = 1; sequence <= maximumRequiredHours; sequence++)
            {
                foreach (var group in groups)
                {
                    int requiredHours = group[0].NumberOfHoursPerWeek;
                    if (group.Any(classSubject => classSubject.NumberOfHoursPerWeek != requiredHours))
                    {
                        errors.Add($"Synchronized group '{group[0].SynchronizedScheduleGroupId}' must use the same weekly hours for every assignment.");
                        return;
                    }

                    if (sequence > requiredHours)
                    {
                        continue;
                    }

                    var block = new ScheduleBlock(group, 1, sequence);
                    if (!TryPrePlaceBlock(context, block))
                    {
                        errors.Add($"Could not pre-place synchronized language group '{group[0].SynchronizedScheduleGroupId}' for hour {sequence}.");
                        return;
                    }
                }
            }
        }

        private bool TryPrePlaceBlock(SchedulePlacementContext context, ScheduleBlock block)
        {
            foreach (var day in ClassDailyLoadPlan.SchoolDays)
            {
                int windowPeriods = block.ClassSubjects
                    .Min(classSubject => _settings.GetScheduleWindowPeriods(classSubject.Class));
                for (int hour = 0; hour < windowPeriods; hour++)
                {
                    var placement = new SchedulePlacement(block, day, hour);
                    if (!context.CanPlace(placement))
                    {
                        continue;
                    }

                    context.Place(placement, GetClassroom);
                    return true;
                }
            }

            return false;
        }

        private Schedule BuildSchedule(
            IEnumerable<TimeSlot> timeSlots,
            List<ClassSubject> classSubjects,
            ClassDailyLoadPlan dailyLoadPlan,
            IReadOnlyList<string> searchFailures,
            bool isComplete,
            bool includeStructuralValidation = true)
        {
            var schedule = new Schedule
            {
                RequiredClassSubjects = classSubjects,
                GenerationErrors = searchFailures.ToList(),
                TimeSlots = timeSlots
                    .OrderBy(timeSlot => timeSlot.Class.Name)
                    .ThenBy(timeSlot => timeSlot.Day)
                    .ThenBy(timeSlot => timeSlot.Hour)
                    .ToList()
            };

            var conflicts = includeStructuralValidation
                ? schedule.GetConflicts(classSubjects, _teacherRestrictions)
                : searchFailures.ToList();

            if (includeStructuralValidation)
            {
                conflicts.AddRange(schedule.GetDailyLoadConflicts(dailyLoadPlan));
                conflicts.AddRange(schedule.GetClassScheduleHoleConflicts());
            }

            schedule.IsValid = isComplete && conflicts.Count == 0;
            schedule.Score = conflicts.Count;

            return schedule;
        }

        private void ResetScheduledHours(IEnumerable<ClassSubject> classSubjects)
        {
            foreach (var classSubject in classSubjects)
            {
                classSubject.ScheduledHours = 0;
            }
        }

        private List<string> GetTeacherRestrictionCapacityConflicts(List<ClassSubject> classSubjects)
        {
            return classSubjects
                .GroupBy(classSubject => classSubject.Teacher)
                .Select(group =>
                {
                    var teacher = group.Key;
                    int requiredHours = CountTeacherTimetableHours(group);
                    int availableSlots = _teacherRestrictions.CountAvailableSchoolSlots(
                        group.Key,
                        group.Select(classSubject => classSubject.Class).DistinctBy(classEntity => classEntity.Id));
                    string subjectBreakdown = string.Join(
                        ", ",
                        group
                            .GroupBy(classSubject => classSubject.Subject.Name)
                            .OrderBy(subjectGroup => subjectGroup.Key)
                            .Select(subjectGroup => $"{subjectGroup.Key}: {CountTeacherTimetableHours(subjectGroup)}h"));

                    return new
                    {
                        Teacher = teacher,
                        RequiredHours = requiredHours,
                        AvailableSlots = availableSlots,
                        SubjectBreakdown = subjectBreakdown
                    };
                })
                .Where(item => item.AvailableSlots < item.RequiredHours)
                .Select(item => $"Teacher {item.Teacher.Name} does not have enough available hours after restrictions. Available: {item.AvailableSlots} clock slot(s). Required: {item.RequiredHours} hour(s). Subjects: {item.SubjectBreakdown}.")
                .ToList();
        }

        private static int CountTeacherTimetableHours(IEnumerable<ClassSubject> classSubjects)
        {
            return classSubjects
                .GroupBy(classSubject => string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId)
                    ? $"ClassSubject:{classSubject.Id}"
                    : $"Shared:{classSubject.SharedLessonGroupId}")
                .Sum(group => group.Max(classSubject => classSubject.NumberOfHoursPerWeek));
        }

        private List<string> GetClassSubjectRestrictionCapacityConflicts(List<ClassSubject> classSubjects)
        {
            return classSubjects
                .Select(classSubject =>
                {
                    int availableSlots = _teacherRestrictions.CountAvailableClassSubjectSlots(classSubject);
                    int availableDays = _teacherRestrictions.CountAvailableClassSubjectDays(classSubject);
                    // No per-subject daily limit means this ceiling does not exist; use the whole
                    // week's worth of slots so the check can only fail on real availability.
                    int maximumBySubjectDailyLimit = classSubject.Subject.MaxHoursPerDay is int subjectLimit
                        ? availableDays * subjectLimit
                        : availableSlots;

                    return new
                    {
                        ClassSubject = classSubject,
                        AvailableSlots = availableSlots,
                        MaximumBySubjectDailyLimit = maximumBySubjectDailyLimit
                    };
                })
                .Where(item =>
                    item.AvailableSlots < item.ClassSubject.NumberOfHoursPerWeek ||
                    item.MaximumBySubjectDailyLimit < item.ClassSubject.NumberOfHoursPerWeek)
                .Select(item =>
                    $"Teacher {item.ClassSubject.Teacher.Name} does not have enough available hours for {item.ClassSubject.Subject.Name} in class {item.ClassSubject.Class.Name}. " +
                    $"Available class slots: {item.AvailableSlots}. " +
                    $"Maximum after subject daily limit: {item.MaximumBySubjectDailyLimit}. " +
                    $"Required: {item.ClassSubject.NumberOfHoursPerWeek} hour(s).")
                .ToList();
        }

        private string GetClassroom(ClassSubject classSubject)
        {
            if (!string.IsNullOrWhiteSpace(classSubject.PreferredClassroom))
            {
                return classSubject.PreferredClassroom;
            }

            if (!string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId))
            {
                return $"Room {classSubject.SharedLessonGroupId}";
            }

            int roomBase = (classSubject.ClassId * 100) + classSubject.SubjectId;
            return $"Room {roomBase}";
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

        private class ScoredScheduleCandidate
        {
            public ScoredScheduleCandidate(List<TimeSlot> timeSlots, int totalScore, int sequence)
            {
                TimeSlots = timeSlots;
                TotalScore = totalScore;
                Sequence = sequence;
            }

            public List<TimeSlot> TimeSlots { get; }
            public int TotalScore { get; }
            public int Sequence { get; }
        }
    }
}
