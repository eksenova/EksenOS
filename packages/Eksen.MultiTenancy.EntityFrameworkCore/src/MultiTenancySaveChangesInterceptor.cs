using Eksen.Identity.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Eksen.MultiTenancy.EntityFrameworkCore;

public sealed class MultiTenancySaveChangesInterceptor(
    ICurrentTenant currentTenant,
    ITenantTransferScope transferScope
) : SaveChangesInterceptor
{
    private const string TenantIdPropertyName = "TenantId";

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context == null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                {
                    StampTenant(entry);
                    break;
                }

                case EntityState.Modified:
                {
                    GuardTenantChange(entry);
                    break;
                }
            }
        }
    }

    private void StampTenant(EntityEntry entry)
    {
        switch (entry.Entity)
        {
            case IMustHaveTenantId mustHaveTenant:
            {
                if (mustHaveTenant.TenantId is null)
                {
                    var tenantId = currentTenant.Id;
                    if (tenantId == null)
                    {
                        throw MultiTenancyErrors.TenantRequired.Raise(entry.Entity.GetType().Name);
                    }

                    SetTenantId(entry, tenantId);
                }

                break;
            }

            case IMayHaveTenantId mayHaveTenant:
            {
                if (mayHaveTenant.TenantId == null && currentTenant.Id != null)
                {
                    SetTenantId(entry, currentTenant.Id);
                }

                break;
            }
        }
    }

    private void GuardTenantChange(EntityEntry entry)
    {
        if (entry.Entity is not IMustHaveTenantId and not IMayHaveTenantId)
        {
            return;
        }

        var property = entry.Metadata.FindProperty(TenantIdPropertyName);
        if (property == null)
        {
            return;
        }

        var propertyEntry = entry.Property(TenantIdPropertyName);
        if (propertyEntry.IsModified
            && !Equals(propertyEntry.OriginalValue, propertyEntry.CurrentValue)
            && !transferScope.IsActive)
        {
            throw MultiTenancyErrors.TenantChangeNotAllowed.Raise(entry.Entity.GetType().Name);
        }
    }

    private static void SetTenantId(EntityEntry entry, EksenTenantId tenantId)
    {
        entry.Property(TenantIdPropertyName).CurrentValue = tenantId;
    }
}
