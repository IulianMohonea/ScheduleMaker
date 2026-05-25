using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Randomization;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling
{
    /// <summary>
    /// Builds complete schedules by trying the earliest valid time slots first.
    /// </summary>
    public class EarlyFirstScheduleAlgorithm
    {
        private readonly ScheduleBlockFactory _blockFactory = new ScheduleBlockFactory();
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
            var scheduledTimeSlots = maximumSchedules > 1
                ? CollectRandomizedScheduledTimeSlots(blocks, dailyLoadPlan, maximumSchedules)
                : CollectScheduledTimeSlots(CreateSearch(useRandomization: false), blocks, CreatePlacementContext(dailyLoadPlan), maximumSchedules);

            if (scheduledTimeSlots.Count == 0)
            {
                var context = CreatePlacementContext(dailyLoadPlan);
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
            return new ClassDailyLoadPlan(classes, classSubjects);
        }

        private List<ScheduleBlock> BuildScheduleBlocks(List<ClassSubject> classSubjects)
        {
            return _blockFactory.BuildBlocks(classSubjects);
        }

        private SchedulePlacementContext CreatePlacementContext(ClassDailyLoadPlan dailyLoadPlan)
        {
            return new SchedulePlacementContext(dailyLoadPlan, _teacherRestrictions);
        }

        private SchedulePlacementContext CreatePlacementContext(
            ClassDailyLoadPlan dailyLoadPlan,
            ScheduleSearchRandomizer randomizer)
        {
            return new SchedulePlacementContext(
                dailyLoadPlan,
                _teacherRestrictions,
                randomizer.ShuffleDays(ClassDailyLoadPlan.SchoolDays));
        }

        private ScheduleSearch CreateSearch(bool useRandomization)
        {
            return new ScheduleSearch(GetClassroom, new ScheduleSearchRandomizer(useRandomization));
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
            int maximumSchedules)
        {
            var schedules = new List<List<TimeSlot>>();
            var fingerprints = new HashSet<string>();
            int maximumAttempts = Math.Max(maximumSchedules * 8, maximumSchedules);

            for (int attempt = 0; attempt < maximumAttempts && schedules.Count < maximumSchedules; attempt++)
            {
                var randomizer = new ScheduleSearchRandomizer();
                var context = CreatePlacementContext(dailyLoadPlan, randomizer);
                var search = new ScheduleSearch(GetClassroom, randomizer);
                var attemptSchedules = CollectScheduledTimeSlots(search, blocks, context, 1);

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
                    int requiredHours = group.Sum(classSubject => classSubject.NumberOfHoursPerWeek);
                    int availableSlots = _teacherRestrictions.CountAvailableSchoolSlots(
                        group.Key,
                        group.Select(classSubject => classSubject.Class).DistinctBy(classEntity => classEntity.Id));
                    string subjectBreakdown = string.Join(
                        ", ",
                        group
                            .GroupBy(classSubject => classSubject.Subject.Name)
                            .OrderBy(subjectGroup => subjectGroup.Key)
                            .Select(subjectGroup => $"{subjectGroup.Key}: {subjectGroup.Sum(classSubject => classSubject.NumberOfHoursPerWeek)}h"));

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

        private List<string> GetClassSubjectRestrictionCapacityConflicts(List<ClassSubject> classSubjects)
        {
            return classSubjects
                .Select(classSubject =>
                {
                    int availableSlots = _teacherRestrictions.CountAvailableClassSubjectSlots(classSubject);
                    int availableDays = _teacherRestrictions.CountAvailableClassSubjectDays(classSubject);
                    int maximumBySubjectDailyLimit = availableDays * classSubject.Subject.MaxHoursPerDay;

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

        private string GetClassroom(ScheduleBlock block)
        {
            int roomBase = (block.ClassSubject.ClassId * 100) + block.ClassSubject.SubjectId;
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
    }
}
