namespace ScheduleMaker.Web.Services
{
    /// <summary>
    /// What an Excel import did with the profiles, so the page can say so.
    /// </summary>
    /// <param name="CreatedProfile">
    /// True when the workbook was given a brand-new profile and the previously active one was left
    /// saved as it was; false when it filled an empty active profile in place. Nothing is ever
    /// overwritten either way — see <see cref="SchoolDataService.ImportFromExcelAsync"/>.
    /// </param>
    /// <param name="ProfileName">The profile now holding the workbook.</param>
    public sealed record ExcelImportOutcome(bool CreatedProfile, string ProfileName);
}
