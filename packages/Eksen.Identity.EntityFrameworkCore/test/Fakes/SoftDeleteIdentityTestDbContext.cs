using Eksen.EntityFrameworkCore;
using Eksen.Identity.EntityFrameworkCore.Roles;
using Eksen.Identity.EntityFrameworkCore.Tenants;
using Eksen.Identity.EntityFrameworkCore.Users;
using Microsoft.EntityFrameworkCore;

namespace Eksen.Identity.EntityFrameworkCore.Tests.Fakes;

public class SoftDeleteIdentityTestDbContext(DbContextOptions<SoftDeleteIdentityTestDbContext> options) : EksenDbContext(options)
{
    public DbSet<TestTenant> Tenants => Set<TestTenant>();
    public DbSet<SoftDeletableTestRole> Roles => Set<SoftDeletableTestRole>();
    public DbSet<SoftDeletableTestUser> Users => Set<SoftDeletableTestUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TestTenant>(entity =>
        {
            entity.ConfigureEksenTenant();
        });

        modelBuilder.Entity<SoftDeletableTestRole>(entity =>
        {
            entity.ToTable("Roles");
            entity.ConfigureEksenRole<SoftDeletableTestRole, TestTenant>();
        });

        modelBuilder.Entity<SoftDeletableTestUser>(entity =>
        {
            entity.ToTable("Users");
            entity.ConfigureEksenUser<SoftDeletableTestUser, TestTenant>();
        });
    }
}
