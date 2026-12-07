using OpenIddict.Abstractions;

namespace Eksen.OpenIddict;

public interface IUserTokenRevoker
{
    Task<long> RevokeRefreshTokensAsync(string subject, CancellationToken cancellationToken = default);

    Task<long> RevokeRefreshTokensAsync(IEnumerable<string> subjects, CancellationToken cancellationToken = default);
}

internal sealed class UserTokenRevoker(IOpenIddictTokenManager tokenManager) : IUserTokenRevoker
{
    public Task<long> RevokeRefreshTokensAsync(string subject, CancellationToken cancellationToken = default)
    {
        return tokenManager.RevokeAsync(
            subject,
            client: null,
            status: null,
            type: OpenIddictConstants.TokenTypeIdentifiers.RefreshToken,
            cancellationToken).AsTask();
    }

    public async Task<long> RevokeRefreshTokensAsync(IEnumerable<string> subjects, CancellationToken cancellationToken = default)
    {
        var revoked = 0L;
        foreach (var subject in subjects.Distinct(StringComparer.Ordinal))
        {
            revoked += await RevokeRefreshTokensAsync(subject, cancellationToken);
        }

        return revoked;
    }
}
