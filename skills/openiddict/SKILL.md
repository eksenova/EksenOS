---
name: openiddict
description: The EksenOS way to issue and validate tokens with Eksen.OpenIddict on top of Eksen.Identity: AddOpenIddictServer<TUser, TTenant> with password, rolling refresh token and client credentials grants, custom grants through IEksenGrantHandler (impersonation, token exchange), an IAccountStatusValidator checked when tokens are issued and on every request, configured clients synchronized into the store, EF Core stores through Eksen.OpenIddict.EntityFrameworkCore, and MapEksenOpenIddictEndpoints for the token and logout endpoints. Use when an EksenOS application signs its own users in.
---

# Token server (Eksen.OpenIddict)

| Package | Adds |
| --- | --- |
| `Eksen.OpenIddict` | server and validation registration, token endpoint (password, refresh, client credentials, custom grants), principal factory, account status validator and middleware, client synchronizer |
| `Eksen.OpenIddict.EntityFrameworkCore` | `UseEntityFrameworkCore<TDbContext>()` stores and `modelBuilder.ConfigureEksenOpenIddict()` |

## Registration

```csharp
services.AddEksen(eksen => eksen
    .AddIdentity(identity => identity.AddAspNetCoreSupport<AppUser, AppRole, AppTenant>())
    .AddOpenIddictServer<AppUser, AppTenant>(
        options =>
        {
            options.Issuer = "https://api.example.com/";
            options.UseDevelopmentCertificates = environment.IsDevelopment();
            options.SigningCertificateBase64 = configuration["OpenIddict:SigningCertificate"];
            options.SigningCertificatePassword = configuration["OpenIddict:SigningCertificatePassword"];
            options.Clients.Add(new EksenOpenIddictClient
            {
                ClientId = "dashboard",
                DisplayName = "Dashboard",
                AllowPasswordFlow = true,
                AllowRefreshTokenFlow = true,
                CustomGrantTypes = ["urn:example:impersonation"],
                Scopes = ["openid", "offline_access", "profile", "email", "roles"]
            });
        },
        openIddict => openIddict
            .UseEntityFrameworkCore<AppDbContext>()
            .AddAccountStatusValidator<AppAccountStatusValidator>()
            .AddGrantHandler<ImpersonationGrantHandler>()));

app.UseAuthentication();
app.UseEksenAccountStatusValidation();
app.UseAuthorization();
app.MapEksenOpenIddictEndpoints();
```

Signing and encryption keys come from one of three sources, checked in this order: `UseEphemeralKeys` (in-memory
keys that die with the process, for test hosts and throwaway local runs), `UseDevelopmentCertificates` (certificates
kept in the current user's certificate store), or the base64 PKCS#12 `SigningCertificateBase64` and
`EncryptionCertificateBase64` with their passwords for staging and production.

The user's tenant claims come from `user.Tenant`, so load that navigation with the user (for example
`builder.Navigation(x => x.Tenant).AutoInclude()` in the user's entity configuration).

Call `modelBuilder.ConfigureEksenOpenIddict()` in the DbContext and run `IOpenIddictClientSynchronizer.SynchronizeAsync()`
from a data seed contributor so configured clients and custom scopes exist.

## Grants

- **Password**: e-mail plus password through `SignInManager.CheckPasswordSignInAsync` with lockout. Failures return
  `invalid_grant` without saying which half was wrong.
- **Refresh token**: rolling. Each use returns a new refresh token, and a reused one inside the leeway is accepted
  once. The principal is rebuilt from the current user, so changed roles and tenant show up on refresh.
  Impersonation claims (`eks_tenant_*`, `eks_original_tenant_*`, `eks_is_impersonating`, `eks_impersonation_*`) are
  carried over.
- **Client credentials**: subject and `client_id` are the client id. No user, no tenant.
- **Custom**: implement `IEksenGrantHandler` with its `GrantType`, return `GrantResult.Success(principal)` built with
  `IEksenPrincipalFactory<TUser>` (use `Finalize` after changing claims) or `GrantResult.Failure(...)`.

## Account status

`IAccountStatusValidator` returns `AccountStatusResult.Allowed` or `Denied(errorInstance)`. It runs before every
token is issued (a denial becomes `invalid_grant`) and, through `UseEksenAccountStatusValidation()`, on every
authenticated user request, where a denial throws the error instance so the normal error pipeline writes the
response. Cache inside the validator. It runs on every request.

## Claims

Every claim goes to the access token except the security stamp. Name and subject also go to the identity token,
e-mail with the `email` scope, roles with `roles`, tenant and impersonation claims with `profile`.

## Authorization code with PKCE and the login page

`AllowAuthorizationCodeFlow` (on by default) adds the authorize endpoint (`AuthorizationEndpoint`, default
`/connect/authorize`) with PKCE required, and a server-rendered login page (`Login.Path`, default `/connect/login`).
The page signs the user in with a cookie (`EksenOpenIddictDefaults.LoginScheme`); the authorize endpoint then issues
the code. Brand it through `options.Login` (`ProductName`, `LogoUrl`, `FaviconUrl`, `AccentColor`, `Texts` per
culture, Turkish and English built in). When one server signs in for several brands, register an
`IEksenLoginBrandingProvider`: the page asks it for an `EksenLoginBranding` (product name, logo, favicon, accent)
on every request and falls back to `options.Login` when it returns null. It validates the antiforgery token, locks out after failed attempts, runs
`IAccountStatusValidator`, and only ever returns to the authorize endpoint. `prompt=login` forces a new sign-in and
`prompt=none` answers `login_required`. The end-session endpoint also clears the login cookie. The cookie stores the
user's security stamp (or, when the user store has none, a digest of the password hash), so a password change ends
the login session at the next authorize request.

```csharp
options.AuthorizationEndpoint = "/connect/authorize";
options.Login.ProductName = "Marketplace";
options.Clients.Add(new EksenOpenIddictClient
{
    ClientId = "docs",
    DisplayName = "API reference",
    AllowAuthorizationCodeFlow = true,
    AllowRefreshTokenFlow = true,
    RedirectUris = ["https://api.marketplace.example/scalar/"],
    Scopes = ["openid", "offline_access"],
    IncludePermissionScopes = true,
    RequirePermissionScopes = true
});
```

A client with `AllowAuthorizationCodeFlow` gets the authorization endpoint, the code response type, the PKCE
requirement and implicit consent.

## Permission scopes

`EksenPermissionScopes.FromPermissionGroups(permissionNames, describeGroup)` turns each permission group
(`Orders.Get`, `Orders.Create` share the group `Orders`) into a scope with all its permissions (`orders`) and, when
the group has read actions (`Get*`, `View*`, `List*`, `Export*`), a read scope (`orders.read`). A group named like a
standard scope gets `.all` (`roles.all`). Add them to `options.PermissionScopes`: they are registered with the
server, synchronised to the scope store with their display names, and granted to clients with
`IncludePermissionScopes`.

The package replaces `IPermissionScopeLimiter` (from `Eksen.Permissions`): a token that carries permission scopes
reaches only the union of their permissions, on top of the user's own. A token without any keeps all of the user's
permissions, unless its client sets `RequirePermissionScopes`, which then gets none.

A custom grant that turns a caller token into a new one (impersonation, token exchange) must not widen it:
check the caller's limits with `OpenIddictPermissionScopeLimiter.Resolve(callerPrincipal, options)` (null means
unrestricted), issue the token to the caller token's own `client_id`, and give it the caller token's scopes.

## OpenAPI

`Eksen.OpenIddict.OpenApi` adds, with `openIddict.AddOpenApiSupport(...)` on the builder callback, the `OAuth2`
security scheme (authorization code only, every scope described, `x-default-scopes` from `DefaultClientId`), a
`Bearer` scheme, and the `/connect` endpoints with the grant types listed in `DocumentedGrantTypes`. Operations get
these schemes through the `Eksen.OpenApi` security layer when OpenIddict validation can authenticate them.
