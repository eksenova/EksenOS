using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict;

internal sealed class AccountStatusMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var principal = context.User;
        var isUserToken = principal.Identity?.IsAuthenticated == true
                          && principal.GetClaim(Claims.Subject) is { } subject
                          && subject != principal.GetClaim(Claims.ClientId);

        if (isUserToken)
        {
            var validator = context.RequestServices.GetRequiredService<IAccountStatusValidator>();
            var status = await validator.ValidateAsync(principal, context.RequestAborted);
            if (!status.IsAllowed && status.Error != null)
            {
                throw status.Error;
            }

            var sessions = context.RequestServices.GetService<Eksen.OpenIddict.Sessions.IUserSessionManager>();
            var sessionId = Eksen.OpenIddict.Sessions.IUserSessionManager.FindSessionId(principal);
            if (sessions != null && sessionId != null && !await sessions.IsActiveAsync(sessionId, context.RequestAborted))
            {
                throw OpenIddictErrors.SessionEnded.Raise();
            }
        }

        await next(context);
    }
}

public static class AccountStatusApplicationBuilderExtensions
{
    public static IApplicationBuilder UseEksenAccountStatusValidation(this IApplicationBuilder app)
    {
        return app.UseMiddleware<AccountStatusMiddleware>();
    }
}
