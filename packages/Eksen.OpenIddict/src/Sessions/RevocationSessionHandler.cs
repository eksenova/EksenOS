using OpenIddict.Abstractions;
using OpenIddict.Server;

namespace Eksen.OpenIddict.Sessions;

internal sealed class RevocationSessionHandler(IUserSessionManager sessions)
    : IOpenIddictServerHandler<OpenIddictServerEvents.HandleRevocationRequestContext>
{
    public async ValueTask HandleAsync(OpenIddictServerEvents.HandleRevocationRequestContext context)
    {
        var authorizationId = context.GenericTokenPrincipal?.GetAuthorizationId();
        if (!string.IsNullOrWhiteSpace(authorizationId))
        {
            await sessions.EndByAuthorizationAsync(authorizationId, SessionEndReason.Revoked, context.CancellationToken);
        }
    }
}
