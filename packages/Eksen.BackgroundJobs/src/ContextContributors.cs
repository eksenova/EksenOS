using System.Globalization;
using Eksen.Identity.Tenants;
using Eksen.MultiTenancy;

namespace Eksen.BackgroundJobs;

internal sealed class CultureContextContributor : IBackgroundJobContextContributor
{
    private const string CultureKey = "culture";
    private const string UiCultureKey = "ui-culture";

    public void Capture(IDictionary<string, string> context)
    {
        context[CultureKey] = CultureInfo.CurrentCulture.Name;
        context[UiCultureKey] = CultureInfo.CurrentUICulture.Name;
    }

    public IDisposable Restore(IReadOnlyDictionary<string, string> context)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;

        if (context.TryGetValue(CultureKey, out var culture))
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        }

        if (context.TryGetValue(UiCultureKey, out var uiCulture))
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        }

        return new DelegateDisposable(() =>
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        });
    }
}

internal sealed class TenantContextContributor(ICurrentTenant? currentTenant = null) : IBackgroundJobContextContributor
{
    private const string TenantKey = "tenant-id";

    public void Capture(IDictionary<string, string> context)
    {
        if (currentTenant?.Id != null)
        {
            context[TenantKey] = currentTenant.Id.Value.ToString();
        }
    }

    public IDisposable Restore(IReadOnlyDictionary<string, string> context)
    {
        if (currentTenant == null)
        {
            return new DelegateDisposable(() => { });
        }

        EksenTenantId? tenantId = null;
        if (context.TryGetValue(TenantKey, out var value) && System.Ulid.TryParse(value, out var ulid))
        {
            tenantId = new EksenTenantId(ulid);
        }

        return currentTenant.Change(tenantId);
    }
}

internal sealed class DelegateDisposable(Action dispose) : IDisposable
{
    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            dispose();
        }
    }
}
