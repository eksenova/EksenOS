using System.Security.Cryptography.X509Certificates;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.OpenIddict;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public interface IEksenOpenIddictBuilder
{
    IEksenBuilder EksenBuilder { get; }

    OpenIddictCoreBuilder Core { get; }
}

internal sealed class EksenOpenIddictBuilder(IEksenBuilder eksenBuilder, OpenIddictCoreBuilder core)
    : IEksenOpenIddictBuilder
{
    public IEksenBuilder EksenBuilder { get; } = eksenBuilder;

    public OpenIddictCoreBuilder Core { get; } = core;
}

public static class OpenIddictDependencyInjectionExtensions
{
    public static IEksenBuilder AddOpenIddictServer<TUser, TTenant>(
        this IEksenBuilder builder,
        Action<EksenOpenIddictOptions> configureOptions,
        Action<IEksenOpenIddictBuilder>? configureAction = null)
        where TUser : class, IEksenUser<TTenant>
        where TTenant : class, IEksenTenant
    {
        var services = builder.Services;
        var options = new EksenOpenIddictOptions();
        configureOptions(options);
        services.Configure(configureOptions);

        services.TryAddScoped<IEksenPrincipalFactory<TUser>, EksenPrincipalFactory<TUser, TTenant>>();
        services.TryAddScoped<IAccountStatusValidator, AllowAllAccountStatusValidator>();
        services.TryAddScoped<IOpenIddictClientSynchronizer, OpenIddictClientSynchronizer>();
        services.TryAddScoped<IUserTokenRevoker, UserTokenRevoker>();
        services.AddHttpContextAccessor();
        services.AddAntiforgery();
        services.RemoveAll<Eksen.Permissions.IPermissionScopeLimiter>();
        services.AddScoped<Eksen.Permissions.IPermissionScopeLimiter, OpenIddictPermissionScopeLimiter>();
        services.AddSingleton(new EksenOpenIddictEndpointRegistration(typeof(TUser), typeof(TTenant)));

        services.Configure<IdentityOptions>(identityOptions =>
        {
            identityOptions.ClaimsIdentity.UserNameClaimType = OpenIddictConstants.Claims.Name;
            identityOptions.ClaimsIdentity.UserIdClaimType = OpenIddictConstants.Claims.Subject;
            identityOptions.ClaimsIdentity.EmailClaimType = OpenIddictConstants.Claims.Email;
            identityOptions.ClaimsIdentity.RoleClaimType = OpenIddictConstants.Claims.Role;
        });

        var openIddict = services.AddOpenIddict();
        OpenIddictCoreBuilder core = null!;
        openIddict.AddCore(coreBuilder => core = coreBuilder);

        openIddict.AddServer(server =>
        {
            server.SetTokenEndpointUris(options.TokenEndpoint)
                .SetAuthorizationEndpointUris(options.AuthorizationEndpoint)
                .SetRevocationEndpointUris(options.RevocationEndpoint)
                .SetEndSessionEndpointUris(options.EndSessionEndpoint);

            if (!string.IsNullOrWhiteSpace(options.Issuer))
            {
                server.SetIssuer(new Uri(options.Issuer));
            }

            if (options.AllowPasswordFlow)
            {
                server.AllowPasswordFlow();
            }

            if (options.AllowRefreshTokenFlow)
            {
                server.AllowRefreshTokenFlow();
            }

            if (options.AllowClientCredentialsFlow)
            {
                server.AllowClientCredentialsFlow();
            }

            if (options.AllowAuthorizationCodeFlow)
            {
                server.AllowAuthorizationCodeFlow();
                server.RequireProofKeyForCodeExchange();
            }

            foreach (var grantType in options.Clients.SelectMany(client => client.CustomGrantTypes).Distinct())
            {
                server.AllowCustomFlow(grantType);
            }

            server.RegisterScopes(options.AllScopes.ToArray());
            server.SetAccessTokenLifetime(options.AccessTokenLifetime);
            server.SetRefreshTokenLifetime(options.RefreshTokenLifetime);
            server.SetRefreshTokenReuseLeeway(options.RefreshTokenReuseLeeway);
            server.DisableAccessTokenEncryption();

            if (options.UseEphemeralKeys)
            {
                server.AddEphemeralSigningKey();
                server.AddEphemeralEncryptionKey();
            }
            else if (options.UseDevelopmentCertificates)
            {
                server.AddDevelopmentSigningCertificate();
                server.AddDevelopmentEncryptionCertificate();
            }
            else
            {
                server.AddSigningCertificate(LoadCertificate(options.SigningCertificateBase64, options.SigningCertificatePassword));
                server.AddEncryptionCertificate(LoadCertificate(
                    options.EncryptionCertificateBase64 ?? options.SigningCertificateBase64,
                    options.EncryptionCertificateBase64 != null ? options.EncryptionCertificatePassword : options.SigningCertificatePassword));
            }

            server.UseAspNetCore()
                .EnableTokenEndpointPassthrough()
                .EnableAuthorizationEndpointPassthrough()
                .EnableEndSessionEndpointPassthrough()
                .DisableTransportSecurityRequirement();
        });

        openIddict.AddValidation(validation =>
        {
            validation.UseLocalServer();
            validation.UseAspNetCore();
            validation.EnableTokenEntryValidation();
        });

        services.AddAuthentication(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme)
            .AddCookie(EksenOpenIddictDefaults.LoginScheme, cookie =>
            {
                cookie.Cookie.Name = options.Login.CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = options.Login.SessionLifetime;
                cookie.SlidingExpiration = true;
                cookie.LoginPath = options.Login.Path;
            });

        configureAction?.Invoke(new EksenOpenIddictBuilder(builder, core));

        return builder;
    }

    public static IEksenOpenIddictBuilder AddUserSessions(this IEksenOpenIddictBuilder builder)
    {
        var services = builder.EksenBuilder.Services;
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<Eksen.OpenIddict.Sessions.IUserSessionManager, Eksen.OpenIddict.Sessions.UserSessionManager>();
        services.AddOpenIddict().AddServer(server => server.AddEventHandler<OpenIddict.Server.OpenIddictServerEvents.HandleRevocationRequestContext>(handler => handler
            .UseScopedHandler<Eksen.OpenIddict.Sessions.RevocationSessionHandler>()
            .SetOrder(int.MaxValue - 1000)));
        return builder;
    }

    public static IEksenOpenIddictBuilder AddUserSessionLifecycleHandler<THandler>(this IEksenOpenIddictBuilder builder)
        where THandler : class, Eksen.OpenIddict.Sessions.IUserSessionLifecycleHandler
    {
        builder.EksenBuilder.Services.AddScoped<Eksen.OpenIddict.Sessions.IUserSessionLifecycleHandler, THandler>();
        return builder;
    }

    public static IEksenOpenIddictBuilder AddGrantHandler<THandler>(this IEksenOpenIddictBuilder builder)
        where THandler : class, IEksenGrantHandler
    {
        builder.EksenBuilder.Services.AddScoped<IEksenGrantHandler, THandler>();
        return builder;
    }

    public static IEksenOpenIddictBuilder AddAccountStatusValidator<TValidator>(this IEksenOpenIddictBuilder builder)
        where TValidator : class, IAccountStatusValidator
    {
        var services = builder.EksenBuilder.Services;
        services.RemoveAll<IAccountStatusValidator>();
        services.AddScoped<IAccountStatusValidator, TValidator>();
        return builder;
    }

    public static IEndpointRouteBuilder MapEksenOpenIddictEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var registration = endpoints.ServiceProvider.GetRequiredService<EksenOpenIddictEndpointRegistration>();
        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<EksenOpenIddictOptions>>().Value;

        var endpointType = typeof(TokenEndpoint<,>).MakeGenericType(registration.UserType, registration.TenantType);
        var handle = (Func<HttpContext, Task<IResult>>)Delegate.CreateDelegate(
            typeof(Func<HttpContext, Task<IResult>>),
            endpointType.GetMethod("HandleAsync")!);

        endpoints.MapPost(options.TokenEndpoint, handle).ExcludeFromDescription().AllowAnonymous();
        endpoints.MapMethods(options.EndSessionEndpoint, [HttpMethods.Get, HttpMethods.Post], (Func<HttpContext, Task<IResult>>)EndSessionEndpoint.HandleAsync)
            .ExcludeFromDescription()
            .AllowAnonymous();

        if (options.AllowAuthorizationCodeFlow)
        {
            endpoints.MapMethods(
                    options.AuthorizationEndpoint,
                    [HttpMethods.Get, HttpMethods.Post],
                    Bind(typeof(AuthorizeEndpoint<,>), registration, "HandleAsync"))
                .ExcludeFromDescription()
                .AllowAnonymous();
            endpoints.MapGet(options.Login.Path, BindSync(typeof(LoginEndpoint<,>), registration, "Show"))
                .ExcludeFromDescription()
                .AllowAnonymous();
            endpoints.MapPost(options.Login.Path, Bind(typeof(LoginEndpoint<,>), registration, "SubmitAsync"))
                .ExcludeFromDescription()
                .AllowAnonymous()
                .DisableAntiforgery();
        }

        return endpoints;
    }

    private static Func<HttpContext, Task<IResult>> Bind(Type openType, EksenOpenIddictEndpointRegistration registration, string method)
    {
        var type = openType.MakeGenericType(registration.UserType, registration.TenantType);
        return (Func<HttpContext, Task<IResult>>)Delegate.CreateDelegate(typeof(Func<HttpContext, Task<IResult>>), type.GetMethod(method)!);
    }

    private static Func<HttpContext, IResult> BindSync(Type openType, EksenOpenIddictEndpointRegistration registration, string method)
    {
        var type = openType.MakeGenericType(registration.UserType, registration.TenantType);
        return (Func<HttpContext, IResult>)Delegate.CreateDelegate(typeof(Func<HttpContext, IResult>), type.GetMethod(method)!);
    }

    private static X509Certificate2 LoadCertificate(string? base64, string? password)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            throw new InvalidOperationException("An OpenIddict certificate is required outside development.");
        }

        var bytes = Convert.FromBase64String(base64);
        return X509CertificateLoader.LoadPkcs12(bytes, string.IsNullOrWhiteSpace(password) ? null : password);
    }
}

internal sealed record EksenOpenIddictEndpointRegistration(Type UserType, Type TenantType);
