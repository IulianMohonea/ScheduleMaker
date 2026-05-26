namespace ProiectOrarV2.Algorithm.ScheduleGrading
{
    public static class ScheduleGradingSettings
    {
        public static string[] HardSubjectNameParts { get; set; } =
        {
            "Matematica",
            "Romana"
        };

        public static int HardSubjectLateStartHour { get; set; } = 4;
        public static int HardSubjectLatePenaltyPerPeriod { get; set; } = 1;
    }
}
