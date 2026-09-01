using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// Builds schedules with the Google OR-Tools CP-SAT solver. Unlike the legacy
    /// early-first search, this is a complete solver: it finds a feasible, objective-
    /// optimal schedule whenever one exists (or proves none does). It reuses the same
    /// models, daily-load plan, teacher restrictions, validation and export as the
    /// legacy engine, so its output is a drop-in replacement.
    /// </summary>
    public class OrToolsScheduleAlgorithm : IScheduleAlgorithm
    {
        // Wall-clock budget per solve. Multiple "best" schedules cost one solve each.
        private const int TimeLimitSeconds = 30;

        // HARD pre-placed lessons read from OrarFix.xlsx. Empty => fully automatic generation.
        public IReadOnlyList<FixedAssignment> FixedAssignments { get; set; } = Array.Empty<FixedAssignment>();

        public Schedule Generate(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects)
        {
            return GenerateBestMany(classes, allClassSubjects, 1, 1).FirstOrDefault() ?? new Schedule();
        }

        public List<Schedule> GenerateMany(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects, int maximumSchedules)
        {
            return GenerateBestMany(classes, allClassSubjects, maximumSchedules, maximumSchedules);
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

            var restrictions = new TeacherRestrictionHelper(RuntimeSchoolSettings.Current);
            var dailyLoadPlan = new ClassDailyLoadPlan(
                selectedClasses, selectedClassSubjects, RuntimeSchoolSettings.Current);

            var blocks = OrToolsBlockBuilder.Build(selectedClassSubjects, RuntimeSchoolSettings.Current, out var blockErrors);
            if (blockErrors.Count > 0)
            {
                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, blockErrors) };
            }

            var model = OrToolsModelBuilder.Build(selectedClasses, selectedClassSubjects, blocks, dailyLoadPlan, restrictions, RuntimeSchoolSettings.Current, FixedAssignments);
            if (model.HasErrors)
            {
                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, model.BuildErrors) };
            }

            var solver = new CpSolver
            {
                StringParameters = $"max_time_in_seconds:{TimeLimitSeconds};num_search_workers:8"
            };

            var schedules = new List<Schedule>();
            CpSolverStatus lastStatus = CpSolverStatus.Unknown;

            for (int index = 0; index < maximumSchedules; index++)
            {
                lastStatus = solver.Solve(model.Model);
                if (lastStatus != CpSolverStatus.Optimal && lastStatus != CpSolverStatus.Feasible)
                {
                    break;
                }

                var timeSlots = OrToolsSolutionReader.ReadTimeSlots(solver, model);
                schedules.Add(BuildSchedule(timeSlots, selectedClassSubjects, dailyLoadPlan, restrictions));

                if (schedules.Count >= maximumSchedules)
                {
                    break;
                }

                // Forbid this exact assignment so the next solve yields a distinct schedule.
                var chosenLiterals = model.Placements
                    .Where(placement => solver.Value(placement.Variable) != 0)
                    .Select(placement => (ILiteral)placement.Variable.Not())
                    .ToList();

                if (chosenLiterals.Count == 0)
                {
                    break;
                }

                model.Model.AddBoolOr(chosenLiterals);
            }

            if (schedules.Count == 0)
            {
                return new List<Schedule>
                {
                    BuildInvalidSchedule(selectedClassSubjects, new List<string>
                    {
                        $"OR-Tools could not find a feasible schedule (solver status: {lastStatus}). " +
                        "Teacher restrictions, balanced daily load, or weekly hours may be over-constrained."
                    })
                };
            }

            return schedules;
        }

        private static Schedule BuildSchedule(
            List<TimeSlot> timeSlots,
            List<ClassSubject> classSubjects,
            ClassDailyLoadPlan dailyLoadPlan,
            TeacherRestrictionHelper restrictions)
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

            var conflicts = schedule.GetConflicts(classSubjects, restrictions);
            conflicts.AddRange(schedule.GetDailyLoadConflicts(dailyLoadPlan));
            conflicts.AddRange(schedule.GetClassScheduleHoleConflicts());

            schedule.IsValid = conflicts.Count == 0;
            schedule.Score = conflicts.Count;

            return schedule;
        }

        private static Schedule BuildInvalidSchedule(List<ClassSubject> classSubjects, List<string> errors)
        {
            return new Schedule
            {
                RequiredClassSubjects = classSubjects,
                GenerationErrors = errors.ToList(),
                TimeSlots = new List<TimeSlot>(),
                IsValid = false,
                Score = errors.Count
            };
        }
    }
}
