using Eksen.EntityFrameworkCore;
using Eksen.Identity.Roles;
using Eksen.Identity.Tenants;
using Eksen.Permissions.Policies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Eksen.Permissions.EntityFrameworkCore;

public sealed class EksenRolePolicyEntityTypeConfiguration<TRole, TTenant> : IEntityTypeConfiguration<EksenRolePolicy<TRole, TTenant>>
    where TRole : class, IEksenRole<TTenant>
    where TTenant : class, IEksenTenant
{
    public void Configure(EntityTypeBuilder<EksenRolePolicy<TRole, TTenant>> builder)
    {
        builder.ToTable(name: "RolePolicies");

        builder.Property(x => x.Id)
            .HasConversion(v => v.Value.ToString(), v => EksenRolePolicyId.Parse(v))
            .HasMaxLength(EksenRolePolicyId.Length)
            .IsRequired();

        builder.Property(x => x.PolicyCode)
            .HasMaxLength(PolicyDefinition.CodeMaxLength)
            .IsRequired();

        builder.Property(x => x.Configuration)
            .IsRequired();

        builder.HasOne(x => x.Role)
            .WithMany()
            .HasForeignKey("RoleId")
            .OnDelete(DeleteBehavior.Cascade)
            .IsRequired();

        builder.HasOne(x => x.Tenant)
            .WithMany()
            .HasForeignKey("TenantId")
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasKey(x => x.Id);

        builder.HasIndex(["RoleId", nameof(EksenRolePolicy<TRole, TTenant>.PolicyCode)])
            .IsUnique();
    }
}

public class EfCoreEksenRolePolicyRepository<TDbContext, TRole, TTenant>(TDbContext dbContext)
    : EfCoreIdRepository<TDbContext, EksenRolePolicy<TRole, TTenant>, EksenRolePolicyId, System.Ulid>(dbContext),
        IEksenRolePolicyRepository<TRole, TTenant>
    where TDbContext : EksenDbContext
    where TRole : class, IEksenRole<TTenant>
    where TTenant : class, IEksenTenant
{
    public async Task<ICollection<EksenRolePolicy<TRole, TTenant>>> GetByRoleIdsAsync(
        ICollection<EksenRoleId> roleIds,
        CancellationToken cancellationToken = default)
    {
        return await GetQueryable()
            .Include(x => x.Role)
            .Where(x => roleIds.Contains(x.Role.Id))
            .ToListAsync(cancellationToken);
    }
}
