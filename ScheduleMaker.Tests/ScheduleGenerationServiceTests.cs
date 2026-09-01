using ProiectOrarV2.Algorithm.Settings;
using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// The one part of <see cref="ScheduleGenerationService"/> that can be tested without solving
/// anything: the guard that stops a run before it reaches an engine. The success path is
/// deliberately not exercised — see the scope note in TestSetup.cs.
/// </summary>
public class ScheduleGenerationServiceTests
{
    [Fact]
    public void AnEmptyProfileIsRefusedInsteadOfFallingBackToOtherData()
    {
        using var host = new SqliteTestHost();

        var result = host.Generation.Generate(
            host.Data.CloneDataForGeneration(),
            host.Data.CloneSettings(),
            SettingsProfile.DefaultSettings,
            AlgorithmChoice.Legacy,
            ExcelFormat.Legacy,
            exportToExcel: false);

        Assert.False(result.Succeeded);
        Assert.Equal("gen.error.noData", Assert.Single(result.Conflicts));

        // Nothing ran: no schedule, no candidates, no rows.
        Assert.Null(result.Schedule);
        Assert.Equal(0, result.GeneratedCount);
        Assert.Empty(result.Slots);
        Assert.Equal(0, result.SourceClassCount);
    }

    [Fact]
    public void AProfileWithClassesButNoAssignmentsIsAlsoRefused()
    {
        using var host = new SqliteTestHost();
        host.Data.AddClass("9A", "Test", true, 6);

        var result = host.Generation.Generate(
            host.Data.CloneDataForGeneration(),
            host.Data.CloneSettings(),
            SettingsProfile.DefaultSettings,
            AlgorithmChoice.Legacy,
            ExcelFormat.Legacy,
            exportToExcel: false);

        Assert.False(result.Succeeded);
        Assert.Equal("gen.error.noData", Assert.Single(result.Conflicts));
    }

    [Fact]
    public void TheRefusalCarriesAKeyTheUiCanTranslate()
    {
        // Services are singletons shared by every tab, so they hand the page a key rather than a
        // sentence. A typo here would surface to the user as the raw key.
        Assert.True(UiStrings.Has("gen.error.noData"));
        Assert.NotEqual(
            UiStrings.Get("gen.error.noData", UiLanguage.Romanian),
            UiStrings.Get("gen.error.noData", UiLanguage.English));
    }
}
