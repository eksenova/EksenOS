using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Eksen.OpenApi;

internal sealed class PolymorphicSchemaNameDocumentTransformer : IOpenApiDocumentTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        var schemas = document.Components?.Schemas;
        if (schemas is null || schemas.Count == 0)
        {
            return Task.CompletedTask;
        }

        var renames = CollectRenames(schemas);
        if (renames.Count == 0)
        {
            return Task.CompletedTask;
        }

        RenameComponents(document, schemas, renames);
        new ReferenceRewriter(document, renames).RewriteDocument();

        return Task.CompletedTask;
    }

    private static Dictionary<string, string> CollectRenames(IDictionary<string, IOpenApiSchema> schemas)
    {
        var candidates = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (baseId, schema) in schemas)
        {
            if (schema.Discriminator?.Mapping is not { Count: > 0 } mapping)
            {
                continue;
            }

            foreach (var reference in mapping.Values)
            {
                var derivedId = reference.Reference?.Id;
                if (string.IsNullOrEmpty(derivedId)
                    || derivedId.Length <= baseId.Length
                    || !derivedId.StartsWith(baseId, StringComparison.Ordinal)
                    || !schemas.ContainsKey(derivedId))
                {
                    continue;
                }

                candidates[derivedId] = derivedId[baseId.Length..];
            }
        }

        var targetCounts = candidates.Values
            .GroupBy(x => x, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Count(), StringComparer.Ordinal);

        return candidates
            .Where(x => targetCounts[x.Value] == 1 && !schemas.ContainsKey(x.Value))
            .ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    }

    private static void RenameComponents(
        OpenApiDocument document,
        IDictionary<string, IOpenApiSchema> schemas,
        Dictionary<string, string> renames)
    {
        var entries = schemas.ToList();

        schemas.Clear();

        foreach (var (id, schema) in entries)
        {
            if (!renames.TryGetValue(id, out var newId))
            {
                schemas[id] = schema;
                continue;
            }

            schemas[newId] = schema;
            document.Workspace?.RegisterComponentForDocument(document, schema, newId);
        }
    }

    private sealed class ReferenceRewriter(OpenApiDocument document, Dictionary<string, string> renames)
    {
        private readonly HashSet<object> visited = new(ReferenceEqualityComparer.Instance);

        internal void RewriteDocument()
        {
            RewritePathItems(document.Paths);
            RewritePathItems(document.Webhooks);

            var components = document.Components;
            if (components is null)
            {
                return;
            }

            RewriteSchemaMap(components.Schemas);
            RewritePathItems(components.PathItems);

            foreach (var parameter in components.Parameters?.Values ?? [])
            {
                RewriteParameter(parameter);
            }

            foreach (var requestBody in components.RequestBodies?.Values ?? [])
            {
                RewriteContent(requestBody?.Content);
            }

            foreach (var response in components.Responses?.Values ?? [])
            {
                RewriteResponse(response);
            }

            RewriteHeaders(components.Headers);

            foreach (var callback in components.Callbacks?.Values ?? [])
            {
                RewritePathItems(callback?.PathItems);
            }
        }

        private void RewritePathItems<TKey>(IDictionary<TKey, IOpenApiPathItem>? pathItems)
        {
            foreach (var pathItem in pathItems?.Values ?? [])
            {
                RewritePathItem(pathItem);
            }
        }

        private void RewritePathItem(IOpenApiPathItem? pathItem)
        {
            if (pathItem is not OpenApiPathItem openApiPathItem || !visited.Add(openApiPathItem))
            {
                return;
            }

            RewriteParameters(openApiPathItem.Parameters);

            foreach (var operation in openApiPathItem.Operations?.Values ?? Enumerable.Empty<OpenApiOperation>())
            {
                RewriteOperation(operation);
            }
        }

        private void RewriteOperation(OpenApiOperation? operation)
        {
            if (operation is null)
            {
                return;
            }

            RewriteParameters(operation.Parameters);
            RewriteContent(operation.RequestBody?.Content);

            foreach (var response in operation.Responses?.Values ?? Enumerable.Empty<IOpenApiResponse>())
            {
                RewriteResponse(response);
            }

            foreach (var callback in operation.Callbacks?.Values ?? [])
            {
                RewritePathItems(callback?.PathItems);
            }
        }

        private void RewriteParameters(IList<IOpenApiParameter>? parameters)
        {
            foreach (var parameter in parameters ?? [])
            {
                RewriteParameter(parameter);
            }
        }

        private void RewriteParameter(IOpenApiParameter? parameter)
        {
            if (parameter is not OpenApiParameter openApiParameter || !visited.Add(openApiParameter))
            {
                return;
            }

            openApiParameter.Schema = Rewrite(openApiParameter.Schema);
            RewriteContent(openApiParameter.Content);
        }

        private void RewriteResponse(IOpenApiResponse? response)
        {
            if (response is not OpenApiResponse openApiResponse || !visited.Add(openApiResponse))
            {
                return;
            }

            RewriteContent(openApiResponse.Content);
            RewriteHeaders(openApiResponse.Headers);
        }

        private void RewriteHeaders(IDictionary<string, IOpenApiHeader>? headers)
        {
            foreach (var header in headers?.Values ?? [])
            {
                if (header is not OpenApiHeader openApiHeader || !visited.Add(openApiHeader))
                {
                    continue;
                }

                openApiHeader.Schema = Rewrite(openApiHeader.Schema);
                RewriteContent(openApiHeader.Content);
            }
        }

        private void RewriteContent(IDictionary<string, OpenApiMediaType>? content)
        {
            foreach (var mediaType in content?.Values ?? [])
            {
                if (mediaType is null || !visited.Add(mediaType))
                {
                    continue;
                }

                mediaType.Schema = Rewrite(mediaType.Schema);

                foreach (var encoding in mediaType.Encoding?.Values ?? [])
                {
                    RewriteHeaders(encoding?.Headers);
                }
            }
        }

        private IOpenApiSchema? Rewrite(IOpenApiSchema? schema)
        {
            switch (schema)
            {
                case OpenApiSchemaReference reference:
                {
                    return RewriteReference(reference);
                }
                case OpenApiSchema openApiSchema:
                {
                    RewriteChildren(openApiSchema);
                    return openApiSchema;
                }
                default:
                {
                    return schema;
                }
            }
        }

        private OpenApiSchemaReference RewriteReference(OpenApiSchemaReference reference)
        {
            var id = reference.Reference?.Id;
            if (string.IsNullOrEmpty(id) || !renames.TryGetValue(id, out var newId))
            {
                return reference;
            }

            return new OpenApiSchemaReference(newId, document)
            {
                Description = reference.Description
            };
        }

        private void RewriteChildren(OpenApiSchema schema)
        {
            if (!visited.Add(schema))
            {
                return;
            }

            schema.Items = Rewrite(schema.Items);
            schema.Not = Rewrite(schema.Not);
            schema.AdditionalProperties = Rewrite(schema.AdditionalProperties);

            RewriteSchemaList(schema.AllOf);
            RewriteSchemaList(schema.AnyOf);
            RewriteSchemaList(schema.OneOf);

            RewriteSchemaMap(schema.Properties);
            RewriteSchemaMap(schema.PatternProperties);
            RewriteSchemaMap(schema.Definitions);

            if (schema.Discriminator?.Mapping is not { Count: > 0 } mapping)
            {
                return;
            }

            foreach (var key in mapping.Keys.ToList())
            {
                mapping[key] = RewriteReference(mapping[key]);
            }
        }

        private void RewriteSchemaList(IList<IOpenApiSchema>? schemas)
        {
            if (schemas is null)
            {
                return;
            }

            for (var i = 0; i < schemas.Count; i++)
            {
                schemas[i] = Rewrite(schemas[i])!;
            }
        }

        private void RewriteSchemaMap(IDictionary<string, IOpenApiSchema>? schemas)
        {
            if (schemas is null)
            {
                return;
            }

            foreach (var key in schemas.Keys.ToList())
            {
                schemas[key] = Rewrite(schemas[key])!;
            }
        }
    }
}
