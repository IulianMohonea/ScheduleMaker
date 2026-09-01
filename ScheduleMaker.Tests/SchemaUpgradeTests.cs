using Microsoft.EntityFrameworkCore;
using ScheduleMaker.Web.Data;
using Xunit;

namespace ScheduleMaker.Tests;

/// <summary>
/// A database written by an older build has to keep working: <c>EnsureCreated</c> leaves an
/// existing file alone, so without a patch step a property added to an entity turns every read of
/// that table into <c>SQLite Error 1: no such column</c>.
/// </summary>
public class SchemaUpgradeTests
{
    /// <summary>Puts the database back into its pre-<c>BlockedSlotsJson</c> shape.</summary>
    private static void DropBlockedSlotsColumn(SqliteTestHost host)
    {
        using var db = host.CreateDbContext();
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Classes\" DROP COLUMN \"BlockedSlotsJson\";");
    }

    private static bool HasBlockedSlotsColumn(SqliteTestHost host)
    {
        using var db = host.CreateDbContext();
        var connection = db.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Classes') WHERE name = 'BlockedSlotsJson';";
            return Convert.ToInt64(command.ExecuteScalar() ?? 0L) > 0;
        }
        finally
        {
            connection.Close();
        }
    }

    [Fact]
    public void AnOlderDatabaseGainsTheColumnInsteadOfFailingToRead()
    {
        using var host = new SqliteTestHost();
        var teacher = host.Data.AddTeacher("POP ANA");
        var subject = host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = host.Data.AddClass("9A", "Test", true, 6);
        host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4);
        int profileId = host.Data.ActiveProfileId;

        DropBlockedSlotsColumn(host);
        Assert.False(HasBlockedSlotsColumn(host));

        using (var db = host.CreateDbContext())
        {
            db.Database.EnsureCreated();     // a no-op on an existing file — this is the whole problem
            SchemaUpgrade.Apply(db);
        }

        Assert.True(HasBlockedSlotsColumn(host));

        // The profile that was already saved still reads, and keeps its data.
        var loaded = host.Repository.LoadProfile(profileId);
        Assert.Equal("9A", Assert.Single(loaded.Classes).Name);
        Assert.Empty(Assert.Single(loaded.Classes).BlockedSlots);
        Assert.Equal(4, Assert.Single(loaded.ClassSubjects).NumberOfHoursPerWeek);
    }

    [Fact]
    public void ExistingRowsGetTheEmptyDefaultRatherThanNull()
    {
        using var host = new SqliteTestHost();
        host.Data.AddClass("9A", "Test", true, 6);

        DropBlockedSlotsColumn(host);
        using (var db = host.CreateDbContext())
        {
            SchemaUpgrade.Apply(db);
        }

        using var check = host.CreateDbContext();
        var stored = check.Classes.AsNoTracking().Single();
        Assert.Equal("[]", stored.BlockedSlotsJson);
    }

    [Fact]
    public void ApplyingItTwiceIsHarmless()
    {
        using var host = new SqliteTestHost();
        host.Data.AddClass("9A", "Test", true, 6);

        using (var db = host.CreateDbContext())
        {
            SchemaUpgrade.Apply(db);   // the host already applied it once
            SchemaUpgrade.Apply(db);
        }

        Assert.True(HasBlockedSlotsColumn(host));
        Assert.Single(host.Repository.LoadProfile(host.Data.ActiveProfileId).Classes);
    }

    [Fact]
    public void BlockedSlotsStillRoundTripAfterAnUpgrade()
    {
        using var host = new SqliteTestHost();
        var classEntity = host.Data.AddClass("9A", "Test", true, 6);
        int profileId = host.Data.ActiveProfileId;

        DropBlockedSlotsColumn(host);
        using (var db = host.CreateDbContext())
        {
            SchemaUpgrade.Apply(db);
        }

        // Saving through the repository after the upgrade must persist the new field as usual.
        var data = host.Repository.LoadProfile(profileId);
        data.Classes.Single().BlockedSlots.Add(new ProiectOrarV2.Algorithm.Models.ClassBlockedSlot
        {
            Day = DayOfWeek.Wednesday,
            Period = 2,
            Reason = "consiliu",
        });
        host.Repository.SaveProfileData(profileId, data);

        var blocked = Assert.Single(host.Repository.LoadProfile(profileId).Classes.Single().BlockedSlots);
        Assert.Equal(DayOfWeek.Wednesday, blocked.Day);
        Assert.Equal(2, blocked.Period);
        Assert.Equal("consiliu", blocked.Reason);
        Assert.Equal(classEntity.Id, host.Repository.LoadProfile(profileId).Classes.Single().Id);
    }
}
