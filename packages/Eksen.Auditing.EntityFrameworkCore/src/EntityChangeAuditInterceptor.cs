using System.Globalization;
using System.Reflection;
using Eksen.Auditing.Entities;
using Eksen.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace Eksen.Auditing.EntityFrameworkCore;

public sealed class EntityChangeAuditInterceptor(
    IOptions<EksenAuditingOptions> options
) : SaveChangesInterceptor, IEksenScopedInterceptor
{
    private const int ValueMaxLength = 2000;

    private static readonly HashSet<string> SensitiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash",
        "SecurityStamp",
        "ConcurrencyStamp",
        "CodeHash"
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Capture(DbContext? context)
    {
        var scope = AuditActivity.Current;
        if (context == null || scope == null || !options.Value.IsEnabled || !options.Value.LogEntityChanges)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted) || !IsAudited(entry))
            {
                continue;
            }

            var changeType = entry.State switch
            {
                EntityState.Added => EntityChangeType.Created,
                EntityState.Deleted => EntityChangeType.Deleted,
                _ => EntityChangeType.Updated
            };

            if (changeType == EntityChangeType.Updated && IsSoftDelete(entry))
            {
                changeType = EntityChangeType.Deleted;
            }

            var change = new AuditLogEntityChange(scope.AuditLog.Id, changeType, entry.Metadata.ClrType.FullName ?? entry.Metadata.Name, KeyOf(entry));
            foreach (var property in entry.Properties)
            {
                if (!IsAuditedProperty(property))
                {
                    continue;
                }

                var original = changeType == EntityChangeType.Created ? null : Format(property, property.OriginalValue);
                var current = changeType == EntityChangeType.Deleted ? null : Format(property, property.CurrentValue);
                if (changeType == EntityChangeType.Updated && (!property.IsModified || original == current))
                {
                    continue;
                }

                if (original == null && current == null)
                {
                    continue;
                }

                change.AddPropertyChange(new AuditLogPropertyChange(
                    change.Id,
                    property.Metadata.Name,
                    property.Metadata.ClrType.FullName,
                    original,
                    current));
            }

            if (changeType != EntityChangeType.Updated || change.PropertyChanges.Count > 0)
            {
                scope.AddEntityChange(change);
            }
        }
    }

    private bool IsAudited(EntityEntry entry)
    {
        var type = entry.Metadata.ClrType;
        if (type.Namespace?.StartsWith("Eksen.Auditing", StringComparison.Ordinal) == true
            || type.Namespace?.StartsWith("OpenIddict", StringComparison.Ordinal) == true
            || type.GetCustomAttribute<ExcludeFromAuditLogsAttribute>() != null)
        {
            return false;
        }

        return !options.Value.IgnoredEntityTypes.Contains(type);
    }

    private bool IsAuditedProperty(PropertyEntry property)
    {
        var metadata = property.Metadata;
        if (metadata.IsShadowProperty() && !metadata.IsForeignKey())
        {
            return false;
        }

        if (metadata.ClrType == typeof(byte[]) || SensitiveNames.Contains(metadata.Name))
        {
            return false;
        }

        return !options.Value.IgnoredPropertyNames.Contains(metadata.Name);
    }

    private static bool IsSoftDelete(EntityEntry entry)
    {
        var property = entry.Properties.FirstOrDefault(x => x.Metadata.Name == "IsDeleted");
        return property is { IsModified: true, CurrentValue: true, OriginalValue: false };
    }

    private static string? KeyOf(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        if (key == null)
        {
            return null;
        }

        return string.Join(",", key.Properties.Select(property => Format(entry.Property(property.Name), entry.Property(property.Name).CurrentValue)));
    }

    private static string? Format(PropertyEntry property, object? value)
    {
        if (value == null)
        {
            return null;
        }

        var converter = property.Metadata.GetValueConverter();
        var provider = converter != null ? converter.ConvertToProvider(value) : value;
        var text = provider switch
        {
            null => null,
            DateTime time => time.ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => provider.ToString()
        };

        if (text == null)
        {
            return null;
        }

        return text.Length <= ValueMaxLength ? text : text[..ValueMaxLength];
    }
}
