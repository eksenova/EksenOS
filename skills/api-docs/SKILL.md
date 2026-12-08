---
name: api-docs
description: API documentation profiles and guide sections with Eksen.ApiDocs (+ .EntityFrameworkCore) - give a partner its own OpenAPI document and Scalar page with only the endpoints it needs, opened with a password or with a sign-in, move those endpoints out of the public document, inherit from the public document or another profile, and put markdown guides at the top of a document. Use when one API serves partners that should each see a different part of it, or when a reference needs written guides next to the endpoints.
---

# API docs (Eksen.ApiDocs)

`Eksen.ApiDocs` stores **API profiles** and **guide sections** and applies them to the OpenAPI documents of an EksenOS
host. A profile has its own document (`/openapi/profiles/{slug}.json`) and Scalar page (`/scalar/{slug}`). All
examples use the marketplace running example: the carrier partner `DHL Express` gets the shipment endpoints, the
storefront gets the public document.

## Model

| Type | What |
| --- | --- |
| `ApiDocProfile` | name, `slug` (lower case, digits, hyphens; `v1`, `internal`, `public`, `profiles` and a few more are reserved), description, active flag, access (`ApiDocAccessType.Password` or `SignIn`), password hash, OAuth client id, allowed tenants, inheritance (`ApiDocInheritance.None`, `Public`, `Profile` with a parent), endpoint keys (`"GET /api/shipments"`), access stamp |
| `ApiDocSection` | optional profile, title, markdown content, order |
| `ApiDocVisibility` | the rules. An endpoint bound to any profile leaves the public document. A profile shows its own endpoints and what its chain inherits. A cycle stops the walk. |

`IApiDocProfileManager` creates, updates, deletes profiles and sets their endpoints (checked against the catalog of
the internal document). `IApiDocDocumentService` renders a view as JSON and lists the catalog. `IApiDocAccessService`
issues and checks access.

## Wiring

```csharp
services.AddEksenApiDocs(apiDocs =>
{
    apiDocs.PublicDocumentName = "v1";
    apiDocs.CatalogDocumentName = "internal";
    apiDocs.DocumentRoute = "/openapi";
    apiDocs.MarkdownBaseUrl = "https://api.marketplace.example";
});
services.AddEksenApiDocsEntityFrameworkCore<MarketplaceDbContext>();

modelBuilder.ApplyEksenApiDocsConfigurations();          // in OnModelCreating, then add a migration

services.AddOpenApi("v1", options => options.UseEksenDocumentScope(OpenApiDocumentScope.Public));
services.AddOpenApi("internal", options => options.UseEksenDocumentScope(OpenApiDocumentScope.Internal));

app.MapOpenApi("/openapi/{documentName}.json");          // guard the internal document yourself
app.MapEksenApiDocProfileDocuments();                    // GET profiles/{slug}.json, POST profiles/{slug}/access
app.MapEksenScalarWithProfiles(
    "/scalar",
    (scalar, httpContext) => scalar.WithEksenDefaults().AddDocument("v1"),
    (scalar, httpContext, profile) =>
    {
        scalar.WithEksenDefaults();
        if (profile.AccessType == ApiDocAccessType.Password)
        {
            scalar.WithEksenProfileAccessPlugin(access =>
            {
                access.AccessEndpoint = "/openapi/profiles/" + profile.Slug.Value + "/access";
                access.DocumentPath = "/openapi/profiles/" + profile.Slug.Value + ".json";
            });
        }
    });
```

The view transformer filters every document (the public one by default, others when a view is pushed); the sections
transformer runs after every other transformer, so its tags stay first and survive the orphan-tag sweep, and it sets
a profile document's title and description. Profiles are rendered from the catalog document, so a profile can carry
`[InternalApi]` endpoints.

## Access

- **Password**: `POST /openapi/profiles/{slug}/access` with `{ "password": "..." }` returns `{ accessToken,
  expirationTime }`, a data-protected token valid for `AccessTokenLifetime` (12 hours). Send it in `X-Api-Docs-Access`.
  A password change or deactivation rotates the access stamp and invalidates issued tokens. Rate-limit the endpoint in
  the host.
- **Sign-in**: a bearer token. When the profile names a client, the token's `client_id` (or `azp`) must match; when it
  lists tenants, a tenant token must belong to one of them. Host tokens (no tenant claim) pass.

## Checklist

- [ ] Keep management endpoints host-only and `[InternalApi]`. The package has no controllers of its own.
- [ ] Register the package assembly with your value object and smart enumeration configuration so DTOs bind.
- [ ] Add a migration after `ApplyEksenApiDocsConfigurations()`.
- [ ] Guard the internal document (`/openapi/internal.json`) for host users.
- [ ] Give password walls and errors your own language through the plugin `Text` and your error resources.
