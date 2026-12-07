using Eksen.Identity;
using Eksen.Identity.Tenants;

namespace Eksen.MultiTenancy;

public interface ICurrentTenant
{
    EksenTenantId? Id { get; }

    bool IsHost { get; }

    IDisposable Change(EksenTenantId? tenantId);
}

internal sealed class CurrentTenant(IAuthContext? authContext = null) : ICurrentTenant
{
    private static readonly AsyncLocal<TenantOverride?> Override = new();

    public EksenTenantId? Id
    {
        get
        {
            var tenantOverride = Override.Value;
            if (tenantOverride != null)
            {
                return tenantOverride.TenantId;
            }

            return authContext?.Tenant?.TenantId;
        }
    }

    public bool IsHost
    {
        get { return Id == null; }
    }

    public IDisposable Change(EksenTenantId? tenantId)
    {
        var previous = Override.Value;
        Override.Value = new TenantOverride(tenantId);
        return new RestoreOnDispose(() => Override.Value = previous);
    }

    private sealed record TenantOverride(EksenTenantId? TenantId);
}

internal sealed class RestoreOnDispose(Action restore) : IDisposable
{
    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            restore();
        }
    }
}
