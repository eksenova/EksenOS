using Eksen.Identity;
using Eksen.Repositories;
using Eksen.Ulid;
using Eksen.ValueObjects.Entities;
using Eksen.Identity.Roles;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;

namespace Eksen.Permissions.Policies;

public record EksenRolePolicyId(System.Ulid Value) : UlidEntityId<EksenRolePolicyId>(Value);

public class EksenRolePolicy<TRole, TTenant> : IEntity<EksenRolePolicyId, System.Ulid>, IMayHaveTenant<TTenant>
    where TRole : class, IEksenRole<TTenant>
    where TTenant : class, IEksenTenant
{
    private EksenRolePolicy()
    {
        Id = EksenRolePolicyId.Empty;
        Role = null!;
        PolicyCode = null!;
        Configuration = null!;
    }

    public EksenRolePolicy(TRole role, string policyCode, string configuration, bool isEnabled) : this()
    {
        Id = EksenRolePolicyId.NewId();
        Role = role;
        Tenant = role.Tenant;
        PolicyCode = policyCode;
        Configuration = configuration;
        IsEnabled = isEnabled;
    }

    public EksenRolePolicyId Id { get; private set; }

    public TRole Role { get; private set; }

    public TTenant? Tenant { get; private set; }

    public string PolicyCode { get; private set; }

    public string Configuration { get; private set; }

    public bool IsEnabled { get; private set; }

    public void Update(string configuration, bool isEnabled)
    {
        Configuration = configuration;
        IsEnabled = isEnabled;
    }
}

public interface IEksenRolePolicyRepository<TRole, TTenant>
    : IIdRepository<EksenRolePolicy<TRole, TTenant>, EksenRolePolicyId, System.Ulid>
    where TRole : class, IEksenRole<TTenant>
    where TTenant : class, IEksenTenant
{
    Task<ICollection<EksenRolePolicy<TRole, TTenant>>> GetByRoleIdsAsync(
        ICollection<EksenRoleId> roleIds,
        CancellationToken cancellationToken = default);
}

public sealed class EffectivePolicies(IReadOnlyCollection<Policy> policies)
{
    public static readonly EffectivePolicies None = new([]);

    public IReadOnlyCollection<Policy> Policies { get; } = policies;

    public bool IsEmpty
    {
        get { return Policies.Count == 0; }
    }

    public TPolicy? Find<TPolicy>()
        where TPolicy : Policy
    {
        return Policies.OfType<TPolicy>().FirstOrDefault();
    }
}

public sealed record RolePolicyState(PolicyDefinition Definition, bool IsEnabled, Policy? Policy);

public interface IRolePolicyManager
{
    Task<IReadOnlyList<RolePolicyState>> GetAsync(EksenRoleId roleId, CancellationToken cancellationToken = default);

    Task SetAsync(EksenRoleId roleId, IReadOnlyCollection<(Policy Policy, bool IsEnabled)> policies, CancellationToken cancellationToken = default);

    Task<EffectivePolicies> ResolveForUserAsync(EksenUserId userId, CancellationToken cancellationToken = default);
}

public interface IPolicyContext
{
    Task<EffectivePolicies> GetAsync(CancellationToken cancellationToken = default);

    Task<TPolicy?> FindAsync<TPolicy>(CancellationToken cancellationToken = default)
        where TPolicy : Policy;
}
