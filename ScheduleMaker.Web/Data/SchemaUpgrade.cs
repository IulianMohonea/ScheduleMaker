using Microsoft.EntityFrameworkCore;

namespace ScheduleMaker.Web.Data
{
    /// <summary>
    /// Brings an existing database up to the current entity shape without migrations.
    /// <para>
    /// <see cref="RelationalDatabaseFacadeExtensions"/>' <c>EnsureCreated</c> builds the schema only
    /// when the file does not exist yet; against an older database it does nothing at all, so a
    /// property added to an entity turns into <c>SQLite Error 1: no such column</c> the moment
    /// anything reads that table. This adds the columns that appeared since, which is all a purely
    /// additive change needs, and leaves every saved profile in place.
    /// </para>
    /// <para>
    /// Add a row to <see cref="AddedColumns"/> whenever an entity gains a property, and one to
    /// <see cref="NullableColumns"/> when a NOT NULL column becomes optional. Anything beyond those
    /// two — a renamed column, a retype that changes the stored type, a new table, a changed key —
    /// is still out of scope and means deleting
    /// <c>%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db</c> or introducing real EF migrations.
    /// </para>
    /// </summary>
    public static class SchemaUpgrade
    {
        /// <summary>
        /// Columns added to existing tables since the first release, with the definition
        /// <c>EnsureCreated</c> would give them plus a default so existing rows stay valid
        /// (<c>ALTER TABLE ... ADD COLUMN</c> requires one for a NOT NULL column).
        /// </summary>
        private static readonly (string Table, string Column, string Definition)[] AddedColumns =
        {
            ("Classes", "BlockedSlotsJson", "TEXT NOT NULL DEFAULT '[]'"),
        };

        /// <summary>
        /// Columns that used to be NOT NULL and are now optional. EF would fail to insert a null into
        /// the old column, so each is rebuilt in place: add a nullable twin, drop the original, rename
        /// the twin back. <b>The stored values are deliberately not copied over</b> — these are the
        /// per-day hour limits, and dropping them is the point of the change that made them optional
        /// (an existing profile would otherwise keep silently enforcing the limits it was imported
        /// with, with no way to tell them from a deliberate choice).
        /// </summary>
        private static readonly (string Table, string Column, string Definition)[] NullableColumns =
        {
            ("Classes", "MaxHoursPerDay", "INTEGER NULL"),
            ("Subjects", "MaxHoursPerDay", "INTEGER NULL"),
        };

        /// <summary>
        /// Idempotent: on a database this has already patched — and on a fresh one, where
        /// <c>EnsureCreated</c> made every column — it does nothing.
        /// </summary>
        public static void Apply(SchoolMakerDbContext db)
        {
            // EF1002 warns that ExecuteSqlRaw interpolates straight into SQL. Every identifier below
            // comes from the two static tables in this class and none of it is reachable from user
            // input, and DDL cannot be parameterised anyway — so the warning is suppressed here
            // rather than left to accumulate as the tables grow.
#pragma warning disable EF1002
            foreach (var (table, column, definition) in AddedColumns)
            {
                if (!TableExists(db, table) || ColumnExists(db, table, column))
                {
                    continue;
                }

                // Identifiers come from the table above, never from user input.
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};");
            }

            foreach (var (table, column, definition) in NullableColumns)
            {
                if (!TableExists(db, table) || !ColumnIsNotNull(db, table, column))
                {
                    continue;
                }

                // SQLite cannot relax NOT NULL in place, but it can add, drop and rename columns
                // (3.35+, which is what EF Core 8 bundles), so the rebuild is three statements and
                // needs no temporary table. Identifiers come from the table above.
                string twin = column + "__nullable";
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" ADD COLUMN \"{twin}\" {definition};");
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" DROP COLUMN \"{column}\";");
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" RENAME COLUMN \"{twin}\" TO \"{column}\";");
            }
#pragma warning restore EF1002
        }

        /// <summary>
        /// True when the column exists and is declared NOT NULL — i.e. still needs rebuilding. A
        /// column this has already rebuilt, or one a fresh <c>EnsureCreated</c> made nullable from
        /// the start, answers false, which is what makes <see cref="Apply"/> idempotent.
        /// </summary>
        private static bool ColumnIsNotNull(SchoolMakerDbContext db, string table, string column)
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText =
                $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column AND \"notnull\" = 1;";
            AddParameter(command, "$column", column);

            return ExecuteScalarLong(db, command) > 0;
        }

        private static bool TableExists(SchoolMakerDbContext db, string table)
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $table;";
            AddParameter(command, "$table", table);

            return ExecuteScalarLong(db, command) > 0;
        }

        private static bool ColumnExists(SchoolMakerDbContext db, string table, string column)
        {
            using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $column;";
            AddParameter(command, "$column", column);

            return ExecuteScalarLong(db, command) > 0;
        }

        private static void AddParameter(System.Data.Common.DbCommand command, string name, string value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        private static long ExecuteScalarLong(SchoolMakerDbContext db, System.Data.Common.DbCommand command)
        {
            var connection = db.Database.GetDbConnection();
            bool opened = connection.State != System.Data.ConnectionState.Open;
            if (opened)
            {
                connection.Open();
            }

            try
            {
                return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
            }
            finally
            {
                if (opened)
                {
                    connection.Close();
                }
            }
        }
    }
}
