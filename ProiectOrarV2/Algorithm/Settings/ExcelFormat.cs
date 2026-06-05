namespace ProiectOrarV2.Algorithm.Settings
{
    /// <summary>
    /// Which Excel layout the schedules are exported in.
    /// </summary>
    public enum ExcelFormat
    {
        // The original export: an overview sheet, one sheet per class and a teacher sheet.
        Legacy = 1,

        // The "Orar Unirea" export: one sheet per weekday for classes and one per weekday
        // for teachers, laid out like the printed Unirea timetables.
        OrarUnirea = 2
    }
}
