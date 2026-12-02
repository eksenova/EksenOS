# Eksen.TestBase.SqlServer

xUnit v3 integration-test base for SQL Server, backed by an assembly-shared, bounded pool of
Testcontainers SQL Server instances. Tests across parallel collections each acquire an idle worker
and release it on completion, so a small set of containers serves the whole assembly.

## Consumer setup

### 1. Register the shared worker pool (once per test assembly)

The pool is an xUnit v3 assembly fixture. Declare it once anywhere in the test assembly
(for example in a file named `AssemblyFixtures.cs`):

```csharp
using Eksen.TestBase.SqlServer;
using Xunit;

[assembly: AssemblyFixture(typeof(SqlServerWorkerPool))]
```

xUnit v3 creates exactly one `SqlServerWorkerPool` for the assembly and injects it into the
constructor of any test class that requests it.

### 2. Derive your test base from `EksenSqlServerTestBase<TDbContext>`

```csharp
public abstract class MyDbTestBase(SqlServerWorkerPool pool)
    : EksenSqlServerTestBase<MyDbContext>(pool);
```

Concrete test classes inherit the pool parameter through their constructor:

```csharp
public sealed class WidgetRepositoryTests(SqlServerWorkerPool pool) : MyDbTestBase(pool)
{
    [Fact]
    public async Task Persists_widget()
    {
        var repository = ServiceProvider.GetRequiredService<IWidgetRepository>();
        // ...
    }
}
```

### 3. Enable parallel idle-worker distribution

The point of the shared pool is that idle workers are picked up by the next waiting test. That
only happens when xUnit runs test collections in parallel. xUnit v3 parallelizes collections within
an assembly by default; cap the degree of parallelism to your worker count via `xunit.runner.json`
in the test project (copied to the output directory):

```json
{
  "$schema": "https://xunit.net/schema/current/xunit.runner.schema.json",
  "parallelizeAssembly": false,
  "parallelizeTestCollections": true,
  "maxParallelThreads": 5
}
```

```xml
<ItemGroup>
  <None Include="xunit.runner.json" CopyToOutputDirectory="PreserveNewest" />
</ItemGroup>
```

Equivalently, configure it via an assembly attribute:

```csharp
[assembly: CollectionBehavior(MaxParallelThreads = 5)]
```

Put each integration test class in its own collection (or leave classes uncollected, which gives
each class its own implicit collection) so they run in parallel and contend for the pool.

## Sharing the pool with an outside host (e.g. `WebApplicationFactory`)

A consumer that is not a `EksenSqlServerTestBase<TDbContext>` — such as a `WebApplicationFactory`
host driving end-to-end tests — can share the same assembly worker pool by leasing a connection
directly. Request the pool in the host's constructor and lease in set-up:

```csharp
public sealed class MyWebTestBase(SqlServerWorkerPool pool) : IAsyncLifetime
{
    private SqlServerConnectionLease? _lease;

    public async ValueTask InitializeAsync()
    {
        _lease = await pool.LeaseConnectionAsync();
        // point the host's DbContext at _lease.ConnectionString
    }

    public async ValueTask DisposeAsync()
    {
        if (_lease is not null)
        {
            await _lease.DisposeAsync();
        }
    }
}
```

Because both the integration base and the host draw from the one `[assembly: AssemblyFixture]`
pool, they contend for the same bounded set of containers instead of standing up their own.

## Configuration

| Environment variable                | Default | Notes                                                                                                           |
| ----------------------------------- | ------- | --------------------------------------------------------------------------------------------------------------- |
| `EKSEN_SQL_MAX_WORKERS`             | 10      | Pool size, in **databases**. Hard-capped at 32 (`Math.Min`). Consumers usually publish a machine-sized value.     |
| `EKSEN_SQL_DATABASES_PER_INSTANCE`  | 8       | Databases hosted per container. Container count is `ceil(MaxWorkers / DatabasesPerInstance)`.                     |
| `EKSEN_SQL_CONTAINER_MEMORY_MB`     | unset   | When set, caps each container's memory (Docker) and the engine's own budget (`MSSQL_MEMORY_LIMIT_MB`, 256 MB less). |
| `EKSEN_SQL_CPUSET`                  | unset   | Logical CPU set pinned on each container. Unset, SQL Server runs unpinned on a Docker server with an even CPU count and is pinned to the largest even set on an odd one (the engine asserts on an odd count). Keep a manual set even. |

Threads beyond the worker count block in `AcquireAsync` until a worker is released. When tests
release workers with `DisposeSanitized`, the sanitize runs in the background, so a few more threads than
workers keep every worker busy while others are being reset.

### Workers are databases, not containers

A worker is one **database**; a container hosts `EKSEN_SQL_DATABASES_PER_INSTANCE` of them. Parallel
throughput is therefore bounded by the database count while memory is paid per *engine*, so a pool of
16 workers costs 2 containers rather than 16. Databases on one engine are fully isolated for data —
nothing crosses a catalogue boundary and no test can observe another test's rows — but they do share
that engine's buffer pool, scheduler and `tempdb`. The trade is throughput, never correctness.

Set `EKSEN_SQL_DATABASES_PER_INSTANCE=1` to restore the old one-container-per-worker behaviour.
