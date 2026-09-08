namespace ProiectOrarV2.Algorithm.Import
{
    /// <summary>
    /// The shape of the input workbook (<c>Date_Reale.xlsx</c>): the two sheet names, the header
    /// labels and the rows they sit on. Shared by <see cref="ExcelScheduleDataImporter"/>, which reads
    /// it, and <see cref="ExcelScheduleDataWorkbookWriter"/>, which writes a profile's catalog back
    /// out in it — one set of constants, so a workbook the writer produces is by construction one the
    /// importer accepts. What each column <i>means</i> and how it is derived stays with the importer
    /// (EXCEL_IMPORT_EXPORT § 1); this is only where things are.
    /// </summary>
    public static class ExcelScheduleDataSchema
    {
        public const string ClassesSheetName = "Clase - rezumat";
        public const string TeachersSheetName = "Profesori - rezumat";

        /// <summary>Header labels sit in this row; whatever is above it is ignored by the import.</summary>
        public const int HeaderRow = 4;

        /// <summary>Data rows are read from this row down.</summary>
        public const int FirstDataRow = 5;

        // ---- Clase - rezumat: Clasa | Materie | Sali -------------------------------------------

        public const string ClassHeaderLabel = "Clasa";
        public const string SubjectHeaderLabel = "Materie";

        /// <summary>
        /// The importer finds this column by its header text, not by position, so older
        /// four-column sheets (with <c>Ore_pe_saptamana</c> before it) still import.
        /// </summary>
        public const string RoomsHeaderLabel = "Sali";

        public const int ClassesSheetClassColumn = 1;
        public const int ClassesSheetSubjectColumn = 2;

        /// <summary>Where <c>Sali</c> is written, and where the importer assumes it when no header says.</summary>
        public const int ClassesSheetRoomsColumn = 3;

        // ---- Profesori - rezumat: Profesor | Clasa | Materie | Ore_pe_saptamana ------------------

        public const string TeacherHeaderLabel = "Profesor";
        public const string HoursHeaderLabel = "Ore_pe_saptamana";

        public const int TeachersSheetTeacherColumn = 1;
        public const int TeachersSheetClassColumn = 2;
        public const int TeachersSheetSubjectColumn = 3;
        public const int TeachersSheetHoursColumn = 4;

        /// <summary>The class sheet's header row, in column order.</summary>
        public static IReadOnlyList<string> ClassesSheetHeaders { get; } =
            new[] { ClassHeaderLabel, SubjectHeaderLabel, RoomsHeaderLabel };

        /// <summary>The teacher sheet's header row, in column order.</summary>
        public static IReadOnlyList<string> TeachersSheetHeaders { get; } =
            new[] { TeacherHeaderLabel, ClassHeaderLabel, SubjectHeaderLabel, HoursHeaderLabel };
    }
}
