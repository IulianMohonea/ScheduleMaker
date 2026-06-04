using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// Translates the scheduling domain into a CP-SAT model that reproduces every legacy
    /// hard constraint and optimizes the same objective as <c>ScheduleGrader</c>.
    ///
    /// Variables are block-start booleans <c>s[block, day, startPeriod]</c>. A block of
    /// length L placed at startPeriod occupies the L consecutive cells startPeriod..+L-1,
    /// which natively encodes MinConsecutiveHours and co-placement of synchronized groups.
    ///
    /// Class occupancy is counted per "unit": lessons in the same class that share a
    /// ParallelGroupId (co-teaching / language splits) collapse to one occupied cell, so a
    /// co-taught hour still counts as a single timetable hour for the class.
    /// </summary>
    internal static class OrToolsModelBuilder
    {
        public static OrToolsScheduleModel Build(
            List<Class> classes,
            List<ClassSubject> classSubjects,
            List<OrToolsBlock> blocks,
            ClassDailyLoadPlan dailyLoadPlan,
            TeacherRestrictionHelper restrictions)
        {
            var result = new OrToolsScheduleModel();
            var model = result.Model;

            var days = ClassDailyLoadPlan.SchoolDays;
            int dayCount = days.Length;
            int globalMaxPeriod = classes.Count == 0 ? 0 : classes.Max(classEntity => classEntity.MaxHoursPerDay);

            // Coverage accumulators keyed by timetable cell.
            var classCellTerms = new Dictionary<(int ClassId, int Day, int Period), List<(string UnitKey, BoolVar Variable)>>();
            var teacherCellTerms = new Dictionary<(int TeacherId, int Day, int Period), List<BoolVar>>();
            var teacherDays = new HashSet<(int TeacherId, int Day)>();
            var subjectDayTerms = new Dictionary<(int ClassSubjectId, int Day), List<(BoolVar Variable, int Length)>>();

            var objectiveVars = new List<LinearExpr>();
            var objectiveCoeffs = new List<long>();

            // --- 1. Block-start variables + coverage + per-block "placed exactly once". ---
            for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
            {
                var block = blocks[blockIndex];
                var blockVars = new List<BoolVar>();

                for (int dayIndex = 0; dayIndex < dayCount; dayIndex++)
                {
                    var day = days[dayIndex];

                    for (int startPeriod = 0; startPeriod + block.Length <= block.MaxPeriodExclusive; startPeriod++)
                    {
                        if (!IsPlacementFeasible(block, day, startPeriod, restrictions))
                        {
                            continue;
                        }

                        var variable = model.NewBoolVar($"s_b{blockIndex}_d{dayIndex}_p{startPeriod}");
                        blockVars.Add(variable);
                        result.Placements.Add(new BlockPlacement(block, dayIndex, startPeriod, variable));

                        long lateCoefficient = 0;
                        for (int offset = 0; offset < block.Length; offset++)
                        {
                            int period = startPeriod + offset;

                            foreach (int classId in block.ClassIds)
                            {
                                string unitKey = block.ParallelKeyForClass(classId) ?? $"B{blockIndex}";
                                AddCell(classCellTerms, (classId, dayIndex, period), unitKey, variable);
                            }

                            foreach (int teacherId in block.TeacherIds)
                            {
                                Add(teacherCellTerms, (teacherId, dayIndex, period), variable);
                                teacherDays.Add((teacherId, dayIndex));
                            }

                            lateCoefficient += HardSubjectLatePenalty(block, period);
                        }

                        foreach (var classSubject in block.ClassSubjects)
                        {
                            AddWeighted(subjectDayTerms, (classSubject.Id, dayIndex), variable, block.Length);
                        }

                        if (lateCoefficient > 0)
                        {
                            objectiveVars.Add(variable);
                            objectiveCoeffs.Add(lateCoefficient);
                        }
                    }
                }

                if (blockVars.Count == 0)
                {
                    var sample = block.ClassSubjects[0];
                    result.BuildErrors.Add(
                        $"Teacher {sample.Teacher.Name} has no available slot to place {sample.Subject.Name} for class {sample.Class.Name} after restrictions.");
                    continue;
                }

                model.Add(LinearExpr.Sum(blockVars) == 1);
            }

            if (result.HasErrors)
            {
                return result;
            }

            // --- 2. Class occupancy: one unit per cell, exact daily load, no holes. ---
            foreach (var classEntity in classes)
            {
                int periodCount = classEntity.MaxHoursPerDay;

                for (int dayIndex = 0; dayIndex < dayCount; dayIndex++)
                {
                    var occupancy = new BoolVar[periodCount];

                    for (int period = 0; period < periodCount; period++)
                    {
                        var occupancyVar = model.NewBoolVar($"occ_c{classEntity.Id}_d{dayIndex}_p{period}");
                        classCellTerms.TryGetValue((classEntity.Id, dayIndex, period), out var terms);
                        BindOccupancy(model, occupancyVar, terms, classEntity.Id, dayIndex, period);
                        occupancy[period] = occupancyVar;
                    }

                    int targetHours = dailyLoadPlan.GetTargetHours(classEntity.Id, days[dayIndex]);
                    model.Add(LinearExpr.Sum(occupancy) == targetHours);

                    // No holes: an occupied period implies the previous period is occupied,
                    // so occupied cells form the prefix 0..target-1.
                    for (int period = 0; period < periodCount - 1; period++)
                    {
                        model.Add(LinearExpr.WeightedSum(
                            new LinearExpr[] { occupancy[period], occupancy[period + 1] },
                            new long[] { 1, -1 }) >= 0);
                    }
                }
            }

            // --- 3. Subject daily maximum. ---
            var classSubjectsById = classSubjects.ToDictionary(classSubject => classSubject.Id);
            foreach (var entry in subjectDayTerms)
            {
                var classSubject = classSubjectsById[entry.Key.ClassSubjectId];
                model.Add(LinearExpr.WeightedSum(
                    entry.Value.Select(term => (LinearExpr)term.Variable),
                    entry.Value.Select(term => (long)term.Length))
                    <= classSubject.Subject.MaxHoursPerDay);
            }

            // --- 4. Teacher occupancy (no double-booking) + gap objective. ---
            var teacherIds = classSubjects.Select(classSubject => classSubject.TeacherId).Distinct();
            foreach (int teacherId in teacherIds)
            {
                for (int dayIndex = 0; dayIndex < dayCount; dayIndex++)
                {
                    var busy = new BoolVar[globalMaxPeriod];
                    for (int period = 0; period < globalMaxPeriod; period++)
                    {
                        var busyVar = model.NewBoolVar($"busy_t{teacherId}_d{dayIndex}_p{period}");
                        teacherCellTerms.TryGetValue((teacherId, dayIndex, period), out var terms);
                        BindToSum(model, busyVar, terms);
                        busy[period] = busyVar;
                    }

                    // A teacher idle all day has no gaps; skip the gap machinery entirely.
                    if (!teacherDays.Contains((teacherId, dayIndex)))
                    {
                        continue;
                    }

                    AddTeacherGapTerms(model, busy, objectiveVars, objectiveCoeffs, teacherId, dayIndex);
                }
            }

            // --- 5. Objective: minimize teacher gaps + hard-subject-late penalty. ---
            if (objectiveVars.Count > 0)
            {
                model.Minimize(LinearExpr.WeightedSum(objectiveVars, objectiveCoeffs));
            }

            return result;
        }

        private static bool IsPlacementFeasible(
            OrToolsBlock block,
            DayOfWeek day,
            int startPeriod,
            TeacherRestrictionHelper restrictions)
        {
            for (int offset = 0; offset < block.Length; offset++)
            {
                int period = startPeriod + offset;
                foreach (var classSubject in block.ClassSubjects)
                {
                    if (!restrictions.CanTeach(classSubject, day, period))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // Sets occupancy = "is this class cell used", collapsing lessons that share a
        // ParallelGroupId into a single unit. occupancy is boolean, so the implied
        // unit-sum <= 1 also enforces the class no-double-booking rule.
        private static void BindOccupancy(
            CpModel model,
            BoolVar occupancy,
            List<(string UnitKey, BoolVar Variable)>? terms,
            int classId,
            int dayIndex,
            int period)
        {
            if (terms == null || terms.Count == 0)
            {
                model.Add(occupancy == 0);
                return;
            }

            var unitIndicators = new List<LinearExpr>();

            foreach (var unit in terms.GroupBy(term => term.UnitKey))
            {
                var unitVars = unit.Select(term => term.Variable).ToList();
                if (unitVars.Count == 1)
                {
                    unitIndicators.Add(unitVars[0]);
                    continue;
                }

                // unitOccupied = OR(unitVars): co-teachers in the same cell count once.
                var unitOccupied = model.NewBoolVar($"unit_{classId}_{dayIndex}_{period}_{unit.Key}");
                foreach (var unitVar in unitVars)
                {
                    model.Add(LinearExpr.WeightedSum(
                        new LinearExpr[] { unitOccupied, unitVar }, new long[] { 1, -1 }) >= 0);
                }

                var orArgs = new List<LinearExpr> { unitOccupied };
                var orCoeffs = new List<long> { 1 };
                foreach (var unitVar in unitVars)
                {
                    orArgs.Add(unitVar);
                    orCoeffs.Add(-1);
                }

                model.Add(LinearExpr.WeightedSum(orArgs, orCoeffs) <= 0);
                unitIndicators.Add(unitOccupied);
            }

            // occupancy == sum(unitIndicators); boolean occupancy forces the sum to <= 1.
            var args = new List<LinearExpr>(unitIndicators) { occupancy };
            var coeffs = new List<long>();
            for (int index = 0; index < unitIndicators.Count; index++)
            {
                coeffs.Add(1);
            }

            coeffs.Add(-1);
            model.Add(LinearExpr.WeightedSum(args, coeffs) == 0);
        }

        private static void AddTeacherGapTerms(
            CpModel model,
            BoolVar[] busy,
            List<LinearExpr> objectiveVars,
            List<long> objectiveCoeffs,
            int teacherId,
            int dayIndex)
        {
            int periodCount = busy.Length;
            var busyBefore = new BoolVar[periodCount];
            var busyAfter = new BoolVar[periodCount];

            for (int period = 0; period < periodCount; period++)
            {
                busyBefore[period] = model.NewBoolVar($"before_t{teacherId}_d{dayIndex}_p{period}");
                model.AddMaxEquality(busyBefore[period], busy.Take(period + 1).Cast<LinearExpr>());

                busyAfter[period] = model.NewBoolVar($"after_t{teacherId}_d{dayIndex}_p{period}");
                model.AddMaxEquality(busyAfter[period], busy.Skip(period).Cast<LinearExpr>());
            }

            for (int period = 0; period < periodCount; period++)
            {
                // gap = 1 when the period is free but a lesson exists both before and after.
                var gap = model.NewBoolVar($"gap_t{teacherId}_d{dayIndex}_p{period}");
                model.Add(LinearExpr.WeightedSum(
                    new LinearExpr[] { gap, busy[period], busyBefore[period], busyAfter[period] },
                    new long[] { 1, 1, -1, -1 }) >= -1);

                objectiveVars.Add(gap);
                objectiveCoeffs.Add(1);
            }
        }

        private static long HardSubjectLatePenalty(OrToolsBlock block, int period)
        {
            if (period < ScheduleGradingSettings.HardSubjectLateStartHour)
            {
                return 0;
            }

            long penaltyPerSubject =
                (period - ScheduleGradingSettings.HardSubjectLateStartHour + 1) *
                ScheduleGradingSettings.HardSubjectLatePenaltyPerPeriod;

            return block.ClassSubjects.Count(IsHardSubject) * penaltyPerSubject;
        }

        private static bool IsHardSubject(ClassSubject classSubject)
        {
            return ScheduleGradingSettings.HardSubjectNameParts.Any(namePart =>
                classSubject.Subject.Name.Contains(namePart, StringComparison.OrdinalIgnoreCase));
        }

        // Binds target == sum(terms); also forces sum <= 1 because target is boolean.
        private static void BindToSum(CpModel model, BoolVar target, List<BoolVar>? terms)
        {
            var args = new List<LinearExpr>();
            var coeffs = new List<long>();

            if (terms != null)
            {
                foreach (var term in terms)
                {
                    args.Add(term);
                    coeffs.Add(1);
                }
            }

            args.Add(target);
            coeffs.Add(-1);

            model.Add(LinearExpr.WeightedSum(args, coeffs) == 0);
        }

        private static void Add<TKey>(Dictionary<TKey, List<BoolVar>> map, TKey key, BoolVar variable)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<BoolVar>();
                map[key] = list;
            }

            list.Add(variable);
        }

        private static void AddCell<TKey>(
            Dictionary<TKey, List<(string UnitKey, BoolVar Variable)>> map,
            TKey key,
            string unitKey,
            BoolVar variable)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<(string, BoolVar)>();
                map[key] = list;
            }

            list.Add((unitKey, variable));
        }

        private static void AddWeighted<TKey>(
            Dictionary<TKey, List<(BoolVar Variable, int Length)>> map,
            TKey key,
            BoolVar variable,
            int length)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = new List<(BoolVar, int)>();
                map[key] = list;
            }

            list.Add((variable, length));
        }
    }
}
