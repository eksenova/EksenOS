using Eksen.ErrorHandling;
using Eksen.Identity.Tenants;
using Microsoft.Extensions.DependencyInjection;

namespace Eksen.MultiTenancy.Tests;

public sealed class TenantTransferServiceTests
{
    private sealed record SiteId(Guid Value);

    private sealed class RecordingContributor(ITenantTransferScope transferScope, ITenantFilter tenantFilter)
        : ITenantTransferContributor<SiteId>
    {
        public List<(SiteId SiteId, EksenTenantId Target, bool ScopeActive, bool FilterEnabled)> Calls { get; } = [];

        public Task TransferAsync(SiteId rootId, EksenTenantId targetTenantId, CancellationToken cancellationToken = default)
        {
            Calls.Add((rootId, targetTenantId, transferScope.IsActive, tenantFilter.IsEnabled));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Runs_Contributors_Inside_A_Transfer_Scope_With_The_Filter_Disabled()
    {
        var services = new ServiceCollection();
        services.AddEksen(eksen => eksen.AddMultiTenancy(multiTenancy =>
            multiTenancy.AddTransferContributor<RecordingContributor, SiteId>()));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var siteId = new SiteId(Guid.NewGuid());
        var target = new EksenTenantId(System.Ulid.NewUlid());

        await scope.ServiceProvider.GetRequiredService<ITenantTransferService>()
            .MoveAsync(siteId, target, TestContext.Current.CancellationToken);

        var contributor = (RecordingContributor)scope.ServiceProvider.GetRequiredService<ITenantTransferContributor<SiteId>>();
        var call = Assert.Single(contributor.Calls);
        Assert.Equal(siteId, call.SiteId);
        Assert.Equal(target, call.Target);
        Assert.True(call.ScopeActive);
        Assert.False(call.FilterEnabled);
        Assert.False(scope.ServiceProvider.GetRequiredService<ITenantTransferScope>().IsActive);
    }

    [Fact]
    public async Task Fails_When_No_Contributor_Is_Registered()
    {
        var services = new ServiceCollection();
        services.AddEksen(eksen => eksen.AddMultiTenancy());
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var exception = await Assert.ThrowsAsync<EksenException>(() => scope.ServiceProvider
            .GetRequiredService<ITenantTransferService>()
            .MoveAsync(new SiteId(Guid.NewGuid()), new EksenTenantId(System.Ulid.NewUlid()), TestContext.Current.CancellationToken));

        Assert.Equal(MultiTenancyErrors.TransferContributorMissing.Code, exception.Descriptor.Code);
    }
}
