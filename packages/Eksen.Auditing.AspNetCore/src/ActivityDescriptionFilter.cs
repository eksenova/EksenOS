using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;

namespace Eksen.Auditing.AspNetCore;

public sealed class ActivityDescriptionFilter(
    IAuditLogManager auditLogManager,
    IOptions<JsonOptions> jsonOptions
) : IAsyncActionFilter, IAsyncResultFilter
{
    private const string BodyItemKey = "Eksen.Auditing.ActivityBody";

    private static readonly HashSet<string> MutatingMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Post,
        HttpMethods.Put,
        HttpMethods.Patch,
        HttpMethods.Delete
    };

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var bodyParameter = context.ActionDescriptor.Parameters
            .FirstOrDefault(parameter => parameter.BindingInfo?.BindingSource == BindingSource.Body);
        if (bodyParameter != null && context.ActionArguments.TryGetValue(bodyParameter.Name, out var body))
        {
            context.HttpContext.Items[BodyItemKey] = body;
        }

        await next();
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        TryRecord(context);
        await next();
    }

    private void TryRecord(ResultExecutingContext context)
    {
        var scope = auditLogManager.CurrentScope;
        if (scope == null || context.ActionDescriptor is not ControllerActionDescriptor descriptor)
        {
            return;
        }

        if (descriptor.MethodInfo.GetCustomAttribute<SuppressActivityAttribute>() != null
            || descriptor.ControllerTypeInfo.GetCustomAttribute<SuppressActivityAttribute>() != null)
        {
            return;
        }

        var httpContext = context.HttpContext;
        var method = httpContext.Request.Method;
        var attribute = descriptor.MethodInfo.GetCustomAttribute<ActivityDescriptionAttribute>();
        if (attribute == null && !MutatingMethods.Contains(method))
        {
            return;
        }

        var statusCode = context.Result is IStatusCodeActionResult { StatusCode: { } explicitCode }
            ? explicitCode
            : httpContext.Response.StatusCode;
        if (statusCode is < 200 or >= 300)
        {
            return;
        }

        var activityType = attribute?.ActivityType ?? DefaultActivityType(descriptor, method);
        if (attribute == null)
        {
            scope.AuditLog.SetActivity(activityType, null, Serialize(scope.ActivityParameters.ToDictionary(pair => "Data." + pair.Key, pair => pair.Value)));
            return;
        }

        var sources = new ActivityTemplateSources(
            httpContext.Request.RouteValues.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase),
            httpContext.Request.Query.ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            httpContext.Items.TryGetValue(BodyItemKey, out var body) ? body : null,
            context.Result is ObjectResult objectResult ? objectResult.Value : null,
            scope.ActivityParameters,
            jsonOptions.Value.JsonSerializerOptions);
        var rendered = ActivityTemplateRenderer.Render(attribute.Template, sources);
        scope.AuditLog.SetActivity(activityType, rendered.Description, Serialize(rendered.Parameters));
    }

    private static string DefaultActivityType(ControllerActionDescriptor descriptor, string method)
    {
        var verb = method.ToUpperInvariant() switch
        {
            "POST" => "create",
            "PUT" or "PATCH" => "update",
            "DELETE" => "delete",
            _ => "read"
        };

        return JsonNamingPolicy.SnakeCaseLower.ConvertName(descriptor.ControllerName) + "." + verb;
    }

    private static string? Serialize(IReadOnlyDictionary<string, string> parameters)
    {
        return parameters.Count == 0 ? null : JsonSerializer.Serialize(parameters);
    }
}
