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

        // Cost per period an afternoon class starts after its shift's first hour. High enough that
        // the solver delays the start only when a shared classroom leaves no earlier slot.
        public static int AfternoonLateStartPenaltyPerPeriod { get; set; } = 10;
    }
}
