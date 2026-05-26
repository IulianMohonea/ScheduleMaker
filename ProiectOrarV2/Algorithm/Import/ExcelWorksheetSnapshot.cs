namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelWorksheetSnapshot
    {
        public string Name { get; set; } = string.Empty;
        public int StartRow { get; set; }
        public int StartColumn { get; set; }
        public int EndRow { get; set; }
        public int EndColumn { get; set; }
        public List<ExcelCellSnapshot> Cells { get; set; } = new List<ExcelCellSnapshot>();

        public IEnumerable<ExcelCellSnapshot> GetRow(int row)
        {
            return Cells
                .Where(cell => cell.Row == row)
                .OrderBy(cell => cell.Column);
        }
    }
}
