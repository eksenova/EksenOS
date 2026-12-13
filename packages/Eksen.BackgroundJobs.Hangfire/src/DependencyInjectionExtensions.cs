using Eksen.BackgroundJobs;
using Eksen.BackgroundJobs.Hangfire;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.SqlServer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public sealed class EksenHangfireOptions
{
    public string? SqlServerConnectionString { get; set; }

    public string SqlServerSchema { get; set; } = "hangfire";

    public bool UseInMemoryStorage { get; set; }

    public bool RunServer { get; set; } = true;

    public int WorkerCount { get; set; } = Math.Max(2, Environment.ProcessorCount);

    public string[] Queues { get; set; } = ["critical", "default", "low"];

    public int AutomaticRetryAttempts { get; set; } = 5;

    /// <summary>
    /// Named storages for a setup that keeps jobs in more than one database (one per tenant or brand). When any is
    /// added, each storage gets its own server, and jobs and recurring schedules go to the storage an
    /// <see cref="Eksen.BackgroundJobs.Hangfire.IHangfireStorageSelector"/> names (the first one without a selector).
    /// <see cref="SqlServerConnectionString"/> and <see cref="UseInMemoryStorage"/> are then ignored.
    /// </summary>
    public Dictionary<string, Func<JobStorage>> Storages { get; } = new(StringComparer.Ordinal);

    public EksenHangfireOptions AddSqlServerStorage(string name, string connectionString)
    {
        Storages[name] = HangfireStorages.SqlServer(connectionString, SqlServerSchema);
        return this;
    }
}

public static class HangfireBackgroundJobsDependencyInjectionExtensions
{
    public static IEksenBackgroundJobsBuilder UseHangfire(
        this IEksenBackgroundJobsBuilder builder,
        Action<EksenHangfireOptions> configure)
    {
        var options = new EksenHangfireOptions();
        configure(options);

        var services = builder.Services;

        if (options.Storages.Count > 0)
        {
            return builder.UseRoutedHangfire(options);
        }

        services.AddHangfire(configuration =>
        {
            configuration
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings();

            if (options.UseInMemoryStorage)
            {
                configuration.UseInMemoryStorage();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(options.SqlServerConnectionString))
                {
                    throw new InvalidOperationException("A SQL Server connection string is required for Hangfire storage.");
                }

                configuration.UseSqlServerStorage(options.SqlServerConnectionString, new SqlServerStorageOptions
                {
                    SchemaName = options.SqlServerSchema,
                    PrepareSchemaIfNecessary = true,
                    QueuePollInterval = TimeSpan.FromSeconds(5),
                    DisableGlobalLocks = true
                });
            }

            configuration.UseFilter(new AutomaticRetryAttribute { Attempts = options.AutomaticRetryAttempts });
        });

        if (options.RunServer)
        {
            services.AddHangfireServer(serverOptions =>
            {
                serverOptions.WorkerCount = options.WorkerCount;
                serverOptions.Queues = options.Queues;
            });
        }

        services.TryAddTransient<HangfireJobAdapter>();
        services.RemoveAll<IBackgroundJobDispatcher>();
        services.RemoveAll<IRecurringBackgroundJobManager>();
        services.AddSingleton<IBackgroundJobDispatcher, HangfireBackgroundJobDispatcher>();
        services.AddSingleton<IRecurringBackgroundJobManager, HangfireRecurringBackgroundJobManager>();

        return builder;
    }

    private static IEksenBackgroundJobsBuilder UseRoutedHangfire(this IEksenBackgroundJobsBuilder builder, EksenHangfireOptions options)
    {
        var services = builder.Services;
        var storages = new HangfireStorages(options.Storages);
        services.AddSingleton(storages);

        services.AddHangfire(configuration => configuration
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseFilter(new AutomaticRetryAttribute { Attempts = options.AutomaticRetryAttempts })
            .UseStorage(storages.Get(storages.DefaultName)));

        if (options.RunServer)
        {
            foreach (var name in storages.Names)
            {
                services.AddHangfireServer(provider =>
                {
                    provider.GetRequiredService<JobStorage>();
                    return new BackgroundJobServer(
                        new BackgroundJobServerOptions
                        {
                            WorkerCount = options.WorkerCount,
                            Queues = options.Queues,
                            Activator = provider.GetRequiredService<JobActivator>()
                        },
                        storages.Get(name));
                });
            }
        }

        services.TryAddTransient<HangfireJobAdapter>();
        services.RemoveAll<IBackgroundJobDispatcher>();
        services.RemoveAll<IRecurringBackgroundJobManager>();
        services.AddSingleton<IBackgroundJobDispatcher, RoutedHangfireBackgroundJobDispatcher>();
        services.AddSingleton<IRecurringBackgroundJobManager, RoutedHangfireRecurringBackgroundJobManager>();

        return builder;
    }

    public static IApplicationBuilder UseEksenHangfireDashboard(
        this IApplicationBuilder app,
        string path,
        Func<HttpContext, bool> authorize)
    {
        return app.UseHangfireDashboard(path, new DashboardOptions
        {
            Authorization = [new DelegateDashboardAuthorizationFilter(authorize)]
        });
    }

    private sealed class DelegateDashboardAuthorizationFilter(Func<HttpContext, bool> authorize)
        : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context)
        {
            return authorize(context.GetHttpContext());
        }
    }
}
