namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelWorkbookSnapshot
    {
        public string FilePath { get; set; } = string.Empty;
        public List<ExcelWorksheetSnapshot> Worksheets { get; set; } = new List<ExcelWorksheetSnapshot>();
    }
}
