using Eksen.Auditing.Entities;
using Eksen.Auditing.Repositories;
using Eksen.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Eksen.Auditing.EntityFrameworkCore;

public class EfCoreAuditLogRepository<TDbContext>(TDbContext dbContext)
    : EfCoreIdRepository<TDbContext, AuditLog, AuditLogId, System.Ulid, AuditLogFilterParameters>(dbContext),
        IAuditLogRepository
    where TDbContext : EksenDbContext
{
    protected override IQueryable<AuditLog> ApplyQueryFilters(
        IQueryable<AuditLog> queryable,
        AuditLogFilterParameters? filterParameters = null)
    {
        queryable = base.ApplyQueryFilters(queryable, filterParameters);

        if (filterParameters == null)
            return queryable;

        if (filterParameters.UserId != null)
            queryable = queryable.Where(x => x.UserId == filterParameters.UserId);

        if (filterParameters.TenantId != null)
            queryable = queryable.Where(x => x.TenantId == filterParameters.TenantId);

        if (filterParameters.FromTime != null)
            queryable = queryable.Where(x => x.LogTime >= filterParameters.FromTime);

        if (filterParameters.ToTime != null)
            queryable = queryable.Where(x => x.LogTime <= filterParameters.ToTime);

        if (!string.IsNullOrWhiteSpace(filterParameters.CorrelationId))
            queryable = queryable.Where(x => x.CorrelationId == filterParameters.CorrelationId);

        if (!string.IsNullOrWhiteSpace(filterParameters.ActivityType))
        {
            var activityType = filterParameters.ActivityType.Trim();
            queryable = activityType.EndsWith('.')
                ? queryable.Where(x => x.ActivityType != null && x.ActivityType.StartsWith(activityType))
                : queryable.Where(x => x.ActivityType == activityType);
        }

        if (filterParameters.IsActivity != null)
        {
            queryable = filterParameters.IsActivity.Value
                ? queryable.Where(x => x.ActivityType != null)
                : queryable.Where(x => x.ActivityType == null);
        }

        if (filterParameters.HasException != null)
        {
            queryable = filterParameters.HasException.Value
                ? queryable.Where(x => x.ExceptionMessage != null || (x.HttpRequest != null && x.HttpRequest.StatusCode >= 500))
                : queryable.Where(x => x.ExceptionMessage == null && (x.HttpRequest == null || x.HttpRequest.StatusCode == null || x.HttpRequest.StatusCode < 500));
        }

        if (!string.IsNullOrWhiteSpace(filterParameters.SearchFilter))
        {
            var search = filterParameters.SearchFilter.Trim();
            queryable = queryable.Where(x =>
                (x.ActivityDescription != null && x.ActivityDescription.Contains(search))
                || (x.UserName != null && x.UserName.Contains(search))
                || (x.TenantName != null && x.TenantName.Contains(search))
                || (x.HttpRequest != null && x.HttpRequest.Path.Contains(search)));
        }

        return queryable;
    }

    protected override IQueryable<AuditLog> ApplyDefaultSorting(IQueryable<AuditLog> queryable)
    {
        return queryable.OrderByDescending(x => x.LogTime).ThenByDescending(x => x.Id);
    }

    protected override IQueryable<AuditLog> ApplyDefaultIncludes(IQueryable<AuditLog> queryable)
    {
        return queryable
            .Include(x => x.HttpRequest)
            .Include(x => x.Actions)
            .Include(x => x.EntityChanges)
            .ThenInclude(x => x.PropertyChanges);
    }
}
