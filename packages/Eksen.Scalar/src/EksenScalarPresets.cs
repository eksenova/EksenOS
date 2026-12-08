using Eksen.Scalar.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Scalar.AspNetCore;

namespace Eksen.Scalar;

public sealed class ScalarDefaultsOptions
{
    public string? FaviconUrl { get; set; }

    public bool PersistAuthentication { get; set; } = true;

    public bool ShowOperationId { get; set; } = true;

    public bool ExpandAllResponses { get; set; } = true;

    public bool SortOperationsByMethod { get; set; } = true;

    public bool UsePathAsOperationTitle { get; set; } = true;

    public bool AllowDocumentDownload { get; set; } = true;
}

public sealed class ScalarOAuth2Options
{
    public string SchemeName { get; set; } = "OAuth2";

    public required string ClientId { get; set; }

    public string? RedirectUri { get; set; }

    public IList<string> SelectedScopes { get; } = new List<string>();

    public bool Preferred { get; set; } = true;

    public IList<string> AdditionalSchemes { get; } = new List<string>();
}

public sealed class ScalarProfileAccessOptions
{
    public required string AccessEndpoint { get; set; }

    public required string DocumentPath { get; set; }

    public string Header { get; set; } = "X-Api-Docs-Access";

    public string StorageKey { get; set; } = "eksen.scalar.profile-access";

    public IDictionary<string, string> Text { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

public static class EksenScalarPresets
{
    public static ScalarOptions WithEksenProfileAccessPlugin(this ScalarOptions scalar, Action<ScalarProfileAccessOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(scalar);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new ScalarProfileAccessOptions { AccessEndpoint = string.Empty, DocumentPath = string.Empty };
        configure(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.AccessEndpoint, nameof(options.AccessEndpoint));
        ArgumentException.ThrowIfNullOrWhiteSpace(options.DocumentPath, nameof(options.DocumentPath));

        EksenScalarScriptBuilder.Inject(
            scalar,
            resourceFileName: "profile-access.js",
            configGlobalName: "__eksenScalarProfileAccessConfig",
            config: new
            {
                accessEndpoint = options.AccessEndpoint,
                documentPath = options.DocumentPath,
                header = options.Header,
                storageKey = options.StorageKey + "." + options.DocumentPath,
                text = options.Text
            });
        return scalar;
    }

    public const string DefaultRoute = "/scalar";

    public static ScalarOptions WithEksenDefaults(this ScalarOptions scalar, Action<ScalarDefaultsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(scalar);

        var options = new ScalarDefaultsOptions();
        configure?.Invoke(options);

        if (!string.IsNullOrWhiteSpace(options.FaviconUrl))
        {
            scalar.WithFavicon(options.FaviconUrl);
        }

        if (options.PersistAuthentication)
        {
            scalar.EnablePersistentAuthentication();
        }

        if (options.ShowOperationId)
        {
            scalar.ShowOperationId();
        }

        if (options.ExpandAllResponses)
        {
            scalar.ExpandAllResponses();
        }

        if (options.SortOperationsByMethod)
        {
            scalar.SortOperationsByMethod();
        }

        if (options.UsePathAsOperationTitle)
        {
            scalar.WithOperationTitleSource(OperationTitleSource.Path);
        }

        if (options.AllowDocumentDownload)
        {
            scalar.WithJsonDocumentDownload();
        }
        else
        {
            scalar.HideDocumentDownload();
        }

        scalar.HideClientButton();
        scalar.HideDeveloperTools();
        scalar.DisableAgent();
        scalar.DisableMcp();
        scalar.DisableTelemetry();
        scalar.WithDotNetFlag();

        return scalar;
    }

    public static ScalarOptions WithEksenOAuth2(this ScalarOptions scalar, Action<ScalarOAuth2Options> configure)
    {
        ArgumentNullException.ThrowIfNull(scalar);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new ScalarOAuth2Options { ClientId = string.Empty };
        configure(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ClientId, nameof(options.ClientId));

        scalar.AddAuthorizationCodeFlow(options.SchemeName, flow =>
        {
            flow.ClientId = options.ClientId;
            flow.Pkce = Pkce.Sha256;
            flow.CredentialsLocation = CredentialsLocation.Body;
            if (!string.IsNullOrWhiteSpace(options.RedirectUri))
            {
                flow.RedirectUri = options.RedirectUri;
            }

            if (options.SelectedScopes.Count > 0)
            {
                flow.SelectedScopes = options.SelectedScopes.ToArray();
            }
        });

        if (options.Preferred)
        {
            scalar.AddPreferredSecuritySchemes([options.SchemeName, .. options.AdditionalSchemes]);
        }

        return scalar;
    }

    public static ScalarOptions WithEksenSidebarLabelsPlugin(this ScalarOptions scalar, IReadOnlyDictionary<string, string> labels)
    {
        ArgumentNullException.ThrowIfNull(scalar);
        ArgumentNullException.ThrowIfNull(labels);

        EksenScalarScriptBuilder.Inject(
            scalar,
            resourceFileName: "sidebar-labels.js",
            configGlobalName: "__eksenScalarSidebarLabelsConfig",
            config: new { labels });
        return scalar;
    }

    public static ScalarOptions WithEksenCodeTabsPlugin(this ScalarOptions scalar)
    {
        ArgumentNullException.ThrowIfNull(scalar);

        EksenScalarScriptBuilder.Inject(scalar, resourceFileName: "code-tabs.js");
        return scalar;
    }

    public static IEndpointConventionBuilder MapEksenScalarRootRedirect(this IEndpointRouteBuilder endpoints, string target = DefaultRoute)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        return endpoints.MapGet("/", (HttpContext context) => Results.Redirect(context.Request.PathBase.Add(target).Value!))
            .ExcludeFromDescription()
            .AllowAnonymous();
    }
}
