using System.Collections.Concurrent;
using System.Globalization;
using Eksen.Identity.Tenants;
using Eksen.MultiTenancy;
using Eksen.UnitOfWork;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;

namespace Eksen.BackgroundJobs.Tests;

public sealed record ReportArgs(string ReportName, int Year);

public sealed class JobLog
{
    public ConcurrentQueue<(string Name, int Year, string? TenantId, string Culture, bool InUnitOfWork)> Runs { get; } = new();
}

public sealed class ReportJob(JobLog log, ICurrentTenant currentTenant, IUnitOfWorkManager unitOfWorkManager)
    : IBackgroundJob<ReportArgs>
{
    public Task ExecuteAsync(ReportArgs args, CancellationToken cancellationToken = default)
    {
        log.Runs.Enqueue((
            args.ReportName,
            args.Year,
            currentTenant.Id?.Value.ToString(),
            CultureInfo.CurrentUICulture.Name,
            unitOfWorkManager.Current != null));
        return Task.CompletedTask;
    }
}

public sealed class CleanupJob(JobLog log) : IRecurringBackgroundJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        log.Runs.Enqueue(("cleanup", 0, null, CultureInfo.CurrentUICulture.Name, false));
        return Task.CompletedTask;
    }
}

public sealed class TenantCleanupJob(JobLog log, ICurrentTenant currentTenant) : IRecurringBackgroundJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        log.Runs.Enqueue(("tenant-cleanup", 0, currentTenant.Id?.Value.ToString(), CultureInfo.CurrentUICulture.Name, false));
        return Task.CompletedTask;
    }
}

public sealed class StorageChoice : Eksen.BackgroundJobs.Hangfire.IHangfireStorageSelector
{
    public static readonly AsyncLocal<string?> Current = new();

    public string? SelectStorage()
    {
        return Current.Value;
    }
}

public sealed class BackgroundJobTests
{
    private static ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddSingleton<JobLog>();
        services.AddEksen(eksen => eksen
            .AddUnitOfWork()
            .AddMultiTenancy()
            .AddBackgroundJobs(jobs => jobs
                .AddJobsFromAssembly(typeof(BackgroundJobTests).Assembly)
                .UseInMemoryQueue()));
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Job_Runs_With_The_Enqueuing_Tenant_Culture_And_A_Unit_Of_Work()
    {
        await using var provider = BuildProvider();
        var tenantId = new EksenTenantId(System.Ulid.NewUlid());
        var previousCulture = CultureInfo.CurrentUICulture;

        using (var scope = provider.CreateScope())
        {
            var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");
            using (currentTenant.Change(tenantId))
            {
                await scope.ServiceProvider.GetRequiredService<IBackgroundJobManager>()
                    .EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs("Kasım", 2026), cancellationToken: TestContext.Current.CancellationToken);
            }

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        }

        var drained = await provider.GetRequiredService<IBackgroundJobQueueDrainer>().DrainAsync(TestContext.Current.CancellationToken);
        CultureInfo.CurrentUICulture = previousCulture;

        Assert.Equal(1, drained);
        var run = Assert.Single(provider.GetRequiredService<JobLog>().Runs);
        Assert.Equal("Kasım", run.Name);
        Assert.Equal(2026, run.Year);
        Assert.Equal(tenantId.Value.ToString(), run.TenantId);
        Assert.Equal("tr-TR", run.Culture);
        Assert.True(run.InUnitOfWork);
    }

    [Fact]
    public async Task Job_Enqueued_In_A_Unit_Of_Work_Is_Dispatched_Only_After_Commit()
    {
        await using var provider = BuildProvider();
        using var scope = provider.CreateScope();
        var drainer = provider.GetRequiredService<IBackgroundJobQueueDrainer>();
        var jobs = scope.ServiceProvider.GetRequiredService<IBackgroundJobManager>();
        var unitOfWorkManager = scope.ServiceProvider.GetRequiredService<IUnitOfWorkManager>();

        await using (var unitOfWork = unitOfWorkManager.BeginScope(cancellationToken: TestContext.Current.CancellationToken))
        {
            await jobs.EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs("committed", 1), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(0, drainer.PendingCount);
            await unitOfWork.CommitAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, drainer.PendingCount);

        await using (var unitOfWork = unitOfWorkManager.BeginScope(cancellationToken: TestContext.Current.CancellationToken))
        {
            await jobs.EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs("rolled back", 2), cancellationToken: TestContext.Current.CancellationToken);
            await unitOfWork.RollbackAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(1, drainer.PendingCount);
    }

    [Fact]
    public async Task Recurring_Jobs_Are_Registered_And_Executed_Through_The_Executor()
    {
        await using var provider = BuildProvider();
        provider.GetRequiredService<IRecurringBackgroundJobManager>().AddOrUpdate<CleanupJob>("cleanup", "0 3 * * *");

        await provider.GetRequiredService<IBackgroundJobExecutor>()
            .ExecuteRecurringAsync(typeof(CleanupJob).AssemblyQualifiedName!, new Dictionary<string, string>(), TestContext.Current.CancellationToken);

        Assert.Contains(provider.GetRequiredService<JobLog>().Runs, run => run.Name == "cleanup");
    }

    [Fact]
    public async Task Hangfire_Provider_Executes_An_Enqueued_Job()
    {
        var services = new ServiceCollection();
        services.AddSingleton<JobLog>();
        services.AddLogging();
        services.AddEksen(eksen => eksen
            .AddUnitOfWork()
            .AddMultiTenancy()
            .AddBackgroundJobs(jobs => jobs
                .AddJobsFromAssembly(typeof(BackgroundJobTests).Assembly)
                .UseHangfire(options =>
                {
                    options.UseInMemoryStorage = true;
                    options.RunServer = false;
                })));
        await using var provider = services.BuildServiceProvider();

        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IBackgroundJobManager>()
                .EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs("hangfire", 3), cancellationToken: TestContext.Current.CancellationToken);
        }

        using var server = new BackgroundJobServer(
            new BackgroundJobServerOptions { WorkerCount = 1, Activator = new ServiceProviderJobActivator(provider) },
            provider.GetRequiredService<JobStorage>());

        var log = provider.GetRequiredService<JobLog>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (log.Runs.IsEmpty && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Contains(log.Runs, run => run.Name == "hangfire" && run.Year == 3);
    }

    [Fact]
    public async Task Hangfire_Recurring_Job_Runs_With_The_Context_It_Was_Registered_With()
    {
        var services = new ServiceCollection();
        services.AddSingleton<JobLog>();
        services.AddLogging();
        services.AddEksen(eksen => eksen
            .AddUnitOfWork()
            .AddMultiTenancy()
            .AddBackgroundJobs(jobs => jobs
                .AddJobsFromAssembly(typeof(BackgroundJobTests).Assembly)
                .UseHangfire(options =>
                {
                    options.UseInMemoryStorage = true;
                    options.RunServer = false;
                })));
        await using var provider = services.BuildServiceProvider();
        var tenantA = System.Ulid.NewUlid().ToString();
        var tenantB = System.Ulid.NewUlid().ToString();

        var recurring = provider.GetRequiredService<IRecurringBackgroundJobManager>();
        recurring.AddOrUpdate<TenantCleanupJob>("cleanup:a", "0 3 * * *", new Dictionary<string, string> { ["tenant-id"] = tenantA });
        recurring.AddOrUpdate<TenantCleanupJob>("cleanup:b", "0 3 * * *", new Dictionary<string, string> { ["tenant-id"] = tenantB });
        provider.GetRequiredService<IRecurringJobManager>().Trigger("cleanup:a");
        provider.GetRequiredService<IRecurringJobManager>().Trigger("cleanup:b");

        using var server = new BackgroundJobServer(
            new BackgroundJobServerOptions { WorkerCount = 1, Activator = new ServiceProviderJobActivator(provider) },
            provider.GetRequiredService<JobStorage>());

        var log = provider.GetRequiredService<JobLog>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (log.Runs.Count < 2 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal([tenantA, tenantB], log.Runs.Where(run => run.Name == "tenant-cleanup").Select(run => run.TenantId).Order());
    }

    [Fact]
    public async Task Hangfire_Keeps_Jobs_And_Schedules_In_The_Storage_The_Selector_Names()
    {
        global::Hangfire.InMemory.InMemoryStorage? harbor = null;
        global::Hangfire.InMemory.InMemoryStorage? anchor = null;
        var services = new ServiceCollection();
        services.AddSingleton<JobLog>();
        services.AddLogging();
        services.AddSingleton<Eksen.BackgroundJobs.Hangfire.IHangfireStorageSelector, StorageChoice>();
        services.AddEksen(eksen => eksen
            .AddUnitOfWork()
            .AddMultiTenancy()
            .AddBackgroundJobs(jobs => jobs
                .AddJobsFromAssembly(typeof(BackgroundJobTests).Assembly)
                .UseHangfire(options =>
                {
                    options.RunServer = false;
                    options.Storages["harbor"] = () => harbor = new global::Hangfire.InMemory.InMemoryStorage();
                    options.Storages["anchor"] = () => anchor = new global::Hangfire.InMemory.InMemoryStorage();
                })));
        await using var provider = services.BuildServiceProvider();

        StorageChoice.Current.Value = "anchor";
        using (var scope = provider.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IBackgroundJobManager>()
                .EnqueueAsync<ReportJob, ReportArgs>(new ReportArgs("anchor", 1), cancellationToken: TestContext.Current.CancellationToken);
        }

        provider.GetRequiredService<IRecurringBackgroundJobManager>().AddOrUpdate<CleanupJob>("cleanup", "0 3 * * *");
        StorageChoice.Current.Value = null;
        var storages = provider.GetRequiredService<Eksen.BackgroundJobs.Hangfire.HangfireStorages>();
        storages.Get("harbor");

        Assert.NotNull(harbor);
        Assert.NotNull(anchor);
        Assert.Equal(0, harbor.GetMonitoringApi().EnqueuedCount("default"));
        Assert.Equal(1, anchor.GetMonitoringApi().EnqueuedCount("default"));
        using var harborConnection = harbor.GetConnection();
        using var anchorConnection = anchor.GetConnection();
        Assert.Empty(global::Hangfire.Storage.StorageConnectionExtensions.GetRecurringJobs(harborConnection));
        Assert.Equal("cleanup", Assert.Single(global::Hangfire.Storage.StorageConnectionExtensions.GetRecurringJobs(anchorConnection)).Id);
    }

    private sealed class ServiceProviderJobActivator(IServiceProvider provider) : JobActivator
    {
        public override object ActivateJob(Type jobType)
        {
            return ActivatorUtilities.GetServiceOrCreateInstance(provider, jobType);
        }
    }
}
