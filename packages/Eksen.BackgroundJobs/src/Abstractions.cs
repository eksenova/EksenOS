using Eksen.Core;

namespace Eksen.BackgroundJobs;

public static class AppModuleExtensions
{
    static AppModuleExtensions()
    {
        AppModuleRegistry.Register(AppModules.BackgroundJobs);
    }

    extension(AppModules)
    {
        public static string BackgroundJobs
        {
            get { return AppModules.Eksen + ".BackgroundJobs"; }
        }
    }
}

public interface IBackgroundJob<in TArgs>
{
    Task ExecuteAsync(TArgs args, CancellationToken cancellationToken = default);
}

public interface IRecurringBackgroundJob
{
    Task ExecuteAsync(CancellationToken cancellationToken = default);
}

[AttributeUsage(AttributeTargets.Class)]
public sealed class JobQueueAttribute(string queue) : Attribute
{
    public string Queue { get; } = queue;
}

public interface IBackgroundJobManager
{
    Task EnqueueAsync<TJob, TArgs>(
        TArgs args,
        TimeSpan? delay = null,
        CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob<TArgs>;
}

public interface IRecurringBackgroundJobManager
{
    void AddOrUpdate<TJob>(string jobId, string cronExpression, TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob;

    void AddOrUpdate<TJob>(
        string jobId,
        string cronExpression,
        IReadOnlyDictionary<string, string> context,
        TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob;

    void Remove(string jobId);
}

public sealed record BackgroundJobEnvelope(
    string JobType,
    string ArgsType,
    string ArgsJson,
    IReadOnlyDictionary<string, string> Context,
    string? Queue);

public interface IBackgroundJobDispatcher
{
    Task DispatchAsync(
        BackgroundJobEnvelope envelope,
        TimeSpan? delay,
        CancellationToken cancellationToken = default);
}

public interface IBackgroundJobContextContributor
{
    void Capture(IDictionary<string, string> context);

    IDisposable Restore(IReadOnlyDictionary<string, string> context);
}
