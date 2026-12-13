using Eksen.ErrorHandling;

namespace Eksen.OpenIddict;

public static class OpenIddictErrors
{
    public const string Category = "Eksen.OpenIddict";

    public static readonly ErrorDescriptor InvalidCredentials = new(ErrorType.Authorization, Category);

    public static readonly ErrorDescriptor AccountLockedOut = new(ErrorType.Authorization, Category);

    public static readonly ErrorDescriptor RefreshTokenInvalid = new(ErrorType.Authorization, Category);

    public static readonly ErrorDescriptor AccountCannotSignIn = new(ErrorType.Authorization, Category);

    public static readonly ErrorDescriptor SessionEnded = new(ErrorType.Authorization, Category);

    internal static readonly IReadOnlyDictionary<string, string> Fallbacks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [InvalidCredentials.Code] = "The e-mail address or password is incorrect.",
        [AccountLockedOut.Code] = "The account is temporarily locked.",
        [RefreshTokenInvalid.Code] = "The refresh token is no longer valid.",
        [AccountCannotSignIn.Code] = "The account cannot sign in.",
        [SessionEnded.Code] = "The session has ended. Sign in again."
    };
}
