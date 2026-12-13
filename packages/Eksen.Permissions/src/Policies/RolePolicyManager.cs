using Eksen.Identity;
using Microsoft.Extensions.Options;
using Eksen.Identity.Roles;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;

namespace Eksen.Permissions.Policies;

public class RolePolicyManager<TUser, TRole, TTenant>(
    IEksenRoleRepository<TRole, TTenant> roleRepository,
    IEksenRolePolicyRepository<TRole, TTenant> rolePolicyRepository,
    IEksenUserRoleRepository<TUser, TRole, TTenant> userRoleRepository,
    IOptions<EksenPolicyOptions> options
) : IRolePolicyManager
    where TUser : class, IEksenUser<TTenant>
    where TRole : class, IEksenRole<TTenant>
    where TTenant : class, IEksenTenant
{
    public virtual async Task<IReadOnlyList<RolePolicyState>> GetAsync(EksenRoleId roleId, CancellationToken cancellationToken = default)
    {
        var stored = (await rolePolicyRepository.GetByRoleIdsAsync([roleId], cancellationToken))
            .ToDictionary(x => x.PolicyCode, StringComparer.Ordinal);

        return options.Value.Definitions
            .Select(definition => stored.TryGetValue(definition.Code, out var rolePolicy)
                ? new RolePolicyState(definition, rolePolicy.IsEnabled, options.Value.Deserialize(definition.Code, rolePolicy.Configuration))
                : new RolePolicyState(definition, false, null))
            .ToList();
    }

    public virtual async Task SetAsync(
        EksenRoleId roleId,
        IReadOnlyCollection<(Policy Policy, bool IsEnabled)> policies,
        CancellationToken cancellationToken = default)
    {
        var role = await roleRepository.GetAsync(roleId, cancellationToken: cancellationToken);
        var existing = (await rolePolicyRepository.GetByRoleIdsAsync([roleId], cancellationToken))
            .ToDictionary(x => x.PolicyCode, StringComparer.Ordinal);
        var requested = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (policy, isEnabled) in policies)
        {
            var definition = options.Value.Get(policy.GetType());
            if (!requested.Add(definition.Code))
            {
                throw PolicyErrors.DuplicatePolicy.Raise(definition.Code);
            }

            policy.Validate();
            var configuration = options.Value.Serialize(policy);
            if (existing.TryGetValue(definition.Code, out var rolePolicy))
            {
                rolePolicy.Update(configuration, isEnabled);
                await rolePolicyRepository.UpdateAsync(rolePolicy, cancellationToken: cancellationToken);
            }
            else
            {
                await rolePolicyRepository.InsertAsync(
                    new EksenRolePolicy<TRole, TTenant>(role, definition.Code, configuration, isEnabled),
                    cancellationToken: cancellationToken);
            }
        }

        foreach (var removed in existing.Values.Where(x => !requested.Contains(x.PolicyCode)))
        {
            await rolePolicyRepository.RemoveAsync(removed, cancellationToken: cancellationToken);
        }
    }

    public virtual async Task<EffectivePolicies> ResolveForUserAsync(EksenUserId userId, CancellationToken cancellationToken = default)
    {
        var roles = await userRoleRepository.GetRolesByUserIdAsync(userId, cancellationToken);
        if (roles.Count == 0)
        {
            return EffectivePolicies.None;
        }

        var roleIds = roles.Select(x => x.Id).ToList();
        var enabled = (await rolePolicyRepository.GetByRoleIdsAsync(roleIds, cancellationToken))
            .Where(x => x.IsEnabled)
            .ToList();

        var effective = new List<Policy>();
        foreach (var group in enabled.GroupBy(x => x.PolicyCode, StringComparer.Ordinal))
        {
            if (group.Select(x => x.Role.Id).Distinct().Count() < roleIds.Count)
            {
                continue;
            }

            var merged = group
                .Select(x => options.Value.Deserialize(x.PolicyCode, x.Configuration))
                .Aggregate((left, right) => left.Merge(right));
            effective.Add(merged);
        }

        return new EffectivePolicies(effective);
    }
}

public class PolicyContext(IAuthContext authContext, IRolePolicyManager rolePolicyManager) : IPolicyContext
{
    private EffectivePolicies? _resolved;

    public async Task<EffectivePolicies> GetAsync(CancellationToken cancellationToken = default)
    {
        if (_resolved != null)
        {
            return _resolved;
        }

        var userId = authContext.User?.UserId;
        _resolved = userId == null || authContext.IsImpersonating
            ? EffectivePolicies.None
            : await rolePolicyManager.ResolveForUserAsync(userId, cancellationToken);
        return _resolved;
    }

    public async Task<TPolicy?> FindAsync<TPolicy>(CancellationToken cancellationToken = default)
        where TPolicy : Policy
    {
        return (await GetAsync(cancellationToken)).Find<TPolicy>();
    }
}
