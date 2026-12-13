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

    private sealed class DictionaryFormatter(Dictionary<string, string> messages) : IErrorFormatter
    {
        public string FormatError(IErrorData errorData)
        {
            return messages.GetValueOrDefault(errorData.Descriptor.Code, "Errors." + errorData.Descriptor.Code);
        }
    }

    [Theory]
    [InlineData(true, "E-posta adresi ya da parola hatalı.")]
    [InlineData(false, "The e-mail address or password is incorrect.")]
    public void Token_Errors_Use_The_Host_Translation_And_Fall_Back_To_English(bool translated, string expected)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IErrorFormatter>(new DictionaryFormatter(translated
            ? new Dictionary<string, string> { [OpenIddictErrors.InvalidCredentials.Code] = "E-posta adresi ya da parola hatalı." }
            : []));
        using var provider = services.BuildServiceProvider();

        var description = TokenResponses.Describe(provider, OpenIddictErrors.InvalidCredentials.Raise());

        Assert.Equal(expected, description);
    }

    [Fact]
    public void Authorization_Code_Client_Gets_Pkce_Its_Redirect_Uris_And_Every_Permission_Scope_When_Asked()
    {
        var scopes = EksenPermissionScopes.FromPermissionGroups(
            ["Orders.Get", "Orders.GetList", "Orders.Create"],
            group => new EksenPermissionScopeGroup(group, null, group + " (read)", null));

        var descriptor = OpenIddictClientSynchronizer.CreateDescriptor(new EksenOpenIddictClient
        {
            ClientId = "scalar",
            DisplayName = "Scalar",
            AllowAuthorizationCodeFlow = true,
            AllowRefreshTokenFlow = true,
            RedirectUris = ["https://api.example.test/scalar/"],
            Scopes = ["openid", "offline_access"],
            IncludePermissionScopes = true
        }, scopes);

        Assert.Equal(ClientTypes.Public, descriptor.ClientType);
        Assert.Equal(ConsentTypes.Implicit, descriptor.ConsentType);
        Assert.Contains(OidcPermissions.Endpoints.Authorization, descriptor.Permissions);
        Assert.Contains(OidcPermissions.GrantTypes.AuthorizationCode, descriptor.Permissions);
        Assert.Contains(OidcPermissions.ResponseTypes.Code, descriptor.Permissions);
        Assert.Contains(Requirements.Features.ProofKeyForCodeExchange, descriptor.Requirements);
        Assert.Equal([new Uri("https://api.example.test/scalar/")], descriptor.RedirectUris);
        Assert.Contains(OidcPermissions.Prefixes.Scope + "orders", descriptor.Permissions);
        Assert.Contains(OidcPermissions.Prefixes.Scope + "orders.read", descriptor.Permissions);
        Assert.DoesNotContain(OidcPermissions.GrantTypes.Password, descriptor.Permissions);
        Assert.DoesNotContain(OidcPermissions.GrantTypes.ClientCredentials, descriptor.Permissions);
    }

    [Fact]
    public void Permission_Groups_Become_A_Full_Scope_And_A_Read_Scope_With_Snake_Case_Names()
    {
        var scopes = EksenPermissionScopes.FromPermissionGroups(
            ["BillingTerms.Get", "BillingTerms.GetList", "BillingTerms.Approve", "PersonalData.View", "Tenants.Impersonate"],
            group => new EksenPermissionScopeGroup(group + " name", group + " text", group + " read", null));

        Assert.Equal(["billing_terms", "billing_terms.read", "personal_data", "tenants"], scopes.Select(x => x.Name));
        Assert.Equal(["BillingTerms.Get", "BillingTerms.GetList", "BillingTerms.Approve"], scopes[0].Permissions);
        Assert.Equal(["BillingTerms.Get", "BillingTerms.GetList"], scopes[1].Permissions);
        Assert.Equal("BillingTerms read", scopes[1].DisplayName);
        Assert.Equal(["PersonalData.View"], scopes[2].Permissions);
    }

    [Fact]
    public void Group_Named_Like_A_Standard_Scope_Gets_The_All_Suffix_So_It_Never_Limits_Ordinary_Tokens()
    {
        var scopes = EksenPermissionScopes.FromPermissionGroups(
            ["Roles.Get", "Roles.Create", "Profile.Update"],
            group => new EksenPermissionScopeGroup(group, null, group + " read", null));

        Assert.Equal(["roles.all", "roles.read", "profile.all"], scopes.Select(x => x.Name));
    }

    [Theory]
    [InlineData("APIKeys", "api_keys")]
    [InlineData("HostSettings", "host_settings")]
    [InlineData("Users", "users")]
    [InlineData("Reports.Export", "reports_export")]
    public void Scope_Names_Are_Snake_Case(string group, string expected)
    {
        Assert.Equal(expected, EksenPermissionScopes.ToScopeName(group));
    }

    private static EksenOpenIddictOptions ScopedOptions()
    {
        return new EksenOpenIddictOptions
        {
            PermissionScopes =
            [
                new EksenPermissionScope { Name = "orders", DisplayName = "Orders", Permissions = ["Orders.Get", "Orders.Create"] },
                new EksenPermissionScope { Name = "orders.read", DisplayName = "Orders read", Permissions = ["Orders.Get"] },
                new EksenPermissionScope { Name = "payments", DisplayName = "Payments", Permissions = ["Payments.Get"] }
            ],
            Clients =
            [
                new EksenOpenIddictClient { ClientId = "dashboard", DisplayName = "Dashboard" },
                new EksenOpenIddictClient { ClientId = "partner", DisplayName = "Partner", RequirePermissionScopes = true }
            ]
        };
    }

    private static ClaimsPrincipal Token(string clientId, params string[] scopes)
    {
        var identity = new ClaimsIdentity([new Claim(Claims.Subject, "01J0000000000000000000000A"), new Claim(Claims.ClientId, clientId)], "Bearer");
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes);
        return principal;
    }

    [Fact]
    public void Token_With_Permission_Scopes_Is_Limited_To_The_Union_Of_Their_Permissions()
    {
        var allowed = OpenIddictPermissionScopeLimiter.Resolve(Token("partner", "openid", "orders.read", "payments"), ScopedOptions());

        Assert.NotNull(allowed);
        Assert.Equal(["Orders.Get", "Payments.Get"], allowed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void First_Party_Token_Without_Permission_Scopes_Keeps_All_Of_The_Users_Permissions()
    {
        Assert.Null(OpenIddictPermissionScopeLimiter.Resolve(Token("dashboard", "openid", "profile"), ScopedOptions()));
    }

    [Fact]
    public void Client_That_Requires_Permission_Scopes_Gets_Nothing_Without_Them()
    {
        var allowed = OpenIddictPermissionScopeLimiter.Resolve(Token("partner", "openid"), ScopedOptions());

        Assert.NotNull(allowed);
        Assert.Empty(allowed);
    }

    [Theory]
    [InlineData("/connect/authorize?client_id=scalar&response_type=code", true)]
    [InlineData("/CONNECT/authorize?client_id=scalar", true)]
    [InlineData("https://evil.test/connect/authorize", false)]
    [InlineData("//evil.test/connect/authorize", false)]
    [InlineData("/\\evil.test/connect/authorize", false)]
    [InlineData("/connect/token", false)]
    [InlineData("", false)]
    public void Login_Only_Returns_To_The_Authorization_Endpoint(string returnUrl, bool allowed)
    {
        Assert.Equal(allowed, LoginRedirect.IsAllowed(returnUrl, PathString.Empty, new EksenOpenIddictOptions()));
    }

    [Fact]
    public void Login_Return_Url_Honours_The_Path_Base()
    {
        Assert.True(LoginRedirect.IsAllowed("/api/connect/authorize?x=1", new PathString("/api"), new EksenOpenIddictOptions()));
        Assert.False(LoginRedirect.IsAllowed("/connect/authorize?x=1", new PathString("/api"), new EksenOpenIddictOptions()));
    }

    private sealed class HostBranding : IEksenLoginBrandingProvider
    {
        public EksenLoginBranding? GetBranding(HttpContext httpContext)
        {
            return httpContext.Request.Host.Host == "login.harbor.example"
                ? new EksenLoginBranding("Harbor Market", "/brand/harbor.png", "/brand/harbor.ico", "#003982")
                : null;
        }
    }

    [Theory]
    [InlineData("login.harbor.example", "Harbor Market", "/brand/harbor.png", "#003982")]
    [InlineData("login.example", "Marketplace", "/brand/marketplace.svg", "#1f3f73")]
    public async Task Login_Page_Shows_The_Branding_Of_The_Request(string host, string productName, string logoUrl, string accent)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddAntiforgery();
        services.AddSingleton<IEksenLoginBrandingProvider, HostBranding>();
        await using var provider = services.BuildServiceProvider();
        var options = new EksenOpenIddictOptions();
        options.Login.ProductName = "Marketplace";
        options.Login.LogoUrl = "/brand/marketplace.svg";
        var httpContext = new DefaultHttpContext { RequestServices = provider };
        httpContext.Request.Host = new HostString(host);
        httpContext.Response.Body = new MemoryStream();

        await LoginPage.Render(httpContext, options, "/connect/authorize", email: null, error: null).ExecuteAsync(httpContext);

        httpContext.Response.Body.Position = 0;
        var html = await new StreamReader(httpContext.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken);
        Assert.Contains("alt=\"" + productName + "\"", html);
        Assert.Contains("src=\"" + logoUrl + "\"", html);
        Assert.Contains(accent, html);
    }
}
