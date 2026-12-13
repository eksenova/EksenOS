using System.ComponentModel;
using Hangfire;
using Hangfire.States;

namespace Eksen.BackgroundJobs.Hangfire;

public sealed class HangfireJobAdapter(IBackgroundJobExecutor executor)
{
    [DisplayName("{0}")]
    public Task ExecuteAsync(
        string jobName,
        BackgroundJobEnvelope envelope,
        CancellationToken cancellationToken)
    {
        return executor.ExecuteAsync(envelope, cancellationToken);
    }

    [DisplayName("{0}")]
    public Task ExecuteRecurringAsync(
        string jobName,
        string jobType,
        CancellationToken cancellationToken)
    {
        return executor.ExecuteRecurringAsync(jobType, new Dictionary<string, string>(), cancellationToken);
    }

    [DisplayName("{0}")]
    public Task ExecuteRecurringWithContextAsync(
        string jobName,
        string jobType,
        Dictionary<string, string> context,
        CancellationToken cancellationToken)
    {
        return executor.ExecuteRecurringAsync(jobType, context, cancellationToken);
    }
}

internal sealed class HangfireBackgroundJobDispatcher(IBackgroundJobClient backgroundJobClient) : IBackgroundJobDispatcher
{
    public Task DispatchAsync(BackgroundJobEnvelope envelope, TimeSpan? delay, CancellationToken cancellationToken = default)
    {
        var jobName = ShortName(envelope.JobType);
        var queue = envelope.Queue ?? EnqueuedState.DefaultQueue;

        if (delay is { } wait && wait > TimeSpan.Zero)
        {
            backgroundJobClient.Schedule<HangfireJobAdapter>(
                queue,
                adapter => adapter.ExecuteAsync(jobName, envelope, CancellationToken.None),
                wait);
        }
        else
        {
            backgroundJobClient.Enqueue<HangfireJobAdapter>(
                queue,
                adapter => adapter.ExecuteAsync(jobName, envelope, CancellationToken.None));
        }

        return Task.CompletedTask;
    }

    internal static string ShortName(string assemblyQualifiedName)
    {
        var typeName = assemblyQualifiedName.Split(',')[0];
        var lastDot = typeName.LastIndexOf('.');
        return lastDot >= 0 ? typeName[(lastDot + 1)..] : typeName;
    }
}

internal sealed class HangfireRecurringBackgroundJobManager(IRecurringJobManager recurringJobManager)
    : IRecurringBackgroundJobManager
{
    public void AddOrUpdate<TJob>(string jobId, string cronExpression, TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        var jobType = typeof(TJob).AssemblyQualifiedName!;
        var jobName = typeof(TJob).Name;

        recurringJobManager.AddOrUpdate<HangfireJobAdapter>(
            jobId,
            adapter => adapter.ExecuteRecurringAsync(jobName, jobType, CancellationToken.None),
            cronExpression,
            new RecurringJobOptions { TimeZone = timeZone ?? TimeZoneInfo.Utc });
    }

    public void AddOrUpdate<TJob>(
        string jobId,
        string cronExpression,
        IReadOnlyDictionary<string, string> context,
        TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        var jobType = typeof(TJob).AssemblyQualifiedName!;
        var jobName = typeof(TJob).Name;
        var values = new Dictionary<string, string>(context);

        recurringJobManager.AddOrUpdate<HangfireJobAdapter>(
            jobId,
            adapter => adapter.ExecuteRecurringWithContextAsync(jobName, jobType, values, CancellationToken.None),
            cronExpression,
            new RecurringJobOptions { TimeZone = timeZone ?? TimeZoneInfo.Utc });
    }

    public void Remove(string jobId)
    {
        recurringJobManager.RemoveIfExists(jobId);
    }
}
