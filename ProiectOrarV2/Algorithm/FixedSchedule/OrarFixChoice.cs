namespace ProiectOrarV2.Algorithm.FixedSchedule
{
    /// <summary>
    /// Startup menu choice for HARD pre-placed lessons (OrarFix).
    /// </summary>
    public enum OrarFixChoice
    {
        None = 1,            // full automatic generation (no pins)
        UseFile = 2,         // pin the lessons from an existing OrarFix workbook
        GenerateTemplate = 3 // write a blank OrarFix template, then continue without pins
    }
}
