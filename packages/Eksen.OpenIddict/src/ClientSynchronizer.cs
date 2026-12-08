using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using OidcPermissions = OpenIddict.Abstractions.OpenIddictConstants.Permissions;

namespace Eksen.OpenIddict;

public interface IOpenIddictClientSynchronizer
{
    Task SynchronizeAsync(CancellationToken cancellationToken = default);
}

internal sealed class OpenIddictClientSynchronizer(
    IOpenIddictApplicationManager applicationManager,
    IOpenIddictScopeManager scopeManager,
    IOptions<EksenOpenIddictOptions> options
) : IOpenIddictClientSynchronizer
{
    public async Task SynchronizeAsync(CancellationToken cancellationToken = default)
    {
        foreach (var scope in options.Value.Scopes.Where(IsCustomScope))
        {
            if (await scopeManager.FindByNameAsync(scope, cancellationToken) == null)
            {
                await scopeManager.CreateAsync(new OpenIddictScopeDescriptor { Name = scope, DisplayName = scope }, cancellationToken);
            }
        }

        foreach (var scope in options.Value.PermissionScopes)
        {
            var descriptor = new OpenIddictScopeDescriptor
            {
                Name = scope.Name,
                DisplayName = scope.DisplayName,
                Description = scope.Description
            };
            var existing = await scopeManager.FindByNameAsync(scope.Name, cancellationToken);
            if (existing == null)
            {
                await scopeManager.CreateAsync(descriptor, cancellationToken);
            }
            else
            {
                await scopeManager.UpdateAsync(existing, descriptor, cancellationToken);
            }
        }

        foreach (var client in options.Value.Clients)
        {
            var descriptor = CreateDescriptor(client, options.Value.PermissionScopes);
            var existing = await applicationManager.FindByClientIdAsync(client.ClientId, cancellationToken);
            if (existing == null)
            {
                await applicationManager.CreateAsync(descriptor, cancellationToken);
            }
            else
            {
                await applicationManager.UpdateAsync(existing, descriptor, cancellationToken);
            }
        }
    }

    private static bool IsCustomScope(string scope)
    {
        return scope is not (Scopes.OpenId or Scopes.OfflineAccess or Scopes.Profile or Scopes.Email or Scopes.Roles);
    }

    internal static OpenIddictApplicationDescriptor CreateDescriptor(
        EksenOpenIddictClient client,
        IReadOnlyCollection<EksenPermissionScope>? permissionScopes = null)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = client.ClientId,
            ClientSecret = client.ClientSecret,
            DisplayName = client.DisplayName,
            ClientType = string.IsNullOrEmpty(client.ClientSecret) ? ClientTypes.Public : ClientTypes.Confidential
        };

        descriptor.Permissions.Add(OidcPermissions.Endpoints.Token);
        descriptor.Permissions.Add(OidcPermissions.Endpoints.Revocation);
        descriptor.Permissions.Add(OidcPermissions.Endpoints.EndSession);

        if (client.AllowPasswordFlow)
        {
            descriptor.Permissions.Add(OidcPermissions.GrantTypes.Password);
        }

        if (client.AllowRefreshTokenFlow)
        {
            descriptor.Permissions.Add(OidcPermissions.GrantTypes.RefreshToken);
        }

        if (client.AllowClientCredentialsFlow)
        {
            descriptor.Permissions.Add(OidcPermissions.GrantTypes.ClientCredentials);
        }

        if (client.AllowAuthorizationCodeFlow)
        {
            descriptor.Permissions.Add(OidcPermissions.Endpoints.Authorization);
            descriptor.Permissions.Add(OidcPermissions.GrantTypes.AuthorizationCode);
            descriptor.Permissions.Add(OidcPermissions.ResponseTypes.Code);
            descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
            descriptor.ConsentType = ConsentTypes.Implicit;
        }

        foreach (var redirectUri in client.RedirectUris.Distinct(StringComparer.Ordinal))
        {
            descriptor.RedirectUris.Add(new Uri(redirectUri, UriKind.Absolute));
        }

        foreach (var redirectUri in client.PostLogoutRedirectUris.Distinct(StringComparer.Ordinal))
        {
            descriptor.PostLogoutRedirectUris.Add(new Uri(redirectUri, UriKind.Absolute));
        }

        foreach (var grantType in client.CustomGrantTypes)
        {
            descriptor.Permissions.Add(OidcPermissions.Prefixes.GrantType + grantType);
        }

        var scopes = client.IncludePermissionScopes && permissionScopes != null
            ? client.Scopes.Concat(permissionScopes.Select(x => x.Name)).Distinct(StringComparer.Ordinal)
            : client.Scopes;
        foreach (var scope in scopes)
        {
            if (scope is Scopes.OpenId or Scopes.OfflineAccess)
            {
                continue;
            }

            descriptor.Permissions.Add(OidcPermissions.Prefixes.Scope + scope);
        }

        return descriptor;
    }
}
