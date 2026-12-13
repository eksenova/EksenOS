using Eksen.Identity.Roles;
using Eksen.Identity.Users;
using Eksen.Permissions.Policies;
using Eksen.Permissions.Tests.Fakes;
using Eksen.TestBase;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;

namespace Eksen.Permissions.Tests;

public class RolePolicyManagerTests : EksenUnitTestBase
{
    private sealed record WarehousePolicy(IReadOnlyList<string> Warehouses) : Policy<WarehousePolicy>
    {
        protected override WarehousePolicy MergeWith(WarehousePolicy other)
        {
            return new WarehousePolicy(Warehouses.Union(other.Warehouses).Order().ToList());
        }
    }

    private readonly Mock<IEksenRolePolicyRepository<FakeRole, FakeTenant>> _rolePolicies = new();
    private readonly Mock<IEksenUserRoleRepository<FakeUser, FakeRole, FakeTenant>> _userRoles = new();
    private readonly EksenPolicyOptions _options = new();
    private readonly FakeRole _clerk = new();
    private readonly FakeRole _picker = new();
    private readonly EksenUserId _userId = new(System.Ulid.NewUlid());

    public RolePolicyManagerTests()
    {
        _options.Add<WarehousePolicy>("Warehouses");
    }

    private RolePolicyManager<FakeUser, FakeRole, FakeTenant> CreateManager()
    {
        return new RolePolicyManager<FakeUser, FakeRole, FakeTenant>(
            Mock.Of<IEksenRoleRepository<FakeRole, FakeTenant>>(),
            _rolePolicies.Object,
            _userRoles.Object,
            Options.Create(_options));
    }

    private EksenRolePolicy<FakeRole, FakeTenant> Stored(FakeRole role, bool isEnabled, params string[] warehouses)
    {
        return new EksenRolePolicy<FakeRole, FakeTenant>(role, "Warehouses", _options.Serialize(new WarehousePolicy(warehouses)), isEnabled);
    }

    private void Given(ICollection<FakeRole> roles, params EksenRolePolicy<FakeRole, FakeTenant>[] policies)
    {
        _userRoles.Setup(x => x.GetRolesByUserIdAsync(_userId, It.IsAny<CancellationToken>())).ReturnsAsync(roles);
        _rolePolicies.Setup(x => x.GetByRoleIdsAsync(It.IsAny<ICollection<EksenRoleId>>(), It.IsAny<CancellationToken>())).ReturnsAsync(policies);
    }

    [Fact]
    public async Task A_Role_Without_The_Restriction_Lifts_It_For_A_User_With_Several_Roles()
    {
        Given([_clerk, _picker], Stored(_clerk, true, "Ankara"));

        var effective = await CreateManager().ResolveForUserAsync(_userId);

        effective.Find<WarehousePolicy>().ShouldBeNull();
    }

    [Fact]
    public async Task A_Disabled_Policy_Does_Not_Restrict()
    {
        Given([_clerk], Stored(_clerk, false, "Ankara"));

        var effective = await CreateManager().ResolveForUserAsync(_userId);

        effective.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public async Task Restrictions_Of_Every_Role_Are_Merged()
    {
        Given([_clerk, _picker], Stored(_clerk, true, "Kayseri"), Stored(_picker, true, "Ankara"));

        var effective = await CreateManager().ResolveForUserAsync(_userId);

        effective.Find<WarehousePolicy>()!.Warehouses.ShouldBe(["Ankara", "Kayseri"]);
    }
}
