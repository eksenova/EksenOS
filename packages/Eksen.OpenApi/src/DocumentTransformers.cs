using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;

namespace Eksen.OpenApi;

public sealed class EksenOpenApiDocumentInfo
{
    public required string Title { get; init; }

    public string Version { get; init; } = "1.0";

    public string? Description { get; init; }

    public string? ContactName { get; init; }

    public string? ContactUrl { get; init; }

    public string? ContactEmail { get; init; }

    public IReadOnlyList<string> Servers { get; init; } = [];
}

internal sealed class DocumentInfoTransformer(
    Func<OpenApiDocumentTransformerContext, HttpContext?, EksenOpenApiDocumentInfo> resolve
) : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        var httpContext = context.ApplicationServices.GetService<IHttpContextAccessor>()?.HttpContext;
        var info = resolve(context, httpContext);
        document.Info = new OpenApiInfo
        {
            Title = info.Title,
            Version = info.Version,
            Description = info.Description
        };

        if (info.ContactName != null || info.ContactUrl != null || info.ContactEmail != null)
        {
            document.Info.Contact = new OpenApiContact
            {
                Name = info.ContactName,
                Url = info.ContactUrl == null ? null : new Uri(info.ContactUrl),
                Email = info.ContactEmail
            };
        }

        if (info.Servers.Count > 0)
        {
            document.Servers = info.Servers.Select(url => new OpenApiServer { Url = url }).ToList();
        }

        return Task.CompletedTask;
    }
}

internal sealed class ObsoleteOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var obsolete = context.Description.ActionDescriptor.EndpointMetadata.OfType<ObsoleteAttribute>().FirstOrDefault();
        if (obsolete == null)
        {
            return Task.CompletedTask;
        }

        operation.Deprecated = true;
        if (!string.IsNullOrWhiteSpace(obsolete.Message))
        {
            operation.Description = string.IsNullOrWhiteSpace(operation.Description)
                ? "**Deprecated**: " + obsolete.Message
                : operation.Description + Environment.NewLine + "**Deprecated**: " + obsolete.Message;
        }

        return Task.CompletedTask;
    }
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class StreamedUploadAttribute : Attribute
{
    public string FileFieldName { get; init; } = "file";

    public bool AcceptsContentRange { get; init; }

    public bool AcceptsContentDisposition { get; init; }

    public string? Description { get; init; }

    public string? ContentRangeDescription { get; init; }

    public string? ContentDispositionDescription { get; init; }
}

internal sealed class StreamedUploadOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        var attribute = context.Description.ActionDescriptor.EndpointMetadata.OfType<StreamedUploadAttribute>().FirstOrDefault();
        if (attribute == null)
        {
            return Task.CompletedTask;
        }

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Description = attribute.Description
                          ?? "The file is sent in the '" + attribute.FileFieldName + "' field of a multipart/form-data request or as an application/octet-stream body.",
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["multipart/form-data"] = new()
                {
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Object,
                        Required = new HashSet<string> { attribute.FileFieldName },
                        Properties = new Dictionary<string, IOpenApiSchema> { [attribute.FileFieldName] = Binary() }
                    }
                },
                ["application/octet-stream"] = new() { Schema = Binary() }
            }
        };

        operation.Parameters ??= [];
        if (attribute.AcceptsContentRange)
        {
            operation.Parameters.Add(Header("Content-Range", attribute.ContentRangeDescription ?? "Range of the uploaded chunk: bytes <first>-<last>/<total>."));
        }

        if (attribute.AcceptsContentDisposition)
        {
            operation.Parameters.Add(Header("Content-Disposition", attribute.ContentDispositionDescription ?? "File name of an application/octet-stream body: attachment; filename=\"archive.zip\"."));
        }

        return Task.CompletedTask;
    }

    private static OpenApiSchema Binary()
    {
        return new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" };
    }

    private static OpenApiParameter Header(string name, string description)
    {
        return new OpenApiParameter
        {
            Name = name,
            In = ParameterLocation.Header,
            Required = false,
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        };
    }
}

public static class EksenOpenApiDocumentExtensions
{
    public static OpenApiOptions WithEksenDocumentInfo(this OpenApiOptions options, EksenOpenApiDocumentInfo info)
    {
        return options.WithEksenDocumentInfo((_, _) => info);
    }

    public static OpenApiOptions WithEksenDocumentInfo(
        this OpenApiOptions options,
        Func<OpenApiDocumentTransformerContext, HttpContext?, EksenOpenApiDocumentInfo> resolve)
    {
        options.AddDocumentTransformer(new DocumentInfoTransformer(resolve));
        return options;
    }
}
