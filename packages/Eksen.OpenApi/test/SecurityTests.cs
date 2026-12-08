using System.Text.Json.Nodes;
using Eksen.OpenApi.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;
using Shouldly;

namespace Eksen.OpenApi.Tests;

[ApiController, Route("payments")]
public sealed class SecurityPaymentsController : ControllerBase
{
    [HttpGet("public"), AllowAnonymous]
    public string Public() => "ok";

    [HttpGet("keys"), Authorize(AuthenticationSchemes = "Keys")]
    public string KeysOnly() => "ok";

    [HttpGet("default"), Authorize]
    public string DefaultScheme() => "ok";

    [HttpGet("open")]
    public string NoAuthorize() => "ok";

    [HttpGet("old"), Authorize, Obsolete("Use /payments/default.")]
    public string Old() => "ok";

    [HttpPost("upload"), Authorize, StreamedUpload(FileFieldName = "archive", AcceptsContentRange = true)]
    public string Upload() => "ok";
}

internal sealed class FakeSchemeProvider : IOpenApiSecuritySchemeProvider
{
    public Task<IReadOnlyList<OpenApiSecuritySchemeDefinition>> GetSchemesAsync(OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<OpenApiSecuritySchemeDefinition> definitions =
        [
            new("ApiKey", new OpenApiSecurityScheme { Type = SecuritySchemeType.ApiKey, Name = "X-Key", In = ParameterLocation.Header }, ["Keys"], 2),
            new("Bearer", new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = "bearer" }, ["Tokens"], 1)
        ];
        return Task.FromResult(definitions);
    }
}

public class SecurityTests
{
    private static async Task<JsonNode> GenerateAsync(string documentName = "v1")
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(SecurityPaymentsController).Assembly);
        builder.Services.AddAuthentication("Combined")
            .AddScheme<AuthenticationSchemeOptions, NoopAuthenticationHandler>("Keys", null)
            .AddScheme<AuthenticationSchemeOptions, NoopAuthenticationHandler>("Tokens", null)
            .AddPolicyScheme("Combined", "Combined", options => options.ForwardDefault = "Tokens");
        builder.Services.AddAuthorization();
        builder.Services.AddOpenApiSecuritySchemeProvider<FakeSchemeProvider>();
        builder.Services.MapOpenApiAuthenticationScheme("Combined", "Tokens", "Keys");
        builder.Services.AddOpenApi(documentName, options => options.UseEksenDocumentScope(OpenApiDocumentScope.Public));

        await using var app = builder.Build();
        app.MapControllers();
        app.MapOpenApi();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        var document = JsonNode.Parse(await client.GetStringAsync($"/openapi/{documentName}.json"))!;
        await app.StopAsync();
        return document;
    }

    private static IEnumerable<string> SchemesOf(JsonNode document, string path, string method = "get")
    {
        var security = document["paths"]![path]![method]!["security"]?.AsArray();
        return security?.SelectMany(requirement => requirement!.AsObject().Select(entry => entry.Key)) ?? [];
    }

    [Fact]
    public async Task Anonymous_And_Unprotected_Operations_Have_No_Requirement()
    {
        var document = await GenerateAsync();

        SchemesOf(document, "/payments/public").ShouldBeEmpty();
        SchemesOf(document, "/payments/open").ShouldBeEmpty();
    }

    [Fact]
    public async Task Operation_Gets_Only_The_Schemes_That_Can_Authenticate_It()
    {
        var document = await GenerateAsync();

        SchemesOf(document, "/payments/keys").ShouldBe(["ApiKey"]);
    }

    [Fact]
    public async Task Policy_Scheme_Alias_Expands_To_Every_Target_In_Provider_Order()
    {
        var document = await GenerateAsync();

        SchemesOf(document, "/payments/default").ShouldBe(["Bearer", "ApiKey"]);
        document["components"]!["securitySchemes"]!.AsObject().Select(x => x.Key).ShouldBe(["Bearer", "ApiKey"]);
        document.ToJsonString().ShouldNotContain("x-eksen-authentication-schemes");
    }

    [Fact]
    public async Task Named_Documents_Get_The_Security_Layer_Too()
    {
        var document = await GenerateAsync("partners");

        SchemesOf(document, "/payments/keys").ShouldBe(["ApiKey"]);
    }

    [Fact]
    public async Task Obsolete_Action_Is_Deprecated_With_Its_Message()
    {
        var document = await GenerateAsync();

        var operation = document["paths"]!["/payments/old"]!["get"]!;
        operation["deprecated"]!.GetValue<bool>().ShouldBeTrue();
        operation["description"]!.GetValue<string>().ShouldContain("Use /payments/default.");
    }

    [Fact]
    public async Task Streamed_Upload_Describes_Both_Body_Forms_And_The_Range_Header()
    {
        var document = await GenerateAsync();

        var operation = document["paths"]!["/payments/upload"]!["post"]!;
        var content = operation["requestBody"]!["content"]!.AsObject();
        content.Select(x => x.Key).ShouldBe(["multipart/form-data", "application/octet-stream"], ignoreOrder: true);
        content["multipart/form-data"]!["schema"]!["required"]!.AsArray().Select(x => x!.GetValue<string>()).ShouldBe(["archive"]);
        operation["parameters"]!.AsArray().Select(x => x!["name"]!.GetValue<string>()).ShouldContain("Content-Range");
    }
}

internal sealed class NoopAuthenticationHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => Task.FromResult(AuthenticateResult.NoResult());
}
