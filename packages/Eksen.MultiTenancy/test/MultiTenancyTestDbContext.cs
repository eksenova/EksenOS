using Eksen.Identity.Tenants;
using Eksen.MultiTenancy.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Eksen.MultiTenancy.Tests;

public sealed class Invoice : IMustHaveTenantId
{
    private Invoice() { }

    public Invoice(Guid id, string number, EksenTenantId? tenantId = null)
    {
        Id = id;
        Number = number;
        TenantId = tenantId!;
    }

    public Guid Id { get; private set; }

    public string Number { get; private set; } = null!;

    public EksenTenantId TenantId { get; private set; } = null!;

    public void MoveTo(EksenTenantId tenantId)
    {
        TenantId = tenantId;
    }
}

public sealed class Template : IMayHaveTenantId
{
    private Template() { }

    public Template(Guid id, string name, EksenTenantId? tenantId)
    {
        Id = id;
        Name = name;
        TenantId = tenantId;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = null!;

    public EksenTenantId? TenantId { get; private set; }
}

public sealed class MultiTenancyTestDbContext(
    DbContextOptions<MultiTenancyTestDbContext> options,
    ICurrentTenant currentTenant,
    ITenantFilter tenantFilter,
    ITenantTransferScope transferScope
) : EksenMultiTenantDbContext(options, currentTenant, tenantFilter, transferScope)
{
    public DbSet<Invoice> Invoices
    {
        get { return Set<Invoice>(); }
    }

    public DbSet<Template> Templates
    {
        get { return Set<Template>(); }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Invoice>(builder =>
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.TenantId)
                .HasConversion(x => x.Value.ToString(), x => new EksenTenantId(System.Ulid.Parse(x)));
        });

        modelBuilder.Entity<Template>(builder =>
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.TenantId)
                .HasConversion(x => x!.Value.ToString(), x => new EksenTenantId(System.Ulid.Parse(x)));
        });

        ApplyEksenMultiTenancyQueryFilters(modelBuilder);
    }
}

public sealed class MultiTenancyFixture : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public MultiTenancyFixture()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddEksen(eksen => eksen.AddMultiTenancy());
        services.AddDbContext<MultiTenancyTestDbContext>(options => options.UseSqlite(_connection));

        ServiceProvider = services.BuildServiceProvider();

        using var scope = ServiceProvider.CreateScope();
        scope.ServiceProvider.GetRequiredService<MultiTenancyTestDbContext>().Database.EnsureCreated();
    }

    public ServiceProvider ServiceProvider { get; }

    public async ValueTask DisposeAsync()
    {
        await ServiceProvider.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
