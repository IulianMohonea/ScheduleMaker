using ProiectOrarV2.Algorithm.Classrooms;
using ProiectOrarV2.Algorithm.FixedSchedule;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;

namespace ProiectOrarV2.Algorithm.Scheduling
{
    /// <summary>
    /// Counting arguments that prove a catalog cannot be timetabled at all, run <b>before</b> the
    /// solver is built. Every check here is a pigeonhole: more hours are required of a teacher, a
    /// class or a room than that teacher, class or room has slots to give. None of them looks at
    /// interactions, so passing them all means nothing — but failing one means no timetable exists,
    /// and saying which resource ran out is far more useful than 30 seconds of solving followed by
    /// <c>INFEASIBLE</c>.
    /// </summary>
    /// <remarks>
    /// These checks were the early-first engine's "pre-flight" pass. They are the part of it worth
    /// keeping: the diagnosis does not depend on how the timetable is searched for, so it now lives
    /// beside the daily-load plan and is called by <c>OrToolsScheduleAlgorithm</c>.
    /// </remarks>
    public static class ScheduleFeasibilityChecker
    {
        /// <summary>
        /// Every reason this catalog has no timetable, in the order teacher → assignment → class →
        /// classroom. Empty when nothing is provably over-subscribed.
        /// </summary>
        /// <param name="windows">
        /// The day windows the run will use — the shift windows, widened by any pin. Omit it and the
        /// settings' own windows are used, which is right for a catalog nobody has pinned into.
        /// </param>
        /// <param name="pins">
        /// The HARD pins the run will be given — an OrarFix workbook's, and every lesson the web
        /// editor's board is keeping. They are counted against the same plan the model enforces, so
        /// a board that no longer fits the catalog it was made from is named here instead of coming
        /// back as a bare <c>INFEASIBLE</c>.
        /// </param>
        public static List<string> FindBlockingProblems(
            IEnumerable<Class> classes,
            IEnumerable<ClassSubject> classSubjects,
            SchoolSettings settings,
            ClassDayWindows? windows = null,
            IEnumerable<FixedAssignment>? pins = null)
        {
            var selectedClasses = classes.ToList();
            var selectedClassSubjects = classSubjects.ToList();
            var restrictions = new TeacherRestrictionHelper(settings);
            windows ??= ClassDayWindows.Build(selectedClasses, settings, Array.Empty<FixedAssignment>());

            var problems = new List<string>();
            problems.AddRange(FindTeacherCapacityProblems(selectedClassSubjects, restrictions));
            problems.AddRange(FindAssignmentCapacityProblems(selectedClassSubjects, restrictions));
            problems.AddRange(FindClassDayProblems(selectedClasses, selectedClassSubjects, settings, windows));
            problems.AddRange(FindClassroomCapacityProblems(
                selectedClasses, selectedClassSubjects, settings, windows));
            problems.AddRange(FindPinProblems(selectedClasses, selectedClassSubjects, windows, pins));

            return problems;
        }

        // What the pins alone already make impossible. A pin is HARD, so more pinned hours than a
        // day plans for — or than an assignment has in the week — is a contradiction the model can
        // only report as INFEASIBLE. It is the ordinary way a kept timetable goes wrong: the board
        // was produced under a catalog that has since lost hours, and every hour of it is being
        // asked for anyway.
        private static IEnumerable<string> FindPinProblems(
            List<Class> classes,
            List<ClassSubject> classSubjects,
            ClassDayWindows windows,
            IEnumerable<FixedAssignment>? pins)
        {
            var pinned = pins?.ToList() ?? new List<FixedAssignment>();
            if (pinned.Count == 0)
            {
                yield break;
            }

            var plan = new ClassDailyLoadPlan(classes, classSubjects, windows);

            // Counted as the model counts a class's day: distinct cells.
            foreach (var perClass in pinned
                .GroupBy(pin => pin.ClassSubject.Class)
                .OrderBy(group => group.Key.Name, StringComparer.Ordinal))
            {
                foreach (var perDay in perClass
                    .GroupBy(pin => pin.Day)
                    .OrderBy(group => group.Key))
                {
                    int pinnedCells = perDay.Select(pin => pin.Period).Distinct().Count();
                    int targetHours = plan.GetTargetHours(perClass.Key.Id, perDay.Key);
                    if (pinnedCells <= targetHours)
                    {
                        continue;
                    }

                    yield return
                        $"Class {perClass.Key.Name} has {pinnedCells} hour(s) pinned on {perDay.Key} but its day " +
                        $"holds {targetHours}. Fixed lessons cannot be dropped to make room, so there is no " +
                        "timetable: the pinned hours are from a timetable made before this catalog lost hours. " +
                        "Generate without keeping the current timetable, or take those hours off the board.";
                }
            }

            foreach (var perAssignment in pinned
                .GroupBy(pin => pin.ClassSubject)
                .Where(group => group.Select(pin => (pin.Day, pin.Period)).Distinct().Count()
                    > group.Key.NumberOfHoursPerWeek)
                .OrderBy(group => group.Key.Class.Name, StringComparer.Ordinal)
                .ThenBy(group => group.Key.Subject.Name, StringComparer.Ordinal))
            {
                int pinnedHours = perAssignment.Select(pin => (pin.Day, pin.Period)).Distinct().Count();
                yield return
                    $"{perAssignment.Key.Class.Name}/{perAssignment.Key.Subject.Name} " +
                    $"({perAssignment.Key.Teacher.Name}) has {pinnedHours} hour(s) pinned but the catalog gives " +
                    $"it {perAssignment.Key.NumberOfHoursPerWeek} a week. Free the extra hours, or generate " +
                    "without keeping the current timetable.";
            }
        }

        // A teacher's week: the hours their assignments need against the cells their restrictions
        // and their classes' blocked hours leave them.
        private static IEnumerable<string> FindTeacherCapacityProblems(
            List<ClassSubject> classSubjects, TeacherRestrictionHelper restrictions)
        {
            return classSubjects
                .GroupBy(classSubject => classSubject.Teacher)
                .Select(group => new
                {
                    Teacher = group.Key,
                    RequiredHours = CountTeacherTimetableHours(group),
                    AvailableSlots = restrictions.CountAvailableSchoolSlots(
                        group.Key,
                        group.Select(classSubject => classSubject.Class).DistinctBy(classEntity => classEntity.Id)),
                    SubjectBreakdown = string.Join(
                        ", ",
                        group
                            .GroupBy(classSubject => classSubject.Subject.Name)
                            .OrderBy(subjectGroup => subjectGroup.Key)
                            .Select(subjectGroup => $"{subjectGroup.Key}: {CountTeacherTimetableHours(subjectGroup)}h")),
                })
                .Where(item => item.AvailableSlots < item.RequiredHours)
                .OrderBy(item => item.Teacher.Name)
                .Select(item =>
                    $"Teacher {item.Teacher.Name} does not have enough available hours after restrictions. " +
                    $"Available: {item.AvailableSlots} clock slot(s). Required: {item.RequiredHours} hour(s). " +
                    $"Subjects: {item.SubjectBreakdown}.");
        }

        // One assignment's week: its weekly hours against the cells the teacher may teach this class
        // in, and against what the subject's own daily maximum allows across the days that are left.
        private static IEnumerable<string> FindAssignmentCapacityProblems(
            List<ClassSubject> classSubjects, TeacherRestrictionHelper restrictions)
        {
            return classSubjects
                .Select(classSubject =>
                {
                    int availableSlots = restrictions.CountAvailableClassSubjectSlots(classSubject);
                    int availableDays = restrictions.CountAvailableClassSubjectDays(classSubject);

                    // No per-subject daily limit means this ceiling does not exist; use the whole
                    // week's worth of slots so the check can only fail on real availability.
                    int maximumBySubjectDailyLimit = classSubject.Subject.MaxHoursPerDay is int subjectLimit
                        ? availableDays * subjectLimit
                        : availableSlots;

                    return new
                    {
                        ClassSubject = classSubject,
                        AvailableSlots = availableSlots,
                        MaximumBySubjectDailyLimit = maximumBySubjectDailyLimit,
                    };
                })
                .Where(item =>
                    item.AvailableSlots < item.ClassSubject.NumberOfHoursPerWeek ||
                    item.MaximumBySubjectDailyLimit < item.ClassSubject.NumberOfHoursPerWeek)
                .OrderBy(item => item.ClassSubject.Class.Name)
                .ThenBy(item => item.ClassSubject.Subject.Name)
                .Select(item =>
                    $"Teacher {item.ClassSubject.Teacher.Name} does not have enough available hours for " +
                    $"{item.ClassSubject.Subject.Name} in class {item.ClassSubject.Class.Name}. " +
                    $"Available class slots: {item.AvailableSlots}. " +
                    $"Maximum after subject daily limit: {item.MaximumBySubjectDailyLimit}. " +
                    $"Required: {item.ClassSubject.NumberOfHoursPerWeek} hour(s).");
        }

        // A class's week against its own day: Class.MaxHoursPerDay narrows the day, and five narrowed
        // days may simply not hold the weekly total. The daily-load plan clamps each day silently, so
        // without this the solver would be handed targets that cannot add up and report only
        // INFEASIBLE.
        private static IEnumerable<string> FindClassDayProblems(
            List<Class> classes, List<ClassSubject> classSubjects, SchoolSettings settings,
            ClassDayWindows windows)
        {
            var plan = new ClassDailyLoadPlan(classes, classSubjects, windows);
            var subjectsByClass = classSubjects
                .GroupBy(classSubject => classSubject.ClassId)
                .ToDictionary(group => group.Key, group => group.ToList());

            foreach (var classEntity in classes.OrderBy(classEntity => classEntity.Name))
            {
                if (!subjectsByClass.TryGetValue(classEntity.Id, out var subjects))
                {
                    continue;
                }

                int requiredHours = ClassDailyLoadPlan.CountTimetableHours(subjects);
                int plannedHours = plan.GetWeeklyTargetHours(classEntity.Id);
                if (plannedHours >= requiredHours)
                {
                    continue;
                }

                var window = windows.For(classEntity);
                string shift = classEntity.IsMorningShift ? "morning" : "afternoon";
                yield return
                    $"Class {classEntity.Name} needs {requiredHours} hour(s) a week but its day allows only " +
                    $"{window.PeriodCount} period(s) ({settings.FormatClockHour(settings.StartingHour + window.FirstPeriod)} " +
                    $"onwards, the {shift} shift), so at most {plannedHours} hour(s) fit across " +
                    $"{ClassDailyLoadPlan.SchoolDays.Length} days. Move the class to the other shift, raise its " +
                    "maximum hours per day, or remove hours from its assignments.";
            }

            // The same arithmetic one day at a time, against the hours somebody blocked for the
            // class. Blocking is the newest way to make a day unschedulable and the easiest to do by
            // accident, so it is worth naming the day rather than leaving the solver to say
            // INFEASIBLE.
            foreach (var classEntity in classes.OrderBy(classEntity => classEntity.Name))
            {
                var window = windows.For(classEntity);
                int windowPeriods = window.PeriodCount;

                foreach (var day in ClassDailyLoadPlan.SchoolDays)
                {
                    int targetHours = plan.GetTargetHours(classEntity.Id, day);
                    int blockedPeriods = window.Periods()
                        .Count(period => classEntity.BlockedSlots.Any(slot => slot.Blocks(day, period)));

                    int usablePeriods = windowPeriods - blockedPeriods;
                    if (targetHours <= usablePeriods)
                    {
                        continue;
                    }

                    yield return
                        $"Class {classEntity.Name} has {targetHours} hour(s) to place on {day} but only " +
                        $"{usablePeriods} of its {windowPeriods} period(s) are free — {blockedPeriods} " +
                        "are blocked. Unblock an hour on that day, or reduce the class's weekly hours.";
                }
            }
        }

        // A room's week, a room's day, and a POOL of rooms' week, against what the catalog asks.
        // One room holds one class at a time (hard), so each of these counts is a proof: more hours
        // than the cells they can go in, and no timetable exists.
        private static IEnumerable<string> FindClassroomCapacityProblems(
            List<Class> classes, List<ClassSubject> classSubjects, SchoolSettings settings,
            ClassDayWindows windows)
        {
            int capacity = ClassDailyLoadPlan.SchoolDays.Length * settings.PeriodsPerDay;
            var plan = new ClassDailyLoadPlan(classes, classSubjects, windows);
            var units = BuildRoomUnits(classSubjects);

            // Every set of rooms the catalog actually offers a lesson, and the hours that have
            // nowhere else to go: a lesson whose rooms are a subset of this pool must be inside it.
            // With one room that is "this room is over its week"; with two labs offered as
            // alternatives it is "these two together are over their week", which no per-room count
            // could see.
            foreach (var pool in units
                .Select(unit => unit.Rooms)
                .Distinct(RoomSetComparer.Instance)
                .OrderBy(rooms => rooms.Count)
                .ThenBy(rooms => string.Join(", ", rooms), StringComparer.OrdinalIgnoreCase))
            {
                var confined = units
                    .Where(unit => unit.Rooms.All(room => pool.Contains(room, StringComparer.OrdinalIgnoreCase)))
                    .ToList();

                int hours = confined.Sum(unit => unit.Hours);
                int poolCapacity = pool.Count * capacity;
                if (hours <= poolCapacity)
                {
                    continue;
                }

                string where = pool.Count == 1
                    ? $"Classroom {pool[0]} is needed for {hours} hour(s) a week but the school week only has " +
                      $"{poolCapacity} ({ClassDailyLoadPlan.SchoolDays.Length} days x {settings.PeriodsPerDay} periods)"
                    : $"Classrooms {string.Join(", ", pool)} are needed for {hours} hour(s) a week between them, " +
                      $"but {pool.Count} rooms only hold {poolCapacity} " +
                      $"({pool.Count} x {ClassDailyLoadPlan.SchoolDays.Length} days x {settings.PeriodsPerDay} periods)";

                yield return
                    $"{where}: {DescribeUnits(confined)}. Some of those hours have to name another room — the " +
                    "room they are really held in, or one more of the same kind.";
            }

            // The same argument one day at a time, for the rooms a lesson has no choice about. It is
            // sharper than the week: a class can only shift an hour out of this room if it has hours
            // somewhere else at all, so what it must place here on its busiest day is that day's
            // target minus everything it does elsewhere.
            foreach (var room in units
                .Where(unit => unit.Rooms.Count == 1)
                .GroupBy(unit => unit.Rooms[0], StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
            {
                var byClass = room
                    .GroupBy(unit => unit.ClassName, StringComparer.Ordinal)
                    .ToDictionary(group => group.Key, group => group.Sum(unit => unit.Hours), StringComparer.Ordinal);

                if (byClass.Values.Sum() > capacity)
                {
                    continue;   // already reported above, and the day count would only repeat it
                }

                foreach (var day in ClassDailyLoadPlan.SchoolDays)
                {
                    int dayHours = 0;
                    foreach (var claimant in byClass)
                    {
                        var classEntity = classes.FirstOrDefault(item => item.Name == claimant.Key);
                        if (classEntity is null)
                        {
                            continue;
                        }

                        int weekly = ClassDailyLoadPlan.CountTimetableHours(
                            classSubjects.Where(assignment => assignment.ClassId == classEntity.Id));
                        int elsewhere = Math.Max(0, weekly - claimant.Value);

                        dayHours += Math.Max(0, plan.GetTargetHours(classEntity.Id, day) - elsewhere);
                    }

                    if (dayHours > settings.PeriodsPerDay)
                    {
                        yield return
                            $"Classroom {room.Key} must hold {dayHours} hour(s) on {day} but the day has only " +
                            $"{settings.PeriodsPerDay} periods: " +
                            $"{DescribeRoomClaimants(byClass)}. Move some of those hours to the room they are " +
                            "really held in, or the classes have to share.";

                        break;
                    }
                }
            }
        }

        /// <summary>One thing that needs a room for some hours, and the rooms it may use.</summary>
        private readonly record struct RoomUnit(IReadOnlyList<string> Rooms, int Hours, string ClassName);

        // One unit per assignment: every hour of every lesson occupies a room of its own for that
        // hour. (Combined lessons and split groups used to be merged here; those exemptions are gone.)
        private static List<RoomUnit> BuildRoomUnits(List<ClassSubject> classSubjects)
        {
            var units = new List<RoomUnit>();

            foreach (var classSubject in classSubjects)
            {
                var rooms = ClassroomHelper.GetOccupiedRooms(classSubject)
                    .OrderBy(room => room, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (rooms.Count == 0)
                {
                    continue;   // the catalog does not say where it is, so it books nothing
                }

                units.Add(new RoomUnit(rooms, classSubject.NumberOfHoursPerWeek, classSubject.Class.Name));
            }

            return units;
        }

        private static string DescribeUnits(List<RoomUnit> units)
        {
            return string.Join(
                ", ",
                units
                    .GroupBy(unit => unit.ClassName, StringComparer.Ordinal)
                    .Select(group => new { Class = group.Key, Hours = group.Sum(unit => unit.Hours) })
                    .OrderByDescending(item => item.Hours)
                    .ThenBy(item => item.Class, StringComparer.Ordinal)
                    .Take(4)
                    .Select(item => $"{item.Class} {item.Hours}h"));
        }

        /// <summary>Room sets compared as sets, so "14, 16" and "16, 14" are one pool.</summary>
        private sealed class RoomSetComparer : IEqualityComparer<IReadOnlyList<string>>
        {
            public static readonly RoomSetComparer Instance = new RoomSetComparer();

            public bool Equals(IReadOnlyList<string>? first, IReadOnlyList<string>? second)
            {
                if (first is null || second is null)
                {
                    return ReferenceEquals(first, second);
                }

                return first.Count == second.Count
                    && first.All(room => second.Contains(room, StringComparer.OrdinalIgnoreCase));
            }

            public int GetHashCode(IReadOnlyList<string> rooms)
            {
                int hash = rooms.Count;
                foreach (string room in rooms)
                {
                    hash ^= StringComparer.OrdinalIgnoreCase.GetHashCode(room);
                }

                return hash;
            }
        }

        /// <summary>
        /// How hard each room is being pushed, worst first — the context an <c>INFEASIBLE</c> solve
        /// needs, since a room can be short of cells without any single count proving it. Only rooms
        /// at 90% of the week or more are listed.
        /// </summary>
        public static List<string> DescribeRoomPressure(
            IEnumerable<Class> classes, IEnumerable<ClassSubject> classSubjects, SchoolSettings settings)
        {
            var selectedClasses = classes.ToList();
            var selectedClassSubjects = classSubjects.ToList();
            int capacity = ClassDailyLoadPlan.SchoolDays.Length * settings.PeriodsPerDay;
            var windows = ClassDayWindows.Build(selectedClasses, settings, Array.Empty<FixedAssignment>());
            var plan = new ClassDailyLoadPlan(selectedClasses, selectedClassSubjects, windows);

            return BuildRoomUnits(selectedClassSubjects)
                .Where(unit => unit.Rooms.Count == 1)
                .GroupBy(unit => unit.Rooms[0], StringComparer.OrdinalIgnoreCase)
                .Select(group => new
                {
                    Room = group.Key,
                    Hours = group.Sum(unit => unit.Hours),
                    Claimants = group
                        .GroupBy(unit => unit.ClassName, StringComparer.Ordinal)
                        .ToDictionary(byClass => byClass.Key, byClass => byClass.Sum(unit => unit.Hours), StringComparer.Ordinal),
                })
                .Where(room => room.Hours * 10 >= capacity * 9)
                .OrderByDescending(room => room.Hours)
                .Select(room =>
                {
                    int busiestDay = ClassDailyLoadPlan.SchoolDays.Max(day => room.Claimants
                        .Sum(claimant => selectedClasses
                            .Where(item => item.Name == claimant.Key)
                            .Sum(item => plan.GetTargetHours(item.Id, day))));

                    return
                        $"Classroom {room.Room}: {room.Hours} of {capacity} hours a week, and up to {busiestDay} " +
                        $"hours on one {settings.PeriodsPerDay}-period day — {DescribeRoomClaimants(room.Claimants)}.";
                })
                .ToList();
        }

        private static string DescribeRoomClaimants(Dictionary<string, int> byClass)
        {
            return string.Join(
                ", ",
                byClass
                    .OrderByDescending(entry => entry.Value)
                    .ThenBy(entry => entry.Key, StringComparer.Ordinal)
                    .Take(4)
                    .Select(entry => $"{entry.Key} {entry.Value}h"));
        }

        // Every hour of every assignment is an hour of its teacher's time. (A combined lesson used
        // to count once for all its classes; that exemption is gone.)
        private static int CountTeacherTimetableHours(IEnumerable<ClassSubject> classSubjects)
        {
            return classSubjects.Sum(classSubject => classSubject.NumberOfHoursPerWeek);
        }
    }
}
