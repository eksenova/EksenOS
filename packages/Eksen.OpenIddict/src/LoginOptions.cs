using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Eksen.OpenIddict;

public static class EksenOpenIddictDefaults
{
    public const string LoginScheme = "Eksen.OpenIddict.Login";
}

public sealed record EksenLoginBranding(string? ProductName, string? LogoUrl, string? FaviconUrl, string AccentColor);

public interface IEksenLoginBrandingProvider
{
    EksenLoginBranding? GetBranding(HttpContext httpContext);
}

public sealed class EksenOpenIddictLoginOptions
{
    public string Path { get; set; } = "/connect/login";

    public string CookieName { get; set; } = ".Eksen.Login";

    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromHours(8);

    public string? ProductName { get; set; }

    public string? LogoUrl { get; set; }

    public string? FaviconUrl { get; set; }

    public string AccentColor { get; set; } = "#1f3f73";

    public string DefaultCulture { get; set; } = "tr";

    public Dictionary<string, EksenLoginTexts> Texts { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tr"] = EksenLoginTexts.Turkish,
        ["en"] = EksenLoginTexts.English
    };

    public EksenLoginBranding Branding
    {
        get { return new EksenLoginBranding(ProductName, LogoUrl, FaviconUrl, AccentColor); }
    }

    public EksenLoginTexts TextsFor(CultureInfo culture)
    {
        if (Texts.TryGetValue(culture.Name, out var exact))
        {
            return exact;
        }

        if (Texts.TryGetValue(culture.TwoLetterISOLanguageName, out var language))
        {
            return language;
        }

        return Texts.TryGetValue(DefaultCulture, out var fallback) ? fallback : EksenLoginTexts.English;
    }
}

public sealed record EksenLoginTexts
{
    public static EksenLoginTexts Turkish { get; } = new()
    {
        Language = "tr",
        Title = "Giriş",
        Heading = "Hesabınıza giriş yapın",
        Email = "E-posta",
        Password = "Parola",
        Submit = "Giriş yap",
        InvalidCredentials = "E-posta ya da parola yanlış.",
        LockedOut = "Çok sayıda hatalı deneme yapıldı. Birkaç dakika sonra yeniden deneyin.",
        AccountCannotSignIn = "Bu hesapla şu anda giriş yapılamıyor.",
        ExpiredForm = "Sayfanın süresi doldu. Bilgilerinizi yeniden girin."
    };

    public static EksenLoginTexts English { get; } = new()
    {
        Language = "en",
        Title = "Sign in",
        Heading = "Sign in to your account",
        Email = "Email",
        Password = "Password",
        Submit = "Sign in",
        InvalidCredentials = "The email or password is incorrect.",
        LockedOut = "Too many failed attempts. Try again in a few minutes.",
        AccountCannotSignIn = "This account cannot sign in right now.",
        ExpiredForm = "This page expired. Enter your details again."
    };

    public required string Language { get; init; }

    public required string Title { get; init; }

    public required string Heading { get; init; }

    public required string Email { get; init; }

    public required string Password { get; init; }

    public required string Submit { get; init; }

    public required string InvalidCredentials { get; init; }

    public required string LockedOut { get; init; }

    public required string AccountCannotSignIn { get; init; }

    public required string ExpiredForm { get; init; }
}
