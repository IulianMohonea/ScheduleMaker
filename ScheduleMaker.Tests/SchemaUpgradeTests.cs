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

    private static bool HasBlockedSlotsColumn(SqliteTestHost host) => HasColumn(host, "Classes", "BlockedSlotsJson");

    /// <summary>Puts the database back into its pre-<c>Teachers.ExternalId</c> shape.</summary>
    private static void DropTeacherExternalIdColumn(SqliteTestHost host)
    {
        using var db = host.CreateDbContext();
        db.Database.ExecuteSqlRaw("ALTER TABLE \"Teachers\" DROP COLUMN \"ExternalId\";");
    }

    /// <summary>The type SQLite has the column declared as, or "" when there is no such column.</summary>
    private static string DeclaredType(SqliteTestHost host, string table, string column)
    {
        using var db = host.CreateDbContext();
        var connection = db.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT type FROM pragma_table_info('{table}') WHERE name = '{column}';";
            return Convert.ToString(command.ExecuteScalar()) ?? string.Empty;
        }
        finally
        {
            connection.Close();
        }
    }

    private static bool HasColumn(SqliteTestHost host, string table, string column)
    {
        using var db = host.CreateDbContext();
        var connection = db.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}';";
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

    // --- The second added column: the teacher's external number -------------------------------

    [Fact]
    public void AnOlderDatabaseGainsTheTeacherExternalIdAndReadsItAsBlank()
    {
        using var host = new SqliteTestHost();
        var teacher = host.Data.AddTeacher("POP ANA");
        int profileId = host.Data.ActiveProfileId;

        DropTeacherExternalIdColumn(host);
        Assert.False(HasColumn(host, "Teachers", "ExternalId"));

        using (var db = host.CreateDbContext())
        {
            db.Database.EnsureCreated();     // a no-op on an existing file, as above
            SchemaUpgrade.Apply(db);
        }

        Assert.True(HasColumn(host, "Teachers", "ExternalId"));

        // A teacher saved before the column existed reads back with no id, not as an error.
        var loaded = Assert.Single(host.Repository.LoadProfile(profileId).Teachers);
        Assert.Equal(teacher.Id, loaded.Id);
        Assert.Equal("POP ANA", loaded.Name);
        Assert.Equal(string.Empty, loaded.ExternalId);

        // And once the column is there the id persists through the usual save.
        var data = host.Repository.LoadProfile(profileId);
        data.Teachers.Single().ExternalId = "A17";
        host.Repository.SaveProfileData(profileId, data);
        Assert.Equal("A17", Assert.Single(host.Repository.LoadProfile(profileId).Teachers).ExternalId);
    }

    [Fact]
    public void AnIntegerExternalIdColumnIsRebuiltAsTextCarryingTheNumbersOver()
    {
        using var host = new SqliteTestHost();
        host.Data.AddTeacher("POP ANA");
        host.Data.AddTeacher("IONESCU DAN");
        int profileId = host.Data.ActiveProfileId;

        // Put the column back into the shape the one build that shipped it as an int left behind:
        // INTEGER, with 0 standing for "not given".
        using (var db = host.CreateDbContext())
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE \"Teachers\" DROP COLUMN \"ExternalId\";");
            db.Database.ExecuteSqlRaw(
                "ALTER TABLE \"Teachers\" ADD COLUMN \"ExternalId\" INTEGER NOT NULL DEFAULT 0;");
            db.Database.ExecuteSqlRaw("UPDATE \"Teachers\" SET \"ExternalId\" = 12 WHERE \"Name\" = 'POP ANA';");
        }

        Assert.Equal("INTEGER", DeclaredType(host, "Teachers", "ExternalId"));

        using (var db = host.CreateDbContext())
        {
            db.Database.EnsureCreated();     // still a no-op on an existing file
            SchemaUpgrade.Apply(db);
        }

        Assert.Equal("TEXT", DeclaredType(host, "Teachers", "ExternalId"));

        // The number survives as its own digits, and the old 0 sentinel becomes the new one.
        var teachers = host.Repository.LoadProfile(profileId).Teachers;
        Assert.Equal("12", teachers.Single(t => t.Name == "POP ANA").ExternalId);
        Assert.Equal(string.Empty, teachers.Single(t => t.Name == "IONESCU DAN").ExternalId);

        // Idempotent: the column is TEXT now, so a second pass leaves it and its values alone.
        using (var db = host.CreateDbContext())
        {
            SchemaUpgrade.Apply(db);
        }

        Assert.Equal("TEXT", DeclaredType(host, "Teachers", "ExternalId"));
        Assert.Equal(
            "12",
            host.Repository.LoadProfile(profileId).Teachers.Single(t => t.Name == "POP ANA").ExternalId);
    }

    // --- Relaxing NOT NULL: the daily hour limits became optional ------------------------------

    /// <summary>Puts a column back into its old NOT NULL shape, values and all.</summary>
    private static void MakeColumnNotNull(SqliteTestHost host, string table, string column)
    {
        using var db = host.CreateDbContext();
        db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" ADD COLUMN \"{column}__old\" INTEGER NOT NULL DEFAULT 6;");
        db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" DROP COLUMN \"{column}\";");
        db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" RENAME COLUMN \"{column}__old\" TO \"{column}\";");
    }

    private static bool IsNotNull(SqliteTestHost host, string table, string column)
    {
        using var db = host.CreateDbContext();
        var connection = db.Database.GetDbConnection();
        connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}' AND \"notnull\" = 1;";
            return Convert.ToInt64(command.ExecuteScalar() ?? 0L) > 0;
        }
        finally
        {
            connection.Close();
        }
    }

    [Theory]
    [InlineData("Classes")]
    [InlineData("Subjects")]
    public void ANotNullDailyLimitColumnIsRebuiltAsNullable(string table)
    {
        using var host = new SqliteTestHost();
        host.Data.AddClass("9A", "Test", true, 6);
        host.Data.AddSubject("MAT", 2, 1, true);

        MakeColumnNotNull(host, table, "MaxHoursPerDay");
        Assert.True(IsNotNull(host, table, "MaxHoursPerDay"));

        using (var db = host.CreateDbContext())
        {
            db.Database.EnsureCreated();     // a no-op on an existing file — this is the whole problem
            SchemaUpgrade.Apply(db);
        }

        Assert.False(IsNotNull(host, table, "MaxHoursPerDay"));
    }

    [Fact]
    public void RebuildingTheLimitColumnsClearsTheLimitsAndLetsNullBeSaved()
    {
        using var host = new SqliteTestHost();
        var teacher = host.Data.AddTeacher("POP ANA");
        var subject = host.Data.AddSubject("MAT", 2, 1, true);
        var classEntity = host.Data.AddClass("9A", "Test", true, 6);
        host.Data.AddAssignment(teacher.Id, classEntity.Id, subject.Id, 4);
        int profileId = host.Data.ActiveProfileId;

        MakeColumnNotNull(host, "Classes", "MaxHoursPerDay");
        MakeColumnNotNull(host, "Subjects", "MaxHoursPerDay");

        using (var db = host.CreateDbContext())
        {
            SchemaUpgrade.Apply(db);
        }

        // The limits are deliberately dropped rather than carried over: removing them is the point
        // of the change that made them optional. Everything else about the profile survives.
        var loaded = host.Repository.LoadProfile(profileId);
        Assert.Null(Assert.Single(loaded.Classes).MaxHoursPerDay);
        Assert.Null(Assert.Single(loaded.Subjects).MaxHoursPerDay);
        Assert.Equal("9A", Assert.Single(loaded.Classes).Name);
        Assert.Equal(4, Assert.Single(loaded.ClassSubjects).NumberOfHoursPerWeek);

        // And a null now saves, which is what the old NOT NULL column would have refused.
        loaded.Classes.Single().MaxHoursPerDay = null;
        loaded.Subjects.Single().MaxHoursPerDay = 3;
        host.Repository.SaveProfileData(profileId, loaded);

        var reloaded = host.Repository.LoadProfile(profileId);
        Assert.Null(Assert.Single(reloaded.Classes).MaxHoursPerDay);
        Assert.Equal(3, Assert.Single(reloaded.Subjects).MaxHoursPerDay);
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
