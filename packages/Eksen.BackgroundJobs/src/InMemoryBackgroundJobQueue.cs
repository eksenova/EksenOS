using System.Collections.Concurrent;

namespace Eksen.BackgroundJobs;

public interface IBackgroundJobQueueDrainer
{
    int PendingCount { get; }

    Task<int> DrainAsync(CancellationToken cancellationToken = default);

    void Clear();
}

internal sealed class InMemoryBackgroundJobQueue(IBackgroundJobExecutor executor)
    : IBackgroundJobDispatcher, IBackgroundJobQueueDrainer, IRecurringBackgroundJobManager
{
    private readonly ConcurrentQueue<BackgroundJobEnvelope> _queue = new();
    private readonly ConcurrentDictionary<string, string> _recurringJobs = new();
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _recurringContexts = new();

    public int PendingCount
    {
        get { return _queue.Count; }
    }

    public IReadOnlyDictionary<string, string> RecurringJobs
    {
        get { return _recurringJobs; }
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> RecurringJobContexts
    {
        get { return _recurringContexts; }
    }

    public Task DispatchAsync(BackgroundJobEnvelope envelope, TimeSpan? delay, CancellationToken cancellationToken = default)
    {
        _queue.Enqueue(envelope);
        return Task.CompletedTask;
    }

    public async Task<int> DrainAsync(CancellationToken cancellationToken = default)
    {
        var executed = 0;
        while (_queue.TryDequeue(out var envelope))
        {
            await executor.ExecuteAsync(envelope, cancellationToken);
            executed++;
        }

        return executed;
    }

    public void Clear()
    {
        _queue.Clear();
    }

    public void AddOrUpdate<TJob>(string jobId, string cronExpression, TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        AddOrUpdate<TJob>(jobId, cronExpression, new Dictionary<string, string>(), timeZone);
    }

    public void AddOrUpdate<TJob>(
        string jobId,
        string cronExpression,
        IReadOnlyDictionary<string, string> context,
        TimeZoneInfo? timeZone = null)
        where TJob : IRecurringBackgroundJob
    {
        _recurringJobs[jobId] = typeof(TJob).AssemblyQualifiedName!;
        _recurringContexts[jobId] = new Dictionary<string, string>(context);
    }

    public void Remove(string jobId)
    {
        _recurringJobs.TryRemove(jobId, out _);
        _recurringContexts.TryRemove(jobId, out _);
    }
}
