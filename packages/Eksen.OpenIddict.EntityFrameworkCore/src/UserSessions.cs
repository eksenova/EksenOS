using Eksen.EntityFrameworkCore;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.OpenIddict.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Eksen.OpenIddict.EntityFrameworkCore;

public sealed class EksenUserSessionEntityTypeConfiguration : IEntityTypeConfiguration<EksenUserSession>
{
    public void Configure(EntityTypeBuilder<EksenUserSession> builder)
    {
        builder.ToTable("UserSessions");

        builder.Property(x => x.Id)
            .HasConversion(v => v.Value.ToString(), v => EksenUserSessionId.Parse(v))
            .HasMaxLength(EksenUserSessionId.Length)
            .ValueGeneratedNever();

        builder.Property(x => x.UserId)
            .HasConversion(v => v.Value.ToString(), v => EksenUserId.Parse(v))
            .HasMaxLength(EksenUserId.Length)
            .IsRequired();

        builder.Property(x => x.TenantId)
            .HasConversion(v => v != null ? v.Value.ToString() : null, v => v != null ? EksenTenantId.Parse(v) : null)
            .HasMaxLength(EksenTenantId.Length);

        builder.Property(x => x.ClientId).HasMaxLength(UserSessionLimits.ClientIdMaxLength).IsRequired();
        builder.Property(x => x.GrantType).HasMaxLength(UserSessionLimits.GrantTypeMaxLength).IsRequired();
        builder.Property(x => x.AuthorizationId).HasMaxLength(UserSessionLimits.AuthorizationIdMaxLength);
        builder.Property(x => x.IpAddress).HasMaxLength(UserSessionLimits.IpAddressMaxLength);
        builder.Property(x => x.UserAgent).HasMaxLength(UserSessionLimits.UserAgentMaxLength);
        builder.Property(x => x.Properties).HasMaxLength(UserSessionLimits.PropertiesMaxLength);

        builder.Property(x => x.EndReason)
            .HasConversion(v => v != null ? v.Code : null, v => v != null ? SessionEndReason.Parse(v) : null)
            .HasMaxLength(64);

        builder.Ignore(x => x.IsActive);

        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.UserId, x.EndTime });
        builder.HasIndex(x => x.AuthorizationId);
    }
}

public class EfCoreUserSessionRepository<TDbContext>(TDbContext dbContext)
    : EfCoreIdRepository<TDbContext, EksenUserSession, EksenUserSessionId, System.Ulid>(dbContext),
        IEksenUserSessionRepository
    where TDbContext : EksenDbContext
{
    public Task<EksenUserSession?> FindByAuthorizationIdAsync(string authorizationId, CancellationToken cancellationToken = default)
    {
        return GetQueryable().FirstOrDefaultAsync(x => x.AuthorizationId == authorizationId, cancellationToken);
    }

    public async Task<IReadOnlyList<EksenUserSession>> GetActiveByUserAsync(EksenUserId userId, CancellationToken cancellationToken = default)
    {
        return await GetQueryable().Where(x => x.UserId == userId && x.EndTime == null).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<EksenUserSession>> GetRecentByUserAsync(EksenUserId userId, int count, CancellationToken cancellationToken = default)
    {
        return await GetQueryable()
            .AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.EndTime == null)
            .ThenByDescending(x => x.LastActivityTime)
            .Take(count)
            .ToListAsync(cancellationToken);
    }
}
