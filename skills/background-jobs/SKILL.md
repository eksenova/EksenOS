---
name: background-jobs
description: The EksenOS way to run work outside the request with Eksen.BackgroundJobs: implement IBackgroundJob<TArgs> or IRecurringBackgroundJob, enqueue through IBackgroundJobManager (dispatched after the unit of work commits), schedule recurring jobs through IRecurringBackgroundJobManager, and run them on Hangfire (SQL Server or in-memory storage) or on the in-memory queue that tests drain synchronously. Jobs run in their own unit of work with the enqueuing request's tenant and culture restored. Use for exports, cleanup, notifications and anything slow or retryable.
---

# Background jobs (Eksen.BackgroundJobs)

| Package | Adds |
| --- | --- |
| `Eksen.BackgroundJobs` | `IBackgroundJob<TArgs>`, `IRecurringBackgroundJob`, `IBackgroundJobManager`, `IRecurringBackgroundJobManager`, executor, context contributors (tenant, culture), in-memory queue with `IBackgroundJobQueueDrainer` |
| `Eksen.BackgroundJobs.Hangfire` | `UseHangfire(...)` provider (SQL Server or in-memory storage, server, retries) and `UseEksenHangfireDashboard(path, authorize)` |

## Registration

```csharp
services.AddEksen(eksen => eksen
    .AddUnitOfWork()
    .AddMultiTenancy()
    .AddBackgroundJobs(jobs => jobs
        .Configure(options => options.JsonSerializerOptions = appJsonOptions)
        .AddJobsFromAssembly(typeof(ExportInvoicesJob).Assembly)
        .UseHangfire(options =>
        {
            options.SqlServerConnectionString = connectionString;
            options.SqlServerSchema = "hangfire";
        })));
```

An application that keeps each tenant's or brand's data in its own database can keep its jobs there too. Add one
named storage per database and register an `IHangfireStorageSelector` that names the storage for the current context.
Each storage gets its own server; an enqueued job and a recurring schedule go to the storage the selector returns
where they are created (the first storage when it returns `null`):

```csharp
.UseHangfire(options =>
{
    foreach (var (name, connectionString) in databases)
    {
        options.AddSqlServerStorage(name, connectionString);
    }
});
services.AddSingleton<IHangfireStorageSelector, CurrentDatabaseStorageSelector>();
```

Register recurring jobs once per storage, inside the context that makes the selector name it, and pass the same
context to the schedule so the job runs in it.

Tests replace the provider with `.UseInMemoryQueue()` and call `IBackgroundJobQueueDrainer.DrainAsync()` to run
everything queued so far on the calling thread.

## Writing jobs

```csharp
[JobQueue("low")]
public sealed class ExportInvoicesJob(IInvoiceExporter exporter) : IBackgroundJob<ExportInvoicesArgs>
{
    public Task ExecuteAsync(ExportInvoicesArgs args, CancellationToken cancellationToken = default)
    {
        return exporter.ExportAsync(args.OrderIds, cancellationToken);
    }
}

public sealed class PurgeExpiredCartsJob(ICartsRepository cartsRepository) : IRecurringBackgroundJob
{
    public Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        return cartsRepository.PurgeExpiredAsync(cancellationToken);
    }
}
```

- Arguments are serialized with `EksenBackgroundJobOptions.JsonSerializerOptions`. Keep them small records of
  primitives or value objects with JSON converters registered in those options.
- Each run gets its own DI scope and unit of work. An exception rolls the unit of work back and lets the provider
  retry (Hangfire: `AutomaticRetryAttempts`, default 5).
- Jobs must be idempotent: a retry can run a job twice.

## Enqueueing

```csharp
await backgroundJobManager.EnqueueAsync<ExportInvoicesJob, ExportInvoicesArgs>(new ExportInvoicesArgs(orderIds));
recurringJobs.AddOrUpdate<PurgeExpiredCartsJob>("purge-expired-carts", "15 3 * * *");
```

Inside a unit of work the job is dispatched as a post-commit action, so a rolled back request never starts its
jobs. Outside a unit of work it is dispatched at once.

## Context

`IBackgroundJobContextContributor` captures ambient state at enqueue time and restores it in the job. Built in:
current tenant (`Eksen.MultiTenancy`) and culture. Add your own contributor for other ambient values.
Recurring jobs run as the host with the invariant context, unless they are registered with one:
`recurringJobs.AddOrUpdate<PurgeExpiredCartsJob>("purge-expired-carts:eu", "15 3 * * *", context)` stores the
dictionary with the schedule and the executor restores it through the contributors on every run, the same way an
enqueued job's captured context is restored. Register one schedule per context value (per tenant, per database)
under its own job id.