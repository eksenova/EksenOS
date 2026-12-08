using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Eksen.Entities;
using Eksen.ErrorHandling;
using Eksen.Identity.Tenants;
using Eksen.Repositories;
using Eksen.SmartEnums;
using Eksen.Ulid;
using Eksen.ValueObjects;
using Eksen.ValueObjects.Entities;
using Eksen.ValueObjects.Hashing;
using JetBrains.Annotations;

namespace Eksen.ApiDocs;

public sealed record ApiDocProfileId(System.Ulid Value) : UlidEntityId<ApiDocProfileId>(Value);

public sealed record ApiDocSectionId(System.Ulid Value) : UlidEntityId<ApiDocSectionId>(Value);

public static class ApiDocErrors
{
    public const string Category = "Eksen.ApiDocs";

    public static readonly ErrorDescriptor EmptyName = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor NameTooLong = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor InvalidSlug = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor ReservedSlug = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor SlugAlreadyExists = new(ErrorType.Conflict, Category);

    public static readonly ErrorDescriptor TextTooLong = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor InvalidEndpointKey = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor UnknownEndpoint = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor InvalidClientId = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor PasswordRequired = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor PasswordTooShort = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor ParentRequired = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor InheritanceCycle = new(ErrorType.Validation, Category);

    public static readonly ErrorDescriptor ProfileNotFound = new(ErrorType.NotFound, Category);

    public static readonly ErrorDescriptor AccessDenied = new(ErrorType.Authorization, Category);
}

public abstract record ApiDocString<TSelf> : ValueObject<TSelf, string>
    where TSelf : ApiDocString<TSelf>, IValueObjectParser<TSelf, string>
{
    protected ApiDocString(string value) : base(value) { }

    public override string ToParseableString(IFormatProvider? provider = null)
    {
        return Value;
    }
}

public sealed record ApiDocProfileName : ApiDocString<ApiDocProfileName>, IValueObjectParser<ApiDocProfileName, string>
{
    public const int MaxLength = 128;

    private ApiDocProfileName(string value) : base(value) { }

    protected override string Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw ApiDocErrors.EmptyName.Raise();
        }

        value = value.Trim();
        if (value.Length > MaxLength)
        {
            throw ApiDocErrors.NameTooLong.Raise();
        }

        return value;
    }

    public static ApiDocProfileName Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocProfileName Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocProfileName(value);
    }
}

public sealed partial record ApiDocProfileSlug : ApiDocString<ApiDocProfileSlug>, IValueObjectParser<ApiDocProfileSlug, string>
{
    public const int MaxLength = 64;

    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.Ordinal)
    {
        "v1", "internal", "public", "profiles", "oauth-callback", "profile-access", "docs-auth"
    };

    private ApiDocProfileSlug(string value) : base(value) { }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$")]
    private static partial Regex SlugPattern();

    protected override string Validate(string value)
    {
        value = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length == 0 || value.Length > MaxLength || !SlugPattern().IsMatch(value))
        {
            throw ApiDocErrors.InvalidSlug.Raise();
        }

        if (Reserved.Contains(value))
        {
            throw ApiDocErrors.ReservedSlug.Raise();
        }

        return value;
    }

    public static ApiDocProfileSlug Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocProfileSlug Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocProfileSlug(value);
    }
}

public sealed record ApiDocText : ApiDocString<ApiDocText>, IValueObjectParser<ApiDocText, string>
{
    public const int MaxLength = 2000;

    private ApiDocText(string value) : base(value) { }

    protected override string Validate(string value)
    {
        value = (value ?? string.Empty).Trim();
        if (value.Length > MaxLength)
        {
            throw ApiDocErrors.TextTooLong.Raise();
        }

        return value;
    }

    public static ApiDocText? CreateOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : Parse(value);
    }

    public static ApiDocText Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocText Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocText(value);
    }
}

public sealed record ApiDocSectionTitle : ApiDocString<ApiDocSectionTitle>, IValueObjectParser<ApiDocSectionTitle, string>
{
    public const int MaxLength = 200;

    private ApiDocSectionTitle(string value) : base(value) { }

    protected override string Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw ApiDocErrors.EmptyName.Raise();
        }

        value = value.Trim();
        if (value.Length > MaxLength)
        {
            throw ApiDocErrors.NameTooLong.Raise();
        }

        return value;
    }

    public static ApiDocSectionTitle Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocSectionTitle Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocSectionTitle(value);
    }
}

public sealed record ApiDocMarkdown : ApiDocString<ApiDocMarkdown>, IValueObjectParser<ApiDocMarkdown, string>
{
    public const int MaxLength = 100_000;

    private ApiDocMarkdown(string value) : base(value) { }

    protected override string Validate(string value)
    {
        value ??= string.Empty;
        if (value.Length > MaxLength)
        {
            throw ApiDocErrors.TextTooLong.Raise();
        }

        return value;
    }

    public static ApiDocMarkdown Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocMarkdown Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocMarkdown(value);
    }
}

public sealed record ApiDocEndpointKey : ApiDocString<ApiDocEndpointKey>, IValueObjectParser<ApiDocEndpointKey, string>
{
    public const int MaxLength = 400;

    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];

    private ApiDocEndpointKey(string value) : base(value) { }

    protected override string Validate(string value)
    {
        var parts = (value ?? string.Empty).Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !Methods.Contains(parts[0].ToUpperInvariant()) || !parts[1].StartsWith('/'))
        {
            throw ApiDocErrors.InvalidEndpointKey.Raise();
        }

        var normalized = parts[0].ToUpperInvariant() + " " + parts[1].Trim();
        if (normalized.Length > MaxLength)
        {
            throw ApiDocErrors.InvalidEndpointKey.Raise();
        }

        return normalized;
    }

    public static ApiDocEndpointKey From(string method, string path)
    {
        return Parse(method + " " + path);
    }

    public static ApiDocEndpointKey Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocEndpointKey Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocEndpointKey(value);
    }
}

public sealed partial record ApiDocClientId : ApiDocString<ApiDocClientId>, IValueObjectParser<ApiDocClientId, string>
{
    public const int MaxLength = 100;

    private ApiDocClientId(string value) : base(value) { }

    [GeneratedRegex("^[A-Za-z0-9._:-]+$")]
    private static partial Regex ClientIdPattern();

    protected override string Validate(string value)
    {
        value = (value ?? string.Empty).Trim();
        if (value.Length == 0 || value.Length > MaxLength || !ClientIdPattern().IsMatch(value))
        {
            throw ApiDocErrors.InvalidClientId.Raise();
        }

        return value;
    }

    public static ApiDocClientId Create(string value)
    {
        return Parse(value);
    }

    public static ApiDocClientId Parse(string value, IFormatProvider? formatProvider = null)
    {
        return new ApiDocClientId(value);
    }
}

public sealed record ApiDocAccessType : Enumeration<ApiDocAccessType>
{
    public static readonly ApiDocAccessType Password = new();
    public static readonly ApiDocAccessType SignIn = new();

    private ApiDocAccessType([System.Runtime.CompilerServices.CallerMemberName] string? code = null) : base(code) { }
}

public sealed record ApiDocInheritance : Enumeration<ApiDocInheritance>
{
    public static readonly ApiDocInheritance None = new();
    public static readonly ApiDocInheritance Public = new();
    public static readonly ApiDocInheritance Profile = new();

    private ApiDocInheritance([System.Runtime.CompilerServices.CallerMemberName] string? code = null) : base(code) { }
}

public sealed class ApiDocProfile : IEntity<ApiDocProfileId, System.Ulid>, IHasCreationTime, ISoftDelete
{
    [JsonInclude]
    public ApiDocProfileId Id { get; [UsedImplicitly] private set; }

    public DateTime CreationTime { get; [UsedImplicitly] private set; }

    public bool IsDeleted { get; [UsedImplicitly] private set; }

    public ApiDocProfileName Name { get; private set; }

    public ApiDocProfileSlug Slug { get; private set; }

    public ApiDocText? Description { get; private set; }

    public bool IsActive { get; private set; }

    public ApiDocAccessType AccessType { get; private set; }

    public PasswordHash? PasswordHash { get; private set; }

    public ApiDocClientId? ClientId { get; private set; }

    public Guid AccessStamp { get; private set; }

    public ApiDocInheritance Inheritance { get; private set; }

    public ApiDocProfileId? ParentProfileId { get; private set; }

    public List<ApiDocEndpointKey> Endpoints { get; private set; }

    public List<EksenTenantId> TenantIds { get; private set; }

    private ApiDocProfile()
    {
        Id = ApiDocProfileId.Empty;
        Name = null!;
        Slug = null!;
        AccessType = ApiDocAccessType.SignIn;
        Inheritance = ApiDocInheritance.None;
        Endpoints = [];
        TenantIds = [];
    }

    public ApiDocProfile(ApiDocProfileName name, ApiDocProfileSlug slug, ApiDocText? description) : this()
    {
        Id = ApiDocProfileId.NewId();
        IsActive = true;
        AccessStamp = Guid.NewGuid();
        Rename(name, slug, description);
    }

    public void Rename(ApiDocProfileName name, ApiDocProfileSlug slug, ApiDocText? description)
    {
        Name = name;
        Slug = slug;
        Description = description;
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
        RotateAccessStamp();
    }

    public void UsePasswordAccess(PasswordHash passwordHash)
    {
        AccessType = ApiDocAccessType.Password;
        PasswordHash = passwordHash;
        ClientId = null;
        TenantIds = [];
        RotateAccessStamp();
    }

    public void UseSignInAccess(ApiDocClientId? clientId, IEnumerable<EksenTenantId> tenantIds)
    {
        AccessType = ApiDocAccessType.SignIn;
        PasswordHash = null;
        ClientId = clientId;
        TenantIds = tenantIds.Distinct().ToList();
        RotateAccessStamp();
    }

    public void InheritFrom(ApiDocInheritance inheritance, ApiDocProfileId? parentProfileId)
    {
        if (inheritance == ApiDocInheritance.Profile && parentProfileId == null)
        {
            throw ApiDocErrors.ParentRequired.Raise();
        }

        if (parentProfileId == Id)
        {
            throw ApiDocErrors.InheritanceCycle.Raise();
        }

        Inheritance = inheritance;
        ParentProfileId = inheritance == ApiDocInheritance.Profile ? parentProfileId : null;
    }

    public void SetEndpoints(IEnumerable<ApiDocEndpointKey> endpoints)
    {
        Endpoints = endpoints.Distinct().OrderBy(x => x.Value, StringComparer.Ordinal).ToList();
    }

    public void RotateAccessStamp()
    {
        AccessStamp = Guid.NewGuid();
    }
}

public sealed class ApiDocSection : IEntity<ApiDocSectionId, System.Ulid>, IHasCreationTime, ISoftDelete
{
    [JsonInclude]
    public ApiDocSectionId Id { get; [UsedImplicitly] private set; }

    public DateTime CreationTime { get; [UsedImplicitly] private set; }

    public bool IsDeleted { get; [UsedImplicitly] private set; }

    public ApiDocProfileId? ProfileId { get; private set; }

    public ApiDocSectionTitle Title { get; private set; }

    public ApiDocMarkdown Content { get; private set; }

    public int Order { get; private set; }

    private ApiDocSection()
    {
        Id = ApiDocSectionId.Empty;
        Title = null!;
        Content = null!;
    }

    public ApiDocSection(ApiDocProfileId? profileId, ApiDocSectionTitle title, ApiDocMarkdown content, int order) : this()
    {
        Id = ApiDocSectionId.NewId();
        ProfileId = profileId;
        Update(title, content, order);
    }

    public void Update(ApiDocSectionTitle title, ApiDocMarkdown content, int order)
    {
        Title = title;
        Content = content;
        Order = order;
    }
}

public interface IApiDocProfileRepository : IIdRepository<ApiDocProfile, ApiDocProfileId, System.Ulid>;

public interface IApiDocSectionRepository : IIdRepository<ApiDocSection, ApiDocSectionId, System.Ulid>;
