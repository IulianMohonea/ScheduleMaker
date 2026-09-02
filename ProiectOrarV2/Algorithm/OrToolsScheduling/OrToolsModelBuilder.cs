using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.Classrooms;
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

            // Every class starts at the same hour, so a class's local period index *is* its offset
            // into the shared clock timeline a teacher and a room are booked on — the two axes only
            // differ by SchoolSettings.StartingHour. (They did not always: with a morning and an
            // afternoon shift, one class's period 6 and another's period 0 were both 13:00, and this
            // is where that was reconciled. Keeping the shared timeline explicit costs nothing and
            // is what the teacher and room constraints below are indexed by.)
            int clockPeriodCount = classes.Count == 0
                ? 0
                : classes.Max(settings.GetScheduleWindowPeriods);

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

            // Room occupancy keyed by (room, day, absolute clock period): one shared timeline per
            // physical room, so any two classes that would be in it at the same time collide. Two
            // kinds of claim land here — a class holds its home room for every hour it is taught,
            // and a lesson holds every *other* room its assignment declares (the labs, the language
            // rooms). Rooms are upper-cased into the key because the catalog's spelling is not
            // authoritative; ClassroomHelper compares them the same way.
            var roomCellTerms = new Dictionary<(string Room, int Day, int ClockPeriod), List<BoolVar>>();

            // One claim variable per (room, cell, *room owner*), where the owner is the combined
            // lesson a lesson belongs to or else its class — exactly who ClassroomHelper says may
            // share a room. Everything that owner puts in that room at that hour raises this one
            // claim, so a class's own parallel groups and the classes of one combined lesson never
            // collide with each other, while two different owners do. The claim is only ever forced
            // *up* (placement ⇒ claim) and appears only in "≤ 1" sums, so it can never rule out a
            // placement the room rule allows.
            var roomClaimVars = new Dictionary<(string Room, int Day, int ClockPeriod, string Owner), BoolVar>();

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
                                // The period index *is* the clock period: one day, one first hour for
                                // every class, so a teacher's lessons are already comparable.
                                Add(teacherCellTerms, (teacherId, dayIndex, period), variable);
                                teacherDays.Add((teacherId, dayIndex));
                            }

                            foreach (var classSubject in block.ClassSubjects)
                            {
                                Add(classSubjectCellTerms, (classSubject.Id, dayIndex, period), variable);

                                // Every room this lesson declares beyond its class's home room: the
                                // lab or the language room it is actually taught in, which another
                                // class may declare too. The home room is skipped because the class
                                // occupancy variable in section 2 already claims it — claiming it
                                // here as well would make the class collide with its own lesson.
                                homeRoomByClass.TryGetValue(classSubject.ClassId, out string? lessonHomeRoom);
                                foreach (string room in ClassroomHelper.GetOccupiedRooms(classSubject))
                                {
                                    if (ClassroomHelper.RoomEquals(room, lessonHomeRoom))
                                    {
                                        continue;
                                    }

                                    var claim = GetRoomClaim(
                                        model, roomCellTerms, roomClaimVars,
                                        RoomKey(room), dayIndex, period, RoomOwnerKey(classSubject));
                                    model.AddImplication(variable, claim);
                                }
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
                            Add(roomCellTerms, (RoomKey(homeRoom), dayIndex, period), occupancyVar);
                        }
                    }

                    int targetHours = dailyLoadPlan.GetTargetHours(classEntity.Id, days[dayIndex]);
                    model.Add(LinearExpr.Sum(occupancy) == targetHours);

                    // Every class may begin later than the day's first hour when its shared room is
                    // still busy, but its lessons must stay one contiguous run (no internal gaps).
                    // "edge[p] = a lesson starts at p" with at most one edge forbids a second run;
                    // minimizing the start index keeps the day as early as the rooms allow.
                    //
                    // This used to be the *afternoon* rule, with morning classes pinned to a prefix
                    // starting at period 0. There is one shift now, so pinning would put every class
                    // in the building at 07:30 and no two of them could share a room — the floating
                    // start is what makes a second class in the same room possible at all, and which
                    // classes end up late is decided by the rooms rather than by a shift flag.
                    AddFloatingDayStart(model, occupancy, objectiveVars, objectiveCoeffs, $"c{classEntity.Id}_d{dayIndex}");
                }
            }

            // --- 2b. Shared classroom: at most one class in a room at any clock hour. ---
            // Covers both claim kinds gathered above: home rooms (a morning class and the afternoon
            // class that reuses its room) and the extra rooms lessons declare (one German group in
            // room 41 at a time, one class in the lab at a time). Two classes taught *together* are
            // one block placement and therefore one term, so a combined lesson is never a clash.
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
                if (classSubject.Subject.MaxHoursPerDay is not int subjectDailyLimit)
                {
                    // No limit set: the subject may take as many of the day's hours as its weekly
                    // total allows, so there is no constraint to add at all.
                    continue;
                }

                model.Add(LinearExpr.WeightedSum(
                    entry.Value.Select(term => (LinearExpr)term.Variable),
                    entry.Value.Select(term => (long)term.Length))
                    <= subjectDailyLimit);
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

        private static IEnumerable<string> SplitRooms(string? rooms) => ClassroomHelper.SplitRooms(rooms);

        // One shared spelling for a room, so the home-room claims and the per-lesson claims land
        // on the same key.
        private static string RoomKey(string room) => room.ToUpperInvariant();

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

        // The room claim of one owner at one cell, created (and added to the room's "≤ 1" sum) the
        // first time that owner needs it.
        private static BoolVar GetRoomClaim(
            CpModel model,
            Dictionary<(string Room, int Day, int ClockPeriod), List<BoolVar>> roomCellTerms,
            Dictionary<(string Room, int Day, int ClockPeriod, string Owner), BoolVar> roomClaimVars,
            string room,
            int dayIndex,
            int period,
            string owner)
        {
            var key = (room, dayIndex, period, owner);
            if (roomClaimVars.TryGetValue(key, out var claim))
            {
                return claim;
            }

            claim = model.NewBoolVar($"room_{room}_d{dayIndex}_p{period}_{owner}");
            roomClaimVars[key] = claim;
            Add(roomCellTerms, (room, dayIndex, period), claim);
            return claim;
        }

        // Who holds a room: the combined lesson a lesson belongs to, else its class. Mirrors
        // ClassroomHelper.MayShareRoom — two lessons with the same owner share one claim.
        private static string RoomOwnerKey(ClassSubject classSubject)
        {
            return string.IsNullOrWhiteSpace(classSubject.SharedLessonGroupId)
                ? $"c{classSubject.ClassId}"
                : $"s{classSubject.SharedLessonGroupId}";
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
