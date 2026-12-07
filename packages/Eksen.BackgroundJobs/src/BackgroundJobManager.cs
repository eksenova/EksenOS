using System.Reflection;
using System.Text.Json;
using Eksen.UnitOfWork;
using Microsoft.Extensions.Options;

namespace Eksen.BackgroundJobs;

public sealed class EksenBackgroundJobOptions
{
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new(JsonSerializerDefaults.Web);

    public string DefaultQueue { get; set; } = "default";
}

internal sealed class BackgroundJobManager(
    IBackgroundJobDispatcher dispatcher,
    IEnumerable<IBackgroundJobContextContributor> contributors,
    IOptions<EksenBackgroundJobOptions> options,
    IUnitOfWorkManager? unitOfWorkManager = null
) : IBackgroundJobManager
{
    public async Task EnqueueAsync<TJob, TArgs>(
        TArgs args,
        TimeSpan? delay = null,
        CancellationToken cancellationToken = default)
        where TJob : IBackgroundJob<TArgs>
    {
        var envelope = CreateEnvelope<TJob, TArgs>(args);

        var unitOfWork = unitOfWorkManager?.Current;
        if (unitOfWork != null)
        {
            unitOfWork.AddPostCommitAction((_, token) => dispatcher.DispatchAsync(envelope, delay, token));
            return;
        }

        await dispatcher.DispatchAsync(envelope, delay, cancellationToken);
    }

    private BackgroundJobEnvelope CreateEnvelope<TJob, TArgs>(TArgs args)
    {
        var context = new Dictionary<string, string>();
        foreach (var contributor in contributors)
        {
            contributor.Capture(context);
        }

        var queue = typeof(TJob).GetCustomAttribute<JobQueueAttribute>()?.Queue ?? options.Value.DefaultQueue;

        return new BackgroundJobEnvelope(
            typeof(TJob).AssemblyQualifiedName!,
            typeof(TArgs).AssemblyQualifiedName!,
            JsonSerializer.Serialize(args, options.Value.JsonSerializerOptions),
            context,
            queue);
    }
}
