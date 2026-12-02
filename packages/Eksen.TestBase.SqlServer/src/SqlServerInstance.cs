using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Eksen.TestBase.SqlServer;

internal sealed class SqlServerInstance
{
    private const string SaPassword = "123*!%AbC";

    private const int EngineMemoryHeadroomMegabytes = 256;

    private const int MinimumEngineMemoryMegabytes = 512;

    private const int StartAttempts = 3;

    private const int OltpCostThresholdForParallelism = 50;

    private const int OltpMaxDegreeOfParallelism = 4;

    private SqlServerInstance(MsSqlContainer container, IReadOnlyList<string> databaseConnectionStrings)
    {
        Container = container;
        DatabaseConnectionStrings = databaseConnectionStrings;
    }

    internal MsSqlContainer Container { get; }

    internal IReadOnlyList<string> DatabaseConnectionStrings { get; }

    internal static async Task<SqlServerInstance> CreateAsync(
        int databaseCount,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(databaseCount, other: 1);

        var image = await SqlServerTestEnvironment.ResolveImageAsync(cancellationToken);
        var cpuSet = await SqlServerTestEnvironment.CpuSetForAsync(image, cancellationToken);

        for (var attempt = 1; ; attempt++)
        {
            var container = BuildContainer(image, cpuSet);

            try
            {
                return await StartInstanceAsync(container, databaseCount, cancellationToken);
            }
            catch (Exception) when (attempt < StartAttempts && !cancellationToken.IsCancellationRequested)
            {
                await container.DisposeAsync();
            }
        }
    }

    private static async Task<SqlServerInstance> StartInstanceAsync(
        MsSqlContainer container,
        int databaseCount,
        CancellationToken cancellationToken)
    {
        await container.StartAsync(cancellationToken);

        var adminConnectionString = container.GetConnectionString();
        await WaitUntilLoginsAreAcceptedAsync(container, adminConnectionString, cancellationToken);
        await ConfigureParallelismAsync(adminConnectionString, cancellationToken);

        var databaseNames = Enumerable
            .Range(start: 0, databaseCount)
            .Select(index => $"EksenTestDb{index}")
            .ToArray();

        await CreateDatabasesAsync(adminConnectionString, databaseNames, cancellationToken);

        var connectionStrings = databaseNames
            .Select(name => new SqlConnectionStringBuilder(adminConnectionString)
            {
                InitialCatalog = name
            }.ConnectionString)
            .ToArray();

        return new SqlServerInstance(container, connectionStrings);
    }

    internal ValueTask DisposeContainerAsync()
    {
        return Container.DisposeAsync();
    }

    private static MsSqlContainer BuildContainer(string image, string? cpuSet)
    {
        var builder = new MsSqlBuilder()
            .WithImage(image)
            .WithPassword(SaPassword)
            .WithWaitStrategy(Wait.ForUnixContainer().AddCustomWaitStrategy(new ContainerRunningWaitStrategy()));

        if (!string.IsNullOrWhiteSpace(cpuSet))
        {
            builder = builder.WithCreateParameterModifier(parameters =>
            {
                parameters.HostConfig ??= new HostConfig();
                parameters.HostConfig.CpusetCpus = cpuSet;
            });
        }

        if (SqlServerTestEnvironment.ContainerMemoryMegabytes is { } containerMemoryMegabytes)
        {
            var engineMemoryMegabytes = Math.Max(
                containerMemoryMegabytes - EngineMemoryHeadroomMegabytes,
                MinimumEngineMemoryMegabytes);

            builder = builder
                .WithEnvironment(name: "MSSQL_MEMORY_LIMIT_MB", engineMemoryMegabytes.ToString())
                .WithCreateParameterModifier(parameters =>
                {
                    parameters.HostConfig ??= new HostConfig();
                    parameters.HostConfig.Memory = (long)containerMemoryMegabytes * 1024 * 1024;
                });
        }

        return builder.Build();
    }

    private static async Task ConfigureParallelismAsync(
        string adminConnectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = new SqlCommand(
            $"""
             EXEC sys.sp_configure N'show advanced options', 1;
             RECONFIGURE;
             EXEC sys.sp_configure N'cost threshold for parallelism', {OltpCostThresholdForParallelism};
             EXEC sys.sp_configure N'max degree of parallelism', {OltpMaxDegreeOfParallelism};
             RECONFIGURE;
             """,
            connection);

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task CreateDatabasesAsync(
        string adminConnectionString,
        IReadOnlyList<string> databaseNames,
        CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(adminConnectionString);
        await connection.OpenAsync(cancellationToken);

        foreach (var databaseName in databaseNames)
        {
            await using var command = new SqlCommand(
                $"""
                 CREATE DATABASE [{databaseName}];
                 ALTER DATABASE [{databaseName}] SET DELAYED_DURABILITY = FORCED;
                 """,
                connection);

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task WaitUntilLoginsAreAcceptedAsync(
        MsSqlContainer container,
        string connectionString,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddMinutes(3);

        while (true)
        {
            if (container.State is TestcontainersStates.Exited or TestcontainersStates.Dead)
            {
                throw new InvalidOperationException(
                    $"The SQL Server container {container.Id} stopped with exit code {await container.GetExitCodeAsync(cancellationToken)} before it accepted logins.");
            }

            try
            {
                await using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync(cancellationToken);

                await using var command = new SqlCommand(cmdText: "SELECT 1", connection);
                await command.ExecuteScalarAsync(cancellationToken);

                return;
            }
            catch (SqlException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
            }
        }
    }

    private sealed class ContainerRunningWaitStrategy : IWaitUntil
    {
        public Task<bool> UntilAsync(IContainer container)
        {
            return Task.FromResult(true);
        }
    }
}
