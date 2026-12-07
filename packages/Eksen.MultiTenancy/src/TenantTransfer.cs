using Eksen.Identity.Tenants;
using Microsoft.Extensions.DependencyInjection;

namespace Eksen.MultiTenancy;

public interface ITenantTransferScope
{
    bool IsActive { get; }

    IDisposable Begin();
}

internal sealed class TenantTransferScope : ITenantTransferScope
{
    private static readonly AsyncLocal<bool> Active = new();

    public bool IsActive
    {
        get { return Active.Value; }
    }

    public IDisposable Begin()
    {
        var previous = Active.Value;
        Active.Value = true;
        return new RestoreOnDispose(() => Active.Value = previous);
    }
}

public interface ITenantTransferContributor<in TRootId>
{
    Task TransferAsync(
        TRootId rootId,
        EksenTenantId targetTenantId,
        CancellationToken cancellationToken = default);
}

public interface ITenantTransferService
{
    Task MoveAsync<TRootId>(
        TRootId rootId,
        EksenTenantId targetTenantId,
        CancellationToken cancellationToken = default);
}

internal sealed class TenantTransferService(
    IServiceProvider serviceProvider,
    ITenantTransferScope transferScope,
    ITenantFilter tenantFilter
) : ITenantTransferService
{
    public async Task MoveAsync<TRootId>(
        TRootId rootId,
        EksenTenantId targetTenantId,
        CancellationToken cancellationToken = default)
    {
        var contributors = serviceProvider.GetServices<ITenantTransferContributor<TRootId>>().ToList();
        if (contributors.Count == 0)
        {
            throw MultiTenancyErrors.TransferContributorMissing.Raise(typeof(TRootId).Name);
        }

        using var scope = transferScope.Begin();
        using var filter = tenantFilter.Disable();

        foreach (var contributor in contributors)
        {
            await contributor.TransferAsync(rootId, targetTenantId, cancellationToken);
        }
    }
}
