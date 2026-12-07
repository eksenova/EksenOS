using Eksen.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Eksen.Identity.EntityFrameworkCore;

internal static class UniqueIndexFilters
{
    public static string Build<TEntity>(EntityTypeBuilder<TEntity> builder, string tenantCondition)
        where TEntity : class
    {
        if (!typeof(ISoftDelete).IsAssignableFrom(typeof(TEntity)))
        {
            return tenantCondition;
        }

        var isDeletedColumnName = builder.Metadata.FindProperty(nameof(ISoftDelete.IsDeleted))?.GetColumnName()
                                  ?? nameof(ISoftDelete.IsDeleted);
        return $"{tenantCondition} AND [{isDeletedColumnName}] = 0";
    }
}
