using Hangfire;
using Hangfire.SqlServer;

namespace Eksen.BackgroundJobs.Hangfire;

/// <summary>
/// Picks the Hangfire storage a job or a recurring schedule goes to, by the name it was registered under in
/// <see cref="Microsoft.Extensions.DependencyInjection.EksenHangfireOptions.Storages"/>. It runs where the job is
/// enqueued or scheduled, so it can read ambient state such as the current tenant or brand. Returning
/// <see langword="null"/> picks the first storage.
/// </summary>
public interface IHangfireStorageSelector
{
    string? SelectStorage();
}

/// <summary>
/// The named Hangfire storages of a multi-storage setup, created on first use.
/// </summary>
public sealed class HangfireStorages
{
    private readonly IReadOnlyDictionary<string, Lazy<JobStorage>> _storages;

    internal HangfireStorages(IReadOnlyDictionary<string, Func<JobStorage>> factories)
    {
        if (factories.Count == 0)
        {
            throw new InvalidOperationException("At least one Hangfire storage is required.");
        }

        _storages = factories.ToDictionary(
            pair => pair.Key,
            pair => new Lazy<JobStorage>(pair.Value, LazyThreadSafetyMode.ExecutionAndPublication),
            StringComparer.Ordinal);
        DefaultName = factories.Keys.First();
    }

    public string DefaultName { get; }

    public IReadOnlyCollection<string> Names
    {
        get { return _storages.Keys.ToList(); }
    }

    public JobStorage Get(string? name)
    {
        var key = name ?? DefaultName;
        return _storages.TryGetValue(key, out var storage)
            ? storage.Value
            : throw new InvalidOperationException($"No Hangfire storage is named '{key}'.");
    }

    internal static Func<JobStorage> SqlServer(string connectionString, string schema)
    {
        return () => new SqlServerStorage(connectionString, new SqlServerStorageOptions
        {
            SchemaName = schema,
            PrepareSchemaIfNecessary = true,
            QueuePollInterval = TimeSpan.FromSeconds(5),
            DisableGlobalLocks = true
        });
    }
}

internal sealed class RoutedHangfireBackgroundJobDispatcher(
    HangfireStorages storages,
    IServiceProvider serviceProvider
) : IBackgroundJobDispatcher
{
    public Task DispatchAsync(BackgroundJobEnvelope envelope, TimeSpan? delay, CancellationToken cancellationToken = default)
    {
        serviceProvider.GetService(typeof(JobStorage));
        var name = serviceProvider.GetService(typeof(IHangfireStorageSelector)) is IHangfireStorageSelector selector
            ? selector.SelectStorage()
            : null;
        var client = new BackgroundJobClient(storages.Get(name));
        return new HangfireBackgroundJobDispatcher(client).DispatchAsync(envelope, delay, cancellationToken);
    }
}

internal sealed class RoutedHangfireRecurringBackgroundJobManager(
    HangfireStorages storages,
    IServiceProvider serviceProvider
) : IRecurringBackgroundJobManager
{
    public void AddOrUpdate<TJob>(string jobId, string cronExpression, TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        Current().AddOrUpdate<TJob>(jobId, cronExpression, timeZone);
    }

    public void AddOrUpdate<TJob>(
        string jobId,
        string cronExpression,
        IReadOnlyDictionary<string, string> context,
        TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        Current().AddOrUpdate<TJob>(jobId, cronExpression, context, timeZone);
    }

    public void Remove(string jobId)
    {
        Current().Remove(jobId);
    }

    private HangfireRecurringBackgroundJobManager Current()
    {
        serviceProvider.GetService(typeof(JobStorage));
        var name = serviceProvider.GetService(typeof(IHangfireStorageSelector)) is IHangfireStorageSelector selector
            ? selector.SelectStorage()
            : null;
        return new HangfireRecurringBackgroundJobManager(new RecurringJobManager(storages.Get(name)));
    }
}
