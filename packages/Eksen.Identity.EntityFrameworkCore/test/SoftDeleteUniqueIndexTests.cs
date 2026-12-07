using Eksen.Identity.EntityFrameworkCore.Tests.Fakes;
using Eksen.Identity.Roles;
using Eksen.TestBase;
using Eksen.ValueObjects.Emailing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace Eksen.Identity.EntityFrameworkCore.Tests;

public class SoftDeleteUniqueIndexTests : EksenUnitTestBase, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SoftDeleteIdentityTestDbContext _dbContext;

    public SoftDeleteUniqueIndexTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<SoftDeleteIdentityTestDbContext>()
            .UseSqlite(_connection)
            .Options;

        _dbContext = new SoftDeleteIdentityTestDbContext(options);
        _dbContext.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Deleted_User_Should_Free_Its_Email_Address()
    {
        var email = EmailAddress.Create("serkan.aydin@example.test");
        _dbContext.Users.Add(new SoftDeletableTestUser { EmailAddress = email, IsDeleted = true });
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        _dbContext.Users.Add(new SoftDeletableTestUser { EmailAddress = email });

        await Should.NotThrowAsync(() => _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Live_Users_Should_Not_Share_An_Email_Address()
    {
        var email = EmailAddress.Create("serkan.aydin@example.test");
        _dbContext.Users.Add(new SoftDeletableTestUser { EmailAddress = email });
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        _dbContext.Users.Add(new SoftDeletableTestUser { EmailAddress = email });

        await Should.ThrowAsync<DbUpdateException>(() => _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Deleted_Role_Should_Free_Its_Name()
    {
        var name = RoleName.Create("Okuma Sorumlusu");
        _dbContext.Roles.Add(new SoftDeletableTestRole { Name = name, IsDeleted = true });
        await _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken);

        _dbContext.Roles.Add(new SoftDeletableTestRole { Name = name });

        await Should.NotThrowAsync(() => _dbContext.SaveChangesAsync(TestContext.Current.CancellationToken));
    }
}
