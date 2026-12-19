# Regira Security — JWT Authentication

Self-issued JWT bearer tokens and their refresh tokens, from `Regira.Security.Authentication`. For tokens issued by an external identity provider, see [External Identity Providers](external-auth.md).

---

## JWT Authentication

### JwtTokenOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Secret` | `string` | *(required)* | HMAC signing key, ASCII characters only — `HS256` needs ≥ 32 bytes, `HS384` ≥ 48, the `HS512` default ≥ 64. Both enforced at registration |
| `Algorithm` | `string?` | `null` | Signing algorithm as a JWA id; HS512 when unset (applied as `SecurityAlgorithms.HmacSha512Signature`, the XML-dsig URI spelling) |
| `ValidateSecretLength` | `bool` | `true` | Whether registration rejects a `Secret` too short for `Algorithm` |
| `AuthenticationScheme` | `string` | `"Bearer"` | Name of the JwtBearer scheme |
| `Authority` | `string?` | `null` | Token issuer, written into each token and checked on the way in. Optional |
| `Audience` | `string?` | `null` | Single audience. Unset, no audience is checked; a blank value (an empty configuration entry) throws at registration unless `Audiences` names one |
| `Audiences` | `ICollection<string>?` | `null` | Multiple audiences; replaces `Audience` when it names at least one, so an empty list leaves `Audience` in force. A list holding only blank entries without `Audience` throws at registration |
| `LifeSpan` | `int` | `7200` | Token lifetime in seconds: the session length a sign-in gives. Registration refuses 0 or below; the scheme refuses a token without an `exp` and one past it |
| `IncludeIssuedDate` | `bool` | `true` | Include an `iat` claim in created tokens |
| `NameClaimType` | `string` | `"name"` | Claim used as user name |
| `RoleClaimType` | `string` | `"role"` | Claim used as role |
| `UseJwtClaimTypes` | `bool` | `true` | Configure the token handlers' claim-type maps to the short JWT spellings (`sub`, `name`, `email`) instead of the WS-2008 URIs |

The signing key is the secret's ASCII bytes, where every other character becomes `?`. A secret holding a character
outside ASCII would sign with less than it appears to hold, and one made only of such characters would be a key anyone
can guess from its length, so `AddJwtAuthentication` throws `InvalidOperationException` for it, whatever
`ValidateSecretLength` says. Use an ASCII secret, such as the Base64 of 64 random bytes.

### ITokenHelper

<!-- no-compile -->
```csharp
string      Create(IEnumerable<Claim> claims, string? audience = null, int? lifeSpan = null); // seconds; null: LifeSpan; 0 or below throws
Task<bool>  Validate(string token);
```

### DI registration

```csharp
var services = new ServiceCollection();
IConfiguration configuration = new ConfigurationManager();

services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o));
// Registers ITokenHelper as transient and configures the JwtBearer scheme.

// or explicitly
services.AddJwtAuthentication(options =>
{
    options.Secret    = configuration["Authentication:Jwt:Secret"]!;
    options.Authority = configuration["Authentication:Jwt:Authority"];
    options.Audience  = configuration["Authentication:Jwt:Audience"];
    options.LifeSpan  = 3600;
});
```

`Authority` is optional for these self-issued tokens: it is written into each token as its issuer and checked when a
token comes in. Left unset, tokens carry no issuer and none is checked.

Give each application its own `Secret`. With neither `Authority` nor an audience set, the secret alone tells this
application's tokens from another's, so a token that another application signed with the same secret is accepted here.
Set `Authority` to any string of the application's own (a URL is customary; nothing is fetched from it) and `Audience`
to the client application's name, and a token from another application is refused even where a secret is shared.
Setting `Authority` on a running application refuses the tokens issued before it, which carry no issuer, so its users
sign in again.

### ClaimsPrincipal extensions

Namespace `Regira.Security.Authentication.Jwt.Extensions` — historical; these apply to every scheme.

<!-- no-compile -->
```csharp
string? userId = User.FindUserId();             // NameIdentifier / sub
string? name   = User.FindUserName();           // Identity.Name, then Name / name
string? email  = User.FindEmail();              // Email / email
IReadOnlyList<string> roles = User.FindRoles(); // every role, across all three spellings
bool canRead   = User.HasScope("api.read");     // splits the space-delimited scp / scope value
```

`FindRoles()` and `HasScope()` exist because the naive read is wrong. Roles reach a principal as `role`, `roles`
(Entra app roles) or the `ClaimTypes.Role` URI (API key, ASP.NET Identity), so reading one spelling answers empty
for the schemes using another. Scopes arrive as one space-delimited string rather than one claim each, so
`User.HasClaim("scp", "api.read")` is `false` against a token that plainly grants it.

### Claim normalization

`ClaimsNormalizer.Normalize(claims, authenticationType)` returns an identity carrying the canonical `sub` / `name`
/ `email` / `role` spellings (`RegiraClaimTypes`) alongside whatever the provider emitted. It is **additive** —
every source claim survives and a canonical copy is added only when missing, so Entra's `roles` keeps working for
anyone reading it directly while `[Authorize(Roles = …)]`, `User.IsInRole` and `RequireClaim("role", …)` all start
agreeing.

Source claim types per canonical claim are configurable via `ClaimNormalizationOptions`; the defaults cover `oid`,
`preferred_username`, `upn`, `unique_name`, `roles` and the `ClaimTypes` URIs. Note that **`oid`, not `sub`, is the
stable user id on an Entra token** — Entra's `sub` is pairwise per application.

### Configuration sections

`AuthenticationSections` holds the `Authentication:` root paths — `Jwt`, `Bearer`, `ApiKeys`, `Cookie`, `Oidc`,
`EntraId`:

```csharp
var services = new ServiceCollection();
IConfiguration configuration = new ConfigurationManager();

services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o));
```

---

## Refresh Tokens (self-issued JWT)

Opt-in, chained off `AddJwtAuthentication`. Closes the gap a SPA on the JWT scheme hits: a 2-hour access token with no
way to renew it.

```csharp
var services = new ServiceCollection();
IConfiguration configuration = new ConfigurationManager();

services.AddJwtAuthentication(o => configuration.GetSection("Authentication:Jwt").Bind(o))
        .AddRefreshTokens();                      // in-memory store — development only
```

Nothing changes for a host that does not call it: `POST auth` returns the same body it always did (the `refreshToken`
and `expiresAt` fields are *absent*, not null) and `POST auth/refresh-token` answers `404`.

### auth/refresh vs auth/refresh-token

| Endpoint | Anon | Needs | Use |
|---|:---:|---|---|
| `POST auth/refresh` | | a **still-valid** bearer token | Pick up role changes mid-session, while the sign-in's refresh token is active |
| `POST auth/refresh-token` | ✅ | the refresh token | Renew **after** the access token expired |

`auth/refresh` cannot help at the one moment renewal matters — once the access token has expired it answers `401`.
`auth/refresh-token` is anonymous by necessity, because the refresh token *is* the credential; rate-limit it.

With refresh tokens registered, `auth/refresh` renews within the sign-in's refresh-token family. Every access token
issued with a refresh token carries its family in the `sid` claim, which replaces a `sid` claim of the application's
own. The renewal answers a new access token and its `expiresAt`, without a refresh token, while the family's newest
refresh token is active, and it extends nothing: the access token expires no later than that refresh token, so
`expiresAt` can come sooner than `JwtTokenOptions.LifeSpan`, and a client reads it rather than assuming a fixed lifetime.
`auth/refresh` answers `401`:

- once the family is revoked: a replayed refresh token, `Revoke` at sign-out, a password change or reset, or a user who
  is gone, blocked or refused by the sign-in options (which ends the family on either route);
- once the family's newest refresh token has expired: `RefreshTokenOptions.LifeSpan` (14 days by default) after the
  last rotation, or, with `Rotate = false`, when the one refresh token ends; and at `AbsoluteLifeSpan` at the latest;
- for an access token that carries no family, whatever minted it.

So a client that renews only through `auth/refresh` and never rotates its refresh token is signed out when that refresh
token's `LifeSpan` ends, 14 days after sign-in by default. For longer sessions, raise `LifeSpan` or have the client
rotate at `auth/refresh-token`. A family begins only at a sign-in that checked the user's credential, and rotation keeps
it and its absolute expiry. An access token lives for `JwtTokenOptions.LifeSpan`, or until its family's
expiry when that comes first. Without refresh tokens, `auth/refresh` renews a still-valid token for as long as its holder keeps calling
it.

### RefreshTokenOptions

| Property | Type | Default | Description |
|---|---|---|---|
| `LifeSpan` | `int` (s) | 14 days | One token's validity |
| `AbsoluteLifeSpan` | `int` (s) | 90 days | Ceiling on the whole rotation chain |
| `Rotate` | `bool` | `true` | Issue a new token on every use, revoking the presented one |
| `RevokeFamilyOnReuse` | `bool` | `true` | End the chain when an already-rotated token is presented again |
| `TokenByteLength` | `int` | `32` | Entropy of the generated token |
| `HashStoredTokens` | `bool` | `true` | Persist a hash rather than the token |

### Security model

- **Opaque and random**, not a JWT — no claims to go stale, nothing readable by its holder.
- **Rotated** on every use, so a captured token is good for one call at most.
- **A replayed token ends the whole chain.** A rotated token should never appear twice, so a second presentation means
  two parties hold it and the server cannot tell which is asking. This also kills the attacker's freshly-minted token.
- **Claims are re-read on every refresh**, through a resolver you supply. It is a required parameter of
  `IRefreshTokenService.Refresh` so it cannot be skipped — replaying sign-in claims would keep a removed role in force
  and a disabled account working. Returning null refuses the refresh and revokes the chain.
- **A family begins only at a sign-in.** Rotation and `auth/refresh` keep it and extend nothing, so
  **`AbsoluteLifeSpan` caps the chain** and every access token issued from it; without it a frequently-used token never
  expires. `auth/refresh` renews only while the family's newest refresh token is active, so revoking the family, or
  leaving its refresh token unused past `LifeSpan`, ends it for the family's access tokens too.
- **Stored hashed** (unsalted SHA-256) so a leaked store yields nothing usable. Unsalted is deliberate — the store is
  looked up by the hash, and a 256-bit random token has no guessable input for a slow KDF to protect. That reasoning
  does not transfer to passwords; use `IHasher` there.

### The in-memory store is development-only

`AddRefreshTokens()` falls back to `InMemoryRefreshTokenStore` when no store is registered. It loses every session on
restart and is per-process, so behind a load balancer a refresh lands on an instance that has never heard of the token
and users are signed out at random. Neither shows up on one developer machine.

Implement `IRefreshTokenStore` over your own `DbContext` — six methods, of which `TryRevoke` and `Store` need care —
and register it first:

<!-- no-compile -->
```csharp
services.AddJwtAuthentication(…)
        .AddRefreshTokenStore<MyEfRefreshTokenStore>()
        .AddRefreshTokens();
```

`RevokeFamily` must reach already-revoked tokens as well as active ones: it ends a chain, and a replayed token is by
definition one that was already revoked.

`Store` must have written the record when it returns: call `SaveChangesAsync` inside it, not in a later unit of work.
The service stores a successor before it claims the rotation, so that a concurrent refresh's `RevokeFamily` reaches it.
The token being rotated is still live at that moment, so `Store` only inserts: no rule of one live token per family
(a unique index on `FamilyId` throws at every refresh), and no revoking of the family's other tokens (the refresh then
reads as a replay).

`FindNewestUnrevokedInFamily` returns the family's newest token that is not revoked, or null. Read the family's
unrevoked rows and take the newest in memory: a family holds one or two of them, and SQLite cannot order by a
`DateTimeOffset` column, so `OrderByDescending(t => t.CreatedAt)` in the query throws there and every `auth/refresh`
answers `500`. The form below works on every provider:

```csharp
using Microsoft.EntityFrameworkCore;
using Regira.Security.Authentication.Jwt.Models;
using System.Threading;

public static class RefreshTokenQueries
{
    // in a store: FindNewestUnrevokedInFamily(familyId, ct) => db.RefreshTokens.NewestUnrevokedInFamily(familyId, ct)
    public static async Task<RefreshTokenRecord?> NewestUnrevokedInFamily(this IQueryable<RefreshTokenRecord> tokens,
        string familyId, CancellationToken cancellationToken = default)
        => (await tokens.Where(t => t.FamilyId == familyId && t.RevokedAt == null).ToListAsync(cancellationToken))
            .MaxBy(t => t.CreatedAt);
}
```

The newest, because during a rotation the successor is stored before the presented token is revoked, and a successor
whose rotation failed can stay unrevoked. `auth/refresh` renews only while that token is active. The method has a
default that answers null, so a store that leaves it out refuses every `auth/refresh` with `401`, and logs a warning
naming the method once, while `auth/refresh-token` keeps working: deploy the method together with the package upgrade.
A refused renewal is logged at Debug.

`TryRevoke` **must be atomic** — it is a test-and-set, revoking only if the token is not already revoked and
returning whether this caller did it. Two concurrent refreshes of one token would otherwise both succeed and split
the family into two live chains with no replay detected. Implement it as a conditional write: `ExecuteUpdate`
filtered on `RevokedAt == null` with a row-count check, or `UPDATE … WHERE TokenKey = @k AND RevokedAt IS NULL`.

The password change and reset of `PasswordControllerBase` call `RevokeAllForUser`. Call it yourself when an account is
disabled, and on a password change of your own.

---

## Overview

1. [Index](../README.md) — Overview, projects, and choosing a scheme
1. [Encryption & Hashing](cryptography.md) — Symmetric encryption, PBKDF2 and BCrypt password hashing
1. **[JWT Authentication](jwt.md)** — Self-issued bearer tokens, claims, and refresh tokens
1. [API Key Authentication](api-keys.md) — Key-based auth for machine callers
1. [External Identity Providers](external-auth.md) — Validating external bearer tokens; OpenID Connect sign-in
1. [Cookie Authentication](cookies.md) — Cookie-backed sessions
1. [Composing Multiple Schemes](schemes.md) — Running several schemes side by side
1. [Pre-built Auth Controllers](controllers.md) — Account, password and user endpoints
1. [Practical Examples](examples.md) — Complete implementation examples

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
