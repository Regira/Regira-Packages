using Regira.Security.Authentication.Jwt.Models;
using System.Security.Claims;

namespace Regira.Security.Authentication.Jwt.Abstraction;

public interface IRefreshTokenService
{
    /// <summary>
    /// Begins a refresh-token family: mints an access token and the refresh token that will renew it, with the family's
    /// absolute lifetime counted from now. Call it only on a sign-in that proved the user's credential (a password, an
    /// external provider), never to renew a session: a renewal goes through <see cref="Refresh"/> or <see cref="Renew"/>,
    /// which keep the family and its absolute expiry.
    /// </summary>
    Task<TokenPair> Issue(string userId, IEnumerable<Claim> claims, string? audience = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Exchanges a refresh token for a new pair, or returns null when it is unknown, expired, revoked, or the user is
    /// no longer valid.
    /// <para>
    /// ⚠️ <c>claimsResolver</c> re-reads the user's claims from the source of truth, given their id. It is a required
    /// parameter rather than something stored precisely because it must not be skippable: replaying the claims captured
    /// at sign-in means a role removed an hour ago is still in force, and a disabled account keeps working until its
    /// refresh token expires. Returning null refuses the refresh — the user is gone, locked out or disabled — and
    /// revokes the rest of the chain with it.
    /// </para>
    /// </summary>
    Task<TokenPair?> Refresh(string refreshToken, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mints a new access token from an access token rather than the refresh token (<c>POST auth/refresh</c>), while the
    /// family it names is live: the family's newest refresh token is active (not revoked, not expired, within the
    /// family's absolute lifetime) and belongs to <paramref name="userId"/>. The family id is the access token's
    /// <see cref="Services.RefreshTokenService.FamilyClaimType"/> claim. Returns a pair without a refresh token, whose
    /// access token expires no later than that refresh token; nothing is extended. Null refuses the renewal.
    /// <para>
    /// <paramref name="claimsResolver"/> re-reads the user's claims, as for <see cref="Refresh"/>; returning null refuses
    /// the renewal and revokes the family, as a refresh does.
    /// </para>
    /// <para>
    /// ⚠️ An implementation of the app's own puts the family id into every access token its <see cref="Issue"/> and
    /// <see cref="Refresh"/> mint, as that claim, or this renewal refuses them. Not implemented: null, so every
    /// renewal through <c>POST auth/refresh</c> is refused.
    /// </para>
    /// </summary>
    Task<TokenPair?> Renew(string familyId, string userId, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken cancellationToken = default)
        => Task.FromResult<TokenPair?>(null);

    /// <summary>Revokes one refresh token and the rest of its chain. Use for an explicit sign-out.</summary>
    Task Revoke(string refreshToken, CancellationToken cancellationToken = default);

    /// <summary>Revokes every refresh token a user holds — password change, disabled account, "sign out everywhere".</summary>
    Task RevokeAllForUser(string userId, CancellationToken cancellationToken = default);
}
