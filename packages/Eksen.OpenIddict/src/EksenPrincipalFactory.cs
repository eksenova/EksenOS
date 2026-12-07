using System.Security.Claims;
using Eksen.Identity.Claims;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Microsoft.AspNetCore.Identity;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict;

public interface IEksenPrincipalFactory<in TUser>
{
    Task<ClaimsPrincipal> CreateAsync(TUser user, IEnumerable<string> scopes);

    ClaimsPrincipal Finalize(ClaimsIdentity identity, IEnumerable<string> scopes);
}

internal sealed class EksenPrincipalFactory<TUser, TTenant>(
    IUserClaimsPrincipalFactory<TUser> claimsPrincipalFactory
) : IEksenPrincipalFactory<TUser>
    where TUser : class, IEksenUser<TTenant>
    where TTenant : class, IEksenTenant
{
    public async Task<ClaimsPrincipal> CreateAsync(TUser user, IEnumerable<string> scopes)
    {
        var principal = await claimsPrincipalFactory.CreateAsync(user);
        var source = (ClaimsIdentity)principal.Identity!;

        var identity = new ClaimsIdentity(
            source.Claims,
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme,
            Claims.Name,
            Claims.Role);

        identity.AddOrReplace(new Claim(Claims.Subject, user.Id.Value.ToString()));

        return Finalize(identity, scopes);
    }

    public ClaimsPrincipal Finalize(ClaimsIdentity identity, IEnumerable<string> scopes)
    {
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes);
        principal.SetDestinations(GetDestinations);
        return principal;
    }

    private static IEnumerable<string> GetDestinations(Claim claim)
    {
        if (claim.Type == "AspNet.Identity.SecurityStamp")
        {
            yield break;
        }

        yield return Destinations.AccessToken;

        var principal = claim.Subject is null ? null : new ClaimsPrincipal(claim.Subject);
        if (principal == null)
        {
            yield break;
        }

        var isIdentityClaim = claim.Type switch
        {
            Claims.Name or Claims.Subject => true,
            Claims.Email => principal.HasScope(Scopes.Email),
            Claims.Role => principal.HasScope(Scopes.Roles),
            EksenClaims.TenantId or EksenClaims.TenantName or EksenClaims.IsImpersonating => principal.HasScope(Scopes.Profile),
            _ => false
        };

        if (isIdentityClaim)
        {
            yield return Destinations.IdentityToken;
        }
    }
}
