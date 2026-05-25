using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.ConstraintScheduling
{
    /// <summary>
    /// Builds complete schedules by trying the earliest valid time slots first.
    /// </summary>
    public class EarlyFirstScheduleAlgorithm
    {
        private readonly ScheduleBlockFactory _blockFactory = new ScheduleBlockFactory();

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

            var dailyLoadPlan = BuildDailyLoadPlan(selectedClasses, selectedClassSubjects);
            var blocks = BuildScheduleBlocks(selectedClassSubjects);
            var context = CreatePlacementContext(dailyLoadPlan);
            var search = CreateSearch();
            var scheduledTimeSlots = CollectScheduledTimeSlots(search, blocks, context, maximumSchedules);

            if (scheduledTimeSlots.Count == 0)
            {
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
            return new SchedulePlacementContext(dailyLoadPlan);
        }

        private ScheduleSearch CreateSearch()
        {
            return new ScheduleSearch(GetClassroom);
        }

        private List<List<TimeSlot>> CollectScheduledTimeSlots(
            ScheduleSearch search,
            List<ScheduleBlock> blocks,
            SchedulePlacementContext context,
            int maximumSchedules)
        {
            return search.CollectSchedules(blocks, context, maximumSchedules);
        }

        private Schedule BuildSchedule(
            IEnumerable<TimeSlot> timeSlots,
            List<ClassSubject> classSubjects,
            ClassDailyLoadPlan dailyLoadPlan,
            IReadOnlyList<string> searchFailures,
            bool isComplete)
        {
            var schedule = new Schedule
            {
                RequiredClassSubjects = classSubjects,
                TimeSlots = timeSlots
                    .OrderBy(timeSlot => timeSlot.Class.Name)
                    .ThenBy(timeSlot => timeSlot.Day)
                    .ThenBy(timeSlot => timeSlot.Hour)
                    .ToList()
            };

            var conflicts = schedule.GetConflicts(classSubjects);
            conflicts.AddRange(schedule.GetDailyLoadConflicts(dailyLoadPlan));
            conflicts.AddRange(schedule.GetClassScheduleHoleConflicts());
            conflicts.AddRange(searchFailures);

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

        private string GetClassroom(ScheduleBlock block)
        {
            int roomBase = (block.ClassSubject.ClassId * 100) + block.ClassSubject.SubjectId;
            return $"Room {roomBase}";
        }
    }
}
