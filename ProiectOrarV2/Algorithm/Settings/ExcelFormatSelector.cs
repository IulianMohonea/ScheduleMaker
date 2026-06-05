namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// Console picker for the Excel export layout. Mirrors <see cref="AlgorithmSelector"/>:
    /// lists the options, reads a number, defaults to Legacy when input is missing or
    /// unrecognized (e.g. when stdin is redirected).
    /// </summary>
    public static class ExcelFormatSelector
    {
        private static readonly IReadOnlyDictionary<ExcelFormat, string> Descriptions =
            new Dictionary<ExcelFormat, string>
            {
                [ExcelFormat.Legacy] = "Legacy (overview + one sheet per class + teacher sheet)",
                [ExcelFormat.OrarUnirea] = "Orar Unirea (one sheet per day for classes and teachers)"
            };

        public static ExcelFormat SelectFromConsole()
        {
            Console.WriteLine("Available Excel formats:");

            foreach (var format in Enum.GetValues<ExcelFormat>())
            {
                Console.WriteLine($"  {(int)format}. {Descriptions[format]}");
            }

            Console.Write("Choose Excel format [1]: ");

            string? input = ReadConsoleInput();
            var selectedFormat = ParseFormat(input);
            RuntimeSchoolSettings.CurrentExcelFormat = selectedFormat;

            Console.WriteLine($"Using Excel format: {Descriptions[selectedFormat]}");
            return selectedFormat;
        }

        private static ExcelFormat ParseFormat(string? input)
        {
            if (int.TryParse(input, out int selectedValue) &&
                Enum.IsDefined(typeof(ExcelFormat), selectedValue))
            {
                return (ExcelFormat)selectedValue;
            }

            if (Enum.TryParse(input, ignoreCase: true, out ExcelFormat selectedFormat))
            {
                return selectedFormat;
            }

            return ExcelFormat.Legacy;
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
