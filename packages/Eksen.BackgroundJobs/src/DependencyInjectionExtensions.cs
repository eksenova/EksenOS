using System.Reflection;
using Eksen.BackgroundJobs;
using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class BackgroundJobsDependencyInjectionExtensions
{
    public static IEksenBuilder AddBackgroundJobs(
        this IEksenBuilder builder,
        Action<IEksenBackgroundJobsBuilder>? configureAction = null)
    {
        var services = builder.Services;

        services.AddOptions<EksenBackgroundJobOptions>();
        services.AddLogging();
        services.TryAddScoped<IBackgroundJobManager, BackgroundJobManager>();
        services.TryAddSingleton<IBackgroundJobExecutor, BackgroundJobExecutor>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IBackgroundJobContextContributor, CultureContextContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IBackgroundJobContextContributor, TenantContextContributor>());

        if (configureAction != null)
        {
            configureAction(new EksenBackgroundJobsBuilder(builder));
        }

        return builder;
    }
}

public interface IEksenBackgroundJobsBuilder
{
    IEksenBuilder EksenBuilder { get; }
}

public sealed class EksenBackgroundJobsBuilder(IEksenBuilder eksenBuilder) : IEksenBackgroundJobsBuilder
{
    public IEksenBuilder EksenBuilder { get; } = eksenBuilder;
}

public static class EksenBackgroundJobsBuilderExtensions
{
    extension(IEksenBackgroundJobsBuilder builder)
    {
        public IServiceCollection Services
        {
            get { return builder.EksenBuilder.Services; }
        }

        public IEksenBackgroundJobsBuilder Configure(Action<EksenBackgroundJobOptions> configure)
        {
            builder.Services.Configure(configure);
            return builder;
        }

        public IEksenBackgroundJobsBuilder AddJobsFromAssembly(Assembly assembly)
        {
            var jobTypes = assembly.GetTypes()
                .Where(type => type is { IsClass: true, IsAbstract: false })
                .Where(type => type.GetInterfaces().Any(IsJobInterface));

            foreach (var jobType in jobTypes)
            {
                builder.Services.TryAddTransient(jobType);
            }

            return builder;
        }

        public IEksenBackgroundJobsBuilder UseInMemoryQueue()
        {
            var services = builder.Services;
            services.RemoveAll<IBackgroundJobDispatcher>();
            services.RemoveAll<IRecurringBackgroundJobManager>();
            services.RemoveAll<IBackgroundJobQueueDrainer>();
            services.TryAddSingleton<InMemoryBackgroundJobQueue>();
            services.AddSingleton<IBackgroundJobDispatcher>(provider => provider.GetRequiredService<InMemoryBackgroundJobQueue>());
            services.AddSingleton<IBackgroundJobQueueDrainer>(provider => provider.GetRequiredService<InMemoryBackgroundJobQueue>());
            services.AddSingleton<IRecurringBackgroundJobManager>(provider => provider.GetRequiredService<InMemoryBackgroundJobQueue>());
            return builder;
        }
    }

    private static bool IsJobInterface(Type type)
    {
        if (type == typeof(IRecurringBackgroundJob))
        {
            return true;
        }

        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IBackgroundJob<>);
    }
}
