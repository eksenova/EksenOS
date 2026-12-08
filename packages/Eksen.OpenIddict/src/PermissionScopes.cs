using System.Text;
using Eksen.Permissions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict;

public sealed class EksenPermissionScope
{
    public required string Name { get; init; }

    public required string DisplayName { get; init; }

    public string? Description { get; init; }

    public required IReadOnlyList<string> Permissions { get; init; }
}

public sealed record EksenPermissionScopeGroup(string DisplayName, string? Description, string ReadDisplayName, string? ReadDescription);

public static class EksenPermissionScopes
{
    public const string ReadSuffix = ".read";

    public const string AllSuffix = ".all";

    public static readonly IReadOnlySet<string> StandardScopes = new HashSet<string>(StringComparer.Ordinal)
    {
        Scopes.OpenId, Scopes.OfflineAccess, Scopes.Profile, Scopes.Email, Scopes.Roles, Scopes.Phone, Scopes.Address
    };

    public static IReadOnlyList<EksenPermissionScope> FromPermissionGroups(
        IEnumerable<string> permissionNames,
        Func<string, EksenPermissionScopeGroup> describeGroup,
        Func<string, bool>? isReadAction = null)
    {
        isReadAction ??= IsReadAction;
        var scopes = new List<EksenPermissionScope>();
        foreach (var group in permissionNames.Distinct(StringComparer.Ordinal).GroupBy(GroupOf, StringComparer.Ordinal))
        {
            var description = describeGroup(group.Key);
            var name = ToScopeName(group.Key);
            var permissions = group.ToList();
            scopes.Add(new EksenPermissionScope
            {
                Name = StandardScopes.Contains(name) ? name + AllSuffix : name,
                DisplayName = description.DisplayName,
                Description = description.Description,
                Permissions = permissions
            });

            var readPermissions = permissions.Where(permission => isReadAction(ActionOf(permission))).ToList();
            if (readPermissions.Count > 0 && readPermissions.Count < permissions.Count)
            {
                scopes.Add(new EksenPermissionScope
                {
                    Name = name + ReadSuffix,
                    DisplayName = description.ReadDisplayName,
                    Description = description.ReadDescription,
                    Permissions = readPermissions
                });
            }
        }

        return scopes;
    }

    public static bool IsReadAction(string action)
    {
        return action.StartsWith("Get", StringComparison.Ordinal)
               || action.StartsWith("View", StringComparison.Ordinal)
               || action.StartsWith("List", StringComparison.Ordinal)
               || action.StartsWith("Export", StringComparison.Ordinal);
    }

    public static string ToScopeName(string group)
    {
        var builder = new StringBuilder(group.Length + 8);
        for (var index = 0; index < group.Length; index++)
        {
            var character = group[index];
            if (char.IsUpper(character))
            {
                if (index > 0 && builder.Length > 0 && builder[^1] != '_' && (char.IsLower(group[index - 1]) || (index + 1 < group.Length && char.IsLower(group[index + 1]))))
                {
                    builder.Append('_');
                }

                builder.Append(char.ToLowerInvariant(character));
            }
            else if (character == '.')
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(character);
            }
        }

        return builder.ToString();
    }

    private static string GroupOf(string permission)
    {
        var separator = permission.LastIndexOf('.');
        return separator < 0 ? permission : permission[..separator];
    }

    private static string ActionOf(string permission)
    {
        var separator = permission.LastIndexOf('.');
        return separator < 0 ? permission : permission[(separator + 1)..];
    }
}

public sealed class OpenIddictPermissionScopeLimiter(
    IHttpContextAccessor httpContextAccessor,
    IOptions<EksenOpenIddictOptions> options
) : IPermissionScopeLimiter
{
    public Task<IReadOnlySet<string>?> GetAllowedPermissionsAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult(Resolve(httpContextAccessor.HttpContext?.User, options.Value));
    }

    public static IReadOnlySet<string>? Resolve(System.Security.Claims.ClaimsPrincipal? principal, EksenOpenIddictOptions options)
    {
        if (principal == null || options.PermissionScopes.Count == 0)
        {
            return null;
        }

        var tokenScopes = principal.GetScopes();
        var clientId = principal.GetClaim(Claims.ClientId);
        if (tokenScopes.IsDefaultOrEmpty && clientId == null)
        {
            return null;
        }

        var granted = options.PermissionScopes
            .Where(scope => tokenScopes.Contains(scope.Name, StringComparer.Ordinal))
            .SelectMany(scope => scope.Permissions)
            .ToHashSet(StringComparer.Ordinal);

        if (granted.Count > 0)
        {
            return granted;
        }

        var client = clientId == null
            ? null
            : options.Clients.FirstOrDefault(x => string.Equals(x.ClientId, clientId, StringComparison.Ordinal));
        return client?.RequirePermissionScopes == true ? granted : null;
    }
}
