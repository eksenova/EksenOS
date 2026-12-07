using Eksen.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Eksen.EntityFrameworkCore;

public sealed class AutoPropertiesSaveChangesInterceptor(TimeProvider? timeProvider = null) : ISaveChangesInterceptor
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        var entries = eventData.Context?.ChangeTracker.Entries() ?? [];
        SaveChanges(entries);
        return result;
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        var entries = eventData.Context?.ChangeTracker.Entries() ?? [];
        SaveChanges(entries);
        return result;
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData) { }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var entries = eventData.Context?.ChangeTracker.Entries() ?? [];
        SaveChanges(entries);
        return ValueTask.FromResult(result);
    }

    public ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        var entries = eventData.Context?.ChangeTracker.Entries() ?? [];
        SaveChanges(entries);

        return ValueTask.FromResult(result);
    }

    public Task SaveChangesFailedAsync(
        DbContextErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }

    private void SaveChanges(IEnumerable<EntityEntry> entries)
    {
        foreach (var entry in entries)
        {
            var entityType = entry.Entity.GetType();

            switch (entry.State)
            {
                case EntityState.Deleted:
                {
                    if (entityType.IsAssignableTo(typeof(ISoftDelete)))
                    {
                        entry.State = EntityState.Modified;

                        foreach (var reference in entry.References)
                        {
                            if (reference.TargetEntry != null)
                            {
                                reference.TargetEntry.State = EntityState.Modified;
                            }
                        }

                        SetPropertyValue(entityType, "IsDeleted", entry.Entity, true);
                    }

                    break;
                }

                case EntityState.Modified:
                {
                    if (entityType.IsAssignableTo(typeof(IHasModificationTime))
                        && (((IHasModificationTime)entry.Entity).LastModificationTime == null
                            || !entry.Property(nameof(IHasModificationTime.LastModificationTime)).IsModified))
                    {
                        SetPropertyValue(entityType, "LastModificationTime", entry.Entity, _timeProvider.GetUtcNow().UtcDateTime);
                    }

                    break;
                }

                case EntityState.Added:
                {
                    if (entityType.IsAssignableTo(typeof(IHasCreationTime)) && ((IHasCreationTime)entry.Entity).CreationTime == default)
                    {
                        SetPropertyValue(entityType, "CreationTime", entry.Entity, _timeProvider.GetUtcNow().UtcDateTime);
                    }

                    break;
                }
            }
        }
    }

    private static void SetPropertyValue(Type entityType, string name, object entity, object value)
    {
        for (var type = entityType; type != null; type = type.BaseType)
        {
            var property = type.GetProperty(
                name,
                System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.Public
                | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.DeclaredOnly);
            if (property?.GetSetMethod(nonPublic: true) != null)
            {
                property.SetValue(entity, value);
                return;
            }
        }
    }
}