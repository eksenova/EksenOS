using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Contracts;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Eksen.ValueObjects;

public interface IValueObject
{
    string ToParseableString(IFormatProvider? provider = null);

    object Value { get; }

    public static abstract Type GetUnderlyingValueType();
}

public interface IValueObject<TValueObject, out TUnderlyingValue> : IValueObject
    where TValueObject : IValueObject<TValueObject, TUnderlyingValue>
{
    new TUnderlyingValue Value { get; }
}

public interface IValueObjectParser<out TValueObject, in TUnderlyingValue>
    where TValueObject : IValueObject<TValueObject, TUnderlyingValue>
{
    public static abstract TValueObject Create(TUnderlyingValue value);

    public static abstract TValueObject Parse(
        string value,
        IFormatProvider? formatProvider = null);
}

public interface IOptionallyValidatedValueObjectParser<out TValueObject, in TUnderlyingValue>
    : IValueObjectParser<TValueObject, TUnderlyingValue>
    where TValueObject : IValueObject<TValueObject, TUnderlyingValue>
{
    public static abstract TValueObject Create(TUnderlyingValue value, bool validate);
}

public abstract record ValueObject<TSelf, TUnderlyingValue>
    : IValueObject<TSelf, TUnderlyingValue>
    where TSelf : ValueObject<TSelf, TUnderlyingValue>, IValueObject<TSelf, TUnderlyingValue>, IValueObjectParser<TSelf, TUnderlyingValue>
    where TUnderlyingValue : notnull
{
    [Pure]
    public static Type GetUnderlyingValueType()
    {
        return typeof(TUnderlyingValue);
    }

    [Pure]
    public static bool TryParse(
        string? value,
        IFormatProvider? formatProvider,
        [NotNullWhen(returnValue: true)] out TSelf? parsedValue)
    {
        parsedValue = null;

        try
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                parsedValue = TSelf.Parse(value, formatProvider);
            }
        }
        catch
        {
            // ignored
        }

        return parsedValue != null;
    }

    [Pure]
    public static bool TryParse(
        string? value,
        [NotNullWhen(returnValue: true)] out TSelf? parsedValue)
    {
        return TryParse(value, formatProvider: null, out parsedValue);
    }

    [Pure]
    public static bool TryCreate(
        TUnderlyingValue? value,
        [NotNullWhen(returnValue: true)] out TSelf? createdValue)
    {
        createdValue = null;

        try
        {
            if (value != null)
            {
                createdValue = TSelf.Create(value);
            }
        }
        catch
        {
            // ignored
        }

        return createdValue != null;
    }

    [Pure]
    public abstract string ToParseableString(IFormatProvider? provider = null);

    public TUnderlyingValue Value { get; }

    object IValueObject.Value
    {
        get { return Value; }
    }

    protected ValueObject(TUnderlyingValue value) : this(value, validate: true)
    {
    }

    protected ValueObject(TUnderlyingValue value, bool validate)
    {
        // ReSharper disable once VirtualMemberCallInConstructor
        Value = validate
            ? Validate(value)
            : value;
    }

    public override string ToString()
    {
        return ToParseableString();
    }

    protected abstract TUnderlyingValue Validate(TUnderlyingValue value);

    public void Deconstruct(out TUnderlyingValue value)
    {
        value = Value;
    }
}

public class ValueObjectTypeConverter<TValueObject, TUnderlyingValue>
    : TypeConverter
    where TValueObject : IValueObject<TValueObject, TUnderlyingValue>, IValueObjectParser<TValueObject, TUnderlyingValue>
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType)
    {
        var baseConverter = TypeDescriptor.GetConverter(typeof(TUnderlyingValue));
        return sourceType == typeof(string) || baseConverter.CanConvertFrom(context, sourceType);
    }

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
    {
        var baseConverter = TypeDescriptor.GetConverter(typeof(TUnderlyingValue));
        return destinationType == typeof(string) || baseConverter.CanConvertTo(context, destinationType);
    }

    public override object? ConvertFrom(
        ITypeDescriptorContext? context,
        CultureInfo? culture,
        object value)
    {
        if (value is string stringValue)
        {
            return TValueObject.Parse(stringValue);
        }

        var baseConverter = TypeDescriptor.GetConverter(typeof(TUnderlyingValue));
        var underlyingValue = (TUnderlyingValue?)baseConverter.ConvertFrom(context, culture, value);

        return underlyingValue != null
            ? TValueObject.Create(underlyingValue)
            : null;
    }

    public override object? ConvertTo(
        ITypeDescriptorContext? context,
        CultureInfo? culture,
        object? value,
        Type destinationType)
    {
        var baseConverter = TypeDescriptor.GetConverter(typeof(TUnderlyingValue));
        if (value is TValueObject valueObject)
        {
            return destinationType.IsInstanceOfType(valueObject.Value)
                ? valueObject.Value
                : baseConverter.ConvertTo(context, culture, valueObject.Value, destinationType);
        }

        return baseConverter.ConvertTo(context, culture, value, destinationType);
    }
}

public class JsonValueObjectTypeInfoResolver(
    IJsonTypeInfoResolver baseTypeInfoResolver,
    bool validate = true
) : IJsonTypeInfoResolver
{
    private static readonly MethodInfo CreateValueInfoMethod = typeof(JsonMetadataServices)
        .GetMethod(nameof(JsonMetadataServices.CreateValueInfo))!;

    public JsonTypeInfo? GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        if (!type.IsConcreteValueObject)
        {
            return baseTypeInfoResolver
                .GetTypeInfo(type, options);
        }

        var converter = options.Converters.FirstOrDefault(x => x.CanConvert(type) && x is not JsonConverterFactory)
                        ?? new JsonValueObjectConverter(validate).CreateConverter(type, options);

        return (JsonTypeInfo)CreateValueInfoMethod
            .MakeGenericMethod(type)
            .Invoke(obj: null, [options, converter])!;
    }
}

public class JsonValueObjectConverter(bool validate = true) : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
    {
        return typeToConvert.IsConcreteValueObject;
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var type = typeToConvert.GetInterfaces()
            .First(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IValueObject<,>).GetGenericTypeDefinition());

        var converterType = typeof(JsonValueObjectConverter<,>)
            .MakeGenericType(type.GetGenericArguments());

        return (JsonConverter)Activator.CreateInstance(converterType, args: [validate])!;
    }
}

public class JsonValueObjectConverter<TValueObject, TUnderlyingValue>
    : JsonConverter<TValueObject>
    where TValueObject : class, IValueObject<TValueObject, TUnderlyingValue>, IValueObjectParser<TValueObject, TUnderlyingValue>

{
    private static readonly Func<TUnderlyingValue, TValueObject>? CreateWithoutValidation = ResolveCreateWithoutValidation();

    private readonly bool _validate;

    public JsonValueObjectConverter() : this(validate: true)
    {
    }

    public JsonValueObjectConverter(bool validate)
    {
        _validate = validate;
    }

    public override bool CanConvert(Type typeToConvert)
    {
        return typeof(TValueObject) == typeToConvert;
    }

    public override TValueObject? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        typeToConvert = typeof(TUnderlyingValue);

        var converter = ResolveConverter(options);
        if (converter is null)
        {
            throw new JsonException(
                $"No converter found for value object with underlying value type {typeof(TUnderlyingValue).Name}");
        }

        var value = converter.Read(ref reader, typeToConvert, options);
        return value != null
            ? Create(value)
            : null;
    }

    public override void Write(Utf8JsonWriter writer, TValueObject value, JsonSerializerOptions options)
    {
        var typeToConvert = typeof(TUnderlyingValue);

        var converter = ResolveConverter(options);
        if (converter is null)
        {
            throw new JsonException(
                $"No converter found for value object with underlying value type {typeof(TUnderlyingValue).Name}");
        }

        converter.Write(writer, value.Value, options);
    }

    private static JsonConverter<TUnderlyingValue>? ResolveConverter(JsonSerializerOptions options)
    {
        var registered = options.Converters
            .FirstOrDefault(x => x.CanConvert(typeof(TUnderlyingValue)));
        if (registered is JsonConverter<TUnderlyingValue> typed)
        {
            return typed;
        }

        return options.GetConverter(typeof(TUnderlyingValue)) as JsonConverter<TUnderlyingValue>;
    }

    private TValueObject Create(TUnderlyingValue value)
    {
        return !_validate && CreateWithoutValidation != null
            ? CreateWithoutValidation(value)
            : TValueObject.Create(value);
    }

    private static Func<TUnderlyingValue, TValueObject>? ResolveCreateWithoutValidation()
    {
        if (!typeof(TValueObject).IsAssignableTo(
                typeof(IOptionallyValidatedValueObjectParser<TValueObject, TUnderlyingValue>)))
        {
            return null;
        }

        return typeof(JsonValueObjectConverter<TValueObject, TUnderlyingValue>)
            .GetMethod(nameof(CreateUnvalidated), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(TValueObject))
            .CreateDelegate<Func<TUnderlyingValue, TValueObject>>();
    }

    private static TValueObject CreateUnvalidated<TImplementation>(TUnderlyingValue value)
        where TImplementation : IOptionallyValidatedValueObjectParser<TValueObject, TUnderlyingValue>
    {
        return TImplementation.Create(value, validate: false);
    }
}

public static class ValueObjectExtensions
{
    extension(Type type)
    {
        public bool IsConcreteValueObject
        {
            get
            {
                return type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
                       && type
                           .GetInterfaces()
                           .Any(y =>
                               y.IsGenericType
                               && typeof(IValueObjectParser<,>) == y.GetGenericTypeDefinition());
            }
        }
    }
}