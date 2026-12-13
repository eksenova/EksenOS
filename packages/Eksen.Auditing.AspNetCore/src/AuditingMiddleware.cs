using System.Diagnostics;
using Eksen.Auditing.Entities;
using Eksen.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Eksen.Auditing.AspNetCore;

public sealed class AuditingMiddleware(
    RequestDelegate next,
    IOptions<EksenAuditingOptions> options)
{
    public async Task InvokeAsync(
        HttpContext httpContext,
        IAuditLogManager auditLogManager,
        IAuthContext authContext)
    {
        if (!options.Value.IsEnabled)
        {
            await next(httpContext);
            return;
        }

        using var scope = auditLogManager.BeginScope();
        var stopwatch = Stopwatch.StartNew();

        PopulateHttpRequestInfo(httpContext, scope);

        if (options.Value.LogHttpRequestPayload)
        {
            await CaptureRequestPayloadAsync(httpContext, scope);
        }

        try
        {
            await next(httpContext);

            stopwatch.Stop();
            scope.AuditLog.SetDuration(stopwatch.Elapsed);
            scope.AuditLog.HttpRequest?.SetStatusCode(httpContext.Response.StatusCode);
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            scope.AuditLog.SetDuration(stopwatch.Elapsed);
            scope.AuditLog.SetException(ex.Message);
            scope.AuditLog.HttpRequest?.SetStatusCode(httpContext.Response.StatusCode);
            throw;
        }
        finally
        {
            if (scope.AuditLog.ExceptionMessage != null || httpContext.Response.StatusCode >= 400)
            {
                scope.AuditLog.EntityChanges.Clear();
            }

            PopulateActor(httpContext, authContext, scope);
            PopulateRequestParameters(httpContext, scope);
            await auditLogManager.SaveAsync(httpContext.RequestAborted);
        }
    }

    private static readonly HashSet<string> IgnoredRouteKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "controller",
        "action",
        "area",
        "page",
        "handler"
    };

    private static void PopulateActor(HttpContext httpContext, IAuthContext authContext, IAuditLogScope scope)
    {
        var principal = httpContext.User;
        var userName = principal.Identity?.IsAuthenticated == true
            ? principal.FindFirst("name")?.Value ?? principal.Identity?.Name ?? authContext.User?.EmailAddress?.Value
            : null;
        var clientId = principal.FindFirst("client_id")?.Value ?? principal.FindFirst("azp")?.Value;
        var tenantName = authContext.Tenant?.TenantName.Value;
        scope.AuditLog.SetActor(userName, tenantName, clientId, authContext.IsImpersonating);
    }

    private static void PopulateRequestParameters(HttpContext httpContext, IAuditLogScope scope)
    {
        var route = httpContext.Request.RouteValues
            .Where(pair => !IgnoredRouteKeys.Contains(pair.Key) && pair.Value != null)
            .ToDictionary(pair => pair.Key, pair => pair.Value!.ToString() ?? string.Empty, StringComparer.Ordinal);
        var query = httpContext.Request.Query
            .ToDictionary(pair => pair.Key, pair => pair.Value.ToString(), StringComparer.Ordinal);
        scope.AuditLog.SetRequestParameters(
            route.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(route),
            query.Count == 0 ? null : System.Text.Json.JsonSerializer.Serialize(query));
    }

    private static void PopulateHttpRequestInfo(HttpContext httpContext, IAuditLogScope scope)
    {
        var request = httpContext.Request;
        var connection = httpContext.Connection;

        var sourceIpAddress = connection.RemoteIpAddress?.ToString();
        var sourcePort = connection.RemotePort;

        scope.AuditLog.SetSourceIpAddress(sourceIpAddress);
        scope.AuditLog.SetSourcePort(sourcePort > 0
            ? sourcePort
            : null);
        scope.AuditLog.SetCorrelationId(ResolveCorrelationId(httpContext));

        var httpRequest = new AuditLogHttpRequest(
            scope.AuditLog.Id,
            request.Method,
            request.Host.ToString(),
            request.Path.ToString(),
            request.QueryString.HasValue
                ? request.QueryString.ToString()
                : null,
            request.Scheme,
            request.Protocol,
            request.Headers.UserAgent.ToString(),
            request.ContentType);

        scope.AuditLog.SetHttpRequest(httpRequest);
    }

    /// <summary>
    /// The W3C trace id of the request span, so an audit row can be looked up in the trace backend; the request's
    /// <see cref="HttpContext.TraceIdentifier"/> when there is no W3C activity.
    /// </summary>
    internal static string ResolveCorrelationId(HttpContext httpContext)
    {
        var activity = Activity.Current;
        return activity is { IdFormat: ActivityIdFormat.W3C } && activity.TraceId != default
            ? activity.TraceId.ToHexString()
            : httpContext.TraceIdentifier;
    }

    private static async Task CaptureRequestPayloadAsync(HttpContext httpContext, IAuditLogScope scope)
    {
        var request = httpContext.Request;

        if (request.ContentLength is null or 0)
        {
            return;
        }

        if (scope.AuditLog.HttpRequest == null)
        {
            return;
        }

        request.EnableBuffering();

        using var reader = new StreamReader(request.Body, leaveOpen: true);
        var body = await reader.ReadToEndAsync();
        request.Body.Position = 0;

        var payload = new AuditLogHttpRequestPayload(
            scope.AuditLog.HttpRequest.Id,
            body,
            request.ContentType,
            request.ContentLength);

        scope.AuditLog.HttpRequest.SetPayload(payload);
    }
}