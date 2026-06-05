using ProiectOrarV2.Algorithm.Settings;

namespace ProiectOrarV2.Algorithm
{
    /// <summary>
    /// Builds the Excel exporter that matches the selected <see cref="ExcelFormat"/>.
    /// </summary>
    public static class ScheduleExporterFactory
    {
        public static IScheduleExporter Create(ExcelFormat format)
        {
            return format switch
            {
                ExcelFormat.OrarUnirea => new UnireaScheduleExporter(),
                _ => new ScheduleExporter()
            };
        }
    }
}
