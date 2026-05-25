using System.Text.Json;

namespace ProiectOrarV2.Algorithm.Settings
{
    public static class SettingsSelector
    {
        private static readonly IReadOnlyDictionary<SettingsProfile, string?> SettingsFiles =
            new Dictionary<SettingsProfile, string?>
            {
                [SettingsProfile.DefaultSettings] = null,
                [SettingsProfile.UnireaSettings] = "UnireaSettings.json"
            };

        public static SchoolSettings SelectFromConsole()
        {
            Console.WriteLine("Available settings:");

            foreach (var profile in Enum.GetValues<SettingsProfile>())
            {
                Console.WriteLine($"  {(int)profile}. {profile}");
            }

            Console.Write("Choose settings profile [1]: ");

            string? input = ReadConsoleInput();
            var selectedProfile = ParseProfile(input);
            RuntimeSchoolSettings.CurrentProfile = selectedProfile;

            Console.WriteLine($"Using settings profile: {selectedProfile}");
            return Load(selectedProfile);
        }

        public static SchoolSettings Load(SettingsProfile profile)
        {
            string? fileName = SettingsFiles[profile];
            return fileName == null ? new SchoolSettings() : LoadFromJson(fileName);
        }

        private static SettingsProfile ParseProfile(string? input)
        {
            if (int.TryParse(input, out int selectedValue) &&
                Enum.IsDefined(typeof(SettingsProfile), selectedValue))
            {
                return (SettingsProfile)selectedValue;
            }

            if (Enum.TryParse(input, ignoreCase: true, out SettingsProfile selectedProfile))
            {
                return selectedProfile;
            }

            return SettingsProfile.DefaultSettings;
        }

        private static SchoolSettings LoadFromJson(string fileName)
        {
            string outputPath = Path.Combine(AppContext.BaseDirectory, fileName);
            string resolvedPath = File.Exists(outputPath) ? outputPath : fileName;

            if (!File.Exists(resolvedPath))
            {
                Console.WriteLine($"Settings file '{fileName}' was not found. Falling back to DefaultSettings.");
                return new SchoolSettings();
            }

            string json = File.ReadAllText(resolvedPath);
            return JsonSerializer.Deserialize<SchoolSettings>(json) ?? new SchoolSettings();
        }

        private static string? ReadConsoleInput()
        {
            try
            {
                return Console.ReadLine();
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }
}
