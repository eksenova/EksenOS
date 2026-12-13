using System.Runtime.CompilerServices;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.Repositories;
using Eksen.SmartEnums;
using Eksen.Ulid;
using Eksen.ValueObjects.Entities;

namespace Eksen.OpenIddict.Sessions;

public sealed record EksenUserSessionId(System.Ulid Value) : UlidEntityId<EksenUserSessionId>(Value);

public sealed record SessionEndReason : Enumeration<SessionEndReason>
{
    public static readonly SessionEndReason Logout = new();
    public static readonly SessionEndReason Revoked = new();
    public static readonly SessionEndReason EndedByAdministrator = new();
    public static readonly SessionEndReason AccountChanged = new();
    public static readonly SessionEndReason ImpersonationEnded = new();
    public static readonly SessionEndReason Expired = new();

    private SessionEndReason([CallerMemberName] string? code = null) : base(code) { }
}

public static class UserSessionLimits
{
    public const int ClientIdMaxLength = 128;

    public const int AuthorizationIdMaxLength = 128;

    public const int GrantTypeMaxLength = 128;

    public const int IpAddressMaxLength = 45;

    public const int UserAgentMaxLength = 512;

    public const int PropertiesMaxLength = 2048;
}

public sealed class EksenUserSession : IEntity<EksenUserSessionId, System.Ulid>
{
    private EksenUserSession()
    {
        Id = EksenUserSessionId.Empty;
        UserId = null!;
        ClientId = null!;
        GrantType = null!;
    }

    public EksenUserSession(
        EksenUserId userId,
        EksenTenantId? tenantId,
        string clientId,
        string grantType,
        string? authorizationId,
        string? ipAddress,
        string? userAgent,
        bool isImpersonation,
        DateTime startTime) : this()
    {
        Id = EksenUserSessionId.NewId();
        UserId = userId;
        TenantId = tenantId;
        ClientId = Truncate(clientId, UserSessionLimits.ClientIdMaxLength)!;
        GrantType = Truncate(grantType, UserSessionLimits.GrantTypeMaxLength)!;
        AuthorizationId = authorizationId;
        IpAddress = Truncate(ipAddress, UserSessionLimits.IpAddressMaxLength);
        UserAgent = Truncate(userAgent, UserSessionLimits.UserAgentMaxLength);
        IsImpersonation = isImpersonation;
        StartTime = startTime;
        LastActivityTime = startTime;
    }

    public EksenUserSessionId Id { get; private set; }

    public EksenUserId UserId { get; private set; }

    public EksenTenantId? TenantId { get; private set; }

    public string ClientId { get; private set; }

    public string GrantType { get; private set; }

    public string? AuthorizationId { get; private set; }

    public string? IpAddress { get; private set; }

    public string? UserAgent { get; private set; }

    public bool IsImpersonation { get; private set; }

    public string? Properties { get; private set; }

    public DateTime StartTime { get; private set; }

    public DateTime LastActivityTime { get; private set; }

    public DateTime? EndTime { get; private set; }

    public SessionEndReason? EndReason { get; private set; }

    public bool IsActive
    {
        get { return EndTime == null; }
    }

    public void AttachAuthorization(string authorizationId)
    {
        AuthorizationId = authorizationId;
    }

    public void SetProperties(string? properties)
    {
        Properties = properties;
    }

    public void Touch(DateTime time, string? ipAddress)
    {
        LastActivityTime = time;
        if (ipAddress != null)
        {
            IpAddress = Truncate(ipAddress, UserSessionLimits.IpAddressMaxLength);
        }
    }

    public bool End(DateTime time, SessionEndReason reason)
    {
        if (EndTime != null)
        {
            return false;
        }

        EndTime = time;
        EndReason = reason;
        return true;
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}

public interface IEksenUserSessionRepository : IIdRepository<EksenUserSession, EksenUserSessionId, System.Ulid>
{
    Task<EksenUserSession?> FindByAuthorizationIdAsync(string authorizationId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EksenUserSession>> GetActiveByUserAsync(EksenUserId userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EksenUserSession>> GetRecentByUserAsync(EksenUserId userId, int count, CancellationToken cancellationToken = default);
}
