using OfficeOpenXml;

namespace ProiectOrarV2.Algorithm.Import
{
    public class ExcelScheduleDataReader
    {
        public ExcelWorkbookSnapshot ReadWorkbook(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("Excel file path is required.", nameof(filePath));
            }

            string fullPath = Path.GetFullPath(filePath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException("Excel file was not found.", fullPath);
            }

            ExcelPackage.LicenseContext = LicenseContext.NonCommercial;

            using var package = new ExcelPackage(new FileInfo(fullPath));
            var workbook = new ExcelWorkbookSnapshot
            {
                FilePath = fullPath
            };

            foreach (var worksheet in package.Workbook.Worksheets)
            {
                workbook.Worksheets.Add(ReadWorksheet(worksheet));
            }

            return workbook;
        }

        private static ExcelWorksheetSnapshot ReadWorksheet(ExcelWorksheet worksheet)
        {
            var snapshot = new ExcelWorksheetSnapshot
            {
                Name = worksheet.Name
            };

            if (worksheet.Dimension == null)
            {
                return snapshot;
            }

            snapshot.StartRow = worksheet.Dimension.Start.Row;
            snapshot.StartColumn = worksheet.Dimension.Start.Column;
            snapshot.EndRow = worksheet.Dimension.End.Row;
            snapshot.EndColumn = worksheet.Dimension.End.Column;

            for (int row = snapshot.StartRow; row <= snapshot.EndRow; row++)
            {
                for (int column = snapshot.StartColumn; column <= snapshot.EndColumn; column++)
                {
                    string text = worksheet.Cells[row, column].Text?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        continue;
                    }

                    snapshot.Cells.Add(new ExcelCellSnapshot
                    {
                        Row = row,
                        Column = column,
                        Address = worksheet.Cells[row, column].Address,
                        Text = text
                    });
                }
            }

            return snapshot;
        }
    }
}
