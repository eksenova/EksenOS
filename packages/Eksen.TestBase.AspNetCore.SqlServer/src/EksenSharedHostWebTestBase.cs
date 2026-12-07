using System.Collections.Concurrent;
using Eksen.TestBase.SqlServer;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Eksen.TestBase.AspNetCore.SqlServer;

public abstract class EksenSharedHostWebTestBase<TProgram>(SqlServerWorkerPool pool) : IAsyncLifetime
    where TProgram : class
{
    private static int _clientAddressCounter;

    private static readonly SemaphoreSlim HostBootGate = new(initialCount: 1, maxCount: 1);

    private static readonly ConcurrentDictionary<string, Lazy<Task<SharedHost>>> Hosts = new();

    private SqlServerConnectionLease? _lease;
    private SharedHost? _host;
    private HttpClient? _client;

    protected HttpClient Client
    {
        get
        {
            return _client ?? throw new InvalidOperationException("The test client has not been created yet.");
        }
    }

    protected WebApplicationFactory<TProgram> Factory
    {
        get
        {
            return _host?.Factory ?? throw new InvalidOperationException("No shared host is attached yet.");
        }
    }

    protected IServiceProvider Services
    {
        get
        {
            return Factory.Services;
        }
    }

    protected string ConnectionString
    {
        get
        {
            return _lease?.ConnectionString ?? throw new InvalidOperationException("No SQL Server worker is leased yet.");
        }
    }

    protected abstract Task CreateSchemaAsync(string connectionString);

    protected abstract WebApplicationFactory<TProgram> CreateFactory(string connectionString);

    protected virtual Task SeedBaselineAsync(WebApplicationFactory<TProgram> factory)
    {
        return Task.CompletedTask;
    }

    protected virtual Task QuiesceAsync(IServiceProvider services)
    {
        return Task.CompletedTask;
    }

    protected virtual Task ResetHostStateAsync(IServiceProvider services)
    {
        return Task.CompletedTask;
    }

    protected string ClientAddress { get; } = NextClientAddress();

    protected virtual HttpClient CreateClient(WebApplicationFactory<TProgram> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-For", ClientAddress);
        return client;
    }

    public static string NextClientAddress()
    {
        var number = (uint)Interlocked.Increment(ref _clientAddressCounter);
        return $"10.{(number >> 16) & 0xFF}.{(number >> 8) & 0xFF}.{number & 0xFF}";
    }

    public virtual async ValueTask InitializeAsync()
    {
        _lease = await pool.LeaseConnectionAsync();

        var connectionString = _lease.ConnectionString;
        var lazyHost = Hosts.GetOrAdd(
            connectionString,
            key => new Lazy<Task<SharedHost>>(() => BootAsync(key)));

        try
        {
            _host = await lazyHost.Value;
            if (!_host.IsBaselineReady)
            {
                await PrepareAsync(_host);
            }

            _client = CreateClient(_host.Factory);
        }
        catch
        {
            Hosts.TryRemove(connectionString, out _);
            _host = null;
            var lease = _lease;
            _lease = null;
            await lease.DisposeAsync();
            throw;
        }
    }

    public virtual async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;

        if (_lease is null)
        {
            return;
        }

        var lease = _lease;
        _lease = null;

        var host = _host;
        _host = null;
        if (host is null)
        {
            await lease.DisposeAsync();
            return;
        }

        host.IsBaselineReady = false;
        lease.DisposeSanitized(
            quiesceAsync: () => QuiesceAsync(host.Factory.Services),
            prepareAsync: () => PrepareAsync(host),
            resetAsync: () => ResetChangedTablesAsync(host));
    }

    private async Task<SharedHost> BootAsync(string connectionString)
    {
        await CreateSchemaAsync(connectionString);

        WebApplicationFactory<TProgram> factory;
        await HostBootGate.WaitAsync();
        try
        {
            factory = CreateFactory(connectionString);
            _ = factory.Server;
        }
        finally
        {
            HostBootGate.Release();
        }

        await QuiesceAsync(factory.Services);

        return new SharedHost(factory, connectionString);
    }

    private async Task PrepareAsync(SharedHost host)
    {
        try
        {
            if (host.Baseline is { } baseline)
            {
                await baseline.RestoreAsync();
            }
            else
            {
                await SeedBaselineAsync(host.Factory);
                await QuiesceAsync(host.Factory.Services);
                host.Baseline = await SqlServerBaselineSnapshot.CaptureAsync(host.ConnectionString);
            }

            await ResetHostStateAsync(host.Factory.Services);
            host.IsBaselineReady = true;
        }
        catch
        {
            Hosts.TryRemove(host.ConnectionString, out _);
            await host.Factory.DisposeAsync();
            throw;
        }
    }

    private async Task<bool> ResetChangedTablesAsync(SharedHost host)
    {
        if (host.Baseline is not { } baseline || !await baseline.TryResetChangedTablesAsync())
        {
            return false;
        }

        await ResetHostStateAsync(host.Factory.Services);
        host.IsBaselineReady = true;

        return true;
    }

    private sealed class SharedHost(WebApplicationFactory<TProgram> factory, string connectionString)
    {
        public WebApplicationFactory<TProgram> Factory { get; } = factory;

        public string ConnectionString { get; } = connectionString;

        public SqlServerBaselineSnapshot? Baseline { get; set; }

        public volatile bool IsBaselineReady;
    }
}
