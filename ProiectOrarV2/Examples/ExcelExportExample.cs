using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Examples
{
    /// <summary>
    /// Demonstrates how to export a schedule to Excel
    /// </summary>
    public class ExcelExportExample
    {
        /// <summary>
        /// Example of exporting a schedule to Excel with custom file path
        /// </summary>
        public static void ExportScheduleExample()
        {
            Console.WriteLine("=== EXCEL EXPORT EXAMPLE ===\n");

            // 1. Load or create your data
            var data = new GetData();

            // 2. Generate a schedule using the ScheduleGenerator
            var generator = new ScheduleGenerator(data);
            var schedule = generator.GenerateSchedule();

            // 3. Export to Excel
            var exporter = new ScheduleExporter();
            
            // Option A: Let the exporter generate a filename (saves to C:\Users\IulianMohonea\PersonalStuff\Generated Schedules)
            string autoFilePath = exporter.ExportToExcel(schedule, data.Classes);
            Console.WriteLine($"Schedule exported to: {autoFilePath}\n");

            // Option B: Specify a custom file path
            string customPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "MySchoolSchedule.xlsx"
            );
            
            try
            {
                string resultPath = exporter.ExportToExcel(schedule, data.Classes, customPath);
                Console.WriteLine($"Schedule also exported to: {resultPath}\n");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error exporting to custom path: {ex.Message}\n");
            }

            Console.WriteLine("Excel files created successfully!");
            Console.WriteLine("\nThe Excel file contains:");
            Console.WriteLine("  - Overview sheet: Summary and validation info");
            Console.WriteLine("  - Class sheets: Individual timetables for each class");
            Console.WriteLine("  - Teachers sheet: Schedule for all teachers");
        }

        /// <summary>
        /// Quick export with minimal code
        /// </summary>
        public static void QuickExport()
        {
            var data = new GetData();
            var generator = new ScheduleGenerator(data);
            var schedule = generator.GenerateSchedule();
            var exporter = new ScheduleExporter();
            
            string filePath = exporter.ExportToExcel(schedule, data.Classes);
            Console.WriteLine($"Exported to: {filePath}");
        }
    }
}
