using Google.OrTools.Sat;
using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.ScheduleGrading;
using ProiectOrarV2.Algorithm.Scheduling;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.OrToolsScheduling
{
    /// <summary>
    /// Translates the scheduling domain into a CP-SAT model. Every rule
    /// <c>Schedule.GetConflicts</c> validates after the fact is a structural constraint here, plus
    /// the objective the validator has no opinion about (teacher gaps, late hard subjects, late day
    /// starts).
    ///
    /// Variables are block-start booleans <c>s[block, day, startPeriod]</c>. A block of length L
    /// placed at startPeriod occupies the L consecutive cells startPeriod..+L-1, which natively
    /// encodes MinConsecutiveHours and the co-placement of a synchronized group.
    ///
    /// <para><b>No exemptions.</b> Every block is its own occupancy <i>unit</i>: one class cell,
    /// one teacher hour, whatever it covers — and two units in one cell collide, whichever lessons
    /// they are. (The parallel-group and combined-lesson exemptions that used to merge units were
    /// retired; <c>BindUnitSum</c> is kept because it is the cell counter.)</para>
    ///
    /// <para><b>Classrooms.</b> One room holds one class at a time, and that is a hard constraint:
    /// per (room, clock period) at most one <i>claim</i>, where a claim belongs to a room
    /// <i>owner</i> — the class — so that two lessons of one class (which cannot share a cell
    /// anyway) never raise two. A lesson whose catalog row names several rooms needs <b>one</b> of them
    /// (<c>placement ⇒ claim(r₁) ∨ claim(r₂) …</c>), and the room it ends up in is stamped on the
    /// slot; that choice is the only give in the rule. Same rule as
    /// <c>Schedule.GetConflicts</c>.</para>
    /// </summary>
    internal static class OrToolsModelBuilder
    {
        public static OrToolsScheduleModel Build(
            List<Class> classes,
            List<ClassSubject> classSubjects,
            List<ScheduleBlock> blocks,
            ClassDailyLoadPlan dailyLoadPlan,
            ClassDayWindows windows,
            TeacherRestrictionHelper restrictions,
            SchoolSettings settings,
            IReadOnlyList<FixedAssignment> fixedAssignments)
        {
            var result = new OrToolsScheduleModel();
            var model = result.Model;

            var days = ClassDailyLoadPlan.SchoolDays;
            int dayCount = days.Length;

            // One period axis for the whole school: period p is the same clock hour for every
            // class, whichever shift it is on, so a teacher's and a room's bookings are directly
            // comparable. A shift moves only *where in this axis* a class's day may sit — its
            // ClassDayWindow — never what a period means. (It used to move the origin: an afternoon
            // class's period 0 meant 11:00 while a morning class's meant 07:00, and every check had
            // to know which axis it was on.)
            int clockPeriodCount = settings.PeriodsPerDay;

            // Coverage accumulators keyed by timetable cell. Every block is its own unit, so the unit
            // key is the block's index (see the class doc).
            var classCellTerms = new Dictionary<(int ClassId, int Day, int Period), List<(string UnitKey, BoolVar Variable)>>();
            var teacherCellTerms = new Dictionary<(int TeacherId, int Day, int Period), List<(string UnitKey, BoolVar Variable)>>();
            var teacherDays = new HashSet<(int TeacherId, int Day)>();
            var subjectDayTerms = new Dictionary<(int ClassSubjectId, int Day), List<(BoolVar Variable, int Length)>>();

            // Per-(class-subject, cell) placement variables: every block placement that would put
            // this class-subject at this exact cell. Used to enforce HARD pins from OrarFix.
            var classSubjectCellTerms = new Dictionary<(int ClassSubjectId, int Day, int Period), List<BoolVar>>();

            // One claim variable per (room, cell, *room owner*), where the owner is the combined
            // lesson a lesson belongs to or else its class — exactly who ClassroomHelper says may
            // share a room. Everything that owner puts in that room at that hour raises this one
            // claim, so a class's own split groups and the classes of one combined lesson never
            // collide with each other, while two different owners do. The claim is only ever forced
            // *up* (placement ⇒ claim) and appears only in "≤ 1" sums, so it can never rule out a
            // placement the room rule allows. Rooms are upper-cased into the key because the
            // catalog's spelling is not authoritative; ClassroomHelper compares them the same way.
            var roomClaimVars = new Dictionary<RoomClaimKey, BoolVar>();

            // Kept so a solved model can say which room a multi-room lesson ended up in: the
            // reader stamps that on the slot, and the validator reads the stamp.
            result.RoomClaims = roomClaimVars;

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

                    for (int startPeriod = block.MinPeriodInclusive;
                        startPeriod + block.Length <= block.MaxPeriodExclusive;
                        startPeriod++)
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

                            string unitKey = $"B{blockIndex}";

                            foreach (int classId in block.ClassIds)
                            {
                                AddUnitTerm(classCellTerms, (classId, dayIndex, period), unitKey, variable);
                            }

                            foreach (int teacherId in block.TeacherIds)
                            {
                                // The period index *is* the clock period: one day, one first hour for
                                // every class, so a teacher's lessons are already comparable.
                                AddUnitTerm(teacherCellTerms, (teacherId, dayIndex, period), unitKey, variable);
                                teacherDays.Add((teacherId, dayIndex));
                            }

                            foreach (var classSubject in block.ClassSubjects)
                            {
                                Add(classSubjectCellTerms, (classSubject.Id, dayIndex, period), variable);

                                // The rooms this lesson could be in, on the clock timeline. Nothing
                                // is claimed for a lesson the catalog gives no room — the app must
                                // not invent one. With several rooms the lesson needs just one of
                                // them, which is how a class whose usual room is taken still gets
                                // its hour; with one room, that room.
                                var candidates = ClassroomHelper.GetOccupiedRooms(classSubject)
                                    .Select(room => GetRoomClaim(model, roomClaimVars, new RoomClaimKey(
                                        RoomKey(room), dayIndex, period, RoomOwnerKey(classSubject))))
                                    .ToList();

                                if (candidates.Count == 1)
                                {
                                    model.AddImplication(variable, candidates[0]);
                                }
                                else if (candidates.Count > 1)
                                {
                                    var literals = new List<ILiteral> { variable.Not() };
                                    literals.AddRange(candidates);
                                    model.AddBoolOr(literals);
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
                    result.BuildErrors.Add(DescribeEmptyDomain(block, days, restrictions, settings));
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
            //
            // Each of those constraints is enforced by a literal of its own, and every literal is
            // added to the model as an ASSUMPTION. Assuming them all is the same model as forcing
            // them — but an infeasible solve can then hand back the assumptions that suffice to
            // prove it, which is the difference between "no timetable exists" and "these four fixed
            // lessons cannot all be kept". A board kept from the last run is a thousand pins, so
            // without that there is nothing to act on.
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
                    var kept = model.NewBoolVar(
                        $"pin_cs{pin.ClassSubject.Id}_d{dayIndex}_p{pin.Period}");
                    model.Add(LinearExpr.Sum(pinVars) == 1).OnlyEnforceIf(kept);
                    model.AddAssumption(kept);
                    result.PinAssumptions.Add(new PinAssumption(kept, pin));
                }
                else
                {
                    result.BuildErrors.Add(
                        $"Fixed lesson {pin.ClassSubject.Class.Name}/{pin.ClassSubject.Subject.Name} ({pin.ClassSubject.Teacher.Name}) " +
                        $"cannot be placed at {pin.Day} {pin.ClockHour}:00 — no feasible placement " +
                        "(teacher restriction, blocked hour, class window, or consecutive-hour rule).");
                }
            }

            if (result.HasErrors)
            {
                return result;
            }

            // --- 2. Class occupancy: one unit per cell, exact daily load, no holes. ---
            foreach (var classEntity in classes)
            {
                // Only the periods the class's shift (and its own daily limit) allow: an afternoon
                // class has no cells before 11:30, so it has no occupancy variables there either.
                var window = windows.For(classEntity);

                for (int dayIndex = 0; dayIndex < dayCount; dayIndex++)
                {
                    var occupancy = new Dictionary<int, BoolVar>();

                    foreach (int period in window.Periods())
                    {
                        var occupancyVar = model.NewBoolVar($"occ_c{classEntity.Id}_d{dayIndex}_p{period}");
                        classCellTerms.TryGetValue((classEntity.Id, dayIndex, period), out var terms);
                        BindUnitSum(model, occupancyVar, terms, $"unit_c{classEntity.Id}_d{dayIndex}_p{period}");
                        occupancy[period] = occupancyVar;
                    }

                    int targetHours = dailyLoadPlan.GetTargetHours(classEntity.Id, days[dayIndex]);
                    model.Add(LinearExpr.Sum(occupancy.Values) == targetHours);

                    // A class's lessons are one contiguous run, and BOTH ends of its shift are
                    // hard: a morning class starts at 07:30 or 08:30 and never later, an afternoon
                    // one at 11:30 or later. Between those bounds the start is free and merely
                    // priced (LateDayStartPenaltyPerPeriod), so an afternoon class sits at 11:30
                    // unless the rooms and teachers leave nothing earlier — "or 13:30 if needed".
                    //
                    // Hours somebody blocked for this class are skipped rather than counted as gaps
                    // (nothing may be scheduled into them, so a block mid-day would otherwise make
                    // the day unschedulable), so "the shift's first hour" means the first one free.
                    // Schedule.GetClassScheduleHoleConflicts skips them the same way.
                    var availablePeriods = window.Periods()
                        .Where(period => !classEntity.BlockedSlots.Any(slot => slot.Blocks(days[dayIndex], period)))
                        .ToList();

                    AddContiguousDay(
                        model, occupancy, availablePeriods, window.FirstPeriod,
                        settings.GetLatestStartPeriod(classEntity),
                        objectiveVars, objectiveCoeffs, $"c{classEntity.Id}_d{dayIndex}");
                }
            }

            // --- 2b. Shared classroom: one room, one class, HARD. ---
            // At most one claim per (room, clock period). One class's split groups and the classes of
            // one combined lesson raise a single claim between them, so they share the room; anything
            // else may not. The give is in the claim, not in this sum: a lesson whose catalog row
            // names several rooms only needs one of them (section 1), so a class whose usual room is
            // busy can still be taught — provided the workbook says where.
            foreach (var cell in roomClaimVars.GroupBy(entry => (entry.Key.Room, entry.Key.Day, entry.Key.ClockPeriod)))
            {
                var claims = cell.Select(entry => (LinearExpr)entry.Value).ToList();
                if (claims.Count > 1)
                {
                    model.Add(LinearExpr.Sum(claims) <= 1);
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
                        BindUnitSum(model, busyVar, terms, $"unit_t{teacherId}_d{dayIndex}_p{period}");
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

            // --- 5. Objective: teacher gaps + hard-subject-late + late day starts + room overlaps. ---
            if (objectiveVars.Count > 0)
            {
                model.Minimize(LinearExpr.WeightedSum(objectiveVars, objectiveCoeffs));
            }

            return result;
        }

        private static bool IsPlacementFeasible(
            ScheduleBlock block,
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

        /// <summary>
        /// Why a block has nowhere to go, in the words of whatever ruled its slots out — a day too
        /// short for the consecutive run it needs, or the restrictions and blocked hours that took
        /// every cell. "Teacher X has no available slot" was the old message for all of these, which
        /// sent the reader looking at the wrong catalog page.
        /// </summary>
        private static string DescribeEmptyDomain(
            ScheduleBlock block,
            DayOfWeek[] days,
            TeacherRestrictionHelper restrictions,
            SchoolSettings settings)
        {
            var sample = block.ClassSubjects[0];
            string lesson = $"{sample.Class.Name}/{sample.Subject.Name} ({sample.Teacher.Name})";

            if (block.Length > block.Window.PeriodCount)
            {
                string when = block.Window.PeriodCount <= 0
                    ? "its classes' shifts leave it no hour in common"
                    : $"the hours its classes have in common are only {block.Window.PeriodCount} period(s) long " +
                      $"({settings.FormatClockHour(settings.StartingHour + block.MinPeriodInclusive)}–" +
                      $"{settings.FormatClockHour(settings.StartingHour + block.MaxPeriodExclusive)})";

                return $"{lesson} needs {block.Length} consecutive hour(s), but {when}.";
            }

            var reasons = new List<string>();
            foreach (var day in days)
            {
                if (reasons.Count >= 3)
                {
                    break;
                }

                for (int startPeriod = block.MinPeriodInclusive;
                    startPeriod + block.Length <= block.MaxPeriodExclusive;
                    startPeriod++)
                {
                    for (int offset = 0; offset < block.Length && reasons.Count < 3; offset++)
                    {
                        foreach (var classSubject in block.ClassSubjects)
                        {
                            string? reason = restrictions.GetRestrictionViolation(
                                classSubject, day, startPeriod + offset);

                            if (reason != null && !reasons.Contains(reason))
                            {
                                reasons.Add(reason);
                            }
                        }
                    }
                }
            }

            string blockedBy = reasons.Count == 0
                ? "no reason recorded"
                : string.Join("; ", reasons);

            return $"{lesson} has no free slot left for a {block.Length}-hour run — every one is " +
                $"taken by a restriction or a blocked hour ({blockedBy}).";
        }

        /// <summary>
        /// Binds <paramref name="target"/> to the number of <i>units</i> covering a cell: the terms
        /// are grouped by unit key, each group OR-ed into one indicator, and the indicators summed.
        /// Because the target is a boolean, that sum is also forced to ≤ 1 — which is exactly the
        /// "no double-booking, except for the exempt groups" rule for both a class cell (parallel
        /// groups) and a teacher's hour (combined lessons).
        /// </summary>
        private static void BindUnitSum(
            CpModel model,
            BoolVar target,
            List<(string UnitKey, BoolVar Variable)>? terms,
            string namePrefix)
        {
            if (terms == null || terms.Count == 0)
            {
                model.Add(target == 0);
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

                // unitOccupied = OR(unitVars): everything in one unit counts once.
                var unitOccupied = model.NewBoolVar($"{namePrefix}_{unit.Key}");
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

            // target == sum(unitIndicators); a boolean target forces the sum to <= 1.
            var args = new List<LinearExpr>(unitIndicators) { target };
            var coeffs = new List<long>();
            for (int index = 0; index < unitIndicators.Count; index++)
            {
                coeffs.Add(1);
            }

            coeffs.Add(-1);
            model.Add(LinearExpr.WeightedSum(args, coeffs) == 0);
        }

        /// <summary>
        /// Keeps a class's lessons in one contiguous run inside its window, and prices how late that
        /// run begins so it sits at the shift's first free hour unless something forces it later.
        /// </summary>
        /// <param name="availablePeriods">
        /// The periods that could hold a lesson, in order — the class's window minus its blocked
        /// hours. Contiguity is required along <i>this</i> sequence, so a blocked hour neither counts
        /// as a gap nor forces the run to reach it, and the shift's first hour means the first hour
        /// of it that is actually free.
        /// </param>
        /// <param name="latestStartPeriod">
        /// The last period the run may begin at — the morning shift's 08:30 bound, or the end of the
        /// window for an afternoon class. Hard: a rising edge past it is forced to 0.
        /// </param>
        private static void AddContiguousDay(
            CpModel model,
            IReadOnlyDictionary<int, BoolVar> occupancy,
            IReadOnlyList<int> availablePeriods,
            int shiftFirstPeriod,
            int latestStartPeriod,
            List<LinearExpr> objectiveVars,
            List<long> objectiveCoeffs,
            string namePrefix)
        {

            var edges = new List<LinearExpr>(availablePeriods.Count);

            for (int index = 0; index < availablePeriods.Count; index++)
            {
                int period = availablePeriods[index];
                var edge = model.NewBoolVar($"start_{namePrefix}_p{period}");

                // edge is forced on at every rising edge along the available sequence:
                // edge >= occ[available[i]] - occ[available[i-1]] (and >= occ[available[0]] at i == 0).
                if (index == 0)
                {
                    model.Add(LinearExpr.WeightedSum(
                        new LinearExpr[] { occupancy[period], edge }, new long[] { 1, -1 }) <= 0);
                }
                else
                {
                    model.Add(LinearExpr.WeightedSum(
                        new LinearExpr[] { occupancy[period], occupancy[availablePeriods[index - 1]], edge },
                        new long[] { 1, -1, -1 }) <= 0);
                }

                edges.Add(edge);

                // Past the shift's latest start there is no legal beginning at all: a morning class
                // may not open its day in the afternoon because a room was busy.
                if (period > latestStartPeriod)
                {
                    model.Add(edge == 0);
                }

                // Later run-starts cost more, and cost more than any room overlap they could save
                // (see LateDayStartPenaltyPerPeriod), so a class begins at its shift's hour unless a
                // HARD constraint leaves it nowhere else. Measured from the shift's own first period,
                // not from 07:30 — an afternoon class beginning at 11:30 is on time, not four
                // periods late.
                if (index > 0)
                {
                    objectiveVars.Add(edge);
                    objectiveCoeffs.Add(
                        (long)(period - shiftFirstPeriod) * ScheduleGradingSettings.LateDayStartPenaltyPerPeriod);
                }
            }

            if (edges.Count > 0)
            {
                // At most one run start => occupied cells form a single contiguous block (no holes).
                model.Add(LinearExpr.Sum(edges) <= 1);
            }
        }

        // One shared spelling for a room, so every claim for it lands on the same key.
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
                // gap = 1 when the period is free but a lesson exists both before and after. Summing
                // these is TeacherScheduleHoleScorer's count of hole *hours* exactly.
                var gap = model.NewBoolVar($"gap_t{teacherId}_d{dayIndex}_p{period}");
                model.Add(LinearExpr.WeightedSum(
                    new LinearExpr[] { gap, busy[period], busyBefore[period], busyAfter[period] },
                    new long[] { 1, 1, -1, -1 }) >= -1);

                objectiveVars.Add(gap);
                objectiveCoeffs.Add(1);
            }
        }

        // Mirrors HardSubjectLateScorer: one penalty per member lesson per covered late period,
        // which is one penalty per TimeSlot the reader will emit.
        private static long HardSubjectLatePenalty(ScheduleBlock block, int period)
        {
            if (period < ScheduleGradingSettings.HardSubjectLateStartHour)
            {
                return 0;
            }

            long penaltyPerSubject =
                (period - ScheduleGradingSettings.HardSubjectLateStartHour + 1) *
                ScheduleGradingSettings.HardSubjectLatePenaltyPerPeriod;

            return block.ClassSubjects.Count(
                classSubject => ScheduleGradingSettings.IsHardSubject(classSubject.Subject.Name)) * penaltyPerSubject;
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

        // The room claim of one owner at one cell, created the first time that owner needs it.
        private static BoolVar GetRoomClaim(
            CpModel model, Dictionary<RoomClaimKey, BoolVar> roomClaimVars, RoomClaimKey key)
        {
            if (roomClaimVars.TryGetValue(key, out var claim))
            {
                return claim;
            }

            claim = model.NewBoolVar($"room_{key.Room}_d{key.Day}_p{key.ClockPeriod}_{key.Owner}");
            roomClaimVars[key] = claim;
            return claim;
        }

        // Who holds a room: the class. Mirrors ClassroomHelper.MayShareRoom — two lessons with the
        // same owner share one claim, and only lessons of one class may.
        private static string RoomOwnerKey(ClassSubject classSubject) => $"c{classSubject.ClassId}";

        private static void AddUnitTerm<TKey>(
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
