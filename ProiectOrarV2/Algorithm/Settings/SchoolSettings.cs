using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm.Settings
{
    public class SchoolSettings
    {
        public int StartingHourMorning { get; set; } = 7;
        public int StartingHourAfternoon { get; set; } = 13;
        public string Language { get; set; } = "en-US";
        public int ScheduleExportCount { get; set; } = 10;
        public int ScheduleCandidatePoolSize { get; set; } = 15;
        public string? DataExcelPath { get; set; }

        public int GetStartingHour(Class classEntity)
        {
            return classEntity.IsMorningShift ? StartingHourMorning : StartingHourAfternoon;
        }

        public int GetClockHour(Class classEntity, int periodIndex)
        {
            return GetStartingHour(classEntity) + periodIndex;
        }
    }
}
