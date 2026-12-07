using System.Security.Claims;
using Eksen.ErrorHandling;
using Microsoft.AspNetCore.Http;
using OpenIddict.Abstractions;

namespace Eksen.OpenIddict;

public sealed record AccountStatusResult(bool IsAllowed, ErrorInstance? Error)
{
    public static AccountStatusResult Allowed { get; } = new(true, null);

    public static AccountStatusResult Denied(ErrorInstance error)
    {
        return new AccountStatusResult(false, error);
    }
}

public interface IAccountStatusValidator
{
    Task<AccountStatusResult> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default);
}

internal sealed class AllowAllAccountStatusValidator : IAccountStatusValidator
{
    public Task<AccountStatusResult> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(AccountStatusResult.Allowed);
    }
}

public sealed record GrantResult(ClaimsPrincipal? Principal, string? Error, string? ErrorDescription)
{
    public static GrantResult Success(ClaimsPrincipal principal)
    {
        return new GrantResult(principal, null, null);
    }

    public static GrantResult Failure(string error, string description)
    {
        return new GrantResult(null, error, description);
    }
}

public interface IEksenGrantHandler
{
    string GrantType { get; }

    Task<GrantResult> HandleAsync(
        OpenIddictRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken = default);
}
