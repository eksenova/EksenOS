using Microsoft.Extensions.Options;

namespace Eksen.OpenIddict.OpenApi.Tests;

public sealed class OpenIddictOpenApiTests
{
    private static EksenOpenIddictOptions Server()
    {
        return new EksenOpenIddictOptions
        {
            Scopes = ["openid", "offline_access", "profile"],
            PermissionScopes =
            [
                new EksenPermissionScope { Name = "orders", DisplayName = "Orders", Description = "Place and change orders", Permissions = ["Orders.Create"] },
                new EksenPermissionScope { Name = "orders.read", DisplayName = "Orders (read)", Permissions = ["Orders.Get"] }
            ],
            Clients =
            [
                new EksenOpenIddictClient { ClientId = "docs", DisplayName = "Docs", Scopes = ["openid", "offline_access"], IncludePermissionScopes = true },
                new EksenOpenIddictClient { ClientId = "dashboard", DisplayName = "Dashboard", Scopes = ["openid", "profile"] }
            ]
        };
    }

    private static OpenIddictSecuritySchemeProvider Provider(string? defaultClientId)
    {
        return new OpenIddictSecuritySchemeProvider(
            Options.Create(Server()),
            new OpenIddictOpenApiOptions { DefaultClientId = defaultClientId, ScopeDescriptions = { ["openid"] = "Sign-in" } });
    }

    [Fact]
    public void Scopes_Are_Described_With_Permission_Scope_Names_And_Descriptions()
    {
        var scopes = Provider("docs").DescribeScopes(Server());

        Assert.Equal("Sign-in", scopes["openid"]);
        Assert.Equal("Name and company of the user", scopes["profile"]);
        Assert.Equal("Orders - Place and change orders", scopes["orders"]);
        Assert.Equal("Orders (read)", scopes["orders.read"]);
    }

    [Fact]
    public void Default_Scopes_Are_Every_Scope_The_Documentation_Client_May_Request()
    {
        Assert.Equal(["openid", "offline_access", "orders", "orders.read"], Provider("docs").DefaultScopes(Server()));
    }

    [Fact]
    public void Default_Scopes_Are_Empty_Without_A_Known_Documentation_Client()
    {
        Assert.Empty(Provider(null).DefaultScopes(Server()));
        Assert.Empty(Provider("missing").DefaultScopes(Server()));
    }
}
