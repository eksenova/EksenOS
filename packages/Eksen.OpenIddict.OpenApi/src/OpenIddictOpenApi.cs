using System.Text.Json.Nodes;
using Eksen.OpenApi.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict.OpenApi;

public sealed class OpenIddictOpenApiOptions
{
    public const string OAuth2SchemeName = "OAuth2";

    public const string BearerSchemeName = "Bearer";

    public string? BaseUrl { get; set; }

    public string? DefaultClientId { get; set; }

    public bool DocumentEndpoints { get; set; } = true;

    public string EndpointsTag { get; set; } = "Connect";

    public string? EndpointsTagDisplayName { get; set; } = "OpenID Connect";

    public string? EndpointsTagDescription { get; set; }

    public string? OAuth2Description { get; set; }

    public string? BearerDescription { get; set; }

    public List<string> DocumentedGrantTypes { get; set; } = [GrantTypes.AuthorizationCode, GrantTypes.RefreshToken];

    public Dictionary<string, string> ScopeDescriptions { get; set; } = new(StringComparer.Ordinal)
    {
        [Scopes.OpenId] = "OpenID Connect sign-in",
        [Scopes.OfflineAccess] = "Refresh tokens",
        [Scopes.Profile] = "Name and company of the user",
        [Scopes.Email] = "Email address of the user",
        [Scopes.Roles] = "Roles of the user"
    };

    public Dictionary<string, string> EndpointSummaries { get; set; } = new(StringComparer.Ordinal)
    {
        ["authorize"] = "Starts the authorization code flow with PKCE.",
        ["token"] = "Issues and refreshes tokens.",
        ["revoke"] = "Revokes a refresh token.",
        ["logout"] = "Ends the sign-in session."
    };
}

internal static class OpenIddictUrls
{
    public static string Absolute(string path, OpenIddictOpenApiOptions openApiOptions, HttpContext? httpContext)
    {
        var baseUrl = openApiOptions.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl) && httpContext != null)
        {
            var request = httpContext.Request;
            baseUrl = request.Scheme + "://" + request.Host.Value + request.PathBase.Value;
        }

        return string.IsNullOrWhiteSpace(baseUrl) ? path : baseUrl.TrimEnd('/') + path;
    }
}

internal sealed class OpenIddictSecuritySchemeProvider(
    IOptions<EksenOpenIddictOptions> serverOptions,
    OpenIddictOpenApiOptions openApiOptions
) : IOpenApiSecuritySchemeProvider
{
    public Task<IReadOnlyList<OpenApiSecuritySchemeDefinition>> GetSchemesAsync(
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var server = serverOptions.Value;
        var httpContext = context.ApplicationServices.GetService<IHttpContextAccessor>()?.HttpContext;
        var validationScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
        var definitions = new List<OpenApiSecuritySchemeDefinition>();

        if (server.AllowAuthorizationCodeFlow)
        {
            var scheme = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.OAuth2,
                Description = openApiOptions.OAuth2Description,
                Flows = new OpenApiOAuthFlows
                {
                    AuthorizationCode = new OpenApiOAuthFlow
                    {
                        AuthorizationUrl = new Uri(OpenIddictUrls.Absolute(server.AuthorizationEndpoint, openApiOptions, httpContext), UriKind.RelativeOrAbsolute),
                        TokenUrl = new Uri(OpenIddictUrls.Absolute(server.TokenEndpoint, openApiOptions, httpContext), UriKind.RelativeOrAbsolute),
                        RefreshUrl = new Uri(OpenIddictUrls.Absolute(server.TokenEndpoint, openApiOptions, httpContext), UriKind.RelativeOrAbsolute),
                        Scopes = DescribeScopes(server)
                    }
                }
            };

            var defaultScopes = DefaultScopes(server);
            if (defaultScopes.Count > 0)
            {
                var array = new JsonArray();
                foreach (var scope in defaultScopes)
                {
                    array.Add(scope);
                }

                scheme.Extensions = new Dictionary<string, IOpenApiExtension> { ["x-default-scopes"] = new JsonNodeExtension(array) };
            }

            definitions.Add(new OpenApiSecuritySchemeDefinition(OpenIddictOpenApiOptions.OAuth2SchemeName, scheme, [validationScheme], 10));
        }

        definitions.Add(new OpenApiSecuritySchemeDefinition(
            OpenIddictOpenApiOptions.BearerSchemeName,
            new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = openApiOptions.BearerDescription
            },
            [validationScheme],
            20));

        return Task.FromResult<IReadOnlyList<OpenApiSecuritySchemeDefinition>>(definitions);
    }

    internal Dictionary<string, string> DescribeScopes(EksenOpenIddictOptions server)
    {
        var scopes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var scope in server.Scopes)
        {
            scopes[scope] = openApiOptions.ScopeDescriptions.GetValueOrDefault(scope, scope);
        }

        foreach (var scope in server.PermissionScopes)
        {
            scopes[scope.Name] = string.IsNullOrWhiteSpace(scope.Description)
                ? scope.DisplayName
                : scope.DisplayName + " - " + scope.Description;
        }

        return scopes;
    }

    internal IReadOnlyList<string> DefaultScopes(EksenOpenIddictOptions server)
    {
        var client = openApiOptions.DefaultClientId == null
            ? null
            : server.Clients.FirstOrDefault(x => string.Equals(x.ClientId, openApiOptions.DefaultClientId, StringComparison.Ordinal));
        if (client == null)
        {
            return [];
        }

        var scopes = client.Scopes.AsEnumerable();
        if (client.IncludePermissionScopes)
        {
            scopes = scopes.Concat(server.PermissionScopes.Select(x => x.Name));
        }

        return scopes.Distinct(StringComparer.Ordinal).ToList();
    }
}

internal sealed class OpenIddictEndpointsDocumentTransformer(
    IOptions<EksenOpenIddictOptions> serverOptions,
    OpenIddictOpenApiOptions openApiOptions
) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        if (!openApiOptions.DocumentEndpoints)
        {
            return Task.CompletedTask;
        }

        var server = serverOptions.Value;
        document.Tags ??= new HashSet<OpenApiTag>();
        var endpointsTag = new OpenApiTag { Name = openApiOptions.EndpointsTag, Description = openApiOptions.EndpointsTagDescription };
        if (!string.IsNullOrWhiteSpace(openApiOptions.EndpointsTagDisplayName))
        {
            endpointsTag.Extensions = new Dictionary<string, IOpenApiExtension>
            {
                ["x-displayName"] = new JsonNodeExtension(JsonValue.Create(openApiOptions.EndpointsTagDisplayName))
            };
        }

        document.Tags.Add(endpointsTag);
        var tag = new HashSet<OpenApiTagReference> { new(openApiOptions.EndpointsTag, document) };

        if (server.AllowAuthorizationCodeFlow)
        {
            document.Paths[server.AuthorizationEndpoint] = new OpenApiPathItem
            {
                Operations = new Dictionary<HttpMethod, OpenApiOperation>
                {
                    [HttpMethod.Get] = new()
                    {
                        OperationId = "OpenIdConnect_Authorize",
                        Summary = openApiOptions.EndpointSummaries.GetValueOrDefault("authorize"),
                        Tags = tag,
                        Parameters =
                        [
                            Query(Parameters.ClientId, true),
                            Query(Parameters.ResponseType, true, ResponseTypes.Code),
                            Query(Parameters.RedirectUri, true),
                            Query(Parameters.Scope, false),
                            Query(Parameters.State, false),
                            Query(Parameters.CodeChallenge, true),
                            Query(Parameters.CodeChallengeMethod, true, CodeChallengeMethods.Sha256),
                            Query(Parameters.Prompt, false)
                        ],
                        Responses = new OpenApiResponses { ["302"] = new OpenApiResponse { Description = "Redirect" } }
                    }
                }
            };
        }

        document.Paths[server.TokenEndpoint] = new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Post] = new()
                {
                    OperationId = "OpenIdConnect_Token",
                    Summary = openApiOptions.EndpointSummaries.GetValueOrDefault("token"),
                    Tags = tag,
                    RequestBody = Form(TokenForm()),
                    Responses = new OpenApiResponses
                    {
                        ["200"] = Json(TokenResponse()),
                        ["400"] = Json(ErrorResponse())
                    }
                }
            }
        };

        document.Paths[server.RevocationEndpoint] = new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Post] = new()
                {
                    OperationId = "OpenIdConnect_Revoke",
                    Summary = openApiOptions.EndpointSummaries.GetValueOrDefault("revoke"),
                    Tags = tag,
                    RequestBody = Form(Object(("token", String()), ("token_type_hint", String()), ("client_id", String()))),
                    Responses = new OpenApiResponses { ["200"] = new OpenApiResponse { Description = "OK" } }
                }
            }
        };

        document.Paths[server.EndSessionEndpoint] = new OpenApiPathItem
        {
            Operations = new Dictionary<HttpMethod, OpenApiOperation>
            {
                [HttpMethod.Post] = new()
                {
                    OperationId = "OpenIdConnect_Logout",
                    Summary = openApiOptions.EndpointSummaries.GetValueOrDefault("logout"),
                    Tags = tag,
                    Responses = new OpenApiResponses { ["302"] = new OpenApiResponse { Description = "Redirect" } }
                }
            }
        };

        return Task.CompletedTask;
    }

    private OpenApiSchema TokenForm()
    {
        var grantType = String();
        grantType.Enum = openApiOptions.DocumentedGrantTypes.Select(value => (JsonNode)JsonValue.Create(value)!).ToList();
        var schema = Object(
            ("grant_type", grantType),
            ("client_id", String()),
            ("code", String()),
            ("redirect_uri", String()),
            ("code_verifier", String()),
            ("refresh_token", String()),
            ("scope", String()));
        schema.Required = new HashSet<string> { "grant_type", "client_id" };
        return schema;
    }

    private static OpenApiSchema TokenResponse()
    {
        return Object(
            ("access_token", String()),
            ("token_type", String()),
            ("expires_in", new OpenApiSchema { Type = JsonSchemaType.Integer }),
            ("refresh_token", String()),
            ("id_token", String()),
            ("scope", String()));
    }

    private static OpenApiSchema ErrorResponse()
    {
        return Object(("error", String()), ("error_description", String()));
    }

    private static OpenApiSchema String()
    {
        return new OpenApiSchema { Type = JsonSchemaType.String };
    }

    private static OpenApiSchema Object(params (string Name, OpenApiSchema Schema)[] properties)
    {
        return new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Properties = properties.ToDictionary(x => x.Name, x => (IOpenApiSchema)x.Schema)
        };
    }

    private static OpenApiParameter Query(string name, bool required, string? value = null)
    {
        var schema = String();
        if (value != null)
        {
            schema.Enum = [JsonValue.Create(value)!];
        }

        return new OpenApiParameter { Name = name, In = ParameterLocation.Query, Required = required, Schema = schema };
    }

    private static OpenApiRequestBody Form(OpenApiSchema schema)
    {
        return new OpenApiRequestBody
        {
            Required = true,
            Content = new Dictionary<string, OpenApiMediaType> { ["application/x-www-form-urlencoded"] = new() { Schema = schema } }
        };
    }

    private static OpenApiResponse Json(OpenApiSchema schema)
    {
        return new OpenApiResponse
        {
            Description = "OK",
            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = schema } }
        };
    }
}

public static class OpenIddictOpenApiExtensions
{
    public static IEksenOpenIddictBuilder AddOpenApiSupport(this IEksenOpenIddictBuilder builder, Action<OpenIddictOpenApiOptions>? configure = null)
    {
        var options = new OpenIddictOpenApiOptions();
        configure?.Invoke(options);
        var services = builder.EksenBuilder.Services;
        services.AddHttpContextAccessor();
        services.AddSingleton(options);
        services.AddOpenApiSecuritySchemeProvider<OpenIddictSecuritySchemeProvider>();
        services.ConfigureAll<OpenApiOptions>(openApi => openApi.AddDocumentTransformer<OpenIddictEndpointsDocumentTransformer>());
        return builder;
    }
}
