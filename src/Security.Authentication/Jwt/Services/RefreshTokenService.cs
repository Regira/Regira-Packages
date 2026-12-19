using Microsoft.IdentityModel.Tokens;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Models;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;

namespace Regira.Security.Authentication.Jwt.Services;

/// <summary>
/// Rotating refresh tokens with replay detection.
/// <para>
/// The security properties, in the order they matter: a refresh token is <b>opaque and random</b>, so it carries no
/// claims to go stale; it is <b>rotated</b> on every use, so a captured token is good for one call at most; and a
/// rotated token presented <b>twice</b> ends the whole chain, because a token that should have been discarded showing
/// up again means two parties hold it and there is no way to tell which one is asking.
/// </para>
/// </summary>
public class RefreshTokenService(ITokenHelper tokenHelper, IRefreshTokenStore store, JwtTokenOptions jwtOptions, RefreshTokenOptions options) : IRefreshTokenService
{
    /// <summary>
    /// The claim that ties an access token to the refresh-token family it was issued with (<c>sid</c>, the session id),
    /// so <see cref="Renew"/> can renew it only while that family is live.
    /// </summary>
    public const string FamilyClaimType = "sid";

    public async Task<TokenPair> Issue(string userId, IEnumerable<Claim> claims, string? audience = null, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        return await IssuePair(userId, claims, audience, Guid.NewGuid().ToString("N"),
            now.AddSeconds(options.AbsoluteLifeSpan), now, CreateToken(), cancellationToken);
    }

    public async Task<TokenPair?> Refresh(string refreshToken, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var record = await store.Find(ToKey(refreshToken), cancellationToken);
        if (record == null)
        {
            return null;
        }

        if (record.RevokedAt != null)
        {
            // A revoked token that names a successor was *used*, so seeing it again is a replay rather than a stale
            // client. Both holders are indistinguishable from here, so the chain ends.
            if (record.ReplacedByTokenKey != null && options.RevokeFamilyOnReuse)
            {
                await store.RevokeFamily(record.FamilyId, now, cancellationToken);
            }

            return null;
        }

        if (!record.IsActive(now))
        {
            return null;
        }

        // The whole reason a resolver is required: claims come from the user as they are now, not as they were.
        var claims = await claimsResolver(record.UserId);
        if (claims == null)
        {
            // The user is gone, locked out or disabled. Their outstanding tokens should not outlive that.
            await store.RevokeFamily(record.FamilyId, now, cancellationToken);
            return null;
        }

        if (!options.Rotate)
        {
            // the one refresh token ends the session, so no access token it renews outlives it
            var (accessToken, accessTokenExpiresAt) = CreateAccessToken(claims, record.Audience, record.FamilyId, Min(record.ExpiresAt, record.FamilyExpiresAt), now);
            return new TokenPair(accessToken, accessTokenExpiresAt, refreshToken, record.ExpiresAt);
        }

        // Store the successor first, then claim the rotation with the test-and-set: of two concurrent refreshes exactly
        // one claims it, and the loser is indistinguishable from a replay because that is precisely what it looks like
        // from here. The order is what makes the loser's response reach the winner: its family revocation runs after
        // the winner's claim, and so after the winner's successor exists. A successor stored after the claim could miss
        // that revocation and stay live; a plain revoke in place of the test-and-set would let both win and split the
        // family into two live chains. Either defeats the detection this whole design exists for.
        var successor = CreateToken();
        var pair = await IssuePair(record.UserId, claims, record.Audience, record.FamilyId, record.FamilyExpiresAt, now, successor, cancellationToken);
        if (!await store.TryRevoke(ToKey(refreshToken), ToKey(successor), now, cancellationToken))
        {
            if (options.RevokeFamilyOnReuse)
            {
                await store.RevokeFamily(record.FamilyId, now, cancellationToken);
            }
            else
            {
                // Stored but never handed out: it must not stay live.
                await store.TryRevoke(ToKey(successor), null, now, cancellationToken);
            }

            return null;
        }

        return pair;
    }

    public async Task<TokenPair?> Renew(string familyId, string userId, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(familyId))
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        // the newest token decides: an abandoned session ends when its refresh token does, on this route too
        var record = await store.FindNewestUnrevokedInFamily(familyId, cancellationToken);
        if (record == null || record.UserId != userId || !record.IsActive(now))
        {
            return null;
        }

        var claims = await claimsResolver(record.UserId);
        if (claims == null)
        {
            // as a refresh does: the user is gone, locked out or disabled, and the session ends with it
            await store.RevokeFamily(record.FamilyId, now, cancellationToken);
            return null;
        }
        // read again: a family revoked while the claims were resolved renews nothing (a rotation meanwhile leaves a successor)
        if (await store.FindNewestUnrevokedInFamily(familyId, cancellationToken) == null)
        {
            return null;
        }

        var (accessToken, accessTokenExpiresAt) = CreateAccessToken(claims, record.Audience, record.FamilyId, Min(record.ExpiresAt, record.FamilyExpiresAt), now);
        return new TokenPair(accessToken, accessTokenExpiresAt);
    }

    public async Task Revoke(string refreshToken, CancellationToken cancellationToken = default)
    {
        var record = await store.Find(ToKey(refreshToken), cancellationToken);
        if (record != null)
        {
            await store.RevokeFamily(record.FamilyId, DateTimeOffset.UtcNow, cancellationToken);
        }
    }

    public Task RevokeAllForUser(string userId, CancellationToken cancellationToken = default)
        => store.RevokeAllForUser(userId, DateTimeOffset.UtcNow, cancellationToken);

    private async Task<TokenPair> IssuePair(string userId, IEnumerable<Claim> claims, string? audience, string familyId, DateTimeOffset familyExpiresAt, DateTimeOffset now, string refreshToken, CancellationToken cancellationToken)
    {
        // Never past the family's ceiling, or rotation would extend a chain indefinitely.
        var expiresAt = Min(now.AddSeconds(options.LifeSpan), familyExpiresAt);
        // nor the access token past the refresh token it comes with, which is what auth/refresh renews it against
        var (accessToken, accessTokenExpiresAt) = CreateAccessToken(claims, audience, familyId, expiresAt, now);

        await store.Store(new RefreshTokenRecord
        {
            TokenKey = ToKey(refreshToken),
            FamilyId = familyId,
            UserId = userId,
            Audience = audience,
            CreatedAt = now,
            ExpiresAt = expiresAt,
            FamilyExpiresAt = familyExpiresAt
        }, cancellationToken);

        return new TokenPair(accessToken, accessTokenExpiresAt, refreshToken, expiresAt);
    }

    /// <summary>
    /// An access token tied to its family by <see cref="FamilyClaimType"/> (which replaces a claim of that type the
    /// claims carry), whose <c>exp</c> is no later than <paramref name="notAfter"/>: the family's absolute expiry, or
    /// the refresh token's on a renewal. The remaining time is rounded down, with a minimum of one second; the token
    /// lives for <see cref="JwtTokenOptions.LifeSpan"/> or that remaining time, whichever is shorter.
    /// </summary>
    private (string Token, DateTimeOffset ExpiresAt) CreateAccessToken(IEnumerable<Claim> claims, string? audience, string familyId, DateTimeOffset notAfter, DateTimeOffset now)
    {
        var claimList = claims.Where(claim => claim.Type != FamilyClaimType).Append(new Claim(FamilyClaimType, familyId)).ToArray();
        var remaining = (int)Math.Clamp(Math.Floor((notAfter - now).TotalSeconds), 1, int.MaxValue);
        var lifeSpan = jwtOptions.LifeSpan > 0 ? Math.Min(jwtOptions.LifeSpan, remaining) : remaining;
        return (tokenHelper.Create(claimList, audience, lifeSpan), now.AddSeconds(lifeSpan));
    }

    private string CreateToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(options.TokenByteLength));

    /// <summary>
    /// The store's lookup key for a token. Unsalted SHA-256 by design: the store is looked up <em>by</em> this, which a
    /// per-token salt would make impossible, and the token is 256 bits of randomness so there is no guessable input for
    /// a slow KDF to protect. That reasoning does not transfer to passwords.
    /// </summary>
    private string ToKey(string refreshToken)
    {
        if (!options.HashStoredTokens)
        {
            return refreshToken;
        }

        // ToHexString, not ToHexStringLower — the latter is .NET 9+ and this package also targets net8.0.
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken))).ToLowerInvariant();
    }

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left < right ? left : right;
}
