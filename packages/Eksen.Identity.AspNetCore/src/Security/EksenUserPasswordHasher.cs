using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Eksen.Identity.AspNetCore.Security;

public sealed class EksenPasswordHashingOptions
{
    public const int DefaultWorkFactor = 10;

    public int WorkFactor { get; set; } = DefaultWorkFactor;
}

public sealed class EksenUserPasswordHasher<TUser, TTenant> : IPasswordHasher<TUser>
    where TUser : class, IEksenUser<TTenant>
    where TTenant : class, IEksenTenant
{
    private readonly int _workFactor;

    public EksenUserPasswordHasher() : this(Options.Create(new EksenPasswordHashingOptions()))
    {
    }

    public EksenUserPasswordHasher(IOptions<EksenPasswordHashingOptions> options)
    {
        _workFactor = options.Value.WorkFactor;
    }

    public string HashPassword(TUser user, string password)
    {
        var salt = BCrypt.Net.BCrypt.GenerateSalt(workFactor: _workFactor);
        return BCrypt.Net.BCrypt.HashPassword(password, salt);
    }

    public PasswordVerificationResult VerifyHashedPassword(
        TUser user,
        string hashedPassword,
        string providedPassword)
    {
        var passwordValid = BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword);
        return passwordValid
            ? PasswordVerificationResult.Success
            : PasswordVerificationResult.Failed;
    }
}