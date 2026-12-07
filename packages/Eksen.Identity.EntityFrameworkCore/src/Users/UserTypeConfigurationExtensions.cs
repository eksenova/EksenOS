using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.ValueObjects.Emailing;
using Eksen.ValueObjects.Hashing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Eksen.Identity.EntityFrameworkCore.Users;

public static class UserTypeConfigurationExtensions
{
    extension<TUser, TTenant>(
        EntityTypeBuilder<TUser> builder)
        where TUser : class, IEksenUser<TTenant>
        where TTenant : class, IEksenTenant
    {
        public EntityTypeBuilder<TUser> ConfigureEksenUser()
        {
            builder.Property(x => x.Id)
                .HasConversion(
                    v => v.Value.ToString(),
                    v => EksenUserId.Parse(v)
                )
                .HasMaxLength(EksenUserId.Length)
                .IsRequired();

            builder.Property(x => x.EmailAddress)
                .HasConversion(
                    v => v != null
                        ? v.Value
                        : null,
                    v => v != null
                        ? EmailAddress.Create(v)
                        : null
                )
                .HasMaxLength(EmailAddress.MaxLength);

            builder.Property(x => x.PasswordHash)
                .HasConversion(
                    v => v != null
                        ? v.Value
                        : null,
                    v => v != null
                        ? PasswordHash.Create(v)
                        : null
                )
                .HasDefaultValue(value: null)
                .HasMaxLength(PasswordHash.MaxLength);


            builder.HasKey(x => x.Id);

            builder.HasOne(x => x.Tenant)
                .WithMany()
                .HasForeignKey("TenantId")
                .OnDelete(DeleteBehavior.Restrict);

            var tableName = builder.Metadata.GetTableName();
            var tenantIdColumnName = builder.Metadata.FindNavigation(nameof(IEksenUser<>.Tenant))
                ?.ForeignKey.Properties
                .FirstOrDefault()
                ?.GetColumnName();

            builder.HasIndex([
                        "EmailAddress",
                        "TenantId"
                    ],
                    $"IX_{tableName}_EmailAddress_TenantId")
                .HasFilter(UniqueIndexFilters.Build(builder, $"{tenantIdColumnName} IS NOT NULL"))
                .IsUnique();

            builder.HasIndex(["EmailAddress"],
                    $"IX_{tableName}_EmailAddress")
                .HasFilter(UniqueIndexFilters.Build(builder, $"{tenantIdColumnName} IS NULL"))
                .IsUnique();

            return builder;
        }
    }
}