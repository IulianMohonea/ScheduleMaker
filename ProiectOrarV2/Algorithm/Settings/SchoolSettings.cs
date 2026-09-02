using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Settings
{
    public class SchoolSettings
    {
        // ---- The school day ------------------------------------------------------------
        // ONE timeline, TWO shifts on it. Every class's period index counts from the same first
        // hour, so clock hour = StartingHour + period for everybody and a period index and a clock
        // hour differ only by that constant — which is what lets a teacher, a room and a pin all be
        // compared on one axis. A shift is therefore not a second origin (it was, once: an
        // afternoon class's period 0 used to mean 11:00 while a morning class's meant 07:00, and
        // every check had to know which axis it was on). A shift is a WINDOW on the shared axis:
        // an afternoon class's day may not begin before AfternoonStartingHour.
        //
        // Class.IsMorningShift decides which window a class gets, so it is load-bearing again; the
        // grade rule that sets it at import is AfternoonGrades below.

        /// <summary>Clock hour of the day's first lesson — the origin of the period axis.</summary>
        public int StartingHour { get; set; } = 7;

        /// <summary>
        /// Clock hour an <b>afternoon</b> class's day may first start at (07:30 + 4 = 11:30 with the
        /// Unirea numbers). It is a floor, not an origin: the class's lessons still sit on the shared
        /// period axis, they simply may not begin before this hour. A pin placed earlier lifts the
        /// floor for that class — see <c>ClassDayWindows</c>.
        /// </summary>
        public int AfternoonStartingHour { get; set; } = 11;

        /// <summary>
        /// Latest clock hour a <b>morning</b> class's day may start at — 8, so a morning class
        /// begins at 07:30 or 08:30 and never later. A hard bound, like the afternoon floor: the two
        /// together are what "shifts" means.
        /// </summary>
        public int MorningLatestStartingHour { get; set; } = 8;

        /// <summary>
        /// The grades taught in the <b>afternoon</b>; every other grade is a morning class. Unirea —
        /// and the in-code default, which mirrors it as the day hours do — is <c>[9, 10]</c>: grades
        /// 5–8 and 11–12 are morning, all sections alike. An empty array means one morning shift for
        /// the whole school.
        /// </summary>
        /// <remarks>
        /// This is the rule, applied to a class name at <b>import</b> time; the answer is then stored
        /// on <see cref="Class.IsMorningShift"/> and can be edited per class. Changing it here does
        /// not relabel classes already imported — re-import the workbook for that.
        /// </remarks>
        public int[] AfternoonGrades { get; set; } = { 9, 10 };

        /// <summary>
        /// Minutes past the hour every lesson rings at, so a school that starts at 07:30 can say so.
        /// A <b>label only</b>: the solver's timeline is the integer period axis, and shifting every
        /// period by the same number of minutes cannot change which placements are legal.
        /// </summary>
        public int StartingMinute { get; set; } = 30;

        /// <summary>
        /// Clock hour the day's <b>last</b> lesson may start at. 18 with a 07:30 start means lessons
        /// run 07:30…18:30 and nothing may be placed later — a hard bound on every class's day, which
        /// no per-class limit can widen.
        /// </summary>
        public int LastStartingHour { get; set; } = 18;

        /// <summary>
        /// Periods in a day: 07:30…18:30 inclusive is 12. Derived, so the two clock hours above stay
        /// the only place the day's shape is stated.
        /// </summary>
        public int PeriodsPerDay => Math.Max(1, LastStartingHour - StartingHour + 1);

        /// <summary>
        /// Language of everything an <b>export</b> is labelled with — sheet names, day names, the
        /// <c>Sala:</c>/<c>Ora</c> headers. Romanian by default because the school these timetables
        /// are printed for is Romanian; the exporters resolve it through
        /// <see cref="Localization.LocalizationProvider"/>, and an explicit <c>en-*</c> tag is the
        /// only thing that switches them to English. It is <b>not</b> the UI language — that is the
        /// web app's own per-viewer preference and never travels with a profile.
        /// </summary>
        public string Language { get; set; } = "ro-RO";
        public int ScheduleExportCount { get; set; } = 10;
        public int ScheduleCandidatePoolSize { get; set; } = 15;
        public string? DataExcelPath { get; set; }

        // Optional workbook of HARD pre-placed lessons (see OrarFix*). Null/missing => the
        // solver builds the whole timetable as before.
        public string? OrarFixExcelPath { get; set; }

        /// <summary>
        /// The <b>origin of the period axis</b> — the same hour for every class, whichever shift it
        /// is on. Kept as a method taking the class because that is what every call site reads like,
        /// and because a class is still the thing whose day is being asked about. For the hour a
        /// class's day may first start at, which a shift does move, use
        /// <see cref="GetDayWindow"/>.
        /// </summary>
        public int GetStartingHour(Class classEntity) => StartingHour;

        public int GetClockHour(Class classEntity, int periodIndex)
        {
            return StartingHour + periodIndex;
        }

        /// <summary>Whether a class name's grade is taught in the morning (see <see cref="AfternoonGrades"/>).</summary>
        public bool IsMorningShiftClass(string? className)
        {
            return !(TryParseGrade(className, out int grade) && AfternoonGrades.Contains(grade));
        }

        /// <summary>
        /// The periods of the day this class may be taught in: its shift's floor to the end of its
        /// day. An afternoon class starts no earlier than <see cref="AfternoonStartingHour"/>; a
        /// class's own <see cref="Class.MaxHoursPerDay"/> shortens the window from that floor. Never
        /// past the day's last hour, so neither a shift nor a stray limit can reach past
        /// <see cref="LastStartingHour"/>.
        /// </summary>
        public ClassDayWindow GetDayWindow(Class classEntity)
        {
            int firstPeriod = classEntity.IsMorningShift
                ? 0
                : Math.Clamp(AfternoonStartingHour - StartingHour, 0, PeriodsPerDay - 1);

            int periodCount = Math.Clamp(
                classEntity.MaxHoursPerDay ?? PeriodsPerDay, 1, PeriodsPerDay - firstPeriod);

            return new ClassDayWindow(firstPeriod, firstPeriod + periodCount);
        }

        /// <summary>
        /// The last period this class's day may <b>start</b> at. A morning class: no later than
        /// <see cref="MorningLatestStartingHour"/> (07:30 or 08:30, nothing later). An afternoon
        /// class: any period of its window — it may not start before 11:30, but 13:30 is allowed
        /// when the rooms and teachers leave nothing earlier.
        /// </summary>
        public int GetLatestStartPeriod(Class classEntity)
        {
            var window = GetDayWindow(classEntity);
            int last = window.EndPeriodExclusive - 1;

            return classEntity.IsMorningShift
                ? Math.Clamp(MorningLatestStartingHour - StartingHour, window.FirstPeriod, last)
                : last;
        }

        /// <summary>
        /// How many periods a class may be scheduled across in a day — the length of
        /// <see cref="GetDayWindow"/>, which is the whole school day for a morning class that set no
        /// limit and the shorter tail of it for an afternoon one.
        /// </summary>
        public int GetScheduleWindowPeriods(Class classEntity) => GetDayWindow(classEntity).PeriodCount;

        /// <summary>The grade a class name starts with — <c>"10B"</c> → 10 — or false when it has none.</summary>
        private static bool TryParseGrade(string? className, out int grade)
        {
            grade = 0;
            if (string.IsNullOrWhiteSpace(className))
            {
                return false;
            }

            string digits = new string(className.TrimStart().TakeWhile(char.IsDigit).ToArray());
            return digits.Length > 0 && int.TryParse(digits, out grade);
        }

        // --- Wall-clock labels -----------------------------------------------------------
        // Everything below only formats times for people to read (UI columns, Excel headers). None
        // of it feeds a constraint. Note that OrarFix cells are deliberately NOT formatted here:
        // OrarFixLayout.FormatClockHour round-trips through a parser and stays on whole hours.

        public static string FormatTime(int hour, int minute) => $"{hour:00}:{minute:00}";

        /// <summary>The time a given clock hour of the day rings at, e.g. <c>07:30</c>.</summary>
        public string FormatClockHour(int clockHour) => FormatTime(clockHour, StartingMinute);

        /// <summary>When a class's given period starts, e.g. <c>07:30</c>.</summary>
        public string FormatPeriodStart(Class classEntity, int periodIndex)
        {
            return FormatClockHour(GetClockHour(classEntity, periodIndex));
        }

        /// <summary>A class's period as a range, e.g. <c>07:30-08:30</c>.</summary>
        public string FormatPeriodRange(Class classEntity, int periodIndex)
        {
            return $"{FormatPeriodStart(classEntity, periodIndex)}-{FormatPeriodStart(classEntity, periodIndex + 1)}";
        }
    }
}
