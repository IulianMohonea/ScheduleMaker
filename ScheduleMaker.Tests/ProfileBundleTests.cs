using System.Text;
using ScheduleMaker.Web.Data;
using ScheduleMaker.Web.Services;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// Portable profile files: the export/import round trip, and the refusals that carry a
/// <see cref="UiStrings"/> key so the page can say what is wrong in the viewer's language.
/// </summary>
public class ProfileBundleTests
{
    private static Task<ProfileBundle> ReadAsync(string json) =>
        ProfileBundle.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public async Task AnExportedProfileReadsBackUnchanged()
    {
        using var host = new SqliteTestHost();
        var teacher = host.Data.AddTeacher("POP ANA");
        host.Data.UpdateTeacher(teacher.Id, "POP ANA", "07");
        var subject = host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = host.Data.AddClass("9A", "Test", isMorningShift: false, maxHoursPerDay: 7);
        host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4);

        var staged = host.Data.CloneSettings();
        staged.LastStartingHour = 17;
        host.Data.SaveSettings(staged);

        var exported = host.Data.ExportActiveProfile(includeSchedule: true);
        var reread = await ProfileBundle.ReadAsync(new MemoryStream(exported.ToBytes()));

        Assert.Equal(ProfileBundle.CurrentVersion, reread.Version);
        Assert.Equal("POP ANA", Assert.Single(reread.Teachers).Name);
        // Verbatim: a leading zero is exactly the thing an int used to eat.
        Assert.Equal("07", Assert.Single(reread.Teachers).ExternalId);
        Assert.Equal("9A", Assert.Single(reread.Classes).Name);
        Assert.False(Assert.Single(reread.Classes).IsMorningShift);
        Assert.Equal(4, Assert.Single(reread.ClassSubjects).NumberOfHoursPerWeek);
        Assert.Equal(17, reread.RunState.Settings.LastStartingHour);
    }

    [Fact]
    public async Task ImportingABundleIntoAProfileReplacesItsContents()
    {
        using var host = new SqliteTestHost();
        var teacher = host.Data.AddTeacher("POP ANA");
        var subject = host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = host.Data.AddClass("9A", "Test", true, 6);
        host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4);
        var exported = host.Data.ExportActiveProfile(includeSchedule: false);

        host.Data.CreateProfile("Target");
        Assert.Empty(host.Data.Data.Teachers);

        var bundle = await ProfileBundle.ReadAsync(new MemoryStream(exported.ToBytes()));
        host.Data.ReplaceActiveProfileFromBundle(bundle);

        Assert.Equal("POP ANA", Assert.Single(host.Data.Data.Teachers).Name);
        Assert.Equal(4, Assert.Single(host.Data.Data.ClassSubjects).NumberOfHoursPerWeek);
    }

    [Fact]
    public async Task NonJsonIsRefusedWithAKey()
    {
        var error = await Assert.ThrowsAsync<ProfileBundleException>(() => ReadAsync("this is not json"));

        Assert.Equal("bundle.err.invalidJson", error.TextKey);
        Assert.True(UiStrings.Has(error.TextKey));
    }

    [Fact]
    public async Task AFileFromAnotherAppIsRefusedWithAKey()
    {
        var error = await Assert.ThrowsAsync<ProfileBundleException>(
            () => ReadAsync("""{ "app": "SomethingElse", "version": 1 }"""));

        Assert.Equal("bundle.err.wrongApp", error.TextKey);
        Assert.True(UiStrings.Has(error.TextKey));
    }

    [Fact]
    public async Task AFileFromANewerBuildIsRefusedWithAKeyAndBothVersions()
    {
        var error = await Assert.ThrowsAsync<ProfileBundleException>(
            () => ReadAsync("""{ "app": "ScheduleMaker", "version": 99 }"""));

        Assert.Equal("bundle.err.newerVersion", error.TextKey);
        Assert.Equal(new object?[] { 99, ProfileBundle.CurrentVersion }, error.Args);
    }

    [Fact]
    public async Task AnEmptyDocumentIsRefusedWithAKey()
    {
        var error = await Assert.ThrowsAsync<ProfileBundleException>(() => ReadAsync("null"));

        Assert.Equal("bundle.err.empty", error.TextKey);
    }

    [Fact]
    public async Task MissingSectionsAreNormalisedRatherThanLeftNull()
    {
        // A hand-edited file that omits everything optional must still import.
        var bundle = await ReadAsync("""{ "app": "ScheduleMaker", "version": 1, "name": "Sparse" }""");

        Assert.Equal("Sparse", bundle.Name);
        Assert.Empty(bundle.Teachers);
        Assert.Empty(bundle.Classes);
        Assert.Empty(bundle.Subjects);
        Assert.Empty(bundle.ClassSubjects);
        Assert.NotNull(bundle.RunState.Settings);
        Assert.Empty(bundle.RunState.ImportWarnings);
        Assert.Empty(bundle.RunState.Slots);
        Assert.Empty(bundle.RunState.Snapshots);
    }

    [Fact]
    public async Task PropertyNamesAreReadCaseInsensitively()
    {
        var bundle = await ReadAsync("""{ "App": "ScheduleMaker", "Version": 1, "NAME": "Shouty" }""");

        Assert.Equal("Shouty", bundle.Name);
    }

    [Theory]
    [InlineData("2023 - 2024 test", "2023-2024-test.schedulemaker.json")]
    [InlineData("   ", "profile.schedulemaker.json")]
    public void SuggestedFileNameIsSafeToDownload(string profileName, string expected)
    {
        Assert.Equal(expected, new ProfileBundle { Name = profileName }.SuggestedFileName());
    }
}
