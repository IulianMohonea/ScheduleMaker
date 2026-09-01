using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Settings
{
    public class SchoolSettings
    {
        public int StartingHourMorning { get; set; } = 7;
        public int StartingHourAfternoon { get; set; } = 11;

        // Minutes past the hour at which each shift's first lesson begins, so a school that rings at
        // 07:30 can say so. These are **labels only**: the solver's timeline is the integer period
        // axis below, and a shift's minute offset moves every one of that shift's periods by the same
        // amount, so it cannot change which placements are legal. Both shifts default to :30, so the
        // out-of-the-box day reads 07:30 / 11:30; a settings file or stored profile that omits them
        // deserialises to 0, i.e. whole hours.
        public int StartingMinuteMorning { get; set; } = 30;
        public int StartingMinuteAfternoon { get; set; } = 30;

        // Length, in periods, of the shared morning+afternoon room timeline. The afternoon shift
        // is allowed to extend this far past the morning start so an afternoon class can begin
        // later (and end later) when its shared classroom is still occupied. 16 = 07:00..23:00.
        public int RoomDayLengthPeriods { get; set; } = 16;
        public string Language { get; set; } = "en-US";
        public int ScheduleExportCount { get; set; } = 10;
        public int ScheduleCandidatePoolSize { get; set; } = 15;
        public string? DataExcelPath { get; set; }

        // Optional workbook of HARD pre-placed lessons (see OrarFix*). Null/missing => the
        // solver builds the whole timetable as before.
        public string? OrarFixExcelPath { get; set; }

        public int GetStartingHour(Class classEntity)
        {
            return classEntity.IsMorningShift ? StartingHourMorning : StartingHourAfternoon;
        }

        public int GetClockHour(Class classEntity, int periodIndex)
        {
            return GetStartingHour(classEntity) + periodIndex;
        }

        // Number of period slots a class may be scheduled across in a day. Morning classes use
        // their own MaxHoursPerDay; afternoon classes get enough slots to reach the end of the
        // shared room timeline, so they can start later when the room is busy and still fit.
        public int GetScheduleWindowPeriods(Class classEntity)
        {
            if (classEntity.IsMorningShift)
            {
                return classEntity.MaxHoursPerDay;
            }

            int afternoonOffset = StartingHourAfternoon - StartingHourMorning;
            return Math.Max(classEntity.MaxHoursPerDay, RoomDayLengthPeriods - afternoonOffset);
        }

        // --- Wall-clock labels -----------------------------------------------------------
        // Everything below only formats times for people to read (UI columns, Excel headers). None
        // of it feeds a constraint. Note that OrarFix cells are deliberately NOT formatted here:
        // OrarFixLayout.FormatClockHour round-trips through a parser and stays on whole hours.

        public int GetStartingMinute(Class classEntity)
        {
            return classEntity.IsMorningShift ? StartingMinuteMorning : StartingMinuteAfternoon;
        }

        public static string FormatTime(int hour, int minute) => $"{hour:00}:{minute:00}";

        /// <summary>When a class's given period starts, e.g. <c>07:30</c>.</summary>
        public string FormatPeriodStart(Class classEntity, int periodIndex)
        {
            return FormatTime(GetClockHour(classEntity, periodIndex), GetStartingMinute(classEntity));
        }

        /// <summary>A class's period as a range, e.g. <c>07:30-08:30</c>.</summary>
        public string FormatPeriodRange(Class classEntity, int periodIndex)
        {
            return $"{FormatPeriodStart(classEntity, periodIndex)}-{FormatPeriodStart(classEntity, periodIndex + 1)}";
        }

        /// <summary>The time a class reaches a given hour of the shared axis, e.g. <c>07:30</c>.</summary>
        public string FormatClassClockHour(Class classEntity, int clockHour)
        {
            return FormatTime(clockHour, GetStartingMinute(classEntity));
        }

        /// <summary>
        /// True when both shifts ring at the same minute past the hour, so one row of the shared
        /// morning+afternoon axis can be labelled with a real time that is right for every class on it.
        /// </summary>
        public bool ShiftMinutesAligned => StartingMinuteMorning == StartingMinuteAfternoon;

        /// <summary>
        /// Label for a row of the shared hour axis: a wall-clock time when the two shifts agree on the
        /// minute, otherwise the bare hour — the axis is a period offset, not a clock reading, and
        /// stamping one shift's minutes on it would be wrong for the other.
        /// </summary>
        public string FormatAxisHour(int clockHour)
        {
            return ShiftMinutesAligned ? FormatTime(clockHour, StartingMinuteMorning) : clockHour.ToString();
        }
    }
}
