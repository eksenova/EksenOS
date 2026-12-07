using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;

namespace Eksen.TestBase.SqlServer;

public sealed class SqlServerBaselineSnapshot
{
    private const string MigrationsHistoryTable = "__EFMigrationsHistory";

    private const char ColumnSeparator = '\u001f';

    private const int MaxResetPasses = 5;

    private readonly string _connectionString;
    private readonly string _databaseName;
    private readonly string _snapshotDatabase;
    private readonly string _restoreBatch;
    private readonly string _changedTablesQuery;
    private readonly IReadOnlyDictionary<string, SeededTable> _seededTables;
    private DateTime? _unchangedSince;

    private SqlServerBaselineSnapshot(
        string connectionString,
        string databaseName,
        string snapshotDatabase,
        IReadOnlyList<SeededTable> tables)
    {
        _connectionString = connectionString;
        _databaseName = databaseName;
        _snapshotDatabase = snapshotDatabase;
        _restoreBatch = BuildRestoreBatch(tables, snapshotDatabase);
        _changedTablesQuery = BuildChangedTablesQuery(tables);
        _seededTables = tables.ToDictionary(x => x.QualifiedName, StringComparer.Ordinal);
    }

    public static async Task<SqlServerBaselineSnapshot> CaptureAsync(string connectionString)
    {
        var databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        var snapshotDatabase = $"{databaseName}_baseline";

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();

        var tables = await ReadSeededTablesAsync(connection);

        var capture = new StringBuilder();
        capture.AppendLine($"IF DB_ID(N'{snapshotDatabase}') IS NOT NULL DROP DATABASE {Quote(snapshotDatabase)};");
        capture.AppendLine($"CREATE DATABASE {Quote(snapshotDatabase)};");
        await ExecuteAsync(connection, capture.ToString());

        foreach (var table in tables)
        {
            await ExecuteAsync(
                connection,
                $"SELECT {table.ColumnList} INTO {table.SnapshotName(snapshotDatabase)} FROM {table.QualifiedName};");
        }

        var snapshot = new SqlServerBaselineSnapshot(connectionString, databaseName, snapshotDatabase, tables);
        await ExecuteAsync(connection, snapshot.BuildRestoreProcedures(tables));
        snapshot._unchangedSince = await ReadServerTimeAfterLastWriteAsync(connection);

        return snapshot;
    }

    public async Task RestoreAsync()
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
        await ExecuteAsync(connection, _restoreBatch);
        _unchangedSince = await ReadServerTimeAfterLastWriteAsync(connection);
    }

    public async Task<bool> TryResetChangedTablesAsync()
    {
        if (_unchangedSince is not { } since)
        {
            return false;
        }

        _unchangedSince = null;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        for (var pass = 0; pass < MaxResetPasses; pass++)
        {
            var changes = await ReadChangesAsync(connection, since);

            if (changes.Tables.Count == 0)
            {
                _unchangedSince = since;

                return true;
            }

            await RestoreChangedTablesAsync(connection, changes);
            since = await ReadServerTimeAfterLastWriteAsync(connection);
        }

        return false;
    }

    private async Task<Changes> ReadChangesAsync(SqlConnection connection, DateTime since)
    {
        await using var command = new SqlCommand(_changedTablesQuery, connection);
        command.CommandTimeout = 120;
        command.Parameters.Add(new SqlParameter("@since", SqlDbType.DateTime2) { Value = since });

        var tables = new List<ChangedTable>();
        var foreignKeys = new List<ForeignKey>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            tables.Add(new ChangedTable(reader.GetString(0), reader.GetInt32(1) == 1, !reader.IsDBNull(2), reader.GetInt32(3) == 1));
        }

        await reader.NextResultAsync();

        while (await reader.ReadAsync())
        {
            foreignKeys.Add(new ForeignKey(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3) == 1, reader.GetInt32(4) == 1));
        }

        return new Changes(tables, foreignKeys);
    }

    private async Task RestoreChangedTablesAsync(SqlConnection connection, Changes changes)
    {
        if (BuildOrderedResetBatch(changes) is { } ordered)
        {
            try
            {
                await ExecuteAsync(connection, ordered);
                return;
            }
            catch (SqlException)
            {
                if (connection.State != ConnectionState.Open)
                {
                    await connection.OpenAsync();
                }
            }
        }

        await ExecuteAsync(connection, BuildResetBatch(changes));
    }

    private string? BuildOrderedResetBatch(Changes changes)
    {
        if (changes.Tables.Any(x => _seededTables.TryGetValue(x.QualifiedName, out var seeded) && seeded.PrimaryKey.Count == 0))
        {
            return null;
        }

        var (parentsFirst, suspended) = OrderParentsFirst(changes);

        var batch = new StringBuilder();
        batch.AppendLine("SET NOCOUNT ON;");
        batch.AppendLine("SET XACT_ABORT ON;");
        batch.AppendLine("SET DEADLOCK_PRIORITY HIGH;");
        batch.AppendLine("BEGIN TRANSACTION;");

        foreach (var foreignKey in suspended)
        {
            batch.AppendLine($"ALTER TABLE {foreignKey.Table} NOCHECK CONSTRAINT {foreignKey.Name};");
        }

        foreach (var table in changes.Tables.Where(x => x.HasTriggers))
        {
            batch.AppendLine($"DISABLE TRIGGER ALL ON {table.QualifiedName};");
        }

        foreach (var table in parentsFirst)
        {
            if (_seededTables.TryGetValue(table.QualifiedName, out var seeded))
            {
                batch.AppendLine($"EXEC {ProcedureName(seeded, RestoreStep.InsertMissing)};");
            }
        }

        foreach (var table in parentsFirst)
        {
            if (_seededTables.TryGetValue(table.QualifiedName, out var seeded) && seeded.UpdatableColumns.Count > 0)
            {
                batch.AppendLine($"EXEC {ProcedureName(seeded, RestoreStep.RestoreChanged)};");
            }
        }

        foreach (var table in parentsFirst.AsEnumerable().Reverse())
        {
            if (_seededTables.TryGetValue(table.QualifiedName, out var seeded))
            {
                batch.AppendLine($"EXEC {ProcedureName(seeded, RestoreStep.DeleteAdded)};");
            }
            else
            {
                batch.AppendLine($"DELETE FROM {table.QualifiedName};");
            }
        }

        AppendReseedAndTriggers(batch, changes);

        foreach (var foreignKey in suspended)
        {
            batch.AppendLine($"ALTER TABLE {foreignKey.Table} WITH NOCHECK CHECK CONSTRAINT {foreignKey.Name};");
        }

        batch.AppendLine("COMMIT TRANSACTION;");

        return batch.ToString();
    }

    private static (IReadOnlyList<ChangedTable> Tables, IReadOnlyList<ForeignKey> Suspended) OrderParentsFirst(Changes changes)
    {
        var parents = changes.Tables.ToDictionary(
            x => x.QualifiedName,
            _ => new List<ForeignKey>(),
            StringComparer.Ordinal);

        foreach (var foreignKey in changes.ForeignKeys.Where(x => x.ParentChanged && x.ReferencedChanged))
        {
            if (!string.Equals(foreignKey.Table, foreignKey.ReferencedTable, StringComparison.Ordinal))
            {
                parents[foreignKey.Table].Add(foreignKey);
            }
        }

        var ordered = new List<ChangedTable>(changes.Tables.Count);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var suspended = new List<ForeignKey>();

        while (ordered.Count < changes.Tables.Count)
        {
            var remaining = changes.Tables.Where(x => !placed.Contains(x.QualifiedName)).ToList();
            var ready = remaining
                .Where(x => parents[x.QualifiedName].All(fk => placed.Contains(fk.ReferencedTable)))
                .ToList();

            if (ready.Count == 0)
            {
                var breaker = remaining
                    .OrderBy(x => parents[x.QualifiedName].Count(fk => !placed.Contains(fk.ReferencedTable)))
                    .First();

                suspended.AddRange(parents[breaker.QualifiedName].Where(fk => !placed.Contains(fk.ReferencedTable)));
                ready = [breaker];
            }

            foreach (var table in ready)
            {
                ordered.Add(table);
                placed.Add(table.QualifiedName);
            }
        }

        return (ordered, suspended);
    }

    private string BuildRestoreProcedures(IReadOnlyList<SeededTable> tables)
    {
        var target = Quote(_databaseName);
        var batch = new StringBuilder();
        batch.AppendLine("SET NOCOUNT ON;");

        foreach (var seeded in tables.Where(x => x.PrimaryKey.Count > 0))
        {
            var snapshot = seeded.SnapshotName(_snapshotDatabase);
            var table = $"{target}.{seeded.QualifiedName}";

            batch.AppendLine(
                $"ALTER TABLE {snapshot} ADD CONSTRAINT {Quote($"PK_{seeded.Schema}${seeded.Name}")} PRIMARY KEY CLUSTERED ({string.Join(",", seeded.PrimaryKey)});");

            AppendCreateProcedure(batch, seeded, RestoreStep.InsertMissing, InsertBaselineSql(seeded, table, snapshot, onlyMissing: true));
            AppendCreateProcedure(batch, seeded, RestoreStep.DeleteAdded, DeleteAddedSql(seeded, table, snapshot));

            if (UpdateBaselineSql(seeded, table, snapshot) is { } update)
            {
                AppendCreateProcedure(batch, seeded, RestoreStep.RestoreChanged, update);
            }
        }

        return batch.ToString();
    }

    private void AppendCreateProcedure(StringBuilder batch, SeededTable seeded, RestoreStep step, string body)
    {
        var definition = $"CREATE PROCEDURE [dbo].{Quote(ProcedureLocalName(seeded, step))} AS\nSET NOCOUNT ON;\n{body}";
        batch.AppendLine($"EXEC {Quote(_snapshotDatabase)}.sys.sp_executesql N'{definition.Replace("'", "''", StringComparison.Ordinal)}';");
    }

    private string ProcedureName(SeededTable seeded, RestoreStep step)
    {
        return $"{Quote(_snapshotDatabase)}.[dbo].{Quote(ProcedureLocalName(seeded, step))}";
    }

    private static string ProcedureLocalName(SeededTable seeded, RestoreStep step)
    {
        return $"{step}${seeded.Schema}${seeded.Name}";
    }

    private static string InsertBaselineSql(SeededTable seeded, string table, string snapshot, bool onlyMissing)
    {
        var sql = new StringBuilder();

        if (seeded.HasIdentity)
        {
            sql.AppendLine($"SET IDENTITY_INSERT {table} ON;");
        }

        var filter = onlyMissing
            ? $" WHERE NOT EXISTS (SELECT 1 FROM {table} t WHERE {KeyMatch(seeded)})"
            : string.Empty;

        sql.AppendLine(
            $"INSERT INTO {table} ({seeded.ColumnList}) SELECT {string.Join(",", seeded.Columns.Select(x => $"b.{x}"))} FROM {snapshot} b{filter};");

        if (seeded.HasIdentity)
        {
            sql.AppendLine($"SET IDENTITY_INSERT {table} OFF;");
        }

        return sql.ToString();
    }

    private static string? UpdateBaselineSql(SeededTable seeded, string table, string snapshot)
    {
        if (seeded.UpdatableColumns.Count == 0)
        {
            return null;
        }

        var assignments = string.Join(", ", seeded.UpdatableColumns.Select(x => $"t.{x} = b.{x}"));
        var changedRowsOnly = seeded.HasIncomparableColumns
            ? string.Empty
            : $" WHERE NOT EXISTS (SELECT {string.Join(", ", seeded.UpdatableColumns.Select(x => $"t.{x}"))} "
              + $"INTERSECT SELECT {string.Join(", ", seeded.UpdatableColumns.Select(x => $"b.{x}"))})";

        return $"UPDATE t SET {assignments} FROM {table} t INNER JOIN {snapshot} b ON {KeyMatch(seeded)}{changedRowsOnly};";
    }

    private static string DeleteAddedSql(SeededTable seeded, string table, string snapshot)
    {
        return $"DELETE t FROM {table} t WHERE NOT EXISTS (SELECT 1 FROM {snapshot} b WHERE {KeyMatch(seeded)});";
    }

    private static string KeyMatch(SeededTable seeded)
    {
        return string.Join(" AND ", seeded.PrimaryKey.Select(x => $"b.{x} = t.{x}"));
    }

    private static void AppendReseedAndTriggers(StringBuilder batch, Changes changes)
    {
        foreach (var (table, index) in changes.Tables.Select((x, i) => (x, i)))
        {
            if (table.HasIdentity && table.IdentityUsed)
            {
                var name = table.QualifiedName.Replace("'", "''", StringComparison.Ordinal);
                batch.AppendLine(
                    $"DECLARE @reseed{index} bigint = ISNULL((SELECT MAX($IDENTITY) FROM {table.QualifiedName}), "
                    + $"CAST(IDENT_SEED(N'{name}') AS bigint) - CAST(IDENT_INCR(N'{name}') AS bigint));");
                batch.AppendLine($"DBCC CHECKIDENT (N'{name}', RESEED, @reseed{index}) WITH NO_INFOMSGS;");
            }

            if (table.HasTriggers)
            {
                batch.AppendLine($"ENABLE TRIGGER ALL ON {table.QualifiedName};");
            }
        }
    }

    private string BuildResetBatch(Changes changes)
    {
        var replacedWhole = changes.Tables
            .Where(x => _seededTables.TryGetValue(x.QualifiedName, out var seeded) && seeded.PrimaryKey.Count == 0)
            .Select(x => x.QualifiedName)
            .ToHashSet(StringComparer.Ordinal);

        var foreignKeysToSuspend = changes.ForeignKeys
            .Where(x => (x.ParentChanged && x.ReferencedChanged) || replacedWhole.Contains(x.ReferencedTable))
            .ToArray();

        var batch = new StringBuilder();
        batch.AppendLine("SET NOCOUNT ON;");
        batch.AppendLine("SET XACT_ABORT ON;");
        batch.AppendLine("SET DEADLOCK_PRIORITY HIGH;");
        batch.AppendLine("BEGIN TRANSACTION;");

        foreach (var foreignKey in foreignKeysToSuspend)
        {
            batch.AppendLine($"ALTER TABLE {foreignKey.Table} NOCHECK CONSTRAINT {foreignKey.Name};");
        }

        foreach (var table in changes.Tables.Where(x => x.HasTriggers))
        {
            batch.AppendLine($"DISABLE TRIGGER ALL ON {table.QualifiedName};");
        }

        foreach (var table in changes.Tables)
        {
            if (!_seededTables.TryGetValue(table.QualifiedName, out var seeded))
            {
                batch.AppendLine($"DELETE FROM {table.QualifiedName};");
                continue;
            }

            var snapshot = seeded.SnapshotName(_snapshotDatabase);

            if (seeded.PrimaryKey.Count == 0)
            {
                batch.AppendLine($"DELETE FROM {table.QualifiedName};");
                batch.Append(InsertBaselineSql(seeded, seeded.QualifiedName, snapshot, onlyMissing: false));
                continue;
            }

            batch.AppendLine(DeleteAddedSql(seeded, seeded.QualifiedName, snapshot));

            if (UpdateBaselineSql(seeded, seeded.QualifiedName, snapshot) is { } update)
            {
                batch.AppendLine(update);
            }

            batch.Append(InsertBaselineSql(seeded, seeded.QualifiedName, snapshot, onlyMissing: true));
        }

        AppendReseedAndTriggers(batch, changes);

        foreach (var foreignKey in foreignKeysToSuspend)
        {
            batch.AppendLine($"ALTER TABLE {foreignKey.Table} WITH NOCHECK CHECK CONSTRAINT {foreignKey.Name};");
        }

        batch.AppendLine("COMMIT TRANSACTION;");

        return batch.ToString();
    }

    private static IReadOnlyList<string> SplitColumns(string? columns)
    {
        return string.IsNullOrEmpty(columns)
            ? []
            : columns.Split(ColumnSeparator);
    }

    private static string BuildChangedTablesQuery(IReadOnlyList<SeededTable> tables)
    {
        var query = new StringBuilder();
        query.AppendLine("SET NOCOUNT ON;");
        query.AppendLine("DECLARE @baseline TABLE (object_id INT PRIMARY KEY, row_count BIGINT NOT NULL);");

        foreach (var chunk in tables.Chunk(500))
        {
            query.AppendLine("INSERT INTO @baseline (object_id, row_count) VALUES");
            query.AppendLine(string.Join(
                ",\n",
                chunk.Select(x => $"(OBJECT_ID(N'{x.QualifiedName.Replace("'", "''", StringComparison.Ordinal)}'), {x.RowCount})")));
            query.AppendLine(";");
        }

        query.AppendLine(
            $"""
             DECLARE @changed TABLE (object_id INT PRIMARY KEY);

             INSERT INTO @changed (object_id)
             SELECT t.object_id
             FROM sys.tables t
             WHERE t.is_ms_shipped = 0
               AND t.name <> N'{MigrationsHistoryTable}'
               AND (
                   EXISTS (
                       SELECT 1
                       FROM sys.dm_db_index_usage_stats u
                       WHERE u.database_id = DB_ID()
                         AND u.object_id = t.object_id
                         AND u.last_user_update >= DATEADD(millisecond, -4, @since))
                   OR ISNULL((
                       SELECT SUM(ps.row_count)
                       FROM sys.dm_db_partition_stats ps
                       WHERE ps.object_id = t.object_id
                         AND ps.index_id IN (0, 1)), 0)
                      <> ISNULL((SELECT b.row_count FROM @baseline b WHERE b.object_id = t.object_id), 0));

             SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name),
                    OBJECTPROPERTY(t.object_id, N'TableHasIdentity'),
                    ic.last_value,
                    CASE WHEN EXISTS (SELECT 1 FROM sys.triggers tr WHERE tr.parent_id = t.object_id AND tr.is_disabled = 0)
                         THEN 1 ELSE 0 END
             FROM @changed c
             INNER JOIN sys.tables t ON t.object_id = c.object_id
             INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
             LEFT JOIN sys.identity_columns ic ON ic.object_id = t.object_id;

             SELECT QUOTENAME(ps.name) + N'.' + QUOTENAME(pt.name),
                    QUOTENAME(fk.name),
                    QUOTENAME(rs.name) + N'.' + QUOTENAME(rt.name),
                    CASE WHEN fk.parent_object_id IN (SELECT object_id FROM @changed) THEN 1 ELSE 0 END,
                    CASE WHEN fk.referenced_object_id IN (SELECT object_id FROM @changed) THEN 1 ELSE 0 END
             FROM sys.foreign_keys fk
             INNER JOIN sys.tables pt ON pt.object_id = fk.parent_object_id
             INNER JOIN sys.schemas ps ON ps.schema_id = pt.schema_id
             INNER JOIN sys.tables rt ON rt.object_id = fk.referenced_object_id
             INNER JOIN sys.schemas rs ON rs.schema_id = rt.schema_id
             WHERE fk.is_disabled = 0
               AND (fk.parent_object_id IN (SELECT object_id FROM @changed)
                    OR fk.referenced_object_id IN (SELECT object_id FROM @changed));
             """);

        return query.ToString();
    }

    private static string BuildRestoreBatch(IReadOnlyList<SeededTable> tables, string snapshotDatabase)
    {
        var batch = new StringBuilder();
        batch.AppendLine("SET NOCOUNT ON;");
        batch.AppendLine("SET XACT_ABORT ON;");
        batch.AppendLine("BEGIN TRANSACTION;");

        foreach (var table in tables)
        {
            batch.AppendLine($"ALTER TABLE {table.QualifiedName} NOCHECK CONSTRAINT ALL;");
        }

        foreach (var table in tables)
        {
            if (table.HasIdentity)
            {
                batch.AppendLine($"SET IDENTITY_INSERT {table.QualifiedName} ON;");
            }

            batch.AppendLine(
                $"INSERT INTO {table.QualifiedName} WITH (TABLOCK) ({table.ColumnList}) "
                + $"SELECT {table.ColumnList} FROM {table.SnapshotName(snapshotDatabase)};");

            if (table.HasIdentity)
            {
                batch.AppendLine($"SET IDENTITY_INSERT {table.QualifiedName} OFF;");
            }
        }

        foreach (var table in tables)
        {
            batch.AppendLine($"ALTER TABLE {table.QualifiedName} WITH CHECK CHECK CONSTRAINT ALL;");
        }

        batch.AppendLine("COMMIT TRANSACTION;");

        return batch.ToString();
    }

    private static async Task<IReadOnlyList<SeededTable>> ReadSeededTablesAsync(SqlConnection connection)
    {
        await using var command = new SqlCommand(
            $"""
             SELECT s.name, t.name,
                    (SELECT STRING_AGG(QUOTENAME(c.name), NCHAR(31)) WITHIN GROUP (ORDER BY c.column_id)
                     FROM sys.columns c
                     INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
                     WHERE c.object_id = t.object_id
                       AND c.is_computed = 0
                       AND ty.name NOT IN (N'timestamp', N'rowversion')),
                    OBJECTPROPERTY(t.object_id, N'TableHasIdentity'),
                    (SELECT STRING_AGG(QUOTENAME(c.name), NCHAR(31)) WITHIN GROUP (ORDER BY ic.key_ordinal)
                     FROM sys.indexes i
                     INNER JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                     INNER JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                     WHERE i.object_id = t.object_id
                       AND i.is_primary_key = 1),
                    (SELECT STRING_AGG(QUOTENAME(c.name), NCHAR(31)) WITHIN GROUP (ORDER BY c.column_id)
                     FROM sys.columns c
                     INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
                     WHERE c.object_id = t.object_id
                       AND c.is_computed = 0
                       AND c.is_identity = 0
                       AND ty.name NOT IN (N'timestamp', N'rowversion')
                       AND NOT EXISTS (
                           SELECT 1
                           FROM sys.indexes i
                           INNER JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
                           WHERE i.object_id = t.object_id
                             AND i.is_primary_key = 1
                             AND ic.column_id = c.column_id)),
                    (SELECT SUM(ps.row_count)
                     FROM sys.dm_db_partition_stats ps
                     WHERE ps.object_id = t.object_id
                       AND ps.index_id IN (0, 1)),
                    CASE WHEN EXISTS (
                        SELECT 1
                        FROM sys.columns c
                        INNER JOIN sys.types ty ON ty.user_type_id = c.user_type_id
                        WHERE c.object_id = t.object_id
                          AND (ty.name IN (N'xml', N'text', N'ntext', N'image', N'sql_variant', N'geography', N'geometry', N'hierarchyid', N'vector', N'json')
                               OR ty.is_assembly_type = 1))
                    THEN 1 ELSE 0 END
             FROM sys.tables t
             INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
             WHERE t.name <> N'{MigrationsHistoryTable}'
               AND t.is_ms_shipped = 0
               AND EXISTS (
                   SELECT 1
                   FROM sys.dm_db_partition_stats ps
                   WHERE ps.object_id = t.object_id
                     AND ps.index_id IN (0, 1)
                     AND ps.row_count > 0)
             ORDER BY s.name, t.name;
             """,
            connection);

        var tables = new List<SeededTable>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            tables.Add(new SeededTable(
                reader.GetString(0),
                reader.GetString(1),
                SplitColumns(reader.GetString(2)),
                reader.GetInt32(3) == 1,
                SplitColumns(reader.IsDBNull(4) ? null : reader.GetString(4)),
                SplitColumns(reader.IsDBNull(5) ? null : reader.GetString(5)),
                reader.GetInt64(6),
                reader.GetInt32(7) == 1));
        }

        return tables;
    }

    private static async Task<DateTime> ReadServerTimeAfterLastWriteAsync(SqlConnection connection)
    {
        await using var command = new SqlCommand("WAITFOR DELAY '00:00:00.010'; SELECT SYSDATETIME();", connection);
        return (DateTime)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql)
    {
        await using var command = new SqlCommand(sql, connection);
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private static string Quote(string identifier)
    {
        return $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    private enum RestoreStep
    {
        InsertMissing,
        RestoreChanged,
        DeleteAdded
    }

    private sealed record SeededTable(
        string Schema,
        string Name,
        IReadOnlyList<string> Columns,
        bool HasIdentity,
        IReadOnlyList<string> PrimaryKey,
        IReadOnlyList<string> UpdatableColumns,
        long RowCount,
        bool HasIncomparableColumns)
    {
        public string QualifiedName => $"{Quote(Schema)}.{Quote(Name)}";

        public string ColumnList => string.Join(",", Columns);

        public string SnapshotName(string snapshotDatabase)
        {
            return $"{Quote(snapshotDatabase)}.[dbo].{Quote($"{Schema}${Name}")}";
        }
    }

    private sealed record ChangedTable(string QualifiedName, bool HasIdentity, bool IdentityUsed, bool HasTriggers);

    private sealed record ForeignKey(
        string Table,
        string Name,
        string ReferencedTable,
        bool ParentChanged,
        bool ReferencedChanged);

    private sealed record Changes(IReadOnlyList<ChangedTable> Tables, IReadOnlyList<ForeignKey> ForeignKeys);
}
