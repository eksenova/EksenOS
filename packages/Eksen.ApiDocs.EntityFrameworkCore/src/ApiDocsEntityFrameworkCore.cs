using Eksen.ApiDocs;
using Eksen.EntityFrameworkCore;
using Eksen.Identity.Tenants;
using Eksen.ValueObjects.Hashing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Eksen.ApiDocs.EntityFrameworkCore;

public sealed class ApiDocProfileEntityTypeConfiguration : IEntityTypeConfiguration<ApiDocProfile>
{
    public void Configure(EntityTypeBuilder<ApiDocProfile> builder)
    {
        builder.ToTable("ApiDocProfiles");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value.ToString(), value => ApiDocProfileId.Parse(value))
            .HasMaxLength(ApiDocProfileId.Length)
            .ValueGeneratedNever();
        builder.Property(x => x.Name)
            .HasConversion(x => x.Value, x => ApiDocProfileName.Parse(x, null))
            .HasMaxLength(ApiDocProfileName.MaxLength)
            .IsRequired();
        builder.Property(x => x.Slug)
            .HasConversion(x => x.Value, x => ApiDocProfileSlug.Parse(x, null))
            .HasMaxLength(ApiDocProfileSlug.MaxLength)
            .IsRequired();
        builder.Property(x => x.Description)
            .HasConversion(x => x != null ? x.Value : null, x => x != null ? ApiDocText.Parse(x, null) : null)
            .HasMaxLength(ApiDocText.MaxLength);
        builder.Property(x => x.AccessType)
            .HasConversion(x => x.Code, x => ApiDocAccessType.Parse(x))
            .HasMaxLength(ApiDocAccessType.MaxLength)
            .IsRequired();
        builder.Property(x => x.PasswordHash)
            .HasConversion(x => x != null ? x.Value : null, x => x != null ? PasswordHash.Parse(x, null) : null)
            .HasMaxLength(PasswordHash.MaxLength);
        builder.Property(x => x.ClientId)
            .HasConversion(x => x != null ? x.Value : null, x => x != null ? ApiDocClientId.Parse(x, null) : null)
            .HasMaxLength(ApiDocClientId.MaxLength);
        builder.Property(x => x.Inheritance)
            .HasConversion(x => x.Code, x => ApiDocInheritance.Parse(x))
            .HasMaxLength(ApiDocInheritance.MaxLength)
            .IsRequired();
        builder.Property(x => x.ParentProfileId)
            .HasConversion(x => x != null ? x.Value.ToString() : null, x => x != null ? ApiDocProfileId.Parse(x) : null)
            .HasMaxLength(ApiDocProfileId.Length);
        builder.Property(x => x.Endpoints)
            .HasConversion(
                x => string.Join('\n', x.Select(key => key.Value)),
                x => x.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(key => ApiDocEndpointKey.Parse(key, null)).ToList(),
                ListComparer<ApiDocEndpointKey>())
            .IsRequired();
        builder.Property(x => x.TenantIds)
            .HasConversion(
                x => string.Join('\n', x.Select(id => id.Value.ToString())),
                x => x.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(id => EksenTenantId.Parse(id)).ToList(),
                ListComparer<EksenTenantId>())
            .IsRequired();
        builder.HasIndex(x => x.Slug).IsUnique().HasFilter("[IsDeleted] = 0");
    }

    internal static ValueComparer<List<T>> ListComparer<T>()
    {
        return new ValueComparer<List<T>>(
            (left, right) => left != null && right != null && left.SequenceEqual(right),
            list => list.Aggregate(0, (hash, item) => HashCode.Combine(hash, item)),
            list => list.ToList());
    }
}

public sealed class ApiDocSectionEntityTypeConfiguration : IEntityTypeConfiguration<ApiDocSection>
{
    public void Configure(EntityTypeBuilder<ApiDocSection> builder)
    {
        builder.ToTable("ApiDocSections");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id)
            .HasConversion(id => id.Value.ToString(), value => ApiDocSectionId.Parse(value))
            .HasMaxLength(ApiDocSectionId.Length)
            .ValueGeneratedNever();
        builder.Property(x => x.ProfileId)
            .HasConversion(x => x != null ? x.Value.ToString() : null, x => x != null ? ApiDocProfileId.Parse(x) : null)
            .HasMaxLength(ApiDocProfileId.Length);
        builder.Property(x => x.Title)
            .HasConversion(x => x.Value, x => ApiDocSectionTitle.Parse(x, null))
            .HasMaxLength(ApiDocSectionTitle.MaxLength)
            .IsRequired();
        builder.Property(x => x.Content)
            .HasConversion(x => x.Value, x => ApiDocMarkdown.Parse(x, null))
            .IsRequired();
        builder.HasIndex(x => new { x.ProfileId, x.Order });
    }
}

public class EfCoreApiDocProfileRepository<TDbContext>(TDbContext dbContext)
    : EfCoreIdRepository<TDbContext, ApiDocProfile, ApiDocProfileId, System.Ulid>(dbContext), IApiDocProfileRepository
    where TDbContext : EksenDbContext;

public class EfCoreApiDocSectionRepository<TDbContext>(TDbContext dbContext)
    : EfCoreIdRepository<TDbContext, ApiDocSection, ApiDocSectionId, System.Ulid>(dbContext), IApiDocSectionRepository
    where TDbContext : EksenDbContext;

public static class ApiDocsModelBuilderExtensions
{
    public static ModelBuilder ApplyEksenApiDocsConfigurations(this ModelBuilder builder)
    {
        builder.ApplyConfiguration(new ApiDocProfileEntityTypeConfiguration());
        builder.ApplyConfiguration(new ApiDocSectionEntityTypeConfiguration());
        return builder;
    }
}
