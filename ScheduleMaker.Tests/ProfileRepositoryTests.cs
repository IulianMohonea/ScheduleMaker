using ProiectOrarV2.Algorithm;
using ProiectOrarV2.Algorithm.Models;
using ProiectOrarV2.Algorithm.Settings;
using ProiectOrarV2.Algorithm.TeacherRestrictions;
using ScheduleMaker.Web.Data;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// <see cref="ScheduleMaker.Web.Data.ProfileRepository"/> — the row ↔ <see cref="GetData"/> mapping
/// the whole web app is built on. Everything a profile stores has to survive a round trip,
/// including the fields no editor exposes.
/// </summary>
public class ProfileRepositoryTests
{
    private static GetData BuildCatalog()
    {
        var data = new GetData();
        data.Classes.Clear();
        data.Teachers.Clear();
        data.Subjects.Clear();
        data.ClassSubjects.Clear();

        var teacher = Domain.Teacher(7, "POP ANA");
        teacher.UnavailableDays.Add(DayOfWeek.Friday);
        teacher.UnavailableHours.Add(0);
        teacher.Restrictions.Add(TeacherRestrictionHelper.NoTeachingIn(DayOfWeek.Monday, 8, 10, "doctor"));
        teacher.IsLocked = true;
        teacher.ExternalId = "42";

        var french = Domain.Subject(3, "FR", maxHoursPerDay: 1, minConsecutiveHours: 1);
        var classEntity = Domain.Class(5, "9A", morningShift: false, maxHoursPerDay: 7);

        var assignment = Domain.Assignment(11, classEntity, french, teacher, hoursPerWeek: 2,
            parallelGroupId: "LANG_CLASS_9A", sharedLessonGroupId: "LANG_SHARED_T7_9_1_2H");
        assignment.SynchronizedScheduleGroupId = "LANG_SYNC_9_1_2H";
        assignment.DisplayAlias = "Limba moderna 2";
        assignment.PreferredClassroom = "14, 16";

        data.Teachers.Add(teacher);
        data.Subjects.Add(french);
        data.Classes.Add(classEntity);
        data.ClassSubjects.Add(assignment);
        return data;
    }

    [Fact]
    public void SaveAndLoad_RoundTripsTheWholeCatalog()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Round trip");

        host.Repository.SaveProfileData(profile.Id, BuildCatalog());
        var loaded = host.Repository.LoadProfile(profile.Id);

        var classEntity = Assert.Single(loaded.Classes);
        Assert.Equal(5, classEntity.Id);              // app-assigned domain ids are preserved
        Assert.Equal("9A", classEntity.Name);
        Assert.False(classEntity.IsMorningShift);
        Assert.Equal(7, classEntity.MaxHoursPerDay);

        var subject = Assert.Single(loaded.Subjects);
        Assert.Equal(3, subject.Id);
        Assert.Equal("FR", subject.Name);
    }

    [Fact]
    public void SaveAndLoad_KeepsTheGroupingFieldsThatOnlyTheImporterSets()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Groups");

        host.Repository.SaveProfileData(profile.Id, BuildCatalog());
        var assignment = Assert.Single(host.Repository.LoadProfile(profile.Id).ClassSubjects);

        Assert.Equal(11, assignment.Id);
        Assert.Equal(2, assignment.NumberOfHoursPerWeek);
        Assert.Equal("LANG_CLASS_9A", assignment.ParallelGroupId);
        Assert.Equal("LANG_SHARED_T7_9_1_2H", assignment.SharedLessonGroupId);
        Assert.Equal("LANG_SYNC_9_1_2H", assignment.SynchronizedScheduleGroupId);
        Assert.Equal("Limba moderna 2", assignment.DisplayAlias);
        Assert.Equal("14, 16", assignment.PreferredClassroom);
    }

    [Fact]
    public void SaveAndLoad_RoundTripsTeacherAvailability()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Availability");

        host.Repository.SaveProfileData(profile.Id, BuildCatalog());
        var teacher = Assert.Single(host.Repository.LoadProfile(profile.Id).Teachers);

        Assert.True(teacher.IsLocked);
        Assert.Equal("42", teacher.ExternalId);
        Assert.Equal(new[] { DayOfWeek.Friday }, teacher.UnavailableDays);
        Assert.Equal(new[] { 0 }, teacher.UnavailableHours);
        var restriction = Assert.Single(teacher.Restrictions);
        Assert.Equal(DayOfWeek.Monday, restriction.Day);
        Assert.Equal(8, restriction.StartClockHour);
        Assert.Equal(10, restriction.EndClockHourExclusive);
        Assert.Equal("doctor", restriction.Reason);
    }

    [Fact]
    public void LoadProfile_RebuildsTheNavigationCollections()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Navigation");

        host.Repository.SaveProfileData(profile.Id, BuildCatalog());
        var loaded = host.Repository.LoadProfile(profile.Id);

        var assignment = Assert.Single(loaded.ClassSubjects);
        Assert.Same(assignment, Assert.Single(loaded.Classes[0].ClassSubjects));
        Assert.Same(assignment, Assert.Single(loaded.Teachers[0].ClassSubjects));
        Assert.Same(loaded.Classes[0], assignment.Class);
        Assert.Same(loaded.Teachers[0], assignment.Teacher);
        Assert.Same(loaded.Subjects[0], assignment.Subject);
    }

    [Fact]
    public void LoadProfile_SkipsDanglingAssignmentsRatherThanThrowing()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Dangling");
        var data = BuildCatalog();

        // An assignment pointing at a teacher that is not in the catalog.
        var orphan = new ClassSubject
        {
            Id = 99,
            ClassId = data.Classes[0].Id,
            SubjectId = data.Subjects[0].Id,
            TeacherId = 404,
            Class = data.Classes[0],
            Subject = data.Subjects[0],
            Teacher = Domain.Teacher(404, "GHOST"),
            NumberOfHoursPerWeek = 1,
        };
        data.ClassSubjects.Add(orphan);

        host.Repository.SaveProfileData(profile.Id, data);
        var loaded = host.Repository.LoadProfile(profile.Id);

        Assert.Equal(11, Assert.Single(loaded.ClassSubjects).Id);
    }

    [Fact]
    public void ListProfiles_IsOrderedByName()
    {
        using var host = new SqliteTestHost();
        host.Repository.CreateProfile("Zebra");
        host.Repository.CreateProfile("Alpha");
        host.Repository.CreateProfile("Mike");

        Assert.Equal(
            new[] { "Alpha", "Mike", "Zebra" },
            host.Repository.ListProfiles().Select(profile => profile.Name));
    }

    [Fact]
    public void DuplicateProfile_CopiesTheCatalogKeepingDomainIds()
    {
        using var host = new SqliteTestHost();
        var source = host.Repository.CreateProfile("Source");
        host.Repository.SaveProfileData(source.Id, BuildCatalog());

        var copy = host.Repository.DuplicateProfile(source.Id, "Copy");
        var loaded = host.Repository.LoadProfile(copy.Id);

        Assert.NotEqual(source.Id, copy.Id);
        Assert.Equal(11, Assert.Single(loaded.ClassSubjects).Id);
        Assert.Equal(5, Assert.Single(loaded.Classes).Id);
        Assert.Equal("42", Assert.Single(loaded.Teachers).ExternalId);
    }

    [Fact]
    public void SaveProfileData_ReplacesTheProfileRatherThanAppending()
    {
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Replace");
        host.Repository.SaveProfileData(profile.Id, BuildCatalog());

        var second = BuildCatalog();
        second.Classes.Add(Domain.Class(6, "9B"));
        host.Repository.SaveProfileData(profile.Id, second);

        Assert.Equal(2, host.Repository.LoadProfile(profile.Id).Classes.Count);
    }

    [Fact]
    public void AStoredEnglishExportLanguageIsRepairedOnLoad()
    {
        // A profile saved before Romanian became the export default carries "en-US" in its settings
        // blob, which is what made its Excel exports say "Monday" and "Room:". Nothing in the app
        // can pick that value, so loading repairs it (ProfileRunState.Repaired).
        using var host = new SqliteTestHost();
        var profile = host.Repository.CreateProfile("Legacy language");

        var state = host.Repository.LoadRunState(profile.Id);
        state.Settings.Language = "en-US";
        state.Snapshots.Add(new ScheduleSnapshot
        {
            Id = 1,
            Name = "before",
            CreatedAt = DateTime.Now,
            Settings = new SchoolSettings { Language = "en-GB" },
        });
        host.Repository.SaveRunState(profile.Id, state);

        var loaded = host.Repository.LoadRunState(profile.Id);
        Assert.Equal("ro-RO", loaded.Settings.Language);
        Assert.Equal("ro-RO", Assert.Single(loaded.Snapshots).Settings.Language);
    }

    [Fact]
    public void ProfilesAreIsolatedFromEachOther()
    {
        using var host = new SqliteTestHost();
        var first = host.Repository.CreateProfile("First");
        var second = host.Repository.CreateProfile("Second");

        host.Repository.SaveProfileData(first.Id, BuildCatalog());

        Assert.Single(host.Repository.LoadProfile(first.Id).Classes);
        Assert.Empty(host.Repository.LoadProfile(second.Id).Classes);
    }
}
