using Eksen.ErrorHandling;
using Eksen.Identity.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Eksen.MultiTenancy.Tests;

public sealed class MultiTenancyTests : IAsyncLifetime
{
    private static readonly EksenTenantId TenantA = new(System.Ulid.NewUlid());
    private static readonly EksenTenantId TenantB = new(System.Ulid.NewUlid());

    private MultiTenancyFixture _fixture = null!;

    public async ValueTask InitializeAsync()
    {
        _fixture = new MultiTenancyFixture();

        using var scope = _fixture.ServiceProvider.CreateScope();
        var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        using (currentTenant.Change(TenantA))
        {
            dbContext.Invoices.Add(new Invoice(Guid.NewGuid(), "A-1"));
            dbContext.Invoices.Add(new Invoice(Guid.NewGuid(), "A-2"));
            dbContext.Templates.Add(new Template(Guid.NewGuid(), "A-template", null));
            await dbContext.SaveChangesAsync();
        }

        using (currentTenant.Change(TenantB))
        {
            dbContext.Invoices.Add(new Invoice(Guid.NewGuid(), "B-1"));
            await dbContext.SaveChangesAsync();
        }

        dbContext.Templates.Add(new Template(Guid.NewGuid(), "host-template", null));
        await dbContext.SaveChangesAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _fixture.DisposeAsync();
    }

    [Fact]
    public async Task Tenant_Sees_Only_Its_Own_Rows()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        using (currentTenant.Change(TenantA))
        {
            var numbers = await dbContext.Invoices.Select(x => x.Number).OrderBy(x => x).ToListAsync(TestContext.Current.CancellationToken);
            Assert.Equal(["A-1", "A-2"], numbers);

            var templates = await dbContext.Templates.Select(x => x.Name).ToListAsync(TestContext.Current.CancellationToken);
            Assert.Equal(["A-template"], templates);
        }
    }

    [Fact]
    public async Task Host_Sees_All_Rows()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        Assert.Equal(3, await dbContext.Invoices.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(2, await dbContext.Templates.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Disabled_Filter_Shows_All_Rows_To_A_Tenant()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
        var tenantFilter = scope.ServiceProvider.GetRequiredService<ITenantFilter>();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        using (currentTenant.Change(TenantB))
        using (tenantFilter.Disable())
        {
            Assert.Equal(3, await dbContext.Invoices.CountAsync(TestContext.Current.CancellationToken));
        }

        Assert.True(tenantFilter.IsEnabled);
    }

    [Fact]
    public async Task Insert_Stamps_Current_Tenant()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        var invoice = new Invoice(Guid.NewGuid(), "B-2");
        using (currentTenant.Change(TenantB))
        {
            dbContext.Invoices.Add(invoice);
            await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(TenantB, invoice.TenantId);
    }

    [Fact]
    public async Task Insert_Without_Tenant_Fails_For_Must_Have_Tenant_Entities()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();

        dbContext.Invoices.Add(new Invoice(Guid.NewGuid(), "orphan"));

        var exception = await Assert.ThrowsAsync<EksenException>(() => dbContext.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(MultiTenancyErrors.TenantRequired.Code, exception.Descriptor.Code);
    }

    [Fact]
    public async Task Changing_Tenant_Requires_A_Transfer_Scope()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>();
        var transferScope = scope.ServiceProvider.GetRequiredService<ITenantTransferScope>();

        var invoice = await dbContext.Invoices.SingleAsync(x => x.Number == "B-1", TestContext.Current.CancellationToken);
        invoice.MoveTo(TenantA);

        var exception = await Assert.ThrowsAsync<EksenException>(() => dbContext.SaveChangesAsync(TestContext.Current.CancellationToken));
        Assert.Equal(MultiTenancyErrors.TenantChangeNotAllowed.Code, exception.Descriptor.Code);

        using (transferScope.Begin())
        {
            await dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(TenantA, invoice.TenantId);
    }

    [Fact]
    public void Change_Restores_The_Previous_Tenant()
    {
        using var scope = _fixture.ServiceProvider.CreateScope();
        var currentTenant = scope.ServiceProvider.GetRequiredService<ICurrentTenant>();

        Assert.True(currentTenant.IsHost);
        using (currentTenant.Change(TenantA))
        {
            using (currentTenant.Change(TenantB))
            {
                Assert.Equal(TenantB, currentTenant.Id);
            }

            Assert.Equal(TenantA, currentTenant.Id);
        }

        Assert.Null(currentTenant.Id);
    }
}
