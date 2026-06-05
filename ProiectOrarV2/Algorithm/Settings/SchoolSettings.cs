using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Settings
{
    public class SchoolSettings
    {
        public int StartingHourMorning { get; set; } = 7;
        public int StartingHourAfternoon { get; set; } = 13;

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
    }
}
