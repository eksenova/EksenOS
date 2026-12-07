using Eksen.EntityFrameworkCore;
using Eksen.Identity.Tenants;
using Microsoft.EntityFrameworkCore;

namespace Eksen.MultiTenancy.EntityFrameworkCore;

public abstract class EksenMultiTenantDbContext : EksenDbContext
{
    private readonly ICurrentTenant? _currentTenant;
    private readonly ITenantFilter? _tenantFilter;
    private readonly ITenantTransferScope? _transferScope;

    protected EksenMultiTenantDbContext(
        DbContextOptions options,
        ICurrentTenant currentTenant,
        ITenantFilter tenantFilter,
        ITenantTransferScope transferScope
    ) : base(options)
    {
        _currentTenant = currentTenant;
        _tenantFilter = tenantFilter;
        _transferScope = transferScope;
    }

    protected EksenMultiTenantDbContext(DbContextOptions options) : base(options) { }

    public EksenTenantId? CurrentTenantIdForFilter
    {
        get { return _currentTenant?.Id; }
    }

    public bool IsTenantFilterActive
    {
        get
        {
            return _currentTenant != null
                   && _tenantFilter != null
                   && _tenantFilter.IsEnabled
                   && _currentTenant.Id != null;
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);

        if (_currentTenant != null && _transferScope != null)
        {
            optionsBuilder.AddInterceptors(new MultiTenancySaveChangesInterceptor(_currentTenant, _transferScope));
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
    }

    protected void ApplyEksenMultiTenancyQueryFilters(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyQueryFilter<IMustHaveTenantId>(e =>
            !IsTenantFilterActive || e.TenantId == CurrentTenantIdForFilter);

        modelBuilder.ApplyQueryFilter<IMayHaveTenantId>(e =>
            !IsTenantFilterActive || e.TenantId == CurrentTenantIdForFilter);
    }
}
