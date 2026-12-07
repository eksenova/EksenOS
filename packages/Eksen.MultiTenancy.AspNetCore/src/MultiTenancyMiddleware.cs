using Eksen.Identity;
using Eksen.Identity.Tenants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Eksen.MultiTenancy.AspNetCore;

public sealed class EksenMultiTenancyAspNetCoreOptions
{
    public string? HostTenantHeaderName { get; set; }

    public Func<HttpContext, Task<bool>>? CanUseHostTenantHeader { get; set; }
}

internal sealed class MultiTenancyMiddleware(
    RequestDelegate next,
    IOptions<EksenMultiTenancyAspNetCoreOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var tenantId = await ResolveHeaderTenantAsync(context);
        if (tenantId == null)
        {
            await next(context);
            return;
        }

        var currentTenant = context.RequestServices.GetRequiredService<ICurrentTenant>();
        using (currentTenant.Change(tenantId))
        {
            await next(context);
        }
    }

    private async Task<EksenTenantId?> ResolveHeaderTenantAsync(HttpContext context)
    {
        var headerName = options.Value.HostTenantHeaderName;
        if (string.IsNullOrWhiteSpace(headerName)
            || !context.Request.Headers.TryGetValue(headerName, out var values))
        {
            return null;
        }

        var authContext = context.RequestServices.GetService<IAuthContext>();
        if (authContext is not { IsAuthenticated: true, IsHost: true })
        {
            return null;
        }

        var authorize = options.Value.CanUseHostTenantHeader;
        if (authorize == null || !await authorize(context))
        {
            return null;
        }

        return System.Ulid.TryParse(values.ToString(), out var ulid)
            ? new EksenTenantId(ulid)
            : null;
    }
}

public static class MultiTenancyApplicationBuilderExtensions
{
    public static IApplicationBuilder UseEksenMultiTenancy(this IApplicationBuilder app)
    {
        return app.UseMiddleware<MultiTenancyMiddleware>();
    }
}
