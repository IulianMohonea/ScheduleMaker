using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.ConstraintScheduling.Helpers;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Settings;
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
            TeacherRestrictionHelper restrictions,
            SchoolSettings settings,
            IReadOnlyList<FixedAssignment> fixedAssignments)
        {
            var result = new OrToolsScheduleModel();
            var model = result.Model;

            var days = ClassDailyLoadPlan.SchoolDays;
            int dayCount = days.Length;

            // Teacher double-booking is checked against wall-clock time, not the per-class
            // local period index: a morning class's local period 6 and an afternoon class's
            // local period 0 can be the same clock hour (e.g. 13:00) when the two shifts start
            // at different hours. We map each class's local period to an absolute clock period
            // (offset by its shift's starting hour) so a teacher occupies one shared timeline.
            int baseStartingHour = classes.Count == 0 ? 0 : classes.Min(classEntity => settings.GetStartingHour(classEntity));
            int clockPeriodCount = classes.Count == 0
                ? 0
                : classes.Max(classEntity => settings.GetStartingHour(classEntity) - baseStartingHour + settings.GetScheduleWindowPeriods(classEntity));

            // Each class is treated as occupying its home room for its whole day, so two classes
            // that share a home room (typically a morning class and the afternoon class that
            // reuses the room) may not both be in it at the same clock hour.
            var homeRoomByClass = ComputeHomeRooms(classes, classSubjects);

            // Coverage accumulators keyed by timetable cell.
            var classCellTerms = new Dictionary<(int ClassId, int Day, int Period), List<(string UnitKey, BoolVar Variable)>>();
            var teacherCellTerms = new Dictionary<(int TeacherId, int Day, int Period), List<BoolVar>>();
            var teacherDays = new HashSet<(int TeacherId, int Day)>();
            var subjectDayTerms = new Dictionary<(int ClassSubjectId, int Day), List<(BoolVar Variable, int Length)>>();

            // Per-(class-subject, cell) placement variables: every block placement that would put
            // this class-subject at this exact cell. Used to enforce HARD pins from OrarFix.
            var classSubjectCellTerms = new Dictionary<(int ClassSubjectId, int Day, int Period), List<BoolVar>>();

            // Room occupancy keyed by (home room, day, absolute clock period): one shared timeline
            // per physical room across both shifts, so morning/afternoon overlap is detected.
            var roomCellTerms = new Dictionary<(string Room, int Day, int ClockPeriod), List<BoolVar>>();

            var objectiveVars = new List<LinearExpr>();
            var objectiveCoeffs = new List<long>();

            // --- 1. Block-start variables + coverage + per-block "placed exactly once". ---
            for (int blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
            {
                var block = blocks[blockIndex];
                var blockVars = new List<BoolVar>();

                // Within a block every member lesson is taught at the same local period, so a
                // teacher's shift offset is that of any class they teach here. Mapping local ->
                // clock period per teacher keeps the same teacher's morning and afternoon lessons
                // on one comparable timeline.
                var teacherClockOffset = block.ClassSubjects
                    .GroupBy(classSubject => classSubject.TeacherId)
                    .ToDictionary(
                        group => group.Key,
                        group => settings.GetStartingHour(group.First().Class) - baseStartingHour);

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
                                int clockPeriod = teacherClockOffset[teacherId] + period;
                                Add(teacherCellTerms, (teacherId, dayIndex, clockPeriod), variable);
                                teacherDays.Add((teacherId, dayIndex));
                            }

                            foreach (var classSubject in block.ClassSubjects)
                            {
                                Add(classSubjectCellTerms, (classSubject.Id, dayIndex, period), variable);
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

            // --- 1b. HARD pins: force each pinned class-subject to occupy its exact cell. ---
            // Forcing the sum of all placements covering the cell to 1 pins the lesson there;
            // "placed exactly once" + "<=1 unit per class cell" reconcile the remaining hours.
            foreach (var pin in fixedAssignments)
            {
                int dayIndex = Array.IndexOf(days, pin.Day);
                if (dayIndex < 0)
                {
                    continue;
                }

                if (classSubjectCellTerms.TryGetValue((pin.ClassSubject.Id, dayIndex, pin.Period), out var pinVars) &&
                    pinVars.Count > 0)
                {
                    model.Add(LinearExpr.Sum(pinVars) == 1);
                }
                else
                {
                    result.BuildErrors.Add(
                        $"Fixed lesson {pin.ClassSubject.Class.Name}/{pin.ClassSubject.Subject.Name} ({pin.ClassSubject.Teacher.Name}) " +
                        $"cannot be placed at {pin.Day} {pin.ClockHour}:00 — no feasible placement " +
                        "(teacher restriction, class window, or consecutive-hour rule).");
                }
            }

            if (result.HasErrors)
            {
                return result;
            }

            // --- 2. Class occupancy: one unit per cell, exact daily load, no holes. ---
            foreach (var classEntity in classes)
            {
                int periodCount = settings.GetScheduleWindowPeriods(classEntity);
                int clockOffset = settings.GetStartingHour(classEntity) - baseStartingHour;
                homeRoomByClass.TryGetValue(classEntity.Id, out string? homeRoom);

                for (int dayIndex = 0; dayIndex < dayCount; dayIndex++)
                {
                    var occupancy = new BoolVar[periodCount];

                    for (int period = 0; period < periodCount; period++)
                    {
                        var occupancyVar = model.NewBoolVar($"occ_c{classEntity.Id}_d{dayIndex}_p{period}");
                        classCellTerms.TryGetValue((classEntity.Id, dayIndex, period), out var terms);
                        BindOccupancy(model, occupancyVar, terms, classEntity.Id, dayIndex, period);
                        occupancy[period] = occupancyVar;

                        // The class holds its home room whenever it has a lesson, on the shared
                        // cross-shift clock timeline.
                        if (!string.IsNullOrEmpty(homeRoom))
                        {
                            Add(roomCellTerms, (homeRoom, dayIndex, clockOffset + period), occupancyVar);
                        }
                    }

                    int targetHours = dailyLoadPlan.GetTargetHours(classEntity.Id, days[dayIndex]);
                    model.Add(LinearExpr.Sum(occupancy) == targetHours);

                    if (classEntity.IsMorningShift)
                    {
                        // Morning classes start at the shift's first hour: an occupied period
                        // implies the previous one is occupied, so cells form the prefix 0..target-1.
                        for (int period = 0; period < periodCount - 1; period++)
                        {
                            model.Add(LinearExpr.WeightedSum(
                                new LinearExpr[] { occupancy[period], occupancy[period + 1] },
                                new long[] { 1, -1 }) >= 0);
                        }
                    }
                    else
                    {
                        // Afternoon classes may begin later than the shift's first hour when their
                        // shared room is still busy, but their lessons must stay one contiguous run
                        // (no internal gaps). "edge[p] = a lesson starts at p" with at most one edge
                        // forbids a second run; minimizing the start index keeps them as early as
                        // the room constraint allows.
                        AddFloatingDayStart(model, occupancy, objectiveVars, objectiveCoeffs, $"c{classEntity.Id}_d{dayIndex}");
                    }
                }
            }

            // --- 2b. Shared classroom: at most one class in a room at any clock hour. ---
            foreach (var entry in roomCellTerms)
            {
                if (entry.Value.Count > 1)
                {
                    model.Add(LinearExpr.Sum(entry.Value) <= 1);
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
                    var busy = new BoolVar[clockPeriodCount];
                    for (int period = 0; period < clockPeriodCount; period++)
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

        // Lets a class day begin after the shift's first period while keeping its lessons in a
        // single contiguous run, and biases the start as early as the room constraint allows.
        private static void AddFloatingDayStart(
            CpModel model,
            BoolVar[] occupancy,
            List<LinearExpr> objectiveVars,
            List<long> objectiveCoeffs,
            string namePrefix)
        {
            int periodCount = occupancy.Length;
            var edges = new List<LinearExpr>(periodCount);

            for (int period = 0; period < periodCount; period++)
            {
                var edge = model.NewBoolVar($"start_{namePrefix}_p{period}");

                // edge is forced on at every rising edge of occupancy:
                // edge >= occupancy[p] - occupancy[p-1] (and >= occupancy[0] when p == 0).
                if (period == 0)
                {
                    model.Add(LinearExpr.WeightedSum(
                        new LinearExpr[] { occupancy[0], edge }, new long[] { 1, -1 }) <= 0);
                }
                else
                {
                    model.Add(LinearExpr.WeightedSum(
                        new LinearExpr[] { occupancy[period], occupancy[period - 1], edge },
                        new long[] { 1, -1, -1 }) <= 0);
                }

                edges.Add(edge);

                // Later run-starts cost more, so the day starts as early as feasible.
                if (period > 0)
                {
                    objectiveVars.Add(edge);
                    objectiveCoeffs.Add((long)period * ScheduleGradingSettings.AfternoonLateStartPenaltyPerPeriod);
                }
            }

            // At most one run start => occupied cells form a single contiguous block (no holes).
            model.Add(LinearExpr.Sum(edges) <= 1);
        }

        // Each class's home room is the room its lessons use most (weighted by weekly hours),
        // derived from the import's PreferredClassroom. This mirrors the exporter's home-room
        // choice so the displayed room-centric layout matches the scheduled occupancy.
        private static Dictionary<int, string> ComputeHomeRooms(List<Class> classes, List<ClassSubject> classSubjects)
        {
            var subjectsByClass = classSubjects
                .GroupBy(classSubject => classSubject.ClassId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var homeRooms = new Dictionary<int, string>();
            foreach (var classEntity in classes)
            {
                if (!subjectsByClass.TryGetValue(classEntity.Id, out var subjects))
                {
                    homeRooms[classEntity.Id] = string.Empty;
                    continue;
                }

                var roomWeights = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var classSubject in subjects)
                {
                    foreach (var room in SplitRooms(classSubject.PreferredClassroom))
                    {
                        roomWeights[room] = roomWeights.GetValueOrDefault(room) + Math.Max(1, classSubject.NumberOfHoursPerWeek);
                    }
                }

                homeRooms[classEntity.Id] = roomWeights.Count == 0
                    ? string.Empty
                    : roomWeights.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First().Key;
            }

            return homeRooms;
        }

        private static IEnumerable<string> SplitRooms(string? rooms)
        {
            if (string.IsNullOrWhiteSpace(rooms))
            {
                yield break;
            }

            foreach (var part in rooms.Split(new[] { ',', ';', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string trimmed = part.Trim();
                if (trimmed.Length > 0)
                {
                    yield return trimmed;
                }
            }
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
