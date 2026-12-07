using Eksen.Identity.Tenants;

namespace Eksen.MultiTenancy;

public interface IMustHaveTenantId
{
    EksenTenantId TenantId { get; }
}

public interface IMayHaveTenantId
{
    EksenTenantId? TenantId { get; }
}
