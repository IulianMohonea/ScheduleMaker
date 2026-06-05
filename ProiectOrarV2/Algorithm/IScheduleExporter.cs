using ProiectOrarV2.Algorithm.Models;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Common contract for the Excel exporters. Keeping a shared surface lets the rest of
    /// the application pick a layout (Legacy or Orar Unirea) at runtime without caring how
    /// each one writes its workbook.
    /// </summary>
    public interface IScheduleExporter
    {
        /// <summary>
        /// Exports the schedule to an Excel file and returns the full path of the file created.
        /// </summary>
        /// <param name="schedule">The schedule to export.</param>
        /// <param name="classes">List of all classes.</param>
        /// <param name="filePath">Output file path or folder (if null, a timestamped name is generated).</param>
        string ExportToExcel(Schedule schedule, List<Class> classes, string? filePath = null);
    }
}
