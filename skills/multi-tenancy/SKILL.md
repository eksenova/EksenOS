---
name: multi-tenancy
description: The EksenOS way to isolate tenant data with Eksen.MultiTenancy: mark entities with IMustHaveTenantId / IMayHaveTenantId, derive the DbContext from EksenMultiTenantDbContext to get global tenant query filters and tenant stamping on insert, read or switch the ambient tenant through ICurrentTenant, disable the filter with ITenantFilter, move an aggregate to another tenant with ITenantTransferService, and let host tools pick a tenant through a request header. Use when an application serves several tenants from one database.
---

# Multi-tenancy (Eksen.MultiTenancy)

`Eksen.MultiTenancy` keeps each tenant's rows invisible to every other tenant without a hand-written predicate in
each query. It builds on the identity contracts of `Eksen.Identity`: the tenant id is `EksenTenantId`, and the
ambient tenant comes from `IAuthContext.Tenant` (the `eks_tenant_id` claim, which already honours impersonation).

| Package | Adds |
| --- | --- |
| `Eksen.MultiTenancy` | `IMustHaveTenantId`, `IMayHaveTenantId`, `ICurrentTenant`, `ITenantFilter`, `ITenantTransferService`, errors |
| `Eksen.MultiTenancy.EntityFrameworkCore` | `EksenMultiTenantDbContext` (global filters, stamping and change guard interceptor) |
| `Eksen.MultiTenancy.AspNetCore` | `UseEksenMultiTenancy()` middleware for a host-only tenant header |

## Registration

```csharp
services.AddEksen(eksen => eksen
    .AddMultiTenancy(multiTenancy => multiTenancy
        .AddAspNetCoreSupport(options =>
        {
            options.HostTenantHeaderName = "X-Tenant-Id";
            options.CanUseHostTenantHeader = context => Task.FromResult(context.User.HasClaim("perm", "Tenants.Get"));
        })
        .AddTransferContributor<SiteTransferContributor, SiteId>()));

app.UseAuthentication();
app.UseEksenMultiTenancy();
app.UseAuthorization();
```

## Entities

```csharp
public sealed class Order : IMustHaveTenantId
{
    public EksenTenantId TenantId { get; private set; } = null!;
}

public sealed class Role : IMayHaveTenantId
{
    public EksenTenantId? TenantId { get; private set; }
}
```

- `IMustHaveTenantId`: tenant data. Inserting one with no `TenantId` stamps the current tenant. With no current
  tenant (host or background without a tenant) the save fails with `MultiTenancyErrors.TenantRequired`.
- `IMayHaveTenantId`: rows that belong to the host when `TenantId` is null (host roles, host templates). Inserts
  get the current tenant when there is one.
- The property must be named `TenantId` and mapped with a value conversion of `EksenTenantId` (26 character ULID
  string), like any other ULID id.

## DbContext

```csharp
public sealed class OrderingDbContext(
    DbContextOptions<OrderingDbContext> options,
    ICurrentTenant currentTenant,
    ITenantFilter tenantFilter,
    ITenantTransferScope transferScope
) : EksenMultiTenantDbContext(options, currentTenant, tenantFilter, transferScope)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OrderingDbContext).Assembly);
        modelBuilder.ApplyEksenQueryFilters();
        ApplyEksenMultiTenancyQueryFilters(modelBuilder);
    }
}
```

Filter semantics: when a tenant is current and the filter is enabled, only that tenant's rows are visible. With no
current tenant (host requests, background work without a tenant) every row is visible. The filter composes with the
soft-delete filter.

The context adds `MultiTenancySaveChangesInterceptor` itself, so `UseSqlServerDbContext` needs nothing extra.
Modifying `TenantId` of a tracked entity throws `TenantChangeNotAllowed` unless it happens inside a transfer scope.

## Current tenant and filter

```csharp
using (currentTenant.Change(tenantId))
{
    await ordersRepository.GetListAsync(...);
}

using (tenantFilter.Disable())
{
    var all = await ordersRepository.GetListAsync(...);
}
```

Both scopes are `AsyncLocal` and restore the previous value on dispose. `Change(null)` acts as the host.

## Moving data to another tenant

Implement one `ITenantTransferContributor<TRootId>` per root type that updates the root and its dependent rows
(for example with repositories or `ExecuteUpdateAsync`), register it with `AddTransferContributor`, then call
`ITenantTransferService.MoveAsync(rootId, targetTenantId)` inside a unit of work. Contributors run inside a transfer
scope with the tenant filter disabled.

## Rules

- Never filter tenant data by hand in repositories. The global filter does it.
- Use `ITenantFilter.Disable()` only in host-only code paths that must see every tenant, and keep the scope small.
- Background jobs carry the tenant explicitly and run inside `ICurrentTenant.Change(...)`.
- Unique indexes on tenant data include `TenantId`.
