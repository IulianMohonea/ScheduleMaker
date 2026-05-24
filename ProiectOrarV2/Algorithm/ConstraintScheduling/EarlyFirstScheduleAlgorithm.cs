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
            bool isComplete = PlaceBlocks(search, blocks, context);

            return BuildSchedule(context, selectedClassSubjects, dailyLoadPlan, search.FailureReasons, isComplete);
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

        private bool PlaceBlocks(ScheduleSearch search, List<ScheduleBlock> blocks, SchedulePlacementContext context)
        {
            return search.TryPlaceAllBlocks(blocks, context);
        }

        private Schedule BuildSchedule(
            SchedulePlacementContext context,
            List<ClassSubject> classSubjects,
            ClassDailyLoadPlan dailyLoadPlan,
            IReadOnlyList<string> searchFailures,
            bool isComplete)
        {
            var schedule = new Schedule
            {
                RequiredClassSubjects = classSubjects,
                TimeSlots = context.TimeSlots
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
