using Eksen.ApiDocs;
using Eksen.OpenApi.Security;
using Eksen.Scalar;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

#pragma warning disable IDE0130

namespace Microsoft.Extensions.DependencyInjection;

public sealed record ApiDocAccessInput(string? Password);

public static class EksenApiDocsExtensions
{
    private const string ProfileItemKey = "Eksen.ApiDocs.ScalarProfile";

    public static IServiceCollection AddEksenApiDocs(this IServiceCollection services, Action<EksenApiDocsOptions>? configure = null)
    {
        services.AddOptions<EksenApiDocsOptions>();
        if (configure != null)
        {
            services.Configure(configure);
        }

        services.AddHttpContextAccessor();
        services.AddDataProtection();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IPasswordHasher<ApiDocProfile>, PasswordHasher<ApiDocProfile>>();
        services.TryAddScoped<IApiDocDocumentService, ApiDocDocumentService>();
        services.TryAddScoped<IApiDocAccessService, ApiDocAccessService>();
        services.TryAddScoped<IApiDocProfileManager, ApiDocProfileManager>();
        services.ConfigureAllOpenApiDocuments(options => options.AddDocumentTransformer<ApiDocViewDocumentTransformer>());
        services.PostConfigureAll<OpenApiOptions>(options => options.AddDocumentTransformer<ApiDocSectionsDocumentTransformer>());
        return services;
    }

    public static RouteHandlerBuilder MapEksenApiDocProfileDocuments(this IEndpointRouteBuilder endpoints)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<EksenApiDocsOptions>>().Value;
        var route = options.DocumentRoute.TrimEnd('/');

        endpoints.MapGet(route + "/profiles/{slug}.json", async (string slug, HttpContext httpContext) =>
            {
                var profile = await FindActiveAsync(httpContext, slug);
                if (profile == null)
                {
                    return Results.NotFound();
                }

                var services = httpContext.RequestServices;
                if (!services.GetRequiredService<IApiDocAccessService>().CanRead(profile, httpContext))
                {
                    return Results.Unauthorized();
                }

                var json = await services.GetRequiredService<IApiDocDocumentService>()
                    .RenderJsonAsync(ApiDocView.ForProfile(profile), httpContext.RequestAborted);
                httpContext.Response.Headers.CacheControl = "no-store";
                return Results.Content(json, "application/json; charset=utf-8");
            })
            .ExcludeFromDescription()
            .AllowAnonymous();

        return endpoints.MapPost(route + "/profiles/{slug}/access", async (string slug, ApiDocAccessInput input, HttpContext httpContext) =>
            {
                var profile = await FindActiveAsync(httpContext, slug);
                if (profile == null || profile.AccessType != ApiDocAccessType.Password)
                {
                    return Results.NotFound();
                }

                try
                {
                    var token = await httpContext.RequestServices.GetRequiredService<IApiDocAccessService>()
                        .IssueAsync(profile, input.Password ?? string.Empty, httpContext.RequestAborted);
                    httpContext.Response.Headers.CacheControl = "no-store";
                    return Results.Ok(new { accessToken = token.Token, expirationTime = token.ExpirationTime });
                }
                catch (Eksen.ErrorHandling.EksenException exception) when (exception.Descriptor.Code == ApiDocErrors.AccessDenied.Code)
                {
                    return Results.Unauthorized();
                }
            })
            .ExcludeFromDescription()
            .AllowAnonymous();
    }

    public static IEndpointConventionBuilder MapEksenScalarWithProfiles(
        this IEndpointRouteBuilder endpoints,
        string pattern,
        Action<ScalarOptions, HttpContext> configurePublic,
        Action<ScalarOptions, HttpContext, ApiDocProfile> configureProfile)
    {
        var docsOptions = endpoints.ServiceProvider.GetRequiredService<IOptions<EksenApiDocsOptions>>().Value;
        return endpoints.MapScalarApiReference(pattern, (scalar, httpContext) =>
            {
                if (httpContext.Items.TryGetValue(ProfileItemKey, out var value) && value is ApiDocProfile profile)
                {
                    var documentRoute = docsOptions.DocumentRoute.TrimEnd('/') + "/profiles/{documentName}.json";
                    scalar.AddDocument(profile.Slug.Value, profile.Name.Value);
                    scalar.WithOpenApiRoutePattern(documentRoute);
                    scalar.WithTitle(profile.Name.Value);
                    configureProfile(scalar, httpContext, profile);
                    return;
                }

                configurePublic(scalar, httpContext);
            })
            .AddEndpointFilter(async (context, next) =>
            {
                var httpContext = context.HttpContext;
                var documentName = httpContext.GetRouteValue("documentName") as string;
                if (string.IsNullOrEmpty(documentName) || string.Equals(documentName, docsOptions.PublicDocumentName, StringComparison.Ordinal))
                {
                    return await next(context);
                }

                var profile = await FindActiveAsync(httpContext, documentName);
                if (profile == null)
                {
                    return Results.NotFound();
                }

                httpContext.Items[ProfileItemKey] = profile;
                return await next(context);
            });
    }

    private static async Task<ApiDocProfile?> FindActiveAsync(HttpContext httpContext, string slug)
    {
        ApiDocProfileSlug parsed;
        try
        {
            parsed = ApiDocProfileSlug.Create(slug);
        }
        catch (Eksen.ErrorHandling.EksenException)
        {
            return null;
        }

        var profiles = await httpContext.RequestServices.GetRequiredService<IApiDocProfileRepository>()
            .GetListAsync(cancellationToken: httpContext.RequestAborted);
        return profiles.FirstOrDefault(x => x.Slug == parsed && x.IsActive);
    }
}
