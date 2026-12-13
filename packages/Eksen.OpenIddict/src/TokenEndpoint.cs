using Eksen.OpenIddict.Sessions;
using System.Security.Claims;
using Eksen.ErrorHandling;
using Eksen.Identity.Claims;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict;

internal sealed class TokenEndpoint<TUser, TTenant>
    where TUser : class, IEksenUser<TTenant>
    where TTenant : class, IEksenTenant
{
    private static readonly string[] PreservedClaimTypes =
    [
        EksenClaims.TenantId,
        EksenClaims.TenantName,
        EksenClaims.OriginalTenantId,
        EksenClaims.OriginalTenantName,
        EksenClaims.IsImpersonating
    ];

    public static async Task<IResult> HandleAsync(HttpContext httpContext)
    {
        var request = httpContext.GetOpenIddictServerRequest()
                      ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        var services = httpContext.RequestServices;
        var cancellationToken = httpContext.RequestAborted;

        if (request.IsPasswordGrantType())
        {
            return await HandlePasswordAsync(httpContext, request, services, cancellationToken);
        }

        if (request.IsRefreshTokenGrantType() || request.IsAuthorizationCodeGrantType())
        {
            return await HandleRefreshAsync(httpContext, request, services, cancellationToken);
        }

        if (request.IsClientCredentialsGrantType())
        {
            return HandleClientCredentials(request, services);
        }

        var customHandler = services.GetServices<IEksenGrantHandler>()
            .FirstOrDefault(handler => handler.GrantType == request.GrantType);
        if (customHandler != null)
        {
            var result = await customHandler.HandleAsync(request, httpContext, cancellationToken);
            if (result.Principal == null)
            {
                return TokenResponses.Forbid(result.Error ?? Errors.InvalidGrant, result.ErrorDescription ?? "The grant was rejected.");
            }

            return await SignInAsync(httpContext, request, result.Principal, services, cancellationToken);
        }

        return TokenResponses.Forbid(Errors.UnsupportedGrantType, "The grant type is not supported.");
    }

    private static async Task<IResult> HandlePasswordAsync(
        HttpContext httpContext,
        OpenIddictRequest request,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var userManager = services.GetRequiredService<UserManager<TUser>>();
        var signInManager = services.GetRequiredService<SignInManager<TUser>>();

        var user = string.IsNullOrWhiteSpace(request.Username)
            ? null
            : await userManager.FindByEmailAsync(request.Username);

        if (user == null)
        {
            return TokenResponses.Reject(services, OpenIddictErrors.InvalidCredentials.Raise());
        }

        var check = await signInManager.CheckPasswordSignInAsync(user, request.Password ?? string.Empty, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            return TokenResponses.Reject(services, check.IsLockedOut
                ? OpenIddictErrors.AccountLockedOut.Raise()
                : OpenIddictErrors.InvalidCredentials.Raise());
        }

        var principal = await services.GetRequiredService<IEksenPrincipalFactory<TUser>>()
            .CreateAsync(user, request.GetScopes());

        return await SignInAsync(httpContext, request, principal, services, cancellationToken);
    }

    private static async Task<IResult> HandleRefreshAsync(
        HttpContext httpContext,
        OpenIddictRequest request,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var authentication = await httpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        var previous = authentication.Principal;
        if (previous == null)
        {
            return TokenResponses.Reject(services, OpenIddictErrors.RefreshTokenInvalid.Raise());
        }

        var subject = global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(previous, Claims.Subject);
        var userManager = services.GetRequiredService<UserManager<TUser>>();
        var user = subject == null ? null : await userManager.FindByIdAsync(subject);
        if (user == null)
        {
            return TokenResponses.Reject(services, OpenIddictErrors.RefreshTokenInvalid.Raise());
        }

        var principal = await services.GetRequiredService<IEksenPrincipalFactory<TUser>>()
            .CreateAsync(user, previous.GetScopes());

        if (bool.TryParse(global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(previous, EksenClaims.IsImpersonating), out var impersonating) && impersonating)
        {
            var identity = (ClaimsIdentity)principal.Identity!;
            foreach (var claimType in PreservedClaimTypes)
            {
                var value = global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(previous, claimType);
                foreach (var existing in identity.FindAll(claimType).ToList())
                {
                    identity.RemoveClaim(existing);
                }

                if (value != null)
                {
                    identity.AddClaim(new Claim(claimType, value));
                }
            }

            foreach (var claim in previous.Claims.Where(claim => claim.Type.StartsWith("eks_impersonation_", StringComparison.Ordinal)))
            {
                identity.AddOrReplace(new Claim(claim.Type, claim.Value));
            }

            principal = services.GetRequiredService<IEksenPrincipalFactory<TUser>>()
                .Finalize(identity, previous.GetScopes());
        }

        var sessions = services.GetService<IUserSessionManager>();
        if (sessions != null && request.IsRefreshTokenGrantType())
        {
            if (!await sessions.ContinueAsync(previous, principal, httpContext, cancellationToken))
            {
                return TokenResponses.Reject(services, OpenIddictErrors.RefreshTokenInvalid.Raise());
            }

            return await SignInAsync(httpContext, request, principal, services, cancellationToken, startSession: false);
        }

        return await SignInAsync(httpContext, request, principal, services, cancellationToken);
    }

    private static IResult HandleClientCredentials(OpenIddictRequest request, IServiceProvider services)
    {
        var identity = new ClaimsIdentity(
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            Claims.Name,
            Claims.Role);

        identity.AddClaim(new Claim(Claims.Subject, request.ClientId!));
        identity.AddClaim(new Claim(Claims.ClientId, request.ClientId!));
        identity.AddClaim(new Claim(EksenClaims.IsImpersonating, "false"));

        var principal = services.GetRequiredService<IEksenPrincipalFactory<TUser>>()
            .Finalize(identity, request.GetScopes());

        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static async Task<IResult> SignInAsync(
        HttpContext httpContext,
        OpenIddictRequest request,
        ClaimsPrincipal principal,
        IServiceProvider services,
        CancellationToken cancellationToken,
        bool startSession = true)
    {
        var status = await services.GetRequiredService<IAccountStatusValidator>().ValidateAsync(principal, cancellationToken);
        if (!status.IsAllowed)
        {
            return TokenResponses.Reject(services, (IErrorData?)status.Error ?? OpenIddictErrors.AccountCannotSignIn.Raise());
        }

        var sessions = services.GetService<IUserSessionManager>();
        if (sessions != null && startSession)
        {
            principal = await sessions.StartAsync(principal, request.GrantType ?? string.Empty, httpContext, cancellationToken);
        }

        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}

internal static class TokenResponses
{
    internal static IResult Reject(IServiceProvider services, IErrorData error)
    {
        return Forbid(Errors.InvalidGrant, Describe(services, error));
    }

    internal static string Describe(IServiceProvider services, IErrorData error)
    {
        var code = error.Descriptor.Code;
        var fallback = OpenIddictErrors.Fallbacks.GetValueOrDefault(code, code);
        var message = services.GetService<IErrorFormatter>()?.FormatError(error);
        return string.IsNullOrWhiteSpace(message) || message.Contains(code, StringComparison.Ordinal) ? fallback : message;
    }

    internal static IResult Forbid(string error, string description)
    {
        var properties = new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
        });

        return Results.Forbid(properties, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }
}
