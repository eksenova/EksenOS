using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Eksen.Identity.Tenants;
using Eksen.Identity.Users;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Eksen.OpenIddict;

internal static class AuthorizeEndpoint<TUser, TTenant>
    where TUser : class, IEksenUser<TTenant>
    where TTenant : class, IEksenTenant
{
    public static async Task<IResult> HandleAsync(HttpContext httpContext)
    {
        var request = httpContext.GetOpenIddictServerRequest()
                      ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        var services = httpContext.RequestServices;
        var options = services.GetRequiredService<IOptions<EksenOpenIddictOptions>>().Value;

        var session = await httpContext.AuthenticateAsync(EksenOpenIddictDefaults.LoginScheme);
        var subject = session.Succeeded ? session.Principal?.FindFirst(Claims.Subject)?.Value : null;
        var forceLogin = request.HasPromptValue(PromptValues.Login);

        if (subject == null || forceLogin)
        {
            if (request.HasPromptValue(PromptValues.None))
            {
                return TokenResponses.Forbid(Errors.LoginRequired, "The user is not signed in.");
            }

            if (forceLogin)
            {
                await httpContext.SignOutAsync(EksenOpenIddictDefaults.LoginScheme);
            }

            return Results.Redirect(LoginRedirect.Build(httpContext.Request.PathBase, options, request));
        }

        var userManager = services.GetRequiredService<UserManager<TUser>>();
        var user = await userManager.FindByIdAsync(subject);
        if (user == null || !await LoginSessionStamp.MatchesAsync(services, userManager, user, session.Principal!))
        {
            await httpContext.SignOutAsync(EksenOpenIddictDefaults.LoginScheme);
            return Results.Redirect(LoginRedirect.Build(httpContext.Request.PathBase, options, request));
        }

        var principal = await services.GetRequiredService<IEksenPrincipalFactory<TUser>>()
            .CreateAsync(user, request.GetScopes());

        var status = await services.GetRequiredService<IAccountStatusValidator>()
            .ValidateAsync(principal, httpContext.RequestAborted);
        if (!status.IsAllowed)
        {
            await httpContext.SignOutAsync(EksenOpenIddictDefaults.LoginScheme);
            return TokenResponses.Forbid(
                Errors.AccessDenied,
                TokenResponses.Describe(services, (Eksen.ErrorHandling.IErrorData?)status.Error ?? OpenIddictErrors.AccountCannotSignIn.Raise()));
        }

        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
}

internal static class LoginRedirect
{
    public static string Build(PathString pathBase, EksenOpenIddictOptions options, OpenIddictRequest request)
    {
        var parameters = request.GetParameters()
            .Where(parameter => parameter.Key != Parameters.Prompt || !string.Equals((string?)parameter.Value, PromptValues.Login, StringComparison.Ordinal))
            .Select(parameter => new KeyValuePair<string, string?>(parameter.Key, (string?)parameter.Value));
        var returnUrl = pathBase.Add(options.AuthorizationEndpoint) + QueryString.Create(parameters).ToUriComponent();
        return pathBase.Add(options.Login.Path) + QueryString.Create("returnUrl", returnUrl).ToUriComponent();
    }

    public static bool IsAllowed(string? returnUrl, PathString pathBase, EksenOpenIddictOptions options)
    {
        if (string.IsNullOrEmpty(returnUrl)
            || !returnUrl.StartsWith('/')
            || returnUrl.StartsWith("//", StringComparison.Ordinal)
            || returnUrl.Contains('\\'))
        {
            return false;
        }

        var authorizePath = pathBase.Add(options.AuthorizationEndpoint).Value!;
        var path = returnUrl.Split('?', 2)[0];
        return string.Equals(path, authorizePath, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class LoginEndpoint<TUser, TTenant>
    where TUser : class, IEksenUser<TTenant>
    where TTenant : class, IEksenTenant
{
    public static IResult Show(HttpContext httpContext)
    {
        var options = httpContext.RequestServices.GetRequiredService<IOptions<EksenOpenIddictOptions>>().Value;
        var returnUrl = httpContext.Request.Query["returnUrl"].ToString();
        if (!LoginRedirect.IsAllowed(returnUrl, httpContext.Request.PathBase, options))
        {
            return Results.BadRequest();
        }

        return LoginPage.Render(httpContext, options, returnUrl, email: null, error: null);
    }

    public static async Task<IResult> SubmitAsync(HttpContext httpContext)
    {
        var services = httpContext.RequestServices;
        var options = services.GetRequiredService<IOptions<EksenOpenIddictOptions>>().Value;
        var texts = options.Login.TextsFor(CultureInfo.CurrentUICulture);
        var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted);
        var returnUrl = form["returnUrl"].ToString();
        var email = form["email"].ToString().Trim();
        var password = form["password"].ToString();

        if (!LoginRedirect.IsAllowed(returnUrl, httpContext.Request.PathBase, options))
        {
            return Results.BadRequest();
        }

        try
        {
            await services.GetRequiredService<IAntiforgery>().ValidateRequestAsync(httpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return LoginPage.Render(httpContext, options, returnUrl, email, texts.ExpiredForm, StatusCodes.Status400BadRequest);
        }

        var userManager = services.GetRequiredService<UserManager<TUser>>();
        var user = string.IsNullOrWhiteSpace(email) ? null : await userManager.FindByEmailAsync(email);
        if (user == null)
        {
            return LoginPage.Render(httpContext, options, returnUrl, email, texts.InvalidCredentials, StatusCodes.Status401Unauthorized);
        }

        var check = await services.GetRequiredService<SignInManager<TUser>>()
            .CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            return LoginPage.Render(
                httpContext,
                options,
                returnUrl,
                email,
                check.IsLockedOut ? texts.LockedOut : texts.InvalidCredentials,
                StatusCodes.Status401Unauthorized);
        }

        var candidate = await services.GetRequiredService<IEksenPrincipalFactory<TUser>>().CreateAsync(user, []);
        var status = await services.GetRequiredService<IAccountStatusValidator>().ValidateAsync(candidate, httpContext.RequestAborted);
        if (!status.IsAllowed)
        {
            var message = status.Error == null ? texts.AccountCannotSignIn : TokenResponses.Describe(services, status.Error);
            return LoginPage.Render(httpContext, options, returnUrl, email, message, StatusCodes.Status403Forbidden);
        }

        var identity = new ClaimsIdentity(EksenOpenIddictDefaults.LoginScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, user.Id.Value.ToString()));
        var stamp = await LoginSessionStamp.ReadAsync(services, userManager, user);
        if (stamp != null)
        {
            identity.AddClaim(new Claim(LoginSessionStamp.ClaimType, stamp));
        }

        await httpContext.SignInAsync(
            EksenOpenIddictDefaults.LoginScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = false });

        return Results.Redirect(returnUrl);
    }
}

internal static class LoginSessionStamp
{
    public const string ClaimType = "eksen_login_stamp";

    public static async Task<string?> ReadAsync<TUser>(IServiceProvider services, UserManager<TUser> userManager, TUser user)
        where TUser : class
    {
        if (userManager.SupportsUserSecurityStamp)
        {
            return await userManager.GetSecurityStampAsync(user);
        }

        if (services.GetService<IUserStore<TUser>>() is not IUserPasswordStore<TUser> passwords)
        {
            return null;
        }

        var hash = await passwords.GetPasswordHashAsync(user, CancellationToken.None);
        return hash == null
            ? null
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(hash)));
    }

    public static async Task<bool> MatchesAsync<TUser>(IServiceProvider services, UserManager<TUser> userManager, TUser user, ClaimsPrincipal session)
        where TUser : class
    {
        var current = await ReadAsync(services, userManager, user);
        return current == null || string.Equals(current, session.FindFirst(ClaimType)?.Value, StringComparison.Ordinal);
    }
}

internal static class LoginPage
{
    public static IResult Render(
        HttpContext httpContext,
        EksenOpenIddictOptions options,
        string returnUrl,
        string? email,
        string? error,
        int statusCode = StatusCodes.Status200OK)
    {
        var login = options.Login;
        var branding = httpContext.RequestServices.GetService<IEksenLoginBrandingProvider>()?.GetBranding(httpContext) ?? login.Branding;
        var texts = login.TextsFor(CultureInfo.CurrentUICulture);
        var tokens = httpContext.RequestServices.GetRequiredService<IAntiforgery>().GetAndStoreTokens(httpContext);
        var html = HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All);
        var title = string.IsNullOrWhiteSpace(branding.ProductName) ? texts.Title : texts.Title + " · " + branding.ProductName;
        var action = httpContext.Request.PathBase.Add(login.Path).Value;

        var builder = new StringBuilder();
        builder.Append("<!doctype html><html lang=\"").Append(html.Encode(texts.Language)).Append("\"><head><meta charset=\"utf-8\">");
        builder.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.Append("<meta name=\"robots\" content=\"noindex\">");
        builder.Append("<title>").Append(html.Encode(title)).Append("</title>");
        if (!string.IsNullOrWhiteSpace(branding.FaviconUrl))
        {
            builder.Append("<link rel=\"icon\" href=\"").Append(html.Encode(branding.FaviconUrl)).Append("\">");
        }

        builder.Append("<style>").Append(Css(branding.AccentColor)).Append("</style></head><body><main>");
        if (!string.IsNullOrWhiteSpace(branding.LogoUrl))
        {
            builder.Append("<img class=\"logo\" src=\"").Append(html.Encode(branding.LogoUrl)).Append("\" alt=\"")
                .Append(html.Encode(branding.ProductName ?? string.Empty)).Append("\">");
        }
        else if (!string.IsNullOrWhiteSpace(branding.ProductName))
        {
            builder.Append("<p class=\"product\">").Append(html.Encode(branding.ProductName)).Append("</p>");
        }

        builder.Append("<h1>").Append(html.Encode(texts.Heading)).Append("</h1>");
        if (!string.IsNullOrWhiteSpace(error))
        {
            builder.Append("<p class=\"error\" role=\"alert\" data-testid=\"login-error\">").Append(html.Encode(error)).Append("</p>");
        }

        builder.Append("<form method=\"post\" action=\"").Append(html.Encode(action ?? string.Empty)).Append("\">");
        builder.Append("<input type=\"hidden\" name=\"").Append(html.Encode(tokens.FormFieldName)).Append("\" value=\"")
            .Append(html.Encode(tokens.RequestToken ?? string.Empty)).Append("\">");
        builder.Append("<input type=\"hidden\" name=\"returnUrl\" value=\"").Append(html.Encode(returnUrl)).Append("\">");
        builder.Append("<label for=\"email\">").Append(html.Encode(texts.Email)).Append("</label>");
        builder.Append("<input id=\"email\" name=\"email\" type=\"email\" autocomplete=\"username\" required autofocus value=\"")
            .Append(html.Encode(email ?? string.Empty)).Append("\">");
        builder.Append("<label for=\"password\">").Append(html.Encode(texts.Password)).Append("</label>");
        builder.Append("<input id=\"password\" name=\"password\" type=\"password\" autocomplete=\"current-password\" required>");
        builder.Append("<button type=\"submit\">").Append(html.Encode(texts.Submit)).Append("</button>");
        builder.Append("</form></main></body></html>");

        httpContext.Response.Headers.CacheControl = "no-store";
        httpContext.Response.Headers["X-Frame-Options"] = "DENY";
        return Results.Content(builder.ToString(), "text/html; charset=utf-8", Encoding.UTF8, statusCode);
    }

    private static string Css(string accent)
    {
        var safeAccent = System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9a-fA-F]{3,8}$") ? accent : "#1f3f73";
        return "*{box-sizing:border-box}"
               + "body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#f4f5f7;color:#1c1f24;"
               + "font:15px/1.5 system-ui,-apple-system,'Segoe UI',Roboto,sans-serif}"
               + "main{width:100%;max-width:360px;margin:16px;padding:28px 24px;background:#fff;border:1px solid #d9dce1;border-radius:4px}"
               + ".logo{display:block;max-height:36px;max-width:180px;margin-bottom:20px}"
               + ".product{margin:0 0 20px;font-weight:600}"
               + "h1{margin:0 0 20px;font-size:19px;font-weight:600}"
               + "label{display:block;margin:14px 0 6px;font-size:13px;font-weight:600}"
               + "input[type=email],input[type=password]{width:100%;height:36px;padding:0 10px;border:1px solid #b9bec7;border-radius:3px;font:inherit}"
               + "input:focus{outline:2px solid " + safeAccent + ";outline-offset:1px;border-color:" + safeAccent + "}"
               + "button{width:100%;height:38px;margin-top:22px;border:0;border-radius:3px;background:" + safeAccent + ";color:#fff;font:inherit;font-weight:600;cursor:pointer}"
               + ".error{margin:0 0 4px;padding:8px 10px;border:1px solid #e0b4b4;background:#fdf3f3;color:#8a1f1f;border-radius:3px;font-size:14px}"
               + "@media (prefers-color-scheme:dark){body{background:#15171a;color:#e6e8eb}main{background:#1d2024;border-color:#33373d}"
               + "input[type=email],input[type=password]{background:#15171a;color:#e6e8eb;border-color:#454a52}"
               + ".error{background:#3a1d1d;border-color:#6b2f2f;color:#f3c4c4}}";
    }
}

internal static class EndSessionEndpoint
{
    public static async Task<IResult> HandleAsync(HttpContext httpContext)
    {
        var sessions = httpContext.RequestServices.GetService<Eksen.OpenIddict.Sessions.IUserSessionManager>();
        if (sessions != null)
        {
            var authentication = await httpContext.AuthenticateAsync(global::OpenIddict.Validation.AspNetCore.OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            var sessionId = Eksen.OpenIddict.Sessions.IUserSessionManager.FindSessionId(authentication.Principal);
            if (sessionId != null)
            {
                await sessions.EndAsync(sessionId, Eksen.OpenIddict.Sessions.SessionEndReason.Logout, httpContext.RequestAborted);
            }
        }

        await httpContext.SignOutAsync(EksenOpenIddictDefaults.LoginScheme);
        return Results.SignOut(authenticationSchemes: [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    }
}
