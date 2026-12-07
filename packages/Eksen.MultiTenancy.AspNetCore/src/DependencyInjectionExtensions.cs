using Eksen.MultiTenancy.AspNetCore;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class MultiTenancyAspNetCoreDependencyInjectionExtensions
{
    public static IEksenMultiTenancyBuilder AddAspNetCoreSupport(
        this IEksenMultiTenancyBuilder builder,
        Action<EksenMultiTenancyAspNetCoreOptions>? configureOptions = null)
    {
        var optionsBuilder = builder.Services.AddOptions<EksenMultiTenancyAspNetCoreOptions>();
        if (configureOptions != null)
        {
            optionsBuilder.Configure(configureOptions);
        }

        return builder;
    }
}
