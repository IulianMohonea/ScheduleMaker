namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Outcome of reading OrarFix.xlsx: the resolved hard pins plus any warnings about
    /// cells that could not be attributed to a known teacher/class/subject. Mirrors the
    /// shape of <see cref="Import.ExcelScheduleDataImportResult"/>.
    /// </summary>
    public class FixedScheduleResult
    {
        public List<FixedAssignment> Assignments { get; set; } = new List<FixedAssignment>();
        public List<string> Warnings { get; set; } = new List<string>();
    }
}
