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
    /// Add a row to <see cref="AddedColumns"/> whenever an entity gains a property. Anything that is
    /// <b>not</b> additive — a renamed or retyped column, a new table, a changed key — is out of
    /// scope here and still means deleting <c>%LOCALAPPDATA%\ScheduleMaker\schedulemaker.db</c> or
    /// introducing real EF migrations.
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
        /// Idempotent: on a database this has already patched — and on a fresh one, where
        /// <c>EnsureCreated</c> made every column — it does nothing.
        /// </summary>
        public static void Apply(SchoolMakerDbContext db)
        {
            foreach (var (table, column, definition) in AddedColumns)
            {
                if (!TableExists(db, table) || ColumnExists(db, table, column))
                {
                    continue;
                }

                // Identifiers come from the table above, never from user input.
                db.Database.ExecuteSqlRaw($"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};");
            }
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
