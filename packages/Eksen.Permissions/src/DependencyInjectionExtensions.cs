using System.Diagnostics.Metrics;
using Eksen.Identity.Roles;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.Permissions;
using Eksen.Permissions.Caching;
using Eksen.Telemetry;
using Eksen.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

#pragma warning disable IDE0130

// ReSharper disable once CheckNamespace
namespace Microsoft.Extensions.DependencyInjection;

public static class DependencyInjectionExtensions
{
    public static IEksenBuilder AddPermissions<TUser, TRole, TTenant>(
        this IEksenBuilder builder,
        Action<IEksenPermissionBuilder>? configureAction = null)
        where TUser : class, IEksenUser<TTenant>
        where TRole : class, IEksenRole<TTenant>
        where TTenant : class, IEksenTenant
    {
        builder.AddValueObjects(valueObjectsBuilder =>
        {
            valueObjectsBuilder.Configure(options =>
            {
                options.AddAssembly(typeof(IPermissionChecker).Assembly);
            });
        });

        var services = builder.Services;

        services.AddMetrics();
        services.TryAddSingleton(provider => PermissionsTelemetry.For(provider.GetService<IMeterFactory>()));
        services.TryAddScoped(provider => new Lazy<IPermissionStore>(provider.GetRequiredService<IPermissionStore>));
        services.TryAddScoped<IPermissionCache, DistributedPermissionCache>();
        services.TryAddScoped<IPermissionStore, PermissionStore<TUser, TRole, TTenant>>();
        services.TryAddSingleton<IPermissionScopeLimiter>(UnrestrictedPermissionScopeLimiter.Instance);
        services.TryAddScoped<IPermissionChecker>(provider => new PermissionChecker<TUser, TTenant>(
            provider.GetRequiredService<IPermissionCache>(),
            provider.GetRequiredService<IEksenUserRepository<TUser, TTenant>>(),
            provider.GetRequiredService<IOptions<EksenPermissionOptions>>(),
            provider.GetRequiredService<IAuthContext>(),
            provider.GetService<IMeterFactory>(),
            provider.GetRequiredService<IPermissionScopeLimiter>()));
        services.AddEksenTelemetrySource(EksenTelemetry.Permissions);
        services.AddEksenTelemetryMeter(EksenTelemetry.Permissions);

        if (configureAction != null)
        {
            var permissionBuilder = new EksenPermissionBuilder(builder);
            configureAction(permissionBuilder);
        }

        return builder;
    }
}

public interface IEksenPermissionBuilder
{
    IEksenBuilder EksenBuilder { get; }

    IEksenPermissionBuilder Configure(Action<EksenPermissionOptions> configureOptions);
}

public class EksenPermissionBuilder(IEksenBuilder eksenBuilder)
    : IEksenPermissionBuilder
{
    public IEksenBuilder EksenBuilder { get; } = eksenBuilder;

    public IEksenPermissionBuilder Configure(Action<EksenPermissionOptions> configureOptions)
    {
        this.Services.Configure(configureOptions);
        return this;
    }
}

public static class EksenPermissionBuilderExtensions
{
    extension(IEksenPermissionBuilder builder)
    {
        public IServiceCollection Services
        {
            get { return builder.EksenBuilder.Services; }
        }

        public IEksenPermissionBuilder AddRolePolicies<TUser, TRole, TTenant>(Action<Eksen.Permissions.Policies.EksenPolicyOptions> configure)
            where TUser : class, IEksenUser<TTenant>
            where TRole : class, IEksenRole<TTenant>
            where TTenant : class, IEksenTenant
        {
            builder.Services.Configure(configure);
            builder.Services.TryAddScoped<Eksen.Permissions.Policies.IRolePolicyManager, Eksen.Permissions.Policies.RolePolicyManager<TUser, TRole, TTenant>>();
            builder.Services.TryAddScoped<Eksen.Permissions.Policies.IPolicyContext, Eksen.Permissions.Policies.PolicyContext>();
            return builder;
        }
    }
}