namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// Console picker for the scheduling engine. Mirrors <see cref="SettingsSelector"/>:
    /// lists the options, reads a number, defaults to Legacy when input is missing or
    /// unrecognized (e.g. when stdin is redirected).
    /// </summary>
    public static class AlgorithmSelector
    {
        private static readonly IReadOnlyDictionary<AlgorithmChoice, string> Descriptions =
            new Dictionary<AlgorithmChoice, string>
            {
                [AlgorithmChoice.Legacy] = "Legacy algorithm (early-first search)",
                [AlgorithmChoice.Google] = "Google algorithm (OR-Tools CP-SAT solver)"
            };

        public static AlgorithmChoice SelectFromConsole()
        {
            Console.WriteLine("Available algorithms:");

            foreach (var choice in Enum.GetValues<AlgorithmChoice>())
            {
                Console.WriteLine($"  {(int)choice}. {Descriptions[choice]}");
            }

            Console.Write("Choose algorithm [1]: ");

            string? input = ReadConsoleInput();
            var selectedChoice = ParseChoice(input);
            RuntimeSchoolSettings.CurrentAlgorithm = selectedChoice;

            Console.WriteLine($"Using algorithm: {Descriptions[selectedChoice]}");
            return selectedChoice;
        }

        private static AlgorithmChoice ParseChoice(string? input)
        {
            if (int.TryParse(input, out int selectedValue) &&
                Enum.IsDefined(typeof(AlgorithmChoice), selectedValue))
            {
                return (AlgorithmChoice)selectedValue;
            }

            if (Enum.TryParse(input, ignoreCase: true, out AlgorithmChoice selectedChoice))
            {
                return selectedChoice;
            }

            return AlgorithmChoice.Legacy;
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
