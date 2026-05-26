namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelCellSnapshot
    {
        public int Row { get; set; }
        public int Column { get; set; }
        public string Address { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
    }
}
