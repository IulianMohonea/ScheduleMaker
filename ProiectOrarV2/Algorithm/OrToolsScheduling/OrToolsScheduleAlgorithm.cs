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

        /// <summary>
        /// The whole budget for working out <b>why</b> a run was refused — the solves that clear the
        /// pins or narrow them down (<c>DiagnosePins</c>). Spent only on a run that has already
        /// failed, where the alternative is an error message nobody can act on.
        /// </summary>
        public int DiagnosisTimeLimitSeconds { get; set; } = 180;

        /// <summary>
        /// Where the diagnosis narrates each solve it makes (subset size, status, seconds), for
        /// whoever is watching a run from a console. Null — the default, and what the web app
        /// leaves it at — means silence.
        /// </summary>
        public Action<string>? DiagnosisTrace { get; set; }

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
                selectedClasses, selectedClassSubjects, settings, windows, FixedAssignments);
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

            // Kept past the loop only so a refused first solve can be asked which assumptions —
            // which pins — it used to prove infeasibility.
            CpSolver? lastSolver = null;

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

                lastSolver = solver;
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
                var errors = new List<string>();
                var pinVerdict = PinVerdict.NoPins;

                if (lastStatus == CpSolverStatus.Infeasible)
                {
                    var diagnosis = DiagnosePins(lastSolver, model, settings);
                    pinVerdict = diagnosis.Verdict;
                    errors.AddRange(diagnosis.Lines);

                    // Only worth guessing at rooms when the pins have been cleared of it: with one
                    // class per room enforced that is the next likeliest cause, but it is a ranking,
                    // not a proof, and it would bury a list that names lessons.
                    if (pinVerdict is PinVerdict.NoPins or PinVerdict.PinsInnocent)
                    {
                        errors.AddRange(ScheduleFeasibilityChecker.DescribeRoomPressure(
                            selectedClasses, selectedClassSubjects, settings));
                    }
                }

                errors.Insert(0, DescribeFailedSolve(lastStatus, FixedAssignments.Count, pinVerdict));

                return new List<Schedule> { BuildInvalidSchedule(selectedClassSubjects, errors) };
            }

            // What "best" means is the grader's verdict, the same number the export's overview sheet
            // prints — not the order the solver happened to find them in. A schedule that failed
            // re-validation sorts last so callers taking the first one get a usable timetable when
            // there is one, and still see the errors when there is not.
            return ScheduleCandidateSelector.SelectForExport(schedules, maximumSchedules);
        }

        /// <summary>What a refused run was able to establish about its own pins.</summary>
        private enum PinVerdict
        {
            /// <summary>The run had none, so they cannot be the cause.</summary>
            NoPins,

            /// <summary>Named: the lessons listed cannot all be kept.</summary>
            PinsNamed,

            /// <summary>Cleared: there is no timetable even with nothing kept.</summary>
            PinsInnocent,

            /// <summary>The budget ran out before either could be shown.</summary>
            Undecided,
        }

        /// <summary>
        /// Why a refused run was refused, as far as its pins are concerned. Two questions, in the
        /// order that makes the answer useful:
        /// <list type="number">
        /// <item>
        /// <b>Are the pins to blame at all?</b> Solve the same model once with <i>no</i> assumptions.
        /// Still infeasible means the catalog cannot be scheduled however the board is arranged, and
        /// the pins are a red herring — worth saying outright, because "1012 fixed lessons" is where
        /// anybody would look first.
        /// </item>
        /// <item>
        /// <b>Which pins?</b> If it becomes solvable once they are lifted, the conflict really is
        /// among them, so halve the assumption set repeatedly, keeping whichever half is still
        /// infeasible. A conflict that lives in one half falls out in a handful of solves; one that
        /// straddles stops early with whatever reduction was reached. CP-SAT's own
        /// <c>SufficientAssumptionsForInfeasibility</c> is the starting point, but it is a
        /// <i>sufficient</i> set and on a fully pinned board it is routinely the whole board, which
        /// says nothing.
        /// </item>
        /// </list>
        /// Every solve here runs on the failure path only, where nothing is left to delay but the
        /// error message, and the whole diagnosis is capped by <see cref="DiagnosisTimeLimitSeconds"/>.
        /// </summary>
        private (PinVerdict Verdict, List<string> Lines) DiagnosePins(
            CpSolver? lastSolver, OrToolsScheduleModel model, SchoolSettings settings)
        {
            if (model.PinAssumptions.Count == 0)
            {
                return (PinVerdict.NoPins, new List<string>());
            }

            var proto = model.Model.Model;
            var assumed = proto.Assumptions.ToList();
            var elapsed = Stopwatch.StartNew();

            int SecondsLeft() =>
                Math.Max(1, DiagnosisTimeLimitSeconds - (int)elapsed.Elapsed.TotalSeconds);

            CpSolverStatus SolveWith(IEnumerable<int> literals, int secondsCap)
            {
                var chosen = literals.ToList();
                proto.Assumptions.Clear();
                proto.Assumptions.AddRange(chosen);

                // Only the STATUS matters here — is this subset still impossible — so two things
                // differ from an ordinary solve. The full worker count: proving impossibility on a
                // nearly fixed timetable took the parallel search seconds where a single worker
                // needed longer than any sensible cap (reading a core back is the one thing a
                // parallel search is worse at, and the narrowing never does that). And
                // stop_after_first_solution: without it a solvable subset keeps improving the
                // objective until the cap, and the first question alone — is the catalog solvable
                // with nothing kept? — ate the whole budget coming back "Feasible".
                var solver = new CpSolver
                {
                    StringParameters =
                        $"max_time_in_seconds:{Math.Min(secondsCap, SecondsLeft())};" +
                        $"num_search_workers:{Math.Max(1, SearchWorkers)};" +
                        "stop_after_first_solution:true",
                };

                var solveClock = Stopwatch.StartNew();
                var status = solver.Solve(model.Model);
                DiagnosisTrace?.Invoke(
                    $"diagnosis: {chosen.Count} pin(s) assumed -> {status} in {solveClock.Elapsed.TotalSeconds:F1}s");
                return status;
            }

            try
            {
                // The decisive question gets whatever budget there is: proving the catalog solvable
                // means finding a whole timetable, which is the slow direction.
                var withoutPins = SolveWith(Array.Empty<int>(), DiagnosisTimeLimitSeconds);
                if (withoutPins == CpSolverStatus.Infeasible)
                {
                    return (PinVerdict.PinsInnocent, new List<string>
                    {
                        "The fixed lessons are not the cause: the same catalog has no timetable even " +
                        "with none of them kept, so clearing the board will not help. Something in the " +
                        "catalog itself rules every arrangement out.",
                    });
                }

                if (withoutPins != CpSolverStatus.Optimal && withoutPins != CpSolverStatus.Feasible)
                {
                    return (PinVerdict.Undecided, new List<string>
                    {
                        "Whether the fixed lessons are to blame could not be established: solving the " +
                        "same catalog with none of them kept ran out of time rather than answering. " +
                        "Generate again without keeping the current timetable — if that succeeds, the " +
                        "pins were the cause.",
                    });
                }

                // Solvable once the pins are lifted, so the conflict is among them. Start from the
                // solver's own core when it gave a useful one, else from every pin.
                var core = ReadCore(lastSolver, model);
                if (core.Count == 0 || core.Count == model.PinAssumptions.Count)
                {
                    core = model.PinAssumptions.ToList();
                }

                // Each narrowing solve is capped like an ordinary one: the ones that matter — a
                // subset that is still impossible — end in presolve, and a subset that turns out
                // solvable (or merely undecided in the time) is simply not kept, so a short cap only
                // costs precision, never correctness.
                core = Narrow(
                    core,
                    literals => SolveWith(literals, TimeLimitSeconds),
                    () => elapsed.Elapsed.TotalSeconds < DiagnosisTimeLimitSeconds);
                return (PinVerdict.PinsNamed, DescribePins(core, model.PinAssumptions.Count, settings));
            }
            finally
            {
                proto.Assumptions.Clear();
                proto.Assumptions.AddRange(assumed);
            }
        }

        /// <summary>
        /// Shrink a set of pins that is impossible together to something a person can read, without
        /// ever returning a set that is not still impossible. Three passes, each stopped by the
        /// budget: <b>halving</b> (keep whichever half is impossible on its own — a conflict that
        /// lives in one half falls out in ~10 solves); then a <b>per-class deletion</b> pass over what
        /// is left (drop one class's pins; if the rest is still impossible that class was never
        /// involved — this is what finds a conflict spread over a few classes, which halving cannot);
        /// then, once it is small, a <b>per-lesson</b> pass of the same kind. A subset that turns out
        /// solvable, or merely undecided in the time, is just not kept.
        /// </summary>
        private static List<PinAssumption> Narrow(
            List<PinAssumption> core,
            Func<IEnumerable<int>, CpSolverStatus> solveWith,
            Func<bool> hasBudget)
        {
            bool StillImpossible(List<PinAssumption> subset) =>
                subset.Count > 0
                && solveWith(subset.Select(pin => pin.Literal.Index)) == CpSolverStatus.Infeasible;

            while (core.Count > 1 && hasBudget())
            {
                var first = core.Take(core.Count / 2).ToList();
                if (StillImpossible(first))
                {
                    core = first;
                    continue;
                }

                var second = core.Skip(core.Count / 2).ToList();
                if (StillImpossible(second))
                {
                    core = second;
                    continue;
                }

                // It needs lessons from both halves; splitting further would only lose the conflict.
                break;
            }

            // One class at a time: the natural unit, because a kept board is whole days of whole
            // classes and a conflict is a few classes' worth of them.
            foreach (var classGroup in core
                .GroupBy(pin => pin.Pin.ClassSubject.ClassId)
                .Select(group => group.ToList())
                .ToList())
            {
                if (!hasBudget() || core.Count <= classGroup.Count)
                {
                    break;
                }

                var without = core.Except(classGroup).ToList();
                if (StillImpossible(without))
                {
                    core = without;
                }
            }

            // One lesson at a time, only once the set is small enough for that to finish.
            const int perLessonLimit = 60;
            if (core.Count <= perLessonLimit)
            {
                foreach (var pin in core.ToList())
                {
                    if (!hasBudget() || core.Count <= 1)
                    {
                        break;
                    }

                    var without = core.Where(candidate => !ReferenceEquals(candidate, pin)).ToList();
                    if (StillImpossible(without))
                    {
                        core = without;
                    }
                }
            }

            return core;
        }

        /// <summary>The core CP-SAT returned, mapped back to pins. Empty when it named none.</summary>
        private static List<PinAssumption> ReadCore(CpSolver? solver, OrToolsScheduleModel model)
        {
            var core = new List<PinAssumption>();
            if (solver is null)
            {
                return core;
            }

            var byLiteralIndex = new Dictionary<int, PinAssumption>();
            foreach (var assumption in model.PinAssumptions)
            {
                byLiteralIndex[assumption.Literal.Index] = assumption;
            }

            foreach (int literalIndex in solver.SufficientAssumptionsForInfeasibility())
            {
                if (byLiteralIndex.TryGetValue(literalIndex, out var assumption))
                {
                    core.Add(assumption);
                }
            }

            return core;
        }

        /// <summary>
        /// The pins CP-SAT itself blamed, in words. Every pin's cell constraint is enforced by a
        /// literal the model assumes (<c>OrToolsModelBuilder</c> section 1b), so an infeasible solve
        /// can return a subset of those assumptions that is already enough to prove it — the lessons
        /// that cannot all be kept. Empty when the run had no pins, when the proof did not need any
        /// of them (the catalog is over-subscribed on its own), or when the solver returned no core.
        /// </summary>
        /// <remarks>
        /// This is the whole reason the pins are assumptions rather than plain constraints. A board
        /// kept from a previous run is a thousand of them; "no timetable satisfies these constraints"
        /// is unusable at that scale, while "these three hours cannot all stay" is a list of things
        /// to delete. The core is a <i>sufficient</i> set, not the smallest one, so it can name more
        /// lessons than strictly have to move — freeing any one of them is the place to start.
        /// </remarks>
        private static List<string> DescribePins(
            List<PinAssumption> core, int pinnedCount, SchoolSettings settings)
        {
            const int listed = 12;
            var lines = new List<string>
            {
                core.Count == pinnedCount
                    ? $"The conflict could not be narrowed below the whole board ({core.Count} fixed " +
                      "lessons) inside the diagnosis budget — the lessons below are only the first of " +
                      "them. Generate without keeping the current timetable, then keep the board again " +
                      "from that run:"
                    : $"These {core.Count} fixed lesson(s) are impossible together — no timetable keeps " +
                      "them all, though each is fine on its own. Delete any one of them from the board " +
                      "and generate again:",
            };

            lines.AddRange(core
                .OrderBy(assumption => assumption.Pin.ClassSubject.Class.Name, StringComparer.Ordinal)
                .ThenBy(assumption => assumption.Pin.Day)
                .ThenBy(assumption => assumption.Pin.Period)
                .Take(listed)
                .Select(assumption =>
                {
                    var pin = assumption.Pin;
                    return $"{pin.ClassSubject.Class.Name}/{pin.ClassSubject.Subject.Name} " +
                        $"({pin.ClassSubject.Teacher.Name}) — {pin.Day}, period {pin.Period + 1} " +
                        $"({settings.FormatClockHour(pin.ClockHour)})";
                }));

            if (core.Count > listed)
            {
                lines.Add($"…and {core.Count - listed} more.");
            }

            return lines;
        }

        /// <param name="pinsNamed">
        /// Whether the solver handed back the pins it used to prove infeasibility. When it did, the
        /// message has nothing left to speculate about: the list that follows is the answer.
        /// </param>
        private static string DescribeFailedSolve(CpSolverStatus status, int pinnedCount, PinVerdict verdict)
        {
            if (status == CpSolverStatus.Infeasible && verdict == PinVerdict.PinsNamed)
            {
                return
                    $"OR-Tools proved that no timetable satisfies these constraints. This run kept " +
                    $"{pinnedCount} lesson(s) fixed — the timetable on the board plus any OrarFix pins " +
                    "— and lifting them all makes the catalog solvable again, so the conflict is among " +
                    "them. The ones below are what is left after narrowing it down.";
            }

            if (status == CpSolverStatus.Infeasible && verdict == PinVerdict.PinsInnocent)
            {
                return
                    $"OR-Tools proved that no timetable satisfies these constraints, and the " +
                    $"{pinnedCount} fixed lesson(s) this run kept are NOT the reason — the same " +
                    "catalog has no timetable with none of them kept either. Clearing the board will " +
                    "not help; something in the catalog rules out every arrangement. The usual cause " +
                    "is classrooms: one room holds one class at a time, and every hour of a class " +
                    "names that class's own room unless the workbook says otherwise, so two classes " +
                    "sharing a room ask for more of it than a day has. Any room under real pressure " +
                    "is listed below.";
            }

            // A run given pins is nearly always refused because of them, and no room count can show
            // it: the pins are individually placeable, they simply leave the solver no room to
            // re-arrange around whatever changed since they were made. Say that first, because the
            // classroom advice below is useless to someone whose real problem is a frozen board.
            if (status == CpSolverStatus.Infeasible && pinnedCount > 0)
            {
                return
                    $"OR-Tools proved that no timetable satisfies these constraints, and this run was given " +
                    $"{pinnedCount} fixed lesson(s) — the timetable kept on the board plus any OrarFix pins. " +
                    "That is the first thing to suspect: a fixed lesson cannot move, so if anything has " +
                    "changed since the kept timetable was produced — an hour blocked, a teacher restricted, " +
                    "an assignment's weekly hours or its room edited, a class or subject deleted — freeing " +
                    "the one lesson that no longer fits needs others to move as well, and they are fixed " +
                    "too. Generate again without keeping the current timetable (or clear it with Fresh " +
                    "schedule); if it succeeds, the pins were the cause. Failing that, the usual cause is " +
                    "classrooms: one room holds one class at a time, and every hour of a class names that " +
                    "class's own room unless the workbook says otherwise, so two classes sharing a room ask " +
                    "for more of it than a day has. Any room under real pressure is listed below.";
            }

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
