namespace Eksen.Permissions;

public interface IPermissionScopeLimiter
{
    Task<IReadOnlySet<string>?> GetAllowedPermissionsAsync(CancellationToken cancellationToken = default);
}

public sealed class UnrestrictedPermissionScopeLimiter : IPermissionScopeLimiter
{
    public static UnrestrictedPermissionScopeLimiter Instance { get; } = new();

    public Task<IReadOnlySet<string>?> GetAllowedPermissionsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlySet<string>?>(null);
    }
}
