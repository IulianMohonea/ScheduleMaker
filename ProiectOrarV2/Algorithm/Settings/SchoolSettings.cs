using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Settings
{
    public class SchoolSettings
    {
        // ---- The school day ------------------------------------------------------------
        // ONE timeline for every class. There used to be two — a morning shift starting at 07:00
        // and an afternoon one starting at 11:00 — which is why period indices and clock hours had
        // to be told apart everywhere (a class's period 0 was not the same time as another's).
        // With a single first hour the two axes differ by a constant: clock hour = StartingHour +
        // period. Class.IsMorningShift survives as a *label* only (it still groups the printed Unirea
        // sheets and comes off the grade rule at import); it no longer decides when a class starts.
        // The solver puts a class where the rooms and the teachers allow, early as it can.

        /// <summary>Clock hour of the day's first lesson.</summary>
        public int StartingHour { get; set; } = 7;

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
        /// Kept as a method taking the class because that is what every call site reads like, and
        /// because a class is still the thing whose day is being asked about — but every class now
        /// starts at the same hour.
        /// </summary>
        public int GetStartingHour(Class classEntity) => StartingHour;

        public int GetClockHour(Class classEntity, int periodIndex)
        {
            return StartingHour + periodIndex;
        }

        /// <summary>
        /// How many periods a class may be scheduled across in a day: its own limit when it has one,
        /// the whole school day when it does not (<see cref="Class.MaxHoursPerDay"/> is nullable and
        /// null by default — no limit). Never past the day's last hour, so a stray limit larger than
        /// the day cannot push a lesson past <see cref="LastStartingHour"/>.
        /// </summary>
        public int GetScheduleWindowPeriods(Class classEntity)
        {
            return Math.Clamp(classEntity.MaxHoursPerDay ?? PeriodsPerDay, 1, PeriodsPerDay);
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
