using Eksen.TestBase.SqlServer;
using Microsoft.Data.SqlClient;
using Shouldly;

namespace Eksen.EntityFrameworkCore.SqlServer.Tests;

public class SqlServerBaselineSnapshotTests(SqlServerWorkerPool pool) : TestDbContextSqlServerTestBase(pool)
{
    private static readonly string[] Baseline =
    [
        "01JZ00000000000000000000A1:Ankara Şubesi",
        "01JZ00000000000000000000A2:İzmir Şubesi"
    ];

    [Fact]
    public async Task Reset_puts_back_updated_and_deleted_rows_and_removes_added_rows()
    {
        await ExecuteAsync(
            "INSERT INTO [TestEntities] ([Id], [Name], [IsDeleted]) VALUES " +
            "('01JZ00000000000000000000A1', N'Ankara Şubesi', 0), ('01JZ00000000000000000000A2', N'İzmir Şubesi', 0);");
        var snapshot = await SqlServerBaselineSnapshot.CaptureAsync(ConnectionString);

        await ExecuteAsync(
            "UPDATE [TestEntities] SET [Name] = N'Bursa Şubesi' WHERE [Id] = '01JZ00000000000000000000A1';" +
            "DELETE FROM [TestEntities] WHERE [Id] = '01JZ00000000000000000000A2';" +
            "INSERT INTO [TestEntities] ([Id], [Name], [IsDeleted]) VALUES ('01JZ00000000000000000000A3', N'Konya Şubesi', 0);");

        (await snapshot.TryResetChangedTablesAsync()).ShouldBeTrue();

        (await ReadRowsAsync()).ShouldBe(Baseline);
    }

    [Fact]
    public async Task Restore_reloads_the_baseline_into_an_emptied_database()
    {
        await ExecuteAsync(
            "INSERT INTO [TestEntities] ([Id], [Name], [IsDeleted]) VALUES " +
            "('01JZ00000000000000000000A1', N'Ankara Şubesi', 0), ('01JZ00000000000000000000A2', N'İzmir Şubesi', 0);");
        var snapshot = await SqlServerBaselineSnapshot.CaptureAsync(ConnectionString);
        await ExecuteAsync("DELETE FROM [TestEntities];");

        await snapshot.RestoreAsync();

        (await ReadRowsAsync()).ShouldBe(Baseline);
    }

    [Fact]
    public async Task Reset_without_changes_touches_nothing_and_reports_success()
    {
        await ExecuteAsync(
            "INSERT INTO [TestEntities] ([Id], [Name], [IsDeleted]) VALUES " +
            "('01JZ00000000000000000000A1', N'Ankara Şubesi', 0), ('01JZ00000000000000000000A2', N'İzmir Şubesi', 0);");
        var snapshot = await SqlServerBaselineSnapshot.CaptureAsync(ConnectionString);

        (await snapshot.TryResetChangedTablesAsync()).ShouldBeTrue();

        (await ReadRowsAsync()).ShouldBe(Baseline);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private async Task<IReadOnlyList<string>> ReadRowsAsync()
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new SqlCommand("SELECT [Id], [Name] FROM [TestEntities] ORDER BY [Id];", connection);
        await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var rows = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            rows.Add($"{reader.GetString(0)}:{reader.GetString(1)}");
        }

        return rows;
    }
}
