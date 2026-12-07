using System.Security.Claims;
using Eksen.ErrorHandling;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;
using OidcPermissions = OpenIddict.Abstractions.OpenIddictConstants.Permissions;

namespace Eksen.OpenIddict.Tests;

public sealed class OpenIddictTests
{
    private static readonly ErrorDescriptor UserInactive = new(ErrorType.Authorization, "Tests");

    private sealed class DenyingValidator : IAccountStatusValidator
    {
        public Task<AccountStatusResult> ValidateAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(AccountStatusResult.Denied(UserInactive.Raise()));
        }
    }

    [Fact]
    public void Public_Dashboard_Client_Gets_Token_Revocation_Password_Refresh_And_Its_Scopes()
    {
        var descriptor = OpenIddictClientSynchronizer.CreateDescriptor(new EksenOpenIddictClient
        {
            ClientId = "dashboard",
            DisplayName = "Dashboard",
            AllowPasswordFlow = true,
            AllowRefreshTokenFlow = true,
            CustomGrantTypes = ["urn:test:impersonation"],
            Scopes = ["openid", "offline_access", "profile"]
        });

        Assert.Equal(ClientTypes.Public, descriptor.ClientType);
        Assert.Contains(OidcPermissions.Endpoints.Token, descriptor.Permissions);
        Assert.Contains(OidcPermissions.Endpoints.Revocation, descriptor.Permissions);
        Assert.Contains(OidcPermissions.GrantTypes.Password, descriptor.Permissions);
        Assert.Contains(OidcPermissions.GrantTypes.RefreshToken, descriptor.Permissions);
        Assert.Contains(OidcPermissions.Prefixes.GrantType + "urn:test:impersonation", descriptor.Permissions);
        Assert.Contains(OidcPermissions.Prefixes.Scope + "profile", descriptor.Permissions);
        Assert.DoesNotContain(OidcPermissions.GrantTypes.ClientCredentials, descriptor.Permissions);
        Assert.DoesNotContain(OidcPermissions.Prefixes.Scope + "openid", descriptor.Permissions);
    }

    [Fact]
    public void Client_With_A_Secret_Is_Confidential()
    {
        var descriptor = OpenIddictClientSynchronizer.CreateDescriptor(new EksenOpenIddictClient
        {
            ClientId = "erp",
            ClientSecret = "secret",
            DisplayName = "ERP",
            AllowClientCredentialsFlow = true
        });

        Assert.Equal(ClientTypes.Confidential, descriptor.ClientType);
        Assert.Contains(OidcPermissions.GrantTypes.ClientCredentials, descriptor.Permissions);
    }

    [Fact]
    public async Task Account_Status_Middleware_Throws_The_Validator_Error_For_User_Tokens()
    {
        var services = new ServiceCollection();
        services.AddScoped<IAccountStatusValidator, DenyingValidator>();
        await using var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(Claims.Subject, "01J0000000000000000000000A")], "Bearer"));

        var nextCalled = false;
        var middleware = new AccountStatusMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var exception = await Assert.ThrowsAsync<EksenException>(() => middleware.InvokeAsync(context));
        Assert.Equal(UserInactive.Code, exception.Descriptor.Code);
        Assert.False(nextCalled);
    }

    [Fact]
    public async Task Account_Status_Middleware_Skips_Client_Credential_Tokens()
    {
        var services = new ServiceCollection();
        services.AddScoped<IAccountStatusValidator, DenyingValidator>();
        await using var provider = services.BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = provider };
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(Claims.Subject, "erp"),
            new Claim(Claims.ClientId, "erp")
        ], "Bearer"));

        var nextCalled = false;
        var middleware = new AccountStatusMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(context);
        Assert.True(nextCalled);
    }
}
