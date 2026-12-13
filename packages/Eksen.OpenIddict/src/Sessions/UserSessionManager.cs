using System.Globalization;
using System.Security.Claims;
using Eksen.Identity.Claims;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.UnitOfWork;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict.Sessions;

public static class UserSessionClaims
{
    public const string SessionId = "eks_session_id";
}

public interface IUserSessionLifecycleHandler
{
    Task OnStartingAsync(EksenUserSession session, ClaimsPrincipal principal, CancellationToken cancellationToken = default);

    Task OnEndedAsync(EksenUserSession session, CancellationToken cancellationToken = default);
}

public interface IUserSessionManager
{
    Task<ClaimsPrincipal> StartAsync(ClaimsPrincipal principal, string grantType, HttpContext httpContext, CancellationToken cancellationToken = default);

    Task<bool> ContinueAsync(ClaimsPrincipal previous, ClaimsPrincipal principal, HttpContext httpContext, CancellationToken cancellationToken = default);

    Task<bool> IsActiveAsync(EksenUserSessionId sessionId, CancellationToken cancellationToken = default);

    Task EndAsync(EksenUserSessionId sessionId, SessionEndReason reason, CancellationToken cancellationToken = default);

    Task EndByAuthorizationAsync(string authorizationId, SessionEndReason reason, CancellationToken cancellationToken = default);

    Task<int> EndAllForUserAsync(EksenUserId userId, SessionEndReason reason, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EksenUserSession>> GetRecentForUserAsync(EksenUserId userId, int count, CancellationToken cancellationToken = default);

    static EksenUserSessionId? FindSessionId(ClaimsPrincipal? principal)
    {
        var value = principal?.FindFirst(UserSessionClaims.SessionId)?.Value;
        return value != null && System.Ulid.TryParse(value, out var ulid) ? new EksenUserSessionId(ulid) : null;
    }
}

internal sealed class UserSessionManager(
    IServiceProvider services,
    IOpenIddictApplicationManager applicationManager,
    IOpenIddictAuthorizationManager authorizationManager,
    IOpenIddictTokenManager tokenManager,
    IDistributedCache cache,
    TimeProvider timeProvider
) : IUserSessionManager
{
    private static readonly TimeSpan StateCacheLifetime = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(5);

    public async Task<ClaimsPrincipal> StartAsync(ClaimsPrincipal principal, string grantType, HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        var subject = global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(principal, Claims.Subject);
        var clientId = global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(principal, Claims.ClientId) ?? global::Microsoft.AspNetCore.OpenIddictServerAspNetCoreHelpers.GetOpenIddictServerRequest(httpContext)?.ClientId;
        if (subject == null || clientId == null || subject == clientId || !System.Ulid.TryParse(subject, out var userUlid))
        {
            return principal;
        }

        var application = await applicationManager.FindByClientIdAsync(clientId, cancellationToken);
        var applicationId = application == null ? null : await applicationManager.GetIdAsync(application, cancellationToken);
        var authorization = await authorizationManager.CreateAsync(
            principal,
            subject,
            applicationId ?? string.Empty,
            AuthorizationTypes.AdHoc,
            principal.GetScopes(),
            cancellationToken);
        var authorizationId = await authorizationManager.GetIdAsync(authorization, cancellationToken);

        var tenantClaim = global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(principal, EksenClaims.TenantId);
        var session = new EksenUserSession(
            new EksenUserId(userUlid),
            tenantClaim != null && System.Ulid.TryParse(tenantClaim, out var tenantUlid) ? new EksenTenantId(tenantUlid) : null,
            clientId,
            grantType,
            authorizationId,
            httpContext.Connection.RemoteIpAddress?.ToString(),
            httpContext.Request.Headers.UserAgent.ToString(),
            bool.TryParse(global::OpenIddict.Abstractions.OpenIddictExtensions.GetClaim(principal, EksenClaims.IsImpersonating), out var impersonating) && impersonating,
            timeProvider.GetUtcNow().UtcDateTime);

        foreach (var handler in services.GetServices<IUserSessionLifecycleHandler>())
        {
            await handler.OnStartingAsync(session, principal, cancellationToken);
        }

        await using (var scope = services.GetRequiredService<IUnitOfWorkManager>().BeginScope(cancellationToken: cancellationToken))
        {
            await services.GetRequiredService<IEksenUserSessionRepository>().InsertAsync(session, cancellationToken: cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddOrReplace(new Claim(UserSessionClaims.SessionId, session.Id.Value.ToString()));
        principal.SetAuthorizationId(authorizationId);
        principal.SetDestinations(claim => claim.Type == UserSessionClaims.SessionId
            ? [Destinations.AccessToken]
            : claim.GetDestinations());
        return principal;
    }

    public async Task<bool> ContinueAsync(ClaimsPrincipal previous, ClaimsPrincipal principal, HttpContext httpContext, CancellationToken cancellationToken = default)
    {
        var sessionId = IUserSessionManager.FindSessionId(previous);
        if (sessionId == null)
        {
            return true;
        }

        var repository = services.GetRequiredService<IEksenUserSessionRepository>();
        await using var scope = services.GetRequiredService<IUnitOfWorkManager>().BeginScope(cancellationToken: cancellationToken);
        var session = await repository.FindAsync(sessionId, cancellationToken: cancellationToken);
        if (session is not { IsActive: true })
        {
            return false;
        }

        session.Touch(timeProvider.GetUtcNow().UtcDateTime, httpContext.Connection.RemoteIpAddress?.ToString());
        await repository.UpdateAsync(session, cancellationToken: cancellationToken);
        await scope.CommitAsync(cancellationToken);

        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddOrReplace(new Claim(UserSessionClaims.SessionId, session.Id.Value.ToString()));
        if (session.AuthorizationId != null)
        {
            principal.SetAuthorizationId(session.AuthorizationId);
        }

        principal.SetDestinations(claim => claim.Type == UserSessionClaims.SessionId
            ? [Destinations.AccessToken]
            : claim.GetDestinations());
        return true;
    }

    public async Task<bool> IsActiveAsync(EksenUserSessionId sessionId, CancellationToken cancellationToken = default)
    {
        var key = CacheKey(sessionId);
        var cached = await cache.GetStringAsync(key, cancellationToken);
        if (cached != null)
        {
            return cached.Length > 0 && cached[0] == '1';
        }

        var repository = services.GetRequiredService<IEksenUserSessionRepository>();
        var session = await repository.FindAsync(sessionId, cancellationToken: cancellationToken);
        var isActive = session is { IsActive: true };
        if (session is { IsActive: true } && timeProvider.GetUtcNow().UtcDateTime - session.LastActivityTime > TouchInterval)
        {
            await using var scope = services.GetRequiredService<IUnitOfWorkManager>().BeginScope(cancellationToken: cancellationToken);
            session.Touch(timeProvider.GetUtcNow().UtcDateTime, null);
            await repository.UpdateAsync(session, cancellationToken: cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        await cache.SetStringAsync(
            key,
            (isActive ? "1|" : "0|") + timeProvider.GetUtcNow().UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = StateCacheLifetime },
            cancellationToken);
        return isActive;
    }

    public async Task EndAsync(EksenUserSessionId sessionId, SessionEndReason reason, CancellationToken cancellationToken = default)
    {
        var repository = services.GetRequiredService<IEksenUserSessionRepository>();
        var session = await repository.FindAsync(sessionId, cancellationToken: cancellationToken);
        if (session != null)
        {
            await EndManyAsync([session], reason, cancellationToken);
        }
    }

    public async Task EndByAuthorizationAsync(string authorizationId, SessionEndReason reason, CancellationToken cancellationToken = default)
    {
        var repository = services.GetRequiredService<IEksenUserSessionRepository>();
        var session = await repository.FindByAuthorizationIdAsync(authorizationId, cancellationToken);
        if (session != null)
        {
            await EndManyAsync([session], reason, cancellationToken);
        }
    }

    public async Task<int> EndAllForUserAsync(EksenUserId userId, SessionEndReason reason, CancellationToken cancellationToken = default)
    {
        var sessions = await services.GetRequiredService<IEksenUserSessionRepository>().GetActiveByUserAsync(userId, cancellationToken);
        return await EndManyAsync(sessions, reason, cancellationToken);
    }

    public Task<IReadOnlyList<EksenUserSession>> GetRecentForUserAsync(EksenUserId userId, int count, CancellationToken cancellationToken = default)
    {
        return services.GetRequiredService<IEksenUserSessionRepository>().GetRecentByUserAsync(userId, count, cancellationToken);
    }

    private async Task<int> EndManyAsync(IReadOnlyCollection<EksenUserSession> sessions, SessionEndReason reason, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var ended = sessions.Where(session => session.End(now, reason)).ToList();
        if (ended.Count == 0)
        {
            return 0;
        }

        await using (var scope = services.GetRequiredService<IUnitOfWorkManager>().BeginScope(cancellationToken: cancellationToken))
        {
            await services.GetRequiredService<IEksenUserSessionRepository>().UpdateManyAsync(ended, cancellationToken: cancellationToken);
            await scope.CommitAsync(cancellationToken);
        }

        foreach (var session in ended)
        {
            if (session.AuthorizationId != null)
            {
                var authorization = await authorizationManager.FindByIdAsync(session.AuthorizationId, cancellationToken);
                if (authorization != null)
                {
                    await authorizationManager.TryRevokeAsync(authorization, cancellationToken);
                }

                await tokenManager.RevokeByAuthorizationIdAsync(session.AuthorizationId, cancellationToken);
            }

            await cache.SetStringAsync(
                CacheKey(session.Id),
                "0|" + now.ToString("O", CultureInfo.InvariantCulture),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = StateCacheLifetime },
                cancellationToken);

            foreach (var handler in services.GetServices<IUserSessionLifecycleHandler>())
            {
                await handler.OnEndedAsync(session, cancellationToken);
            }
        }

        return ended.Count;
    }

    private static string CacheKey(EksenUserSessionId sessionId)
    {
        return "eksen:session:" + sessionId.Value;
    }
}
