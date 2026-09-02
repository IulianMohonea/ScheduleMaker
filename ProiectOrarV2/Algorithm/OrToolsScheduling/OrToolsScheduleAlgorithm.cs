using System.Diagnostics;
using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.ScheduleSelection;
using ProiectOrarV2.Algorithm.Scheduling;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// The scheduling engine: a Google OR-Tools CP-SAT model of the whole timetable. It is a
    /// complete solver — it finds an objective-optimal schedule whenever one exists, or proves none
    /// does — and it is the only engine, so nothing about a timetable is decided anywhere else.
    /// </summary>
    /// <remarks>
    /// <para>The pipeline: work out each class's day window from its shift and the pins
    /// (<see cref="ClassDayWindows"/>) → prove nothing is over-subscribed
    /// (<see cref="ScheduleFeasibilityChecker"/>) → chop weekly hours into blocks
    /// (<see cref="ScheduleBlockFactory"/>) → build the model once
    /// (<see cref="OrToolsModelBuilder"/>) → solve, adding a no-good cut after each solution so the
    /// next one differs → re-validate every solution through the shared
    /// <c>Schedule.GetConflicts</c> and rank them with <see cref="ScheduleGrader"/>.</para>
    /// <para>It never mutates <see cref="ClassSubject.ScheduledHours"/>, so the catalog it is handed
    /// comes back untouched.</para>
    /// </remarks>
    public class OrToolsScheduleAlgorithm
    {
        /// <summary>Wall-clock budget for one solve. The first solve is the one that matters.</summary>
        public int TimeLimitSeconds { get; set; } = 30;

        /// <summary>
        /// Wall-clock budget for the whole call, however many schedules were asked for. Without it,
        /// asking for the export's default ten schedules bought ten full-length solves; the extra
        /// ones only ever tie or lose against the first (each is the optimum of a strictly smaller
        /// problem), so they are worth a slice of the budget, not a multiple of it.
        /// </summary>
        public int TotalTimeLimitSeconds { get; set; } = 120;

        /// <summary>Parallel workers CP-SAT may use for one solve.</summary>
        public int SearchWorkers { get; set; } = 8;

        /// <summary>
        /// HARD pre-placed lessons — the OrarFix workbook plus anything placed by hand in the web
        /// editor. Empty means fully automatic generation.
        /// </summary>
        public IReadOnlyList<FixedAssignment> FixedAssignments { get; set; } = Array.Empty<FixedAssignment>();

        public Schedule Generate(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects)
        {
            return GenerateBestMany(classes, allClassSubjects, 1, 1).FirstOrDefault() ?? new Schedule();
        }

        public List<Schedule> GenerateMany(IEnumerable<Class> classes, IEnumerable<ClassSubject> allClassSubjects, int maximumSchedules)
        {
            return GenerateBestMany(classes, allClassSubjects, maximumSchedules, maximumSchedules);
        }

        /// <param name="candidatePoolSize">
        /// Accepted and ignored. It sizes the "generate many, keep the best" pool a randomized search
        /// needs; this engine's objective already ranks solutions and its cuts only produce
        /// distinct, worse-or-equal ones, so there is no pool to draw from.
        /// </param>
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

            var settings = RuntimeSchoolSettings.Current;
            var restrictions = new TeacherRestrictionHelper(settings);

            // Each class's day window before anything else happens: its shift's share of the day —
            // 07:30 onwards for a morning class, AfternoonStartingHour onwards for an afternoon one —
            // widened to hold any hour a pin has already put that class into. Everything downstream
            // reads these, so the shift is stated once.
            var windows = ClassDayWindows.Build(selectedClasses, settings, FixedAssignments);
            var dailyLoadPlan = new ClassDailyLoadPlan(selectedClasses, selectedClassSubjects, windows);

            // Counting arguments next: when a teacher, a class or a room is over-subscribed there is
            // no timetable at all, and saying which one is far more useful than a solve that ends in
            // INFEASIBLE.
            var blockingProblems = ScheduleFeasibilityChecker.FindBlockingProblems(
                selectedClasses, selectedClassSubjects, settings, windows);
            if (blockingProblems.Count > 0)
            {
                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, blockingProblems) };
            }

            var blocks = ScheduleBlockFactory.Build(selectedClassSubjects, windows, out var blockErrors);
            if (blockErrors.Count > 0)
            {
                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, blockErrors) };
            }

            var model = OrToolsModelBuilder.Build(
                selectedClasses, selectedClassSubjects, blocks, dailyLoadPlan, windows, restrictions,
                settings, FixedAssignments);
            if (model.HasErrors)
            {
                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, model.BuildErrors) };
            }

            var schedules = new List<Schedule>();
            var elapsed = Stopwatch.StartNew();
            CpSolverStatus lastStatus = CpSolverStatus.Unknown;

            for (int index = 0; index < maximumSchedules; index++)
            {
                int secondsLeft = Math.Max(0, TotalTimeLimitSeconds - (int)elapsed.Elapsed.TotalSeconds);
                int solveSeconds = Math.Min(TimeLimitSeconds, secondsLeft);

                // The first solve always gets its full slice: returning nothing because the budget
                // was oddly configured would be worse than overrunning it.
                if (solveSeconds <= 0)
                {
                    if (schedules.Count > 0)
                    {
                        break;
                    }

                    solveSeconds = TimeLimitSeconds;
                }

                var solver = new CpSolver
                {
                    StringParameters =
                        $"max_time_in_seconds:{solveSeconds};num_search_workers:{Math.Max(1, SearchWorkers)}"
                };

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
                var errors = new List<string> { DescribeFailedSolve(lastStatus) };

                // A room can be short of cells without any single count proving it, so name the
                // rooms under most pressure: with one class per room enforced, that is nearly always
                // where an INFEASIBLE comes from, and the numbers say which workbook rows to fix.
                if (lastStatus == CpSolverStatus.Infeasible)
                {
                    errors.AddRange(ScheduleFeasibilityChecker.DescribeRoomPressure(
                        selectedClasses, selectedClassSubjects, settings));
                }

                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, errors) };
            }

            // What "best" means is the grader's verdict, the same number the export's overview sheet
            // prints — not the order the solver happened to find them in. A schedule that failed
            // re-validation sorts last so callers taking the first one get a usable timetable when
            // there is one, and still see the errors when there is not.
            return ScheduleCandidateSelector.SelectForExport(schedules, maximumSchedules);
        }

        private static string DescribeFailedSolve(CpSolverStatus status)
        {
            return status == CpSolverStatus.Infeasible
                ? "OR-Tools proved that no timetable satisfies these constraints. Something rules out " +
                  "every arrangement rather than merely making one hard to find. The usual cause is " +
                  "classrooms: one room holds one class at a time, and every hour of a class names " +
                  "that class's own room unless the workbook says otherwise, so two classes sharing a " +
                  "room ask for more of it than a day has. The rooms under most pressure are listed " +
                  "below; the fix is to record the room an hour is really held in (the gym for sport, " +
                  "the lab for a lab hour). Fixed pins and blocked hours can do it too."
                : $"OR-Tools found no schedule (solver status: {status}). The search ran out of time " +
                  "rather than proving anything: raise the time limit, or relax the tightest inputs — " +
                  "teacher restrictions, blocked hours, shared classrooms and per-day limits.";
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

            // The single validation authority, plus the two checks that need the plan the model was
            // built from. A solved model should never trip these — they are the assertion that the
            // model and the validator still say the same thing.
            var conflicts = schedule.GetConflicts(classSubjects, restrictions);
            conflicts.AddRange(schedule.GetDailyLoadConflicts(dailyLoadPlan));
            conflicts.AddRange(schedule.GetClassScheduleHoleConflicts());

            // Deliberately not stored on GenerationErrors: GetConflicts() prepends that list to what
            // it finds, so a caller re-validating an invalid schedule would see every message twice.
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
