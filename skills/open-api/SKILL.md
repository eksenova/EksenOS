---
name: open-api
description: OpenAPI document polish for EksenOS APIs with Eksen.OpenApi — a set of IOpenApiSchemaTransformer implementations that render plain C# enums as strings, inject example values via [ExampleValue], drop [NotMapped] properties from request/response schemas, and flag [Obsolete] types as deprecated. Use when your generated OpenAPI document leaks internal fields, shows enums as integers, or needs examples and deprecation notices.
---

# OpenAPI Schema Transformers (Eksen.OpenApi)

`Eksen.OpenApi` is a small bag of **schema transformers** for the built-in ASP.NET Core OpenAPI pipeline (`Microsoft.AspNetCore.OpenApi`). Each one is an `IOpenApiSchemaTransformer` that fixes a single recurring wart in the generated document: plain enums serialized as integers, internal `[NotMapped]` properties leaking onto the wire, missing example values, and removed-but-not-yet-deleted types that should read as deprecated. There is no Eksen builder wrapper here — these are raw transformers you hand to `AddOpenApi`.

All examples use the marketplace's e-commerce running example (`Order`, `Customer`, `Product`, `Shipment`, `Payment`).

## What's in the box

| Transformer | Trigger | Effect on the schema |
|---|---|---|
| `EnumStringSchemaTransformer` | The schema's CLR type is a plain C# `enum` | Switches `type` from integer to `string` and lists the member names (honouring `[EnumMember(Value = …)]`) in `enum`. |
| `ExampleValueSchemaTransformer` | A property/field carries `[ExampleValue(…)]` | Sets the schema's `example` to the serialized attribute value. |
| `NotMappedSchemaTransformer` | An object's property/field carries `[NotMapped]` | Removes that property from the object schema entirely. |
| `ObsoleteSchemaTransformer` | The schema's CLR type carries `[Obsolete("…")]` | Sets `deprecated: true` and appends `**Deprecated**: <message>` to the description. |

All four live in the `Eksen.OpenApi` namespace and are `sealed`.

## Registration

These transformers plug straight into the framework's `AddOpenApi(...)` call via `AddSchemaTransformer<T>()`. Register the ones you want — there is no all-in-one `AddOpenApiSupport()` on this package:

```csharp
using Eksen.OpenApi;

builder.Services.AddOpenApi("v1", options =>
{
    options.AddSchemaTransformer<EnumStringSchemaTransformer>();
    options.AddSchemaTransformer<ExampleValueSchemaTransformer>();
    options.AddSchemaTransformer<NotMappedSchemaTransformer>();
    options.AddSchemaTransformer<ObsoleteSchemaTransformer>();
});
```

Then map the document as usual:

```csharp
app.MapOpenApi();
```

The domain's closed value sets — `OrderStatus`, `PaymentStatus`, `ShipmentCarrier` — are **smart enumerations**, not plain C# enums, and they bring their own OpenAPI transformer; register those through `AddSmartEnums(...).AddOpenApiSupport()` (see the **smart-enumerations** skill). Strongly-typed ULID ids (`OrderId`, `CustomerId`) likewise have their own schema transformer (see the **ulid** skill). `EnumStringSchemaTransformer` here is for any residual *plain* `enum` still on your API surface.

## Enums as strings

Reach for a smart enumeration for genuine domain status/type sets. For an incidental plain `enum` — say a shipping-speed selector on an order request — `EnumStringSchemaTransformer` keeps the wire contract human-readable:

```csharp
using System.Runtime.Serialization;

public enum ShippingSpeed
{
    Standard,

    [EnumMember(Value = "express")]
    Express,

    Overnight,
}

public sealed record PlaceOrderRequest(
    OrderNumber OrderNumber,
    ShippingSpeed ShippingSpeed
);
```

Without the transformer the OpenAPI document types `shippingSpeed` as an integer. With it registered, the property becomes a string with the member names enumerated, and any `[EnumMember(Value = …)]` override wins over the field name:

```yaml
shippingSpeed:
  type: string
  enum: [Standard, express, Overnight]
```

The transformer resolves the underlying type first (via `TypeHelper.GetUnderlyingType`), so nullable enums (`ShippingSpeed?`) and enum collections are handled too.

## Example values

Annotate a DTO property with `[ExampleValue(…)]` and `ExampleValueSchemaTransformer` writes it into the schema's `example`, so the generated document and any UI render a realistic sample instead of a zero/empty placeholder:

```csharp
using Eksen.OpenApi;

public sealed record CustomerSummaryDto
{
    [ExampleValue("Ada Lovelace")]
    public required string DisplayName { get; init; }

    [ExampleValue(3)]
    public required int OpenOrderCount { get; init; }
}
```

```yaml
displayName:
  type: string
  example: Ada Lovelace
openOrderCount:
  type: integer
  example: 3
```

`[ExampleValue]` accepts any `object?` and targets properties or fields. The value is a
compile-time constant serialized with the member's JSON type info, so its type must match the
member — which means `[ExampleValue]` applies to the residual *primitive* members (counts,
flags, free-form labels). Value objects, smart enumerations, and ULID ids carry their examples
through their own schema transformers (see the **value-objects**, **smart-enumerations**, and
**ulid** skills), so you never annotate those. A `null` value is ignored.

## Hiding internal properties

A property you persist or compute but never want on the wire gets `[NotMapped]` (from `System.ComponentModel.DataAnnotations.Schema`); `NotMappedSchemaTransformer` strips it from the object schema. This is the same attribute EF Core honours, so a field excluded from the database column set stays out of the API document too — one annotation, both boundaries:

```csharp
using System.ComponentModel.DataAnnotations.Schema;

public sealed class Order
{
    public OrderId Id { get; private set; }

    public OrderNumber OrderNumber { get; private set; }

    public OrderStatus Status { get; private set; }

    [NotMapped]
    public decimal InternalRiskScore { get; private set; }
}
```

`InternalRiskScore` is dropped from the `Order` schema. The transformer only touches object schemas with a properties collection; everything else passes through untouched.

## Marking types deprecated

Tag a request/response type with `[Obsolete("…")]` and `ObsoleteSchemaTransformer` marks its schema `deprecated: true` and folds the message into the description, so consumers reading the spec see why and what to use instead:

```csharp
[Obsolete("Use ShipmentDto instead — Shipment now carries the carrier value object.")]
public sealed record LegacyShipmentDto(
    OrderNumber OrderNumber,
    ShipmentCarrier Carrier
);
```

```yaml
LegacyShipmentDto:
  deprecated: true
  description: |
    **Deprecated**: Use ShipmentDto instead — Shipment now carries the carrier value object.
```

An existing description is preserved; the deprecation note is appended on a new line.

## Public and internal documents

`UseEksenDocumentScope(OpenApiDocumentScope)` configures one document as public or internal and adds the document hygiene transformers in the right order:

```csharp
builder.Services.AddOpenApi("v1", options => options.UseEksenDocumentScope(OpenApiDocumentScope.Public));
builder.Services.AddOpenApi("internal", options => options.UseEksenDocumentScope(OpenApiDocumentScope.Internal));
```

- **Internal endpoints.** `[InternalApi]` on a controller or action, or any `IInternalApiMetadata` in endpoint metadata (add it from an `IApplicationModelConvention` to classify by rule, for example by required permission), keeps the operation out of public documents. The internal document lists every endpoint.
- **No orphan models.** `OrphanSchemaDocumentTransformer` removes component schemas no remaining operation reaches, so models used only by internal endpoints never appear in the public document. `[InternalApi]` on a contract type also drops it from polymorphic unions there.
- **Tags.** `ControllerTagMetadataDocumentTransformer` turns `[Description]` on a controller into the tag description and `[DisplayName]` into `x-displayName`, sorts tags by display name, and `OrphanTagDocumentTransformer` drops tags nothing uses.
- **Standard descriptions.** Configure `OpenApiStandardDescriptions` once for names that recur across the API (`skip`, `take`, `search`, `totalCount`, …); blank parameter and property descriptions are filled from it, and a description written on the member wins.

```csharp
builder.Services.Configure<OpenApiStandardDescriptions>(descriptions => descriptions
    .Add("skip", "Number of matching items to skip before the first returned item.")
    .Add("take", "Maximum number of items to return in this page."));
```

Gate the internal document on the server (a middleware or endpoint filter that checks the caller); the Scalar sign-in wall is only the client side of it.

## Pairing with sibling packages

`Eksen.OpenApi` only shapes schemas. The rest of the API surface is documented by the packages that own those types:

- **smart-enumerations** — `OrderStatus`, `PaymentStatus`, `ShipmentCarrier` render as strings with their codes via `AddSmartEnums(...).AddOpenApiSupport()`, not via `EnumStringSchemaTransformer`.
- **ulid** — strongly-typed ids (`OrderId`, `CustomerId`) get their string format and schema from `Eksen.Ulid.OpenApi`.
- **value-objects** — `Money`, `OrderNumber`, `EmailAddress` bind and serialize through `Eksen.ValueObjects`; transform their schemas there.
- **scalar** — once the document is clean, surface it through the Scalar API reference UI; see the **scalar** skill.
- **error-handling** — the `EksenExceptionHandler` defines the error response shape consumers see for 4xx/5xx; document those via the **error-handling** skill.

## Testing

Each transformer is a plain class with a `TransformAsync(schema, context, ct)` method, so you can unit-test it directly against an `OpenApiSchema` and an `OpenApiSchemaTransformerContext` built from a `JsonTypeInfo` — no web host required:

```csharp
[Fact]
public async Task Plain_Enum_Becomes_A_String_Schema()
{
    var schema = new OpenApiSchema { Type = JsonSchemaType.Integer };
    var context = CreateContext(typeof(ShippingSpeed)); // builds JsonTypeInfo for the type

    await new EnumStringSchemaTransformer()
        .TransformAsync(schema, context, CancellationToken.None);

    (schema.Type!.Value & JsonSchemaType.String).ShouldBe(JsonSchemaType.String);
    (schema.Type!.Value & JsonSchemaType.Integer).ShouldBe((JsonSchemaType)0);
}

[Fact]
public async Task NotMapped_Property_Is_Removed()
{
    var schema = new OpenApiSchema
    {
        Type = JsonSchemaType.Object,
        Properties = new Dictionary<string, IOpenApiSchema>
        {
            ["OrderNumber"] = new OpenApiSchema { Type = JsonSchemaType.String },
            ["InternalRiskScore"] = new OpenApiSchema { Type = JsonSchemaType.Number },
        },
    };
    var context = CreateContext(typeof(Order));

    await new NotMappedSchemaTransformer()
        .TransformAsync(schema, context, CancellationToken.None);

    schema.Properties.ShouldContainKey("OrderNumber");
    schema.Properties.ShouldNotContainKey("InternalRiskScore");
}
```

Build the context from a `JsonSerializerOptions.GetTypeInfo(type)` and assert the post-transform schema. Use the `EksenUnitTestBase` from the **test-base** skill for the fixture.

## Security, document info and operation transformers

`UseEksenDocumentScope(scope)` also wires the security layer and a few operation transformers into the document, so
every named document gets them:

- **Security schemes.** Authentication packages register an `IOpenApiSecuritySchemeProvider`
  (`AddOpenApiSecuritySchemeProvider<T>()`): `Eksen.Authentication.ApiKeys.OpenApi` the API key scheme,
  `Eksen.OpenIddict.OpenApi` the `OAuth2` and `Bearer` schemes. Each operation gets one requirement per scheme that
  can authenticate it, taken from its `[Authorize(AuthenticationSchemes = ...)]`, its policies, the default or
  fallback policy, then the default authenticate scheme. `[AllowAnonymous]` operations, and operations without any
  authorization when there is no fallback policy, get none. Map a policy scheme onto the schemes it forwards to:

  ```csharp
  services.MapOpenApiAuthenticationScheme("marketplace", OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme, "api-key");
  ```

- **Obsolete operations.** `[Obsolete("Use /orders/search.")]` on an action marks it deprecated and appends the message.
- **Streamed uploads.** `[StreamedUpload(FileFieldName = "archive", AcceptsContentRange = true)]` describes a body that is
  either multipart with that field or `application/octet-stream`, plus the optional `Content-Range` and
  `Content-Disposition` headers. The descriptions are properties of the attribute.
- **Polymorphic schema names.** Derived schemas named `OrderEventShipped` become `Shipped` when that name is unique, and
  every `$ref` follows.

`options.WithEksenDocumentInfo(new EksenOpenApiDocumentInfo { Title = "Marketplace API", ContactEmail = "api@marketplace.example", Servers = ["https://api.marketplace.example"] })`
sets the title, version, description, contact and servers; the overload with a callback reads the request.

The ULID, smart enumeration and API key `AddOpenApiSupport` / `AddOpenApiSecurityScheme` helpers apply to every
document (`ConfigureAll<OpenApiOptions>`), not only the default one.

## Checklist

- [ ] Register only the transformers you need inside `AddOpenApi("v1", options => options.AddSchemaTransformer<T>())`; call `app.MapOpenApi()`.
- [ ] Use smart enumerations (and their `AddOpenApiSupport()`) for domain status/type sets; reserve `EnumStringSchemaTransformer` for plain C# enums.
- [ ] Override an enum member's wire value with `[EnumMember(Value = "…")]` when the field name isn't the contract.
- [ ] Add `[ExampleValue(…)]` to primitive DTO members for realistic samples; keep the constant's type matching the member (value objects, smart enums, and ULID ids get examples from their own transformers).
- [ ] Mark internal-only properties `[NotMapped]` to drop them from both the schema and the EF Core model.
- [ ] Tag retiring types `[Obsolete("use X instead")]` so the document shows `deprecated: true` with guidance.
- [ ] Unit-test each transformer directly against an `OpenApiSchema` + `OpenApiSchemaTransformerContext`.
