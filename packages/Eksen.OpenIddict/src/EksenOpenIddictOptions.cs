using Eksen.Core;

namespace Eksen.OpenIddict;

public static class AppModuleExtensions
{
    static AppModuleExtensions()
    {
        AppModuleRegistry.Register(AppModules.OpenIddict);
    }

    extension(AppModules)
    {
        public static string OpenIddict
        {
            get { return AppModules.Eksen + ".OpenIddict"; }
        }
    }
}

public sealed class EksenOpenIddictOptions
{
    public string? Issuer { get; set; }

    public TimeSpan AccessTokenLifetime { get; set; } = TimeSpan.FromHours(1);

    public TimeSpan RefreshTokenLifetime { get; set; } = TimeSpan.FromDays(30);

    public TimeSpan RefreshTokenReuseLeeway { get; set; } = TimeSpan.FromSeconds(30);

    public string? SigningCertificateBase64 { get; set; }

    public string? SigningCertificatePassword { get; set; }

    public string? EncryptionCertificateBase64 { get; set; }

    public string? EncryptionCertificatePassword { get; set; }

    public bool UseDevelopmentCertificates { get; set; }

    public bool UseEphemeralKeys { get; set; }

    public bool AllowPasswordFlow { get; set; } = true;

    public bool AllowClientCredentialsFlow { get; set; } = true;

    public bool AllowRefreshTokenFlow { get; set; } = true;

    public bool AllowAuthorizationCodeFlow { get; set; } = true;

    public string AuthorizationEndpoint { get; set; } = "/connect/authorize";

    public string TokenEndpoint { get; set; } = "/connect/token";

    public string RevocationEndpoint { get; set; } = "/connect/revoke";

    public string EndSessionEndpoint { get; set; } = "/connect/logout";

    public List<string> Scopes { get; set; } = ["openid", "offline_access", "profile", "email", "roles"];

    public List<EksenOpenIddictClient> Clients { get; set; } = [];

    public List<EksenPermissionScope> PermissionScopes { get; set; } = [];

    public EksenOpenIddictLoginOptions Login { get; } = new();

    public IEnumerable<string> AllScopes
    {
        get { return Scopes.Concat(PermissionScopes.Select(x => x.Name)).Distinct(StringComparer.Ordinal); }
    }
}

public sealed class EksenOpenIddictClient
{
    public required string ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public required string DisplayName { get; set; }

    public bool AllowPasswordFlow { get; set; }

    public bool AllowRefreshTokenFlow { get; set; }

    public bool AllowClientCredentialsFlow { get; set; }

    public bool AllowAuthorizationCodeFlow { get; set; }

    public List<string> RedirectUris { get; set; } = [];

    public List<string> PostLogoutRedirectUris { get; set; } = [];

    public List<string> CustomGrantTypes { get; set; } = [];

    public List<string> Scopes { get; set; } = [];

    public bool IncludePermissionScopes { get; set; }

    public bool RequirePermissionScopes { get; set; }
}
