namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// Process-wide selections the engine, the validator and the exporters read at construction
    /// time. Set them before building any of those; see CLAUDE.md on the ordering hazard.
    /// </summary>
    /// <remarks>
    /// There is no <c>CurrentAlgorithm</c> any more: the OR-Tools CP-SAT model is the only engine,
    /// so there is nothing to choose between.
    /// </remarks>
    public static class RuntimeSchoolSettings
    {
        public static SchoolSettings Current { get; set; } = new SchoolSettings();
        public static SettingsProfile CurrentProfile { get; set; } = SettingsProfile.DefaultSettings;
        public static string CurrentProfileName => CurrentProfile.ToString();
        public static ExcelFormat CurrentExcelFormat { get; set; } = ExcelFormat.Legacy;
    }
}
