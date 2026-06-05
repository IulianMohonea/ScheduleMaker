using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Console picker for the fixed (HARD) schedule. Mirrors <see cref="AlgorithmSelector"/>
    /// and friends: lists the options, reads a number, defaults to "no fixed schedule" when
    /// input is missing or unrecognized (e.g. when stdin is redirected). The chosen file is
    /// stored on <see cref="RuntimeSchoolSettings.Current"/> so the rest of the run picks it up.
    /// </summary>
    public static class OrarFixSelector
    {
        private const string DefaultOrarFixFileName = "OrarFix.xlsx";

        private static readonly IReadOnlyDictionary<OrarFixChoice, string> Descriptions =
            new Dictionary<OrarFixChoice, string>
            {
                [OrarFixChoice.None] = "No fixed schedule (generate everything automatically)",
                [OrarFixChoice.UseFile] = "Use an OrarFix file (pin its lessons as HARD)",
                [OrarFixChoice.GenerateTemplate] = "Create a blank OrarFix template now"
            };

        /// <param name="dataPath">Effective data workbook path, used only to list the teachers
        /// when generating a blank template.</param>
        public static void SelectFromConsole(string? dataPath)
        {
            Console.WriteLine("Available fixed-schedule options:");

            foreach (var choice in Enum.GetValues<OrarFixChoice>())
            {
                Console.WriteLine($"  {(int)choice}. {Descriptions[choice]}");
            }

            Console.Write($"Choose fixed-schedule option [{(int)OrarFixChoice.None}]: ");

            var selected = ParseChoice(ReadConsoleInput());

            switch (selected)
            {
                case OrarFixChoice.UseFile:
                    UseExistingFile();
                    break;

                case OrarFixChoice.GenerateTemplate:
                    GenerateTemplate(dataPath);
                    break;

                default:
                    RuntimeSchoolSettings.Current.OrarFixExcelPath = null;
                    Console.WriteLine("Using full automatic generation (no fixed schedule).");
                    break;
            }
        }

        private static void UseExistingFile()
        {
            string path = PromptPath("Path to OrarFix file");
            string? resolved = DataPathResolver.Resolve(path);

            if (resolved == null || !File.Exists(resolved))
            {
                Console.WriteLine($"OrarFix file '{path}' was not found. Continuing with full automatic generation.");
                RuntimeSchoolSettings.Current.OrarFixExcelPath = null;
                return;
            }

            RuntimeSchoolSettings.Current.OrarFixExcelPath = path;
            Console.WriteLine($"Using fixed schedule: {resolved}");

            if (RuntimeSchoolSettings.CurrentAlgorithm != AlgorithmChoice.Google)
            {
                Console.WriteLine("Note: HARD pins are only enforced by the Google (OR-Tools) algorithm; they will be ignored for the selected engine.");
            }
        }

        private static void GenerateTemplate(string? dataPath)
        {
            string outputPath = PromptPath("Output path for blank template");

            try
            {
                var data = new GetData(dataPath);
                string written = new OrarFixTemplateWriter().Write(data.Teachers, RuntimeSchoolSettings.Current, outputPath);
                Console.WriteLine($"Blank OrarFix template written for {data.Teachers.Count} teachers:");
                Console.WriteLine($"  {written}");
                Console.WriteLine("Fill in class names, then re-run and choose option 2 to use it.");
            }
            catch (Exception exception)
            {
                Console.WriteLine($"Could not generate template: {exception.Message}");
            }

            // The freshly written template is empty, so this run still generates automatically.
            RuntimeSchoolSettings.Current.OrarFixExcelPath = null;
        }

        private static string PromptPath(string label)
        {
            Console.Write($"{label} [{DefaultOrarFixFileName}]: ");
            string? input = ReadConsoleInput();
            return string.IsNullOrWhiteSpace(input) ? DefaultOrarFixFileName : input.Trim();
        }

        private static OrarFixChoice ParseChoice(string? input)
        {
            if (int.TryParse(input, out int selectedValue) &&
                Enum.IsDefined(typeof(OrarFixChoice), selectedValue))
            {
                return (OrarFixChoice)selectedValue;
            }

            if (Enum.TryParse(input, ignoreCase: true, out OrarFixChoice selectedChoice))
            {
                return selectedChoice;
            }

            return OrarFixChoice.None;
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
