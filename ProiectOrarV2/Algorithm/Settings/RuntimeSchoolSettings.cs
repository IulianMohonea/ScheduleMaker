namespace ProiectOrarV2.Algorithm.Settings
{
    public static class RuntimeSchoolSettings
    {
        public static SchoolSettings Current { get; set; } = new SchoolSettings();
        public static SettingsProfile CurrentProfile { get; set; } = SettingsProfile.DefaultSettings;
        public static string CurrentProfileName => CurrentProfile.ToString();
        public static AlgorithmChoice CurrentAlgorithm { get; set; } = AlgorithmChoice.Legacy;
        public static ExcelFormat CurrentExcelFormat { get; set; } = ExcelFormat.Legacy;
    }
}
