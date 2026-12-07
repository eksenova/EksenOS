using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Eksen.TestBase.SqlServer;

/// <summary>
/// Resolves the environment-driven configuration that governs the shared SQL Server worker pool.
/// </summary>
public static class SqlServerTestEnvironment
{
    /// <summary>
    /// Environment variable controlling how many SQL Server containers the assembly-wide pool may run.
    /// </summary>
    public const string MaxWorkersVariable = "EKSEN_SQL_MAX_WORKERS";

    /// <summary>
    /// Environment variable controlling the logical CPU set pinned on every SQL Server container.
    /// </summary>
    public const string CpuSetVariable = "EKSEN_SQL_CPUSET";

    public const string DatabasesPerInstanceVariable = "EKSEN_SQL_DATABASES_PER_INSTANCE";

    public const string ContainerMemoryVariable = "EKSEN_SQL_CONTAINER_MEMORY_MB";

    public const int DefaultDatabasesPerInstance = 8;

    /// <summary>
    /// Environment variable overriding the container image used for the SQL Server worker.
    /// </summary>
    public const string ImageVariable = "EKSEN_TEST_SQLSERVER_IMAGE";

    /// <summary>
    /// The amd64 SQL Server image used by default. It is the production-parity engine and is what CI runs.
    /// </summary>
    public const string DefaultSqlServerImage = "mcr.microsoft.com/mssql/server:2025-latest";

    /// <summary>
    /// The arm64-native default image. The SQL Server images ship for amd64 only and segfault under
    /// emulation on arm64 hosts (Apple Silicon), so Azure SQL Edge — the SQL Server engine built for
    /// arm64 — is used there instead.
    /// </summary>
    public const string DefaultArm64Image = "mcr.microsoft.com/azure-sql-edge:latest";

    /// <summary>
    /// Upper bound on the number of pool workers (databases), regardless of the requested value.
    /// </summary>
    public const int MaxWorkersHardCap = 32;

    /// <summary>
    /// The pool size when <see cref="MaxWorkersVariable"/> is not set.
    /// </summary>
    public const int DefaultMaxWorkers = 10;

    /// <summary>
    /// The pool size: the requested worker count clamped to the inclusive range [1, <see cref="MaxWorkersHardCap"/>].
    /// </summary>
    public static int MaxWorkers
    {
        get
        {
            var requested =
                int.TryParse(Environment.GetEnvironmentVariable(MaxWorkersVariable), out var value) && value > 0
                    ? value
                    : MachineDefaultMaxWorkers;

            return Math.Min(requested, MaxWorkersHardCap);
        }
    }

    public const int MachineExtraWorkers = 2;

    public const int MachineMinWorkers = 2;

    public const int MachineMaxWorkers = 16;

    public static int MachineDefaultMaxWorkers
    {
        get
        {
            return Math.Clamp(
                Environment.ProcessorCount + MachineExtraWorkers,
                MachineMinWorkers,
                MachineMaxWorkers);
        }
    }

    public static int DatabasesPerInstance
    {
        get
        {
            var requested =
                int.TryParse(Environment.GetEnvironmentVariable(DatabasesPerInstanceVariable), out var value)
                && value > 0
                    ? value
                    : DefaultDatabasesPerInstance;

            return Math.Clamp(requested, min: 1, MaxWorkers);
        }
    }

    public static int? ContainerMemoryMegabytes
    {
        get
        {
            return int.TryParse(Environment.GetEnvironmentVariable(ContainerMemoryVariable), out var value)
                   && value > 0
                ? value
                : null;
        }
    }

    private static readonly SemaphoreSlim DockerServerInfoGate = new(initialCount: 1, maxCount: 1);

    private static DockerServerInfo? _dockerServerInfo;

    public static async Task<string?> CpuSetForAsync(string image, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(image);

        var configured = Environment.GetEnvironmentVariable(CpuSetVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        if (image.Contains(value: "azure-sql-edge", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var serverInfo = await GetDockerServerInfoAsync(cancellationToken);

        return CpuSetForServerCpuCount(serverInfo.CpuCount);
    }

    public static string? CpuSetForServerCpuCount(int serverCpuCount)
    {
        if (serverCpuCount <= 0 || serverCpuCount % 2 == 0)
        {
            return null;
        }

        var evenCount = Math.Max(serverCpuCount - 1, val2: 2);

        return $"0-{evenCount - 1}";
    }

    public static async Task<string> ResolveImageAsync(CancellationToken cancellationToken = default)
    {
        var configured = Environment.GetEnvironmentVariable(ImageVariable);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var serverInfo = await GetDockerServerInfoAsync(cancellationToken);

        return ImageForServerArchitecture(serverInfo.Architecture);
    }

    public static string ImageForServerArchitecture(string serverArchitecture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverArchitecture);

        return serverArchitecture.Trim().ToLowerInvariant() is "aarch64" or "arm64"
            ? DefaultArm64Image
            : DefaultSqlServerImage;
    }

    private static async Task<DockerServerInfo> GetDockerServerInfoAsync(CancellationToken cancellationToken)
    {
        if (_dockerServerInfo != null)
        {
            return _dockerServerInfo;
        }

        await DockerServerInfoGate.WaitAsync(cancellationToken);

        try
        {
            return _dockerServerInfo ??= await ReadDockerServerInfoAsync(cancellationToken);
        }
        finally
        {
            DockerServerInfoGate.Release();
        }
    }

    private static async Task<DockerServerInfo> ReadDockerServerInfoAsync(CancellationToken cancellationToken)
    {
        var endpoint = TestcontainersSettings.OS.DockerEndpointAuthConfig
            ?? throw new InvalidOperationException(
                $"Testcontainers found no Docker endpoint. Set DOCKER_HOST (and the TLS variables) or set {ImageVariable} to choose the SQL Server image.");

        using var client = endpoint.GetDockerClientBuilder(ResourceReaper.DefaultSessionId).Build();
        var info = await client.System.GetSystemInfoAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(info.Architecture))
        {
            throw new InvalidOperationException(
                $"The Docker server did not report its architecture. Set {ImageVariable} to choose the SQL Server image.");
        }

        return new DockerServerInfo(info.Architecture, (int)info.NCPU);
    }

    private sealed record DockerServerInfo(string Architecture, int CpuCount);
}
