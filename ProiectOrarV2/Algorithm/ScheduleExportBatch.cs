using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    public class ScheduleExportBatch
    {
        private const string DefaultOutputRoot = @"C:\Users\IulianMohonea\PersonalStuff\Generated Schedules";
        private readonly IScheduleExporter _exporter;

        public ScheduleExportBatch(IScheduleExporter exporter)
        {
            _exporter = exporter;
        }

        public List<string> Export(IEnumerable<Schedule> schedules, List<Class> classes, string customerName)
        {
            string outputFolder = CreateOutputFolder(customerName);
            var exportedFiles = new List<string>();

            int scheduleNumber = 1;
            foreach (var schedule in schedules)
            {
                string filePath = Path.Combine(outputFolder, $"Schedule_{scheduleNumber:00}.xlsx");
                exportedFiles.Add(_exporter.ExportToExcel(schedule, classes, filePath));
                scheduleNumber++;
            }

            return exportedFiles;
        }

        private static string CreateOutputFolder(string customerName)
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string safeCustomerName = SanitizePathPart(customerName);
            string outputFolder = Path.Combine(DefaultOutputRoot, $"{timestamp}_{safeCustomerName}");

            Directory.CreateDirectory(outputFolder);
            return outputFolder;
        }

        private static string SanitizePathPart(string value)
        {
            var invalidCharacters = Path.GetInvalidFileNameChars().ToHashSet();
            string sanitized = new string(value
                .Select(character => invalidCharacters.Contains(character) ? '_' : character)
                .ToArray());

            return string.IsNullOrWhiteSpace(sanitized) ? "UnknownCustomer" : sanitized;
        }
    }
}
