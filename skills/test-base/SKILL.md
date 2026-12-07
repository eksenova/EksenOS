---
name: test-base
description: The EksenOS way to write unit, service, integration, and end-to-end tests with Eksen.TestBase — xUnit base classes that build a DI container from the IEksenBuilder, spin up a real database via Testcontainers, share a bounded SQL Server container pool across an assembly, and host the full ASP.NET Core app behind an HttpClient. Use when you need a test that resolves real Eksen services, runs against a real EF Core schema, or exercises HTTP endpoints end to end.
---

# Test Base (Eksen.TestBase)

The test-base family gives you a ladder of xUnit base classes, each adding one layer of real infrastructure: a plain unit test, a test with a DI container built from `AddEksen`, the same container wired to a real database, and finally the whole ASP.NET Core app behind an `HttpClient`. You inherit the rung you need and override a couple of hooks — the base class owns the `IAsyncLifetime` set-up/tear-down, schema creation, and disposal. The packages target xUnit v3 (`IAsyncLifetime`, `AssemblyFixture`) and use Testcontainers for the database.

All examples use the marketplace's e-commerce running example.

## The four base classes

| Base class | Package | Gives you | Inherit when |
|---|---|---|---|
| `EksenUnitTestBase` | Eksen.TestBase | nothing (an empty marker base) | pure unit tests with no container |
| `EksenServiceTestBase` | Eksen.TestBase | a built `ServiceProvider` from `AddEksen` | you need to resolve real Eksen services |
| `EksenDatabaseTestBase<TDbContext>` | Eksen.TestBase | the above + a created EF Core schema | you need a real database |
| `EksenWebTestBase<TProgram, TDbContext>` | Eksen.TestBase.AspNetCore | a hosted app + `HttpClient` | you exercise HTTP endpoints end to end |
| `EksenSharedHostWebTestBase<TProgram>` | Eksen.TestBase.AspNetCore.SqlServer | one hosted app per SQL worker, reset between tests from a baseline snapshot | a large end-to-end suite where booting a host per test dominates the run time |

## Unit tests

`EksenUnitTestBase` is an empty base — derive from it to mark a class as a plain unit test (value objects, smart enumerations, domain logic) that needs no DI container:

```csharp
using Eksen.TestBase;

public class OrderNumberTests : EksenUnitTestBase
{
    [Fact]
    public void Parse_Rejects_Blank()
    {
        Should.Throw<EksenException>(() => OrderNumber.Parse("  "));
    }
}
```

## Service tests

`EksenServiceTestBase` implements `IAsyncLifetime`. Its `InitializeAsync` builds a `ServiceCollection`, calls `services.AddEksen(...)` — always wiring `AddUnitOfWork()` for you — runs your `ConfigureEksen`/`ConfigureServices` hooks, then exposes the built `ServiceProvider`. Override `ConfigureEksen` to register the Eksen modules under test:

```csharp
using Eksen.TestBase;
using Microsoft.Extensions.DependencyInjection;

public class OrderPricingTests : EksenServiceTestBase
{
    protected override void ConfigureEksen(IEksenBuilder builder)
    {
        base.ConfigureEksen(builder);
        builder.AddDistributedTransactions();   // whatever module the test exercises
    }

    [Fact]
    public void Resolves_The_Service_Under_Test()
    {
        var pricing = ServiceProvider.GetRequiredService<IOrderPricingService>();
        pricing.ShouldNotBeNull();
    }
}
```

The hooks, in call order:

| Hook | Signature | Purpose |
|---|---|---|
| `ConfigureEksen` | `void (IEksenBuilder builder)` | add Eksen modules (`AddUnitOfWork` is already wired) |
| `ConfigureServices` | `Task (ServiceCollection services)` | register plain services, replace registrations |
| `OnServiceProviderBuiltAsync` | `Task ()` | run set-up after `ServiceProvider` exists |
| `DisposeAsync` | `ValueTask ()` | tear-down |

`ServiceProvider` is the seam for the whole test: resolve repositories, the `IUnitOfWork`, and your services from it. Configure `AddEksen` with the same builder calls your production composition root uses — see the **core** skill for the `IEksenBuilder` root and **unit-of-work** for the transaction boundary the base class enables.

## Database tests

`EksenDatabaseTestBase<TDbContext>` adds a real database to the service test. You supply two things: a connection string and the EF Core provider configuration. The base then builds the provider via `AddEntityFrameworkCore` and calls `EnsureCreatedAsync` on your context so every test starts against a live schema:

```csharp
protected abstract Task<string> GetConnectionStringAsync();

protected abstract void ConfigureDbContext(
    IEksenEntityFrameworkCoreBuilder efCoreBuilder,
    string connectionString);
```

A SQLite-in-memory variant for the e-commerce `ShopDbContext` (one shared-cache database per test, kept alive by an open connection):

```csharp
using Eksen.TestBase;
using Microsoft.Data.Sqlite;

public abstract class ShopDbSqliteTestBase : EksenDatabaseTestBase<ShopDbContext>
{
    private SqliteConnection? _keepAlive;

    protected override async Task<string> GetConnectionStringAsync()
    {
        var connectionString =
            "DataSource=file:shop-tests-" + Guid.NewGuid().ToString("N") + "?mode=memory&cache=shared";
        _keepAlive = new SqliteConnection(connectionString);
        await _keepAlive.OpenAsync();
        return connectionString;
    }

    protected override void ConfigureDbContext(
        IEksenEntityFrameworkCoreBuilder efCoreBuilder,
        string connectionString)
    {
        efCoreBuilder.UseSqliteDbContext<ShopDbContext>(connectionString);
    }

    public override async ValueTask DisposeAsync()
    {
        if (_keepAlive is not null)
        {
            await _keepAlive.DisposeAsync();
        }
        await base.DisposeAsync();
    }
}
```

A concrete test resolves the repository from `ServiceProvider` and round-trips an aggregate through the real schema:

```csharp
public class OrderRepositoryTests : ShopDbSqliteTestBase
{
    [Fact]
    public async Task Persists_And_Reloads_An_Order()
    {
        var ordersRepository = ServiceProvider.GetRequiredService<IOrderRepository>();

        var order = new Order(OrderNumber.Parse("ORD-1001"), CustomerId.NewId());
        await ordersRepository.InsertAsync(order);

        var reloaded = await ordersRepository.GetAsync(order.Id);
        reloaded.Status.ShouldBe(OrderStatus.Pending);
    }
}
```

`TDbContext` is your application context (derive it from `EksenDbContext`) and `IOrderRepository` your repository abstraction — see the **entity-framework-core** and **repositories** skills. For the Sqlite/SqlServer provider extension methods (`UseSqliteDbContext`, `UseSqlServerDbContext`) see **entity-framework-core**.

## Real SQL Server with a shared pool

`Eksen.TestBase.SqlServer` runs database tests against actual SQL Server containers without one container per test. `EksenSqlServerTestBase<TDbContext>` draws an idle worker from an assembly-shared `SqlServerWorkerPool`, hands you its freshly cleaned `ConnectionString`, configures the provider with `UseSqlServerDbContext`, and returns the worker to the pool on disposal.

Register the pool once for the whole test assembly with xUnit's `AssemblyFixture`:

```csharp
using Eksen.TestBase.SqlServer;
using Xunit;

[assembly: AssemblyFixture(typeof(SqlServerWorkerPool))]
```

The pool is then injected into each derived base via its constructor:

```csharp
using Eksen.TestBase.SqlServer;

public abstract class ShopDbSqlServerTestBase(
    SqlServerWorkerPool pool
) : EksenSqlServerTestBase<ShopDbContext>(pool);

public class OrderRepositorySqlServerTests(
    SqlServerWorkerPool pool
) : ShopDbSqlServerTestBase(pool)
{
    [Fact]
    public async Task Captures_A_Payment_Against_An_Order()
    {
        var ordersRepository = ServiceProvider.GetRequiredService<IOrderRepository>();
        // ConnectionString is available if you need raw ADO.NET assertions
        ConnectionString.ShouldNotBeNullOrEmpty();
        // ... exercise the aggregate against real SQL Server ...
    }
}
```

Between leases each worker is wiped (all foreign keys and user tables dropped) and the base re-runs `EnsureCreatedAsync`, so every test sees an empty `ShopDbContext` schema.

### Tuning the pool

`SqlServerTestEnvironment` reads two environment variables; the pool size is clamped to `[1, MaxWorkersHardCap]` (hard cap 32):

| Variable (`SqlServerTestEnvironment` const) | Controls | Default |
|---|---|---|
| `EKSEN_SQL_MAX_WORKERS` (`MaxWorkersVariable`) | concurrent worker databases | `MachineDefaultMaxWorkers`: logical processors + 2, clamped to [2, 16] |
| `EKSEN_SQL_CPUSET` (`CpuSetVariable`) | logical CPU set pinned per container | unset: unpinned when the Docker server has an even CPU count, the largest even set otherwise (`CpuSetForServerCpuCount`) |

The CPU set is pinned because SQL Server 2025 asserts on an odd logical-CPU count — keep it an even set.

### Engine settings

Every SQL Server instance starts with `cost threshold for parallelism` 50 and `max degree of parallelism` 4
(`SqlServerInstance.ConfigureParallelismAsync`). An unpinned container sees every CPU of the Docker server, and
with the engine defaults (5 and 0) small test queries ran with a parallel plan across all of them inside
transactions, so the worker databases sharing an instance waited on each other's latches. Query results do not
depend on these settings.

### Sharing the pool with an outside host

When a host you stand up yourself (for example a `WebApplicationFactory`) needs the same bounded pool instead of its own containers, lease a connection with `SqlServerWorkerPool.LeaseConnectionAsync()`, point the host's `DbContext` at the lease's `ConnectionString`, and dispose the `SqlServerConnectionLease` in tear-down to return the worker:

```csharp
await using var lease = await pool.LeaseConnectionAsync();
// configure the host's ShopDbContext with lease.ConnectionString
```

### Baseline snapshots

`SqlServerBaselineSnapshot` copies the rows of a seeded worker database into a sibling `<database>_baseline`
database once, then puts them back between tests on the server side:

| Call | What it does |
|---|---|
| `CaptureAsync(connectionString)` | copies every non-empty table and creates per-table restore procedures |
| `TryResetChangedTablesAsync()` | restores only the tables written since the last reset (index usage stats or a row count that differs from the baseline); returns `false` when it cannot, so the caller falls back to a full wipe |
| `RestoreAsync()` | reloads the whole baseline into an emptied database |

Seeded row ids stay stable for the whole run, and a test that touched two tables costs two table restores.

## Shared host per worker

`Eksen.TestBase.AspNetCore.SqlServer` adds `EksenSharedHostWebTestBase<TProgram>`. It boots one application host per
pool worker and shares it across every test that leases that worker, instead of booting a host per test:

- the first test on a worker creates the schema (`CreateSchemaAsync`), builds the factory (`CreateFactory`) behind a
  process-wide gate, seeds the baseline once (`SeedBaselineAsync`) and captures a `SqlServerBaselineSnapshot`;
- every test gets its own `Client` (`CreateClient`), which sends an `X-Forwarded-For` address unique to the test
  (`ClientAddress`), so per-client limits such as rate limiting never leak between tests sharing a host; an override
  calls `base.CreateClient(factory)` to keep it;
- on dispose the worker is sanitized off the next test's critical path: `QuiesceAsync` settles background work,
  the snapshot restores the changed tables (full wipe and restore as the fallback), and `ResetHostStateAsync`
  clears in-memory state (fakes, caches).

```csharp
public abstract class ShopWebTestBase(SqlServerWorkerPool pool) : EksenSharedHostWebTestBase<Program>(pool)
{
    protected override async Task CreateSchemaAsync(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ShopDbContext>().UseSqlServer(connectionString).Options;
        await using var dbContext = new ShopDbContext(options);
        await dbContext.Database.MigrateAsync();
    }

    protected override WebApplicationFactory<Program> CreateFactory(string connectionString)
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", connectionString);
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("ConnectionStrings:Default", connectionString));
    }

    protected override async Task SeedBaselineAsync(WebApplicationFactory<Program> factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataSeeder>().SeedAsync();
    }

    protected override Task ResetHostStateAsync(IServiceProvider services)
    {
        services.GetRequiredService<FakePaymentProvider>().Reset();
        return Task.CompletedTask;
    }
}
```

Rules for tests on a shared host:

- `CreateFactory` runs inside the boot gate, so setting a process environment variable there reaches a `Program`
  that reads configuration before `Build()`.
- Every stateful fake and cache is reset in `ResetHostStateAsync`, or its state leaks into the next test.
- Tests do not assume a freshly booted host: assert deltas, not absolute counts on fakes.
- Use one shared-host base per application in a test assembly. Hosts are keyed by the worker's connection string.

## End-to-end web tests

`EksenWebTestBase<TProgram, TDbContext>` hosts the whole application through a `WebApplicationFactory<TProgram>` and exposes an `HttpClient` named `Client`. `TProgram` is the app entry point (`Program`); `TDbContext` is the context the app uses. The base pre-creates the database, removes the app's own `DbContext`/unit-of-work registrations, and re-registers them against your test connection string — so the real pipeline (controllers, EF Core, unit of work) runs against a real schema:

```csharp
using Eksen.TestBase.AspNetCore;
using Eksen.TestBase.SqlServer;

public class OrderEndpointsTests(
    SqlServerWorkerPool pool
) : EksenWebTestBase<Program, ShopDbContext>
{
    private SqlServerConnectionLease? _lease;

    protected override async Task<string> GetConnectionStringAsync()
    {
        _lease = await pool.LeaseConnectionAsync();
        return _lease.ConnectionString;
    }

    protected override void ConfigureDbContext(
        IEksenEntityFrameworkCoreBuilder efCoreBuilder,
        string connectionString)
    {
        efCoreBuilder.UseSqlServerDbContext<ShopDbContext>(connectionString);
    }

    [Fact]
    public async Task Get_Orders_Returns_Ok()
    {
        var response = await Client.GetAsync("/api/orders");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_lease is not null)
        {
            await _lease.DisposeAsync();
        }
    }
}
```

Override hooks for the host:

| Hook | Signature | Purpose |
|---|---|---|
| `ConfigureWebHost` | `void (IWebHostBuilder builder)` | tweak the host (config, replace services) |
| `ConfigureDbContextOptions` | `void (DbContextOptionsBuilder<TDbContext>, string)` | provider for the pre-create step before the factory builds |
| `EnsureDatabaseCreatedAsync` | `Task (string connectionString)` | override the schema pre-creation |

`Factory` is available (protected) if you need to build extra clients or resolve `Factory.Services`.

## Fakes

`AddFakeRandomStringGenerator()` (an `IServiceCollection` extension) replaces the registered `IRandomStringGenerator` with `FakeRandomStringGenerator`, which returns a deterministic run of `'a'` of the requested length. Use it from `ConfigureServices` to make any code that generates random strings (tokens, codes) predictable:

```csharp
protected override async Task ConfigureServices(ServiceCollection services)
{
    await base.ConfigureServices(services);
    services.AddFakeRandomStringGenerator();
}
```

## Errors

Tests assert on real EksenOS errors. A failed value-object parse or a not-found aggregate surfaces as an `EksenException`; assert the exception, not a generic one:

```csharp
[Fact]
public async Task Get_Missing_Order_Throws_NotFound()
{
    var ordersRepository = ServiceProvider.GetRequiredService<IOrderRepository>();
    await Should.ThrowAsync<EksenException>(() => ordersRepository.GetAsync(OrderId.NewId()));
}
```

In a web test, the same domain error is mapped to its HTTP status by the exception handler — see the **error-handling** skill — so assert on `response.StatusCode` instead.

## Checklist

- [ ] Pick the lowest rung that fits: `EksenUnitTestBase` → `EksenServiceTestBase` → `EksenDatabaseTestBase<TDbContext>` → `EksenWebTestBase<TProgram, TDbContext>`.
- [ ] In service tests, register modules in `ConfigureEksen` (call `base` first); `AddUnitOfWork` is already wired.
- [ ] In database tests, implement `GetConnectionStringAsync` and `ConfigureDbContext`; let the base `EnsureCreated` the schema.
- [ ] For real SQL Server, add `[assembly: AssemblyFixture(typeof(SqlServerWorkerPool))]` and take `SqlServerWorkerPool` in the constructor.
- [ ] Tune the pool with `EKSEN_SQL_MAX_WORKERS` / `EKSEN_SQL_CPUSET`; keep the CPU set even.
- [ ] Share the pool with a self-hosted app via `LeaseConnectionAsync()` and dispose the `SqlServerConnectionLease`.
- [ ] In web tests, drive the app through `Client`; override `ConfigureWebHost` only for host tweaks.
- [ ] Use `AddFakeRandomStringGenerator()` to make random-string generation deterministic.
- [ ] Resolve everything from `ServiceProvider`; assert `EksenException` in code and `StatusCode` over HTTP.
