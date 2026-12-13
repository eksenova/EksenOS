using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Eksen.Auditing.AspNetCore;

public sealed record ActivityTemplateSources(
    IReadOnlyDictionary<string, object?> RouteValues,
    IReadOnlyDictionary<string, string> QueryValues,
    object? Body,
    object? Result,
    IReadOnlyDictionary<string, string> Data,
    JsonSerializerOptions SerializerOptions);

public sealed record RenderedActivity(string Description, IReadOnlyDictionary<string, string> Parameters);

public static class ActivityTemplateRenderer
{
    public const string MissingToken = "-";

    private const string CoalesceSeparator = "??";

    public static RenderedActivity Render(string template, ActivityTemplateSources sources)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        var bodyNode = new Lazy<JsonNode?>(() => ToJsonNode(sources.Body, sources.SerializerOptions));
        var resultNode = new Lazy<JsonNode?>(() => ToJsonNode(sources.Result, sources.SerializerOptions));

        var description = Replace(template, token =>
        {
            var value = ResolveCoalesced(token, sources, bodyNode, resultNode);
            if (value != null)
            {
                parameters[token] = value;
            }

            return value;
        });

        foreach (var (key, value) in sources.Data)
        {
            parameters.TryAdd("Data." + key, value);
        }

        return new RenderedActivity(description, parameters);
    }

    public static string Format(string template, IReadOnlyDictionary<string, string> parameters)
    {
        return Replace(template, token => parameters.TryGetValue(token, out var value) ? value : null);
    }

    private static string Replace(string template, Func<string, string?> resolve)
    {
        var builder = new StringBuilder(template.Length);
        var index = 0;
        while (index < template.Length)
        {
            var open = template.IndexOf('{', index);
            var close = open < 0 ? -1 : template.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                builder.Append(template, index, template.Length - index);
                break;
            }

            builder.Append(template, index, open - index);
            builder.Append(resolve(template[(open + 1)..close].Trim()) ?? MissingToken);
            index = close + 1;
        }

        return builder.ToString();
    }

    private static string? ResolveCoalesced(
        string token,
        ActivityTemplateSources sources,
        Lazy<JsonNode?> bodyNode,
        Lazy<JsonNode?> resultNode)
    {
        foreach (var candidate in token.Split(CoalesceSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var resolved = Resolve(candidate, sources, bodyNode, resultNode);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        return null;
    }

    private static string? Resolve(
        string token,
        ActivityTemplateSources sources,
        Lazy<JsonNode?> bodyNode,
        Lazy<JsonNode?> resultNode)
    {
        var separator = token.IndexOf('.');
        if (separator <= 0)
        {
            return null;
        }

        var scope = token[..separator];
        var path = token[(separator + 1)..];

        if (scope.Equals("Route", StringComparison.OrdinalIgnoreCase))
        {
            return sources.RouteValues.FirstOrDefault(pair => pair.Key.Equals(path, StringComparison.OrdinalIgnoreCase)).Value?.ToString();
        }

        if (scope.Equals("Query", StringComparison.OrdinalIgnoreCase))
        {
            return sources.QueryValues.FirstOrDefault(pair => pair.Key.Equals(path, StringComparison.OrdinalIgnoreCase)).Value;
        }

        if (scope.Equals("Data", StringComparison.OrdinalIgnoreCase))
        {
            return sources.Data.TryGetValue(path, out var value) ? value : null;
        }

        if (scope.Equals("Body", StringComparison.OrdinalIgnoreCase))
        {
            return ReadJsonPath(bodyNode.Value, path);
        }

        if (scope.Equals("Result", StringComparison.OrdinalIgnoreCase))
        {
            return ReadJsonPath(resultNode.Value, path);
        }

        return null;
    }

    private static JsonNode? ToJsonNode(object? value, JsonSerializerOptions options)
    {
        if (value == null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.SerializeToNode(value, value.GetType(), options);
        }
        catch (Exception exception) when (exception is NotSupportedException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? ReadJsonPath(JsonNode? node, string path)
    {
        var current = node;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current is not JsonObject jsonObject)
            {
                return null;
            }

            var match = jsonObject.FirstOrDefault(pair => pair.Key.Equals(segment, StringComparison.OrdinalIgnoreCase));
            if (match.Value == null)
            {
                return null;
            }

            current = match.Value;
        }

        return current switch
        {
            JsonValue value => value.ToString(),
            JsonArray array => array.Count.ToString(CultureInfo.InvariantCulture),
            _ => null
        };
    }
}
