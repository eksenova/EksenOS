using Eksen.Identity.Roles;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Eksen.ValueObjects.Emailing;
using Eksen.ValueObjects.Hashing;

namespace Eksen.Identity.EntityFrameworkCore.Tests.Fakes;

public class TestTenant : IEksenTenant
{
    public EksenTenantId Id { get; set; } = new(System.Ulid.NewUlid());
    public TenantName Name { get; set; } = TenantName.Create("Test Tenant");
    public bool IsActive { get; set; } = true;
}

public class TestRole : IEksenRole<TestTenant>
{
    public EksenRoleId Id { get; set; } = new(System.Ulid.NewUlid());
    public RoleName Name { get; set; } = RoleName.Create("TestRole");
    public TestTenant? Tenant { get; set; }

    public void SetName(RoleName roleName) => Name = roleName;
}

public class TestUser : IEksenUser<TestTenant>
{
    public EksenUserId Id { get; set; } = new(System.Ulid.NewUlid());
    public EmailAddress? EmailAddress { get; set; }
    public PasswordHash? PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsPasswordChangeRequired { get; set; }
    public TestTenant? Tenant { get; set; }

    public void SetPasswordHash(PasswordHash? passwordHash) => PasswordHash = passwordHash;
    public void SetActive(bool isActive) => IsActive = isActive;
}

public class SoftDeletableTestRole : IEksenRole<TestTenant>, Eksen.Entities.ISoftDelete
{
    public EksenRoleId Id { get; set; } = new(System.Ulid.NewUlid());
    public RoleName Name { get; set; } = RoleName.Create("TestRole");
    public TestTenant? Tenant { get; set; }
    public bool IsDeleted { get; set; }

    public void SetName(RoleName roleName) => Name = roleName;
}

public class SoftDeletableTestUser : IEksenUser<TestTenant>, Eksen.Entities.ISoftDelete
{
    public EksenUserId Id { get; set; } = new(System.Ulid.NewUlid());
    public EmailAddress? EmailAddress { get; set; }
    public PasswordHash? PasswordHash { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsPasswordChangeRequired { get; set; }
    public TestTenant? Tenant { get; set; }
    public bool IsDeleted { get; set; }

    public void SetPasswordHash(PasswordHash? passwordHash) => PasswordHash = passwordHash;
    public void SetActive(bool isActive) => IsActive = isActive;
}
