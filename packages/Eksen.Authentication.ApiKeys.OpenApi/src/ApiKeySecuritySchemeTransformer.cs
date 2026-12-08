using Eksen.Authentication.ApiKeys.AspNetCore;
using Eksen.OpenApi.Security;
using Eksen.ValueObjects.Entities;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Eksen.Authentication.ApiKeys.OpenApi;

public sealed class ApiKeySecuritySchemeProvider<TApiKey, TId>(
    EksenApiKeyAspNetCoreOptions<TApiKey, TId> options,
    ApiKeyOpenApiOptions openApiOptions
) : IOpenApiSecuritySchemeProvider
    where TApiKey : class, IEksenApiKey<TId>
    where TId : IEntityId<TId, System.Ulid>
{
    public Task<IReadOnlyList<OpenApiSecuritySchemeDefinition>> GetSchemesAsync(
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var scheme = options.AuthenticationMethod switch
        {
            CustomHeaderAuthenticationMethod customHeader => new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                Name = customHeader.HeaderName,
                In = ParameterLocation.Header,
                Description = openApiOptions.Description ?? $"API key sent in the '{customHeader.HeaderName}' header."
            },
            AuthorizationHeaderAuthenticationMethod authorizationHeader => new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = authorizationHeader.Scheme,
                BearerFormat = "API Key",
                Description = openApiOptions.Description ?? $"API key sent in the Authorization header with the '{authorizationHeader.Scheme}' scheme."
            },
            _ => throw new NotSupportedException(
                $"Authentication method type '{options.AuthenticationMethod.GetType().Name}' is not supported for OpenAPI security scheme generation.")
        };

        IReadOnlyList<OpenApiSecuritySchemeDefinition> definitions =
        [
            new(openApiOptions.SchemeName ?? options.Scheme, scheme, [options.Scheme], openApiOptions.Order)
        ];
        return Task.FromResult(definitions);
    }
}

public sealed class ApiKeyOpenApiOptions
{
    public string? SchemeName { get; set; }

    public string? Description { get; set; }

    public int Order { get; set; } = 30;
}
