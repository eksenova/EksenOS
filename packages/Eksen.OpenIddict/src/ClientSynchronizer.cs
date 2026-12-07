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

        foreach (var client in options.Value.Clients)
        {
            var descriptor = CreateDescriptor(client);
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

    internal static OpenIddictApplicationDescriptor CreateDescriptor(EksenOpenIddictClient client)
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

        foreach (var grantType in client.CustomGrantTypes)
        {
            descriptor.Permissions.Add(OidcPermissions.Prefixes.GrantType + grantType);
        }

        foreach (var scope in client.Scopes)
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
