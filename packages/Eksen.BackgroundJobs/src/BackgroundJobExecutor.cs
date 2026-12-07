using System.Text.Json;
using Eksen.UnitOfWork;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Eksen.BackgroundJobs;

public interface IBackgroundJobExecutor
{
    Task ExecuteAsync(BackgroundJobEnvelope envelope, CancellationToken cancellationToken = default);

    Task ExecuteRecurringAsync(
        string jobType,
        IReadOnlyDictionary<string, string> context,
        CancellationToken cancellationToken = default);
}

internal sealed class BackgroundJobExecutor(
    IServiceScopeFactory scopeFactory,
    IOptions<EksenBackgroundJobOptions> options,
    ILogger<BackgroundJobExecutor> logger
) : IBackgroundJobExecutor
{
    private static readonly System.Reflection.MethodInfo ExecuteTypedMethod =
        typeof(BackgroundJobExecutor).GetMethod(
            nameof(ExecuteTypedAsync),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

    public async Task ExecuteAsync(BackgroundJobEnvelope envelope, CancellationToken cancellationToken = default)
    {
        var jobType = ResolveType(envelope.JobType);
        var argsType = ResolveType(envelope.ArgsType);
        var args = JsonSerializer.Deserialize(envelope.ArgsJson, argsType, options.Value.JsonSerializerOptions);

        await RunInScopeAsync(envelope.Context, jobType, async provider =>
        {
            var job = provider.GetRequiredService(jobType);
            var task = (Task)ExecuteTypedMethod
                .MakeGenericMethod(argsType)
                .Invoke(null, [job, args, cancellationToken])!;
            await task;
        }, cancellationToken);
    }

    public async Task ExecuteRecurringAsync(
        string jobType,
        IReadOnlyDictionary<string, string> context,
        CancellationToken cancellationToken = default)
    {
        var type = ResolveType(jobType);

        await RunInScopeAsync(context, type, async provider =>
        {
            var job = (IRecurringBackgroundJob)provider.GetRequiredService(type);
            await job.ExecuteAsync(cancellationToken);
        }, cancellationToken);
    }

    private static Task ExecuteTypedAsync<TArgs>(object job, TArgs args, CancellationToken cancellationToken)
    {
        return ((IBackgroundJob<TArgs>)job).ExecuteAsync(args, cancellationToken);
    }

    private async Task RunInScopeAsync(
        IReadOnlyDictionary<string, string> context,
        Type jobType,
        Func<IServiceProvider, Task> execute,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var provider = scope.ServiceProvider;

        var restorations = provider.GetServices<IBackgroundJobContextContributor>()
            .Select(contributor => contributor.Restore(context))
            .ToList();

        try
        {
            var unitOfWorkManager = provider.GetService<IUnitOfWorkManager>();
            if (unitOfWorkManager == null)
            {
                await execute(provider);
                return;
            }

            await using var unitOfWork = unitOfWorkManager.BeginScope(cancellationToken: cancellationToken);
            try
            {
                await execute(provider);
                await unitOfWork.CommitAsync(cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Background job {JobType} failed", jobType.FullName);
                await unitOfWork.RollbackAsync(cancellationToken);
                throw;
            }
        }
        finally
        {
            for (var index = restorations.Count - 1; index >= 0; index--)
            {
                restorations[index].Dispose();
            }
        }
    }

    private static Type ResolveType(string assemblyQualifiedName)
    {
        return Type.GetType(assemblyQualifiedName, throwOnError: true)!;
    }
}
