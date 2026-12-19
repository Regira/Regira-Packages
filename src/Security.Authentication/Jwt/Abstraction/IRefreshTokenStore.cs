using Regira.Security.Authentication.Jwt.Models;

namespace Regira.Security.Authentication.Jwt.Abstraction;

/// <summary>
/// Persistence for refresh tokens. Deals in opaque lookup keys — whether a key is the token or a hash of it is
/// <see cref="Services.RefreshTokenService"/>'s decision, not the store's.
/// <para>
/// Refresh tokens are the one part of this scheme that <b>needs server-side state</b>: revocation, rotation and
/// replay detection are all impossible against a stateless token. The shipped
/// <see cref="Services.InMemoryRefreshTokenStore"/> is for development and tests; a real deployment implements this
/// over its own <c>DbContext</c>.
/// </para>
/// </summary>
public interface IRefreshTokenStore
{
    Task<RefreshTokenRecord?> Find(string tokenKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists a new token. The record must be written when this returns, not left to a later unit of work: the
    /// service stores a successor before it claims the rotation with <see cref="TryRevoke"/>, so that a concurrent
    /// caller's <see cref="RevokeFamily"/> reaches it. The token being rotated is still live at that moment, so this only
    /// inserts: no rule of one live token per family, and no revoking of the family's other tokens.
    /// </summary>
    Task Store(RefreshTokenRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes a token <b>only if it is not already revoked</b>, returning whether this caller was the one that did
    /// it. The single point at which a rotation is claimed.
    /// <para>
    /// ⚠️ This must be atomic, and it is the whole reason the method is shaped as a test-and-set rather than a plain
    /// update. Two concurrent refreshes of the same token — a SPA firing two calls after one 401, as much as an
    /// attacker racing the legitimate client — would otherwise both read <c>RevokedAt == null</c>, both succeed, and
    /// split the family into two live chains with no replay detected. Returning <c>false</c> is what lets the service
    /// treat the loser as a replay.
    /// </para>
    /// <para>
    /// Implement it as a conditional write, not a read-then-write: in EF, an
    /// <c>ExecuteUpdate</c> filtered on <c>RevokedAt == null</c> with a row-count check; in SQL,
    /// <c>UPDATE … WHERE TokenKey = @k AND RevokedAt IS NULL</c> and return whether one row changed.
    /// </para>
    /// </summary>
    Task<bool> TryRevoke(string tokenKey, string? replacedByTokenKey, DateTimeOffset revokedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes every token in one rotation chain. The response to a replayed token, so it must reach tokens that are
    /// already revoked as well as active ones — the chain is what is being ended, not one token.
    /// </summary>
    Task RevokeFamily(string familyId, DateTimeOffset revokedAt, CancellationToken cancellationToken = default);

    /// <summary>Revokes every token belonging to a user — a password change, a disabled account, "sign out everywhere".</summary>
    Task RevokeAllForUser(string userId, DateTimeOffset revokedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// The family's newest token that is not revoked (the latest <see cref="RefreshTokenRecord.CreatedAt"/>), or null
    /// when every token of it is. It decides whether the family can still renew an access token
    /// (<see cref="IRefreshTokenService.Renew"/>, behind <c>POST auth/refresh</c>): the service checks that it is active
    /// and belongs to the caller. The newest, because during a rotation the successor is stored before the presented
    /// token is revoked, and a successor whose rotation failed can stay unrevoked. In EF: read the rows with this
    /// <c>FamilyId</c> and <c>RevokedAt == null</c>, and take the one with the latest <c>CreatedAt</c> in memory (a family
    /// holds one or two); SQLite cannot order by a <see cref="DateTimeOffset"/> column, so ordering in the query throws
    /// there.
    /// Not implemented: null, so <c>POST auth/refresh</c> answers <c>401</c> on a host with refresh tokens, and
    /// <c>POST auth/refresh-token</c> is unaffected.
    /// </summary>
    Task<RefreshTokenRecord?> FindNewestUnrevokedInFamily(string familyId, CancellationToken cancellationToken = default)
        => Task.FromResult<RefreshTokenRecord?>(null);
}
