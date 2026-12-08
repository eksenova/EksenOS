using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Eksen.Identity.Tenants;
using Eksen.OpenApi.Internal;
using Eksen.ValueObjects.Hashing;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace Eksen.ApiDocs;

public sealed class EksenApiDocsOptions
{
    public string PublicDocumentName { get; set; } = "v1";

    public string CatalogDocumentName { get; set; } = "internal";

    public string DocumentRoute { get; set; } = "/openapi";

    public string AccessHeader { get; set; } = "X-Api-Docs-Access";

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromHours(12);

    public int MinimumPasswordLength { get; set; } = 10;

    public string TenantClaim { get; set; } = "tenant_id";

    public string ClientIdClaim { get; set; } = "client_id";

    public string? MarkdownBaseUrl { get; set; }
}

public abstract record ApiDocView
{
    private const string ItemKey = "Eksen.ApiDocs.View";

    public static ApiDocView Public { get; } = new PublicView();

    public static ApiDocView Catalog { get; } = new CatalogView();

    public static ApiDocView ForProfile(ApiDocProfile profile)
    {
        return new ProfileView(profile.Id, profile.Name.Value, profile.Description?.Value);
    }

    public static ApiDocView? Current(HttpContext? httpContext)
    {
        return httpContext?.Items.TryGetValue(ItemKey, out var value) == true ? value as ApiDocView : null;
    }

    internal static IDisposable Push(HttpContext httpContext, ApiDocView view)
    {
        var previous = Current(httpContext);
        httpContext.Items[ItemKey] = view;
        return new Restore(() =>
        {
            if (previous == null)
            {
                httpContext.Items.Remove(ItemKey);
            }
            else
            {
                httpContext.Items[ItemKey] = previous;
            }
        });
    }

    public sealed record PublicView : ApiDocView;

    public sealed record CatalogView : ApiDocView;

    public sealed record ProfileView(ApiDocProfileId ProfileId, string Name, string? Description) : ApiDocView;

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose()
        {
            restore();
        }
    }
}

public sealed class ApiDocVisibility(IReadOnlyCollection<ApiDocProfile> profiles)
{
    private readonly HashSet<ApiDocEndpointKey> _bound = profiles.SelectMany(x => x.Endpoints).ToHashSet();

    private readonly Dictionary<ApiDocProfileId, ApiDocProfile> _byId = profiles.ToDictionary(x => x.Id);

    public bool IsPublic(ApiDocEndpointKey key)
    {
        return !_bound.Contains(key);
    }

    public bool IsVisibleInProfile(ApiDocEndpointKey key, ApiDocProfileId profileId)
    {
        var visited = new HashSet<ApiDocProfileId>();
        var current = _byId.GetValueOrDefault(profileId);
        while (current != null && visited.Add(current.Id))
        {
            if (current.Endpoints.Contains(key))
            {
                return true;
            }

            if (current.Inheritance == ApiDocInheritance.Public)
            {
                return IsPublic(key);
            }

            current = current.Inheritance == ApiDocInheritance.Profile && current.ParentProfileId != null
                ? _byId.GetValueOrDefault(current.ParentProfileId)
                : null;
        }

        return false;
    }

    public IReadOnlyList<ApiDocProfileId?> OwnerChain(ApiDocProfileId? profileId)
    {
        var chain = new List<ApiDocProfileId?>();
        var visited = new HashSet<ApiDocProfileId>();
        var current = profileId == null ? null : _byId.GetValueOrDefault(profileId);
        while (current != null && visited.Add(current.Id))
        {
            chain.Add(current.Id);
            if (current.Inheritance == ApiDocInheritance.Public)
            {
                chain.Add(null);
                return chain;
            }

            current = current.Inheritance == ApiDocInheritance.Profile && current.ParentProfileId != null
                ? _byId.GetValueOrDefault(current.ParentProfileId)
                : null;
        }

        if (profileId == null)
        {
            chain.Add(null);
        }

        return chain;
    }
}

internal sealed class ApiDocViewDocumentTransformer(IServiceScopeFactory scopeFactory) : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.ApplicationServices.GetService<IHttpContextAccessor>()?.HttpContext;
        if (httpContext == null)
        {
            return;
        }

        var options = context.ApplicationServices.GetRequiredService<IOptions<EksenApiDocsOptions>>().Value;
        var view = ApiDocView.Current(httpContext)
                   ?? (string.Equals(context.DocumentName, options.PublicDocumentName, StringComparison.Ordinal) ? ApiDocView.Public : null);
        if (view == null || view is ApiDocView.CatalogView)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var profiles = await scope.ServiceProvider.GetRequiredService<IApiDocProfileRepository>().GetListAsync(cancellationToken: cancellationToken);
        var visibility = new ApiDocVisibility(profiles.ToList());

        FilterPaths(document, view, visibility);
    }

    private static void FilterPaths(OpenApiDocument document, ApiDocView view, ApiDocVisibility visibility)
    {
        foreach (var (path, item) in document.Paths.ToList())
        {
            if (item.Operations == null)
            {
                continue;
            }

            foreach (var method in item.Operations.Keys.ToList())
            {
                var key = ApiDocEndpointKey.From(method.Method, path);
                var visible = view is ApiDocView.ProfileView profile
                    ? visibility.IsVisibleInProfile(key, profile.ProfileId)
                    : visibility.IsPublic(key);
                if (!visible)
                {
                    item.Operations.Remove(method);
                }
            }

            if (item.Operations.Count == 0)
            {
                document.Paths.Remove(path);
            }
        }
    }
}

internal sealed class ApiDocSectionsDocumentTransformer(IServiceScopeFactory scopeFactory) : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.ApplicationServices.GetService<IHttpContextAccessor>()?.HttpContext;
        if (httpContext == null)
        {
            return;
        }

        var options = context.ApplicationServices.GetRequiredService<IOptions<EksenApiDocsOptions>>().Value;
        var view = ApiDocView.Current(httpContext)
                   ?? (string.Equals(context.DocumentName, options.PublicDocumentName, StringComparison.Ordinal) ? ApiDocView.Public : null);
        if (view == null || view is ApiDocView.CatalogView)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var profiles = await scope.ServiceProvider.GetRequiredService<IApiDocProfileRepository>().GetListAsync(cancellationToken: cancellationToken);
        var sections = await scope.ServiceProvider.GetRequiredService<IApiDocSectionRepository>().GetListAsync(cancellationToken: cancellationToken);
        AddSections(document, view, new ApiDocVisibility(profiles.ToList()), sections, options);

        if (view is ApiDocView.ProfileView profile)
        {
            document.Info ??= new OpenApiInfo();
            document.Info.Title = profile.Name;
            document.Info.Description = profile.Description;
        }
    }

    private static void AddSections(
        OpenApiDocument document,
        ApiDocView view,
        ApiDocVisibility visibility,
        IEnumerable<ApiDocSection> sections,
        EksenApiDocsOptions options)
    {
        var chain = visibility.OwnerChain(view is ApiDocView.ProfileView profile ? profile.ProfileId : null);
        var chosen = new Dictionary<string, ApiDocSection>(StringComparer.Ordinal);
        foreach (var owner in chain)
        {
            foreach (var section in sections.Where(x => x.ProfileId == owner).OrderBy(x => x.Order))
            {
                chosen.TryAdd(section.Title.Value, section);
            }
        }

        if (chosen.Count == 0)
        {
            return;
        }

        var sectionTags = chosen.Values
            .OrderBy(x => x.Order)
            .Select(section => new OpenApiTag
            {
                Name = section.Title.Value,
                Description = options.MarkdownBaseUrl == null
                    ? section.Content.Value
                    : section.Content.Value.Replace("$API", options.MarkdownBaseUrl.TrimEnd('/'), StringComparison.Ordinal),
                Extensions = new Dictionary<string, IOpenApiExtension> { ["x-eksen-section"] = new JsonNodeExtension(JsonValue.Create(true)) }
            })
            .ToList();
        var existing = document.Tags?.Where(x => !chosen.ContainsKey(x.Name ?? string.Empty)).ToList() ?? [];
        document.Tags = new HashSet<OpenApiTag>(sectionTags.Concat(existing));
    }
}

public sealed record ApiDocCatalogEndpoint(string Key, string? Summary, string? OperationId, bool IsInternal, IReadOnlyList<string> Tags);

public interface IApiDocDocumentService
{
    Task<string> RenderJsonAsync(ApiDocView view, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApiDocCatalogEndpoint>> GetCatalogAsync(CancellationToken cancellationToken = default);
}

internal sealed class ApiDocDocumentService(
    IHttpContextAccessor httpContextAccessor,
    IServiceProvider serviceProvider,
    IOptions<EksenApiDocsOptions> options
) : IApiDocDocumentService
{
    public async Task<string> RenderJsonAsync(ApiDocView view, CancellationToken cancellationToken = default)
    {
        var document = await GetDocumentAsync(view, cancellationToken);
        return await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1, cancellationToken);
    }

    public async Task<IReadOnlyList<ApiDocCatalogEndpoint>> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var document = await GetDocumentAsync(ApiDocView.Catalog, cancellationToken);
        var endpoints = new List<ApiDocCatalogEndpoint>();
        foreach (var (path, item) in document.Paths)
        {
            foreach (var (method, operation) in item.Operations ?? new Dictionary<HttpMethod, OpenApiOperation>())
            {
                endpoints.Add(new ApiDocCatalogEndpoint(
                    ApiDocEndpointKey.From(method.Method, path).Value,
                    operation.Summary ?? operation.Description,
                    operation.OperationId,
                    operation.Extensions?.ContainsKey(InternalApi.MarkerExtension) == true,
                    operation.Tags?.Select(x => x.Name).OfType<string>().ToList() ?? []));
            }
        }

        return endpoints.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
    }

    private async Task<OpenApiDocument> GetDocumentAsync(ApiDocView view, CancellationToken cancellationToken)
    {
        var httpContext = httpContextAccessor.HttpContext
                          ?? throw new InvalidOperationException("API documents are rendered within an HTTP request.");
        var documentName = view is ApiDocView.PublicView ? options.Value.PublicDocumentName : options.Value.CatalogDocumentName;
        var provider = serviceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>(documentName);
        using (ApiDocView.Push(httpContext, view))
        {
            return await provider.GetOpenApiDocumentAsync(cancellationToken);
        }
    }
}

public sealed record ApiDocAccessToken(string Token, DateTime ExpirationTime);

public interface IApiDocAccessService
{
    Task<ApiDocAccessToken> IssueAsync(ApiDocProfile profile, string password, CancellationToken cancellationToken = default);

    bool CanRead(ApiDocProfile profile, HttpContext httpContext);
}

internal sealed class ApiDocAccessService(
    IDataProtectionProvider dataProtection,
    IPasswordHasher<ApiDocProfile> passwordHasher,
    IOptions<EksenApiDocsOptions> options,
    TimeProvider timeProvider
) : IApiDocAccessService
{
    private IDataProtector Protector
    {
        get { return dataProtection.CreateProtector("Eksen.ApiDocs.Access"); }
    }

    public Task<ApiDocAccessToken> IssueAsync(ApiDocProfile profile, string password, CancellationToken cancellationToken = default)
    {
        if (!profile.IsActive
            || profile.AccessType != ApiDocAccessType.Password
            || profile.PasswordHash == null
            || passwordHasher.VerifyHashedPassword(profile, profile.PasswordHash.Value, password ?? string.Empty) == PasswordVerificationResult.Failed)
        {
            throw ApiDocErrors.AccessDenied.Raise();
        }

        var expiration = timeProvider.GetUtcNow().UtcDateTime.Add(options.Value.AccessTokenLifetime);
        var payload = JsonSerializer.Serialize(new AccessPayload(profile.Id.Value.ToString(), profile.AccessStamp, expiration));
        return Task.FromResult(new ApiDocAccessToken(Protector.Protect(payload), expiration));
    }

    public bool CanRead(ApiDocProfile profile, HttpContext httpContext)
    {
        if (!profile.IsActive)
        {
            return false;
        }

        return profile.AccessType == ApiDocAccessType.Password
            ? HasValidAccessToken(profile, httpContext.Request.Headers[options.Value.AccessHeader].ToString())
            : IsSignedInReader(profile, httpContext.User);
    }

    private bool HasValidAccessToken(ApiDocProfile profile, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<AccessPayload>(Protector.Unprotect(token));
            return payload != null
                   && payload.ProfileId == profile.Id.Value.ToString()
                   && payload.Stamp == profile.AccessStamp
                   && payload.ExpirationTime > timeProvider.GetUtcNow().UtcDateTime;
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }
    }

    private bool IsSignedInReader(ApiDocProfile profile, ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var clientId = user.FindFirst(options.Value.ClientIdClaim)?.Value ?? user.FindFirst("azp")?.Value;
        if (profile.ClientId != null && !string.Equals(clientId, profile.ClientId.Value, StringComparison.Ordinal))
        {
            return false;
        }

        var tenant = user.FindFirst(options.Value.TenantClaim)?.Value;
        if (tenant == null || profile.TenantIds.Count == 0)
        {
            return true;
        }

        return profile.TenantIds.Any(x => string.Equals(x.Value.ToString(), tenant, StringComparison.Ordinal));
    }

    private sealed record AccessPayload(string ProfileId, Guid Stamp, DateTime ExpirationTime);
}

public sealed record SaveApiDocProfileCommand(
    string Name,
    string Slug,
    string? Description,
    bool IsActive,
    ApiDocAccessType AccessType,
    string? Password,
    string? ClientId,
    IReadOnlyList<EksenTenantId> TenantIds,
    ApiDocInheritance Inheritance,
    ApiDocProfileId? ParentProfileId);

public interface IApiDocProfileManager
{
    Task<ApiDocProfile> CreateAsync(SaveApiDocProfileCommand command, CancellationToken cancellationToken = default);

    Task<ApiDocProfile> UpdateAsync(ApiDocProfileId id, SaveApiDocProfileCommand command, CancellationToken cancellationToken = default);

    Task<ApiDocProfile> SetEndpointsAsync(ApiDocProfileId id, IReadOnlyList<string> endpointKeys, CancellationToken cancellationToken = default);

    Task DeleteAsync(ApiDocProfileId id, CancellationToken cancellationToken = default);
}

internal sealed class ApiDocProfileManager(
    IApiDocProfileRepository profilesRepository,
    IApiDocSectionRepository sectionsRepository,
    IApiDocDocumentService documentService,
    IPasswordHasher<ApiDocProfile> passwordHasher,
    IOptions<EksenApiDocsOptions> options
) : IApiDocProfileManager
{
    public async Task<ApiDocProfile> CreateAsync(SaveApiDocProfileCommand command, CancellationToken cancellationToken = default)
    {
        var slug = ApiDocProfileSlug.Create(command.Slug);
        await EnsureSlugFreeAsync(slug, null, cancellationToken);
        var profile = new ApiDocProfile(ApiDocProfileName.Create(command.Name), slug, ApiDocText.CreateOptional(command.Description));
        await ApplyAsync(profile, command, cancellationToken);
        await profilesRepository.InsertAsync(profile, cancellationToken: cancellationToken);
        return profile;
    }

    public async Task<ApiDocProfile> UpdateAsync(ApiDocProfileId id, SaveApiDocProfileCommand command, CancellationToken cancellationToken = default)
    {
        var profile = await profilesRepository.GetAsync(id, cancellationToken: cancellationToken);
        var slug = ApiDocProfileSlug.Create(command.Slug);
        await EnsureSlugFreeAsync(slug, id, cancellationToken);
        profile.Rename(ApiDocProfileName.Create(command.Name), slug, ApiDocText.CreateOptional(command.Description));
        await ApplyAsync(profile, command, cancellationToken);
        await profilesRepository.UpdateAsync(profile, cancellationToken: cancellationToken);
        return profile;
    }

    public async Task<ApiDocProfile> SetEndpointsAsync(ApiDocProfileId id, IReadOnlyList<string> endpointKeys, CancellationToken cancellationToken = default)
    {
        var profile = await profilesRepository.GetAsync(id, cancellationToken: cancellationToken);
        var catalog = (await documentService.GetCatalogAsync(cancellationToken)).Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var keys = endpointKeys.Select(ApiDocEndpointKey.Create).ToList();
        if (keys.Any(key => !catalog.Contains(key.Value)))
        {
            throw ApiDocErrors.UnknownEndpoint.Raise();
        }

        profile.SetEndpoints(keys);
        await profilesRepository.UpdateAsync(profile, cancellationToken: cancellationToken);
        return profile;
    }

    public async Task DeleteAsync(ApiDocProfileId id, CancellationToken cancellationToken = default)
    {
        var profile = await profilesRepository.GetAsync(id, cancellationToken: cancellationToken);
        var sections = await sectionsRepository.GetListAsync(cancellationToken: cancellationToken);
        foreach (var section in sections.Where(x => x.ProfileId == id))
        {
            await sectionsRepository.RemoveAsync(section, cancellationToken: cancellationToken);
        }

        await profilesRepository.RemoveAsync(profile, cancellationToken: cancellationToken);
    }

    private async Task ApplyAsync(ApiDocProfile profile, SaveApiDocProfileCommand command, CancellationToken cancellationToken)
    {
        if (command.AccessType == ApiDocAccessType.Password)
        {
            if (!string.IsNullOrEmpty(command.Password))
            {
                if (command.Password.Length < options.Value.MinimumPasswordLength)
                {
                    throw ApiDocErrors.PasswordTooShort.Raise();
                }

                profile.UsePasswordAccess(PasswordHash.Create(passwordHasher.HashPassword(profile, command.Password)));
            }
            else if (profile.PasswordHash == null)
            {
                throw ApiDocErrors.PasswordRequired.Raise();
            }
        }
        else
        {
            profile.UseSignInAccess(string.IsNullOrWhiteSpace(command.ClientId) ? null : ApiDocClientId.Create(command.ClientId), command.TenantIds);
        }

        await EnsureNoCycleAsync(profile, command, cancellationToken);
        profile.InheritFrom(command.Inheritance, command.ParentProfileId);
        if (profile.IsActive != command.IsActive)
        {
            profile.SetActive(command.IsActive);
        }
    }

    private async Task EnsureNoCycleAsync(ApiDocProfile profile, SaveApiDocProfileCommand command, CancellationToken cancellationToken)
    {
        if (command.Inheritance != ApiDocInheritance.Profile || command.ParentProfileId == null)
        {
            return;
        }

        var all = (await profilesRepository.GetListAsync(cancellationToken: cancellationToken)).ToDictionary(x => x.Id);
        var current = command.ParentProfileId;
        var visited = new HashSet<ApiDocProfileId>();
        while (current != null && visited.Add(current))
        {
            if (current == profile.Id)
            {
                throw ApiDocErrors.InheritanceCycle.Raise();
            }

            if (!all.TryGetValue(current, out var parent))
            {
                throw ApiDocErrors.ProfileNotFound.Raise();
            }

            current = parent.Inheritance == ApiDocInheritance.Profile ? parent.ParentProfileId : null;
        }
    }

    private async Task EnsureSlugFreeAsync(ApiDocProfileSlug slug, ApiDocProfileId? exceptId, CancellationToken cancellationToken)
    {
        var profiles = await profilesRepository.GetListAsync(cancellationToken: cancellationToken);
        if (profiles.Any(x => x.Slug == slug && x.Id != exceptId))
        {
            throw ApiDocErrors.SlugAlreadyExists.Raise();
        }
    }
}
