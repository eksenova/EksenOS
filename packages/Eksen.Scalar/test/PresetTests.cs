using System.Net;
using Eksen.TestBase;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Scalar.AspNetCore;
using Shouldly;

namespace Eksen.Scalar.Tests;

public class PresetTests : EksenUnitTestBase
{
    [Fact]
    public async Task Defaults_Hide_The_Client_Button_And_Persist_Authentication()
    {
        await using var host = await ScalarTestHost.StartAsync(scalar => scalar.WithEksenDefaults());

        var html = await host.GetReferenceHtmlAsync();

        html.ShouldContain("\"hideClientButton\":true");
        html.ShouldContain("\"persistAuth\":true");
        html.ShouldContain("\"showOperationId\":true");
    }

    [Fact]
    public async Task OAuth2_Preset_Uses_Authorization_Code_With_Pkce_The_Client_And_The_Selected_Scopes()
    {
        await using var host = await ScalarTestHost.StartAsync(scalar => scalar.WithEksenOAuth2(oauth =>
        {
            oauth.ClientId = "docs";
            oauth.RedirectUri = "https://api.example.test/scalar/";
            oauth.SelectedScopes.Add("openid");
            oauth.SelectedScopes.Add("orders");
        }));

        var html = await host.GetReferenceHtmlAsync();

        html.ShouldContain("\"preferredSecurityScheme\":[\"OAuth2\"]");
        html.ShouldContain("\"authorizationCode\"");
        html.ShouldContain("\"x-scalar-client-id\":\"docs\"");
        html.ShouldContain("\"x-usePkce\":\"SHA-256\"");
        html.ShouldContain("\"x-scalar-credentials-location\":\"body\"");
        html.ShouldContain("\"x-scalar-redirect-uri\":\"https://api.example.test/scalar/\"");
        html.ShouldContain("\"selectedScopes\":[\"openid\",\"orders\"]");
        html.ShouldNotContain("\"password\":{");
        html.ShouldNotContain("\"clientCredentials\"");
    }

    [Fact]
    public async Task Sidebar_Labels_And_Code_Tabs_Are_Injected_With_Their_Configuration()
    {
        await using var host = await ScalarTestHost.StartAsync(scalar => scalar
            .WithEksenSidebarLabelsPlugin(new Dictionary<string, string> { ["Introduction"] = "Genel Bakış" })
            .WithEksenCodeTabsPlugin());

        var html = await host.GetReferenceHtmlAsync();

        html.ShouldContain("window.__eksenScalarSidebarLabelsConfig = {\"labels\":{\"Introduction\":\"Genel Bakış\"}}");
        html.ShouldContain("__eksenScalarCodeTabsLoaded");
    }

    [Fact]
    public async Task Root_Redirects_To_The_Reference()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.MapEksenScalarRootRedirect();
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(app.Urls.First()) };

        var response = await client.GetAsync("/", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().ShouldBe("/scalar");
        await app.StopAsync();
    }
}
