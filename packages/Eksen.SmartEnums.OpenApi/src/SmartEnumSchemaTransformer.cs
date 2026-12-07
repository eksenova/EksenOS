using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using Eksen.Core.Helpers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Eksen.SmartEnums.OpenApi;

public sealed class SmartEnumSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var schemaClrType = context.JsonPropertyInfo?.AttributeProvider as Type
                            ?? context.JsonPropertyInfo?.PropertyType ?? context.JsonTypeInfo.Type;

        Process(schema, schemaClrType, context.JsonPropertyInfo?.AttributeProvider as MemberInfo, out _, out _, out _);

        return Task.CompletedTask;
    }

    public static void ProcessSchema(
        OpenApiSchema schema,
        Type schemaClrType)
    {
        ProcessSchema(schema, schemaClrType, out _, out _, out _);
    }

    public static void ProcessSchema(
        OpenApiSchema schema,
        Type schemaClrType,
        out bool isNullable,
        out bool isCollection,
        out bool isNullableCollection)
    {
        Process(schema, schemaClrType, member: null, out isNullable, out isCollection, out isNullableCollection);
    }

    public static void ProcessSchema(
        OpenApiSchema schema,
        MemberInfo member)
    {
        var memberType = member switch
        {
            PropertyInfo property => property.PropertyType,
            FieldInfo field => field.FieldType,
            _ => throw new ArgumentException($"{member.MemberType} is not a property or a field.", nameof(member))
        };

        Process(schema, memberType, member, out _, out _, out _);
    }

    private static void Process(
        OpenApiSchema schema,
        Type schemaClrType,
        MemberInfo? member,
        out bool isNullable,
        out bool isCollection,
        out bool isNullableCollection)
    {
        schemaClrType = TypeHelper.GetUnderlyingType(schemaClrType, out isNullable, out isCollection, out isNullableCollection);

        var (memberIsNullable, elementIsNullable) = ReadNullableAnnotations(member);
        if (isCollection)
        {
            isNullable |= elementIsNullable;
            isNullableCollection |= memberIsNullable;
        }
        else
        {
            isNullable |= memberIsNullable;
        }

        if (schemaClrType is not { IsEnumeration: true })
        {
            var properties = schema.Properties ?? new Dictionary<string, IOpenApiSchema>();

            foreach (var propertyName in properties.Keys.ToList())
            {
                const BindingFlags bindingFlags = BindingFlags.Instance
                                                  | BindingFlags.Public
                                                  | BindingFlags.FlattenHierarchy;

                var clrMember = schemaClrType.GetProperty(propertyName, bindingFlags)
                                ?? (MemberInfo?)schemaClrType.GetField(propertyName, bindingFlags);

                if (clrMember is not (FieldInfo or PropertyInfo))
                {
                    continue;
                }

                ProcessSchema((OpenApiSchema)properties[propertyName], clrMember);
            }

            return;
        }

        if (isCollection)
        {
            var collectionAcceptsNull = isNullableCollection || AcceptsNull(schema);
            schema.Type = JsonSchemaType.Array;
            if (collectionAcceptsNull)
            {
                schema.Type |= JsonSchemaType.Null;
            }

            schema.Items ??= new OpenApiSchema();

            SetElementSchema((OpenApiSchema)schema.Items, schemaClrType, isNullable);
        }
        else
        {
            SetElementSchema(schema, schemaClrType, isNullable);
        }
    }

    private static (bool Member, bool Element) ReadNullableAnnotations(MemberInfo? member)
    {
        var context = new NullabilityInfoContext();
        var info = member switch
        {
            PropertyInfo property => context.Create(property),
            FieldInfo field => context.Create(field),
            _ => null
        };

        if (info == null)
        {
            return (false, false);
        }

        var element = info.ElementType
                      ?? (info.GenericTypeArguments.Length == 1 ? info.GenericTypeArguments[0] : null);

        return (info.ReadState == NullabilityState.Nullable, element?.ReadState == NullabilityState.Nullable);
    }

    private static void SetElementSchema(OpenApiSchema elementSchema, Type elementType, bool isNullable)
    {
        var acceptsNull = isNullable || AcceptsNull(elementSchema);
        elementSchema.Type = JsonSchemaType.String;

        if (acceptsNull)
        {
            elementSchema.Type |= JsonSchemaType.Null;
        }

        var method = elementType.GetMethod(nameof(Enumeration<>.GetValues),
            BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)!;
        var allValuesEnumerable = (IEnumerable)method.Invoke(obj: null, Array.Empty<object>())!;
        var codePropertyGetter = elementType
            .GetProperty(nameof(Enumeration<>.Code), BindingFlags.Instance | BindingFlags.Public)!
            .GetGetMethod()!;

        var codes = new List<string>();
        var enumerator = allValuesEnumerable.GetEnumerator();
        try
        {
            while (enumerator.MoveNext())
            {
                codes.Add((string)codePropertyGetter.Invoke(enumerator.Current, [])!);
            }
        }
        finally
        {
            (enumerator as IDisposable)?.Dispose();
        }

        if (IsNarrowedTo(elementSchema.Enum, codes))
        {
            return;
        }

        elementSchema.Enum ??= new List<JsonNode>();
        elementSchema.Enum.Clear();

        foreach (var code in codes)
        {
            elementSchema.Enum.Add(JsonValue.Create(code)!);
        }
    }

    private static bool AcceptsNull(OpenApiSchema schema)
    {
        return schema.Type is { } type && type.HasFlag(JsonSchemaType.Null);
    }

    private static bool IsNarrowedTo(IList<JsonNode>? existing, ICollection<string> codes)
    {
        if (existing == null || existing.Count == 0 || existing.Count >= codes.Count)
        {
            return false;
        }

        return existing.All(x => x is JsonValue value
                                 && value.TryGetValue<string>(out var code)
                                 && codes.Contains(code));
    }
}