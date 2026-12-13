using System.Text.Json;
using System.Text.Json.Serialization;
using Eksen.Core;
using Eksen.ErrorHandling;

namespace Eksen.Permissions.Policies;

public abstract record Policy
{
    public virtual void Validate()
    {
    }

    public abstract Policy Merge(Policy other);
}

public abstract record Policy<TSelf> : Policy
    where TSelf : Policy<TSelf>
{
    protected abstract TSelf MergeWith(TSelf other);

    public sealed override Policy Merge(Policy other)
    {
        if (other is not TSelf typed)
        {
            throw PolicyErrors.MergeTypeMismatch.Raise(GetType().Name, other.GetType().Name);
        }

        return MergeWith(typed);
    }
}

public sealed record PolicyDefinition(string Code, Type ClrType)
{
    public const int CodeMaxLength = 128;
}

public sealed class EksenPolicyOptions
{
    private readonly Dictionary<string, PolicyDefinition> _definitions = new(StringComparer.Ordinal);

    public IReadOnlyCollection<PolicyDefinition> Definitions
    {
        get { return _definitions.Values; }
    }

    public JsonSerializerOptions SerializerOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() }
    };

    public void Add<TPolicy>(string code)
        where TPolicy : Policy
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > PolicyDefinition.CodeMaxLength)
        {
            throw new ArgumentException("A policy code is required and must fit the column.", nameof(code));
        }

        if (_definitions.Values.Any(definition => definition.ClrType == typeof(TPolicy)))
        {
            throw new InvalidOperationException($"{typeof(TPolicy).Name} is already registered.");
        }

        _definitions[code] = new PolicyDefinition(code, typeof(TPolicy));
    }

    public PolicyDefinition Get(string code)
    {
        return _definitions.TryGetValue(code, out var definition)
            ? definition
            : throw PolicyErrors.UnknownPolicy.Raise(code);
    }

    public PolicyDefinition Get(Type clrType)
    {
        return _definitions.Values.FirstOrDefault(definition => definition.ClrType == clrType)
               ?? throw PolicyErrors.UnknownPolicy.Raise(clrType.Name);
    }

    public string Serialize(Policy policy)
    {
        return JsonSerializer.Serialize(policy, policy.GetType(), SerializerOptions);
    }

    public Policy Deserialize(string code, string json)
    {
        var definition = Get(code);
        try
        {
            return JsonSerializer.Deserialize(json, definition.ClrType, SerializerOptions) as Policy
                   ?? throw PolicyErrors.InvalidConfiguration.Raise(code);
        }
        catch (JsonException)
        {
            throw PolicyErrors.InvalidConfiguration.Raise(code);
        }
    }
}

public static class PolicyErrors
{
    public static readonly string Category = AppModules.Permissions + ".Policies";

    public delegate ErrorInstance PolicyCodeError(string policy);

    public delegate ErrorInstance PolicyMergeError(string policy, string otherPolicy);

    public static readonly ErrorDescriptor<PolicyCodeError> UnknownPolicy = new(
        ErrorType.Validation,
        Category,
        self => policy => new ErrorInstance(self).WithValue(policy, nameof(policy)));

    public static readonly ErrorDescriptor<PolicyCodeError> InvalidConfiguration = new(
        ErrorType.Validation,
        Category,
        self => policy => new ErrorInstance(self).WithValue(policy, nameof(policy)));

    public static readonly ErrorDescriptor<PolicyCodeError> DuplicatePolicy = new(
        ErrorType.Validation,
        Category,
        self => policy => new ErrorInstance(self).WithValue(policy, nameof(policy)));

    public static readonly ErrorDescriptor<PolicyMergeError> MergeTypeMismatch = new(
        ErrorType.Validation,
        Category,
        self => (policy, otherPolicy) => new ErrorInstance(self)
            .WithValue(policy, nameof(policy))
            .WithValue(otherPolicy, nameof(otherPolicy)));
}
