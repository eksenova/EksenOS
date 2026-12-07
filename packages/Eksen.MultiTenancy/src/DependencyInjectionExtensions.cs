using Eksen.MultiTenancy;
using Microsoft.Extensions.DependencyInjection.Extensions;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public static class DependencyInjectionExtensions
{
    public static IEksenBuilder AddMultiTenancy(
        this IEksenBuilder builder,
        Action<IEksenMultiTenancyBuilder>? configureAction = null)
    {
        var services = builder.Services;

        services.TryAddScoped<ICurrentTenant, CurrentTenant>();
        services.TryAddSingleton<ITenantFilter, TenantFilter>();
        services.TryAddSingleton<ITenantTransferScope, TenantTransferScope>();
        services.TryAddScoped<ITenantTransferService, TenantTransferService>();

        if (configureAction != null)
        {
            configureAction(new EksenMultiTenancyBuilder(builder));
        }

        return builder;
    }
}

public interface IEksenMultiTenancyBuilder
{
    IEksenBuilder EksenBuilder { get; }
}

public sealed class EksenMultiTenancyBuilder(IEksenBuilder eksenBuilder) : IEksenMultiTenancyBuilder
{
    public IEksenBuilder EksenBuilder { get; } = eksenBuilder;
}

public static class EksenMultiTenancyBuilderExtensions
{
    extension(IEksenMultiTenancyBuilder builder)
    {
        public IServiceCollection Services
        {
            get { return builder.EksenBuilder.Services; }
        }

        public IEksenMultiTenancyBuilder AddTransferContributor<TContributor, TRootId>()
            where TContributor : class, ITenantTransferContributor<TRootId>
        {
            builder.Services.AddScoped<ITenantTransferContributor<TRootId>, TContributor>();
            return builder;
        }
    }
}
