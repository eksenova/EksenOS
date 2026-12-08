using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Eksen.OpenApi.Security;

public sealed record OpenApiSecuritySchemeDefinition(
    string Name,
    OpenApiSecurityScheme Scheme,
    IReadOnlyCollection<string> AuthenticationSchemes,
    int Order = 0);

public interface IOpenApiSecuritySchemeProvider
{
    Task<IReadOnlyList<OpenApiSecuritySchemeDefinition>> GetSchemesAsync(
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken);
}

public sealed class EksenOpenApiSecurityOptions
{
    public Dictionary<string, List<string>> SchemeAliases { get; } = new(StringComparer.Ordinal);

    public EksenOpenApiSecurityOptions MapAuthenticationScheme(string scheme, params string[] targets)
    {
        if (!SchemeAliases.TryGetValue(scheme, out var list))
        {
            list = [];
            SchemeAliases[scheme] = list;
        }

        list.AddRange(targets.Where(target => !list.Contains(target, StringComparer.Ordinal)));
        return this;
    }
}

internal static class OperationSecurityMarker
{
    public const string Extension = "x-eksen-authentication-schemes";
}

internal sealed class OperationAuthenticationSchemesTransformer : IOpenApiOperationTransformer
{
    public async Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        if (metadata.OfType<IAllowAnonymous>().Any())
        {
            return;
        }

        var services = context.ApplicationServices;
        var policies = services.GetRequiredService<IAuthorizationPolicyProvider>();
        var authorizeData = metadata.OfType<IAuthorizeData>().ToList();
        var fallback = await policies.GetFallbackPolicyAsync();
        if (authorizeData.Count == 0 && fallback == null)
        {
            return;
        }

        var schemes = await ResolveSchemesAsync(authorizeData, fallback, policies, services.GetRequiredService<IAuthenticationSchemeProvider>());
        var array = new JsonArray();
        foreach (var scheme in schemes)
        {
            array.Add(scheme);
        }

        operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
        operation.Extensions[OperationSecurityMarker.Extension] = new JsonNodeExtension(array);
    }

    private static async Task<IReadOnlyList<string>> ResolveSchemesAsync(
        IReadOnlyList<IAuthorizeData> authorizeData,
        AuthorizationPolicy? fallback,
        IAuthorizationPolicyProvider policies,
        IAuthenticationSchemeProvider authenticationSchemes)
    {
        var schemes = authorizeData
            .Where(data => !string.IsNullOrWhiteSpace(data.AuthenticationSchemes))
            .SelectMany(data => data.AuthenticationSchemes!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();

        foreach (var policyName in authorizeData.Select(data => data.Policy).Where(name => !string.IsNullOrWhiteSpace(name)))
        {
            var policy = await policies.GetPolicyAsync(policyName!);
            schemes.AddRange(policy?.AuthenticationSchemes ?? []);
        }

        if (schemes.Count == 0)
        {
            var policy = authorizeData.Count == 0 ? fallback : await policies.GetDefaultPolicyAsync();
            schemes.AddRange(policy?.AuthenticationSchemes ?? []);
        }

        if (schemes.Count == 0)
        {
            var defaultScheme = await authenticationSchemes.GetDefaultAuthenticateSchemeAsync();
            if (defaultScheme != null)
            {
                schemes.Add(defaultScheme.Name);
            }
        }

        return schemes.Distinct(StringComparer.Ordinal).ToList();
    }
}

internal sealed class SecuritySchemesDocumentTransformer : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var services = context.ApplicationServices;
        var aliases = services.GetService<IOptions<EksenOpenApiSecurityOptions>>()?.Value.SchemeAliases
                      ?? new Dictionary<string, List<string>>();
        var definitions = new List<OpenApiSecuritySchemeDefinition>();
        foreach (var provider in services.GetServices<IOpenApiSecuritySchemeProvider>())
        {
            definitions.AddRange(await provider.GetSchemesAsync(context, cancellationToken));
        }

        definitions = definitions
            .GroupBy(definition => definition.Name, StringComparer.Ordinal)
            .Select(group => group.Last())
            .OrderBy(definition => definition.Order)
            .ToList();

        AddSchemes(document, definitions);
        foreach (var operation in document.Paths.Values
                     .Where(path => path.Operations != null)
                     .SelectMany(path => path.Operations!.Values))
        {
            ApplyRequirements(document, operation, definitions, aliases);
        }
    }

    private static void AddSchemes(OpenApiDocument document, IReadOnlyList<OpenApiSecuritySchemeDefinition> definitions)
    {
        if (definitions.Count == 0)
        {
            return;
        }

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        foreach (var definition in definitions)
        {
            document.Components.SecuritySchemes[definition.Name] = definition.Scheme;
        }
    }

    private static void ApplyRequirements(
        OpenApiDocument document,
        OpenApiOperation operation,
        IReadOnlyList<OpenApiSecuritySchemeDefinition> definitions,
        IReadOnlyDictionary<string, List<string>> aliases)
    {
        if (operation.Extensions == null
            || !operation.Extensions.Remove(OperationSecurityMarker.Extension, out var extension)
            || extension is not JsonNodeExtension { Node: JsonArray array })
        {
            return;
        }

        var schemes = Expand(array.Select(node => node!.GetValue<string>()), aliases);
        foreach (var definition in definitions.Where(definition => definition.AuthenticationSchemes.Any(schemes.Contains)))
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                { new OpenApiSecuritySchemeReference(definition.Name, document), [] }
            });
        }
    }

    private static HashSet<string> Expand(IEnumerable<string> schemes, IReadOnlyDictionary<string, List<string>> aliases)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(schemes);
        while (pending.TryDequeue(out var scheme))
        {
            if (!result.Add(scheme) || !aliases.TryGetValue(scheme, out var targets))
            {
                continue;
            }

            foreach (var target in targets)
            {
                pending.Enqueue(target);
            }
        }

        return result;
    }
}

public static class EksenOpenApiSecurityServiceCollectionExtensions
{
    public static IServiceCollection MapOpenApiAuthenticationScheme(this IServiceCollection services, string scheme, params string[] targets)
    {
        services.Configure<EksenOpenApiSecurityOptions>(options => options.MapAuthenticationScheme(scheme, targets));
        return services;
    }

    public static IServiceCollection AddOpenApiSecuritySchemeProvider<TProvider>(this IServiceCollection services)
        where TProvider : class, IOpenApiSecuritySchemeProvider
    {
        services.AddSingleton<IOpenApiSecuritySchemeProvider, TProvider>();
        return services;
    }

    public static IServiceCollection ConfigureAllOpenApiDocuments(this IServiceCollection services, Action<OpenApiOptions> configure)
    {
        services.ConfigureAll(configure);
        return services;
    }
}
