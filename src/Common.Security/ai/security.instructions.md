# Regira Security AI Agent Instructions

> Encryption, password hashing, and authentication for .NET applications — self-issued JWT with refresh tokens,
> API keys, cookie sessions, external-authority bearer (Entra ID / OIDC), and interactive OpenID Connect sign-in.

## Projects

| Project | Package | Purpose |
|---|---|---|
| `Common.Security` | `Regira.Security` | Symmetric encryption and PBKDF2 hashing |
| `Security.Hashing.BCryptNet` | `Regira.Security.Hashing.BCryptNet` | BCrypt password hashing |
| `Security.Authentication` | `Regira.Security.Authentication` | JWT (+ refresh tokens), API keys, cookies, external bearer / Entra ID, OpenID Connect sign-in, scheme selection |
| `Security.Authentication.Web` | `Regira.Security.Authentication.Web` | Pre-built auth controllers |

---

## Installation

```bash
# Core encryption + PBKDF2 hashing
dotnet add package Regira.Security

# BCrypt password hashing (recommended for passwords)
dotnet add package Regira.Security.Hashing.BCryptNet

# JWT + API Key authentication
dotnet add package Regira.Security.Authentication

# Pre-built auth controller bases (AccountControllerBase, UserControllerBase, PasswordControllerBase)
dotnet add package Regira.Security.Authentication.Web
```

---

## Encryption

### `IEncrypter` — `Regira.Security.Abstractions`

<!-- no-compile -->
```csharp
string Encrypt(string plainText, string? key = null);
string Decrypt(string encryptedText, string? key = null);
```

### `SymmetricEncrypter` — obsolete, decrypting only

AES-256 with a key and vector derived from the secret alone, so a value always encrypts to the same ciphertext, and
nothing authenticates it. Keep it only to decrypt what it encrypted, and re-encrypt those values with `AesEncrypter`: it
is removed in v7. Without a secret it uses the built-in key, which is published with the source: `Decrypt` still reads
what that key encrypted, and `Encrypt` with it (no secret, or the published one) throws `InvalidOperationException`. A
`secret` passed to one call is that call's; the instance keeps its own key.

### `AesEncrypter` — AES with random salt

Produces different ciphertext on each call. **Recommended for stored secrets.** The costly step, 500,000 PBKDF2-SHA512
iterations over the secret (`CryptoUtility.DefaultIterations`, about 0.2 s), runs once per secret and key salt, and is
cached for the process; each value then gets a key of its own from its random salt in microseconds. Each process picks
one key salt per secret for what it encrypts, so a process pays the step once for its own values and once for each
earlier process lifetime or other instance whose values it reads: 50 rows one process wrote decrypt in milliseconds,
rows written across 50 restarts cost about 10 s on the first read after the next one; a key salt is cached once a value
with it decrypts, never for a text that failed. Three caches, each bounded and evicting its oldest entry, keep the key
each secret encrypts with (10,000 secrets, a secret in use keeping its place), `aes1:` master keys (10,000) and earlier-format keys by exact stored text
(10,000), about 10 MiB at most; reading earlier values never pushes out the key `Encrypt` uses. The text is `aes1:` and the Base64 of 32 bytes of salt, the cipher (the
value's bytes padded to the next 16) and a 32-byte HMAC-SHA256 tag: size a column for it, a 34-character IBAN taking 157
characters. The tag is checked in constant time before anything is decrypted. Encrypting and decrypting need a secret —
`CryptoOptions.Secret`, read from configuration, or a key passed to the call — and throw `InvalidOperationException`
without one; the built-in key is never used.

What `Decrypt` guarantees for a text a client sends:

- **One exception for every failure:** changed, cut short, another secret, not Base64, too short, or the earlier format
  while it is refused — one `CryptographicException`, one message, no inner exception, in both formats. Not one
  timing: a malformed text is refused at once, an unseen key salt first costs a PBKDF2 derivation.
- **`AcceptLegacyFormat = false`:** only an `aes1:` text whose tag holds decrypts. A key salt the process has not seen
  costs one PBKDF2 derivation (about 0.2 s of CPU) before the text is refused, and is not cached: rate-limit an endpoint
  that decrypts client text, or keep client text away from `Decrypt` (send an id, look up the stored value).
- **`AcceptLegacyFormat = true` (default):** a text without the `aes1:` prefix is the format `Regira.Security` wrote
  before 6.6.0, which has no tag. While the earlier format is accepted, a client that can send texts to `Decrypt` and see whether they decrypt learns something about earlier-format values with every attempt, and with enough attempts may read them or make new ones that decrypt. A changed text costs a PBKDF2 derivation and must decrypt to
  valid text, which slows that down but authenticates nothing. The valid-text check uses the configured `CryptoOptions.Encoding` and runs only for UTF-8 (the default) and ASCII, where a changed text rarely passes it; with any other encoding (UTF-16, Latin1, a code page) an earlier-format value decodes replacing what it cannot read, and nothing but the padding and the derivation's cost stands in the way. An earlier-format value whose bytes are not valid UTF-8 or ASCII, such as one written under another encoding, throws when read in that encoding. Set `false` on every path that decrypts text a client
  sends. An empty or blank text reads as `""` with `true` and throws with `false`.
- **7.0 makes `false` the default.** Before an app takes 7.0, it moves its earlier-format values as below; one that still holds some then
  sets `true` itself.

`AesEncrypter.IsCurrentFormat(text)` tells the formats apart; `Encrypt(Decrypt(value))` moves an earlier value to
`aes1:`, which a version before 6.6.0 cannot read: mind a rollback, or a second application reading the same data. A
value an app without a secret wrote before 6.6.0, with the built-in key, decrypts only with that key passed:
`enc.Encrypt(enc.Decrypt(value, DefaultSecuritySettings.SaltKey))` moves it to the app's secret. A value 6.5.0 wrote
with an empty or blank `Secret` decrypts with that blank key passed to the call (`enc.Decrypt(value, "")`), which reads
the earlier format only. Keep the old values until the moved ones are checked (a new column, or a backup): an
earlier-format value decrypted with the wrong key can, about once in a million, give other text instead of an error.
Try the app's secret first, then the built-in key, and review the rows only the built-in key decrypted
(`docs/cryptography.md` has the loop).

```csharp
using Regira.Security.Encryption; // AesEncrypter
using Regira.Security.Core;       // CryptoOptions

var enc = new AesEncrypter(new CryptoOptions { Secret = Environment.GetEnvironmentVariable("APP_CRYPTO_SECRET")! }); // a random secret of 32+ characters, kept out of the source
string cipher = enc.Encrypt("sensitive value");
string plain  = enc.Decrypt(cipher);
```

**An encrypted column: decrypt one value on demand.** A value converter decrypts the column whenever the entity loads
— through an `Include` on a list that never shows it, into a DTO that drops it — and a read DTO that carries it sends
the plain value to every client that lists the entity. For a value few screens show (a bank account, a national
number), keep the ciphertext in a plain `string` property instead: a prepper encrypts it from a write-only input field
(`NewBankAccount`) and can store a masked copy beside it for the lists (`BE71 •••• 6769`); the read DTOs leave the
ciphertext out; and an endpoint of its own returns the one decrypted value, behind an authorization of its own
(`GET parties/{id}/bank-account`). A value converter stays the shortcut for a column every read needs in plain text.
A column that holds `""` for "no value" (an EF migration's `defaultValue: ""`) reads as `""` while
`AcceptLegacyFormat` is `true`; with `false`, check for it before decrypting.

### `CryptoOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `Secret` | `string?` | `null` | The key `AesEncrypter` derives from; it refuses to encrypt or decrypt without one. Without it, the obsolete `SymmetricEncrypter` and `SimpleHasher` use a built-in key, published with the source |
| `AcceptLegacyFormat` | `bool` | `true` | `AesEncrypter` only: decrypt a text without the `aes1:` prefix, the earlier untagged format, and read an empty text as `""`. Set `false` on every path where `Decrypt` reads client text: while it is `true`, a client that sees which texts decrypt can learn about earlier-format values |
| `AlgorithmType` | `string?` | `"SHA512"` | Hash algorithm — read only by `SymmetricEncrypter`, `SimpleHasher`, and the BCrypt hasher; `AesEncrypter` and the PBKDF2 `Hasher` hard-wire SHA-512 |
| `Iterations` | `int?` | `500000` | PBKDF2 iteration count used by the `Hasher` |
| `Encoding` | `Encoding?` | UTF-8 | Text encoding |

---

## Hashing

### `IHasher` — `Regira.Security.Abstractions`

<!-- no-compile -->
```csharp
using Regira.Security.Abstractions; // IHasher

string Hash(string plainText);
bool   Verify(string plainText, string hashedValue);
```

### `Hasher` — PBKDF2 (in `Regira.Security`)

Per-hash random salt + PBKDF2 digest (500,000 iterations by default, `CryptoUtility.DefaultIterations`, set with
`CryptoOptions.Iterations`; SHA-512, 64-byte output). Constant-time verification.

```csharp
var hasher = new Regira.Security.Hashing.Hasher();
string stored = hasher.Hash("myPassword123");
bool ok       = hasher.Verify("myPassword123", stored);  // true
```

### `BCryptNet.Hasher` — BCrypt (in `Regira.Security.Hashing.BCryptNet`)

Enhanced BCrypt (SHA-384 by default). **Recommended for passwords.**

```csharp
var hasher = new Regira.Security.Hashing.BCryptNet.Hasher();
string stored = hasher.Hash("myPassword123");
bool ok       = hasher.Verify("myPassword123", stored);
```

### `SimpleHasher` — obsolete

A double SHA with a fixed salt, compared in constant time; removed in v7. Use `Hasher` (PBKDF2), or BCrypt for passwords.

---

## Hashing Decision Guide

| Use case | Recommended |
|---|---|
| User passwords | `BCryptNet.Hasher` |
| General data hashing with security | `Hasher` (PBKDF2) |
| Cache keys / non-security checksums | `SHA256.HashData` (.NET) |

---

## Choosing a scheme

`SelfHostingApiWithAuth` is the usual starting point for an authenticated app — the scheme is a registration call
on top of it, so every scheme fits the same scaffold. Pick by what the caller presents:

| The caller is | Register | Read |
|---|---|---|
| A machine or service holding a shared secret | `AddApiKeyAuthentication` | *API Key Authentication* |
| A SPA or mobile client against your own user table | `AddJwtAuthentication` (+ `AddRefreshTokens` for a client that renews with a refresh token; `@regira/modules` does not) | *JWT Authentication*, *Refresh Tokens (self-issued JWT)* |
| A browser session — server-rendered, Blazor Server, same-site SPA | `AddCookieAuthentication` | *Cookie Authentication* |
| Presenting tokens an external authority issued (Entra ID, Auth0, Keycloak, Okta) | `AddBearerAuthentication` / `AddEntraIdBearer` | *External Bearer Authentication (OIDC / Entra ID)* |
| Signing in interactively through a provider | `AddOidcAuthentication` / `AddEntraIdSignIn` | *Interactive Sign-in (OpenID Connect)* |
| More than one of the above | each scheme above, then `AddSchemeSelector` | *Composing multiple schemes — `AddSchemeSelector`* |

Each `Add*` registration is independent, so more than one is normal; `AddSchemeSelector` only decides which
registered scheme authenticates a given request. Claims differ per scheme — read
*⚠️ Claims emitted per scheme — the two spellings* before reading a claim by name.

---

## JWT Authentication

### `JwtTokenOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `Secret` | `string` | *(required)* | HMAC signing key, ASCII characters only — **length must fit the algorithm**: `HS256` ≥ 32 bytes, `HS384` ≥ 48, the `HS512` default ≥ 64. Both enforced at registration |
| `Algorithm` | `string?` | `null` | Signing algorithm as a JWA id; `HS512` when unset |
| `ValidateSecretLength` | `bool` | `true` | Whether registration rejects a `Secret` too short for `Algorithm` |
| `Authority` | `string?` | `null` | Token issuer: written into each token and checked on the way in. Optional — unset, no issuer is written or checked, and the secret alone tells this application's tokens from another's (below) |
| `Audience` | `string?` | `null` | Single audience. Unset, no audience is checked; a blank value (an empty configuration entry) throws at registration unless `Audiences` names one |
| `Audiences` | `ICollection<string>?` | `null` | Multiple audiences; replaces `Audience` when it names at least one, so an empty list leaves `Audience` in force. A list holding only blank entries without `Audience` throws at registration |
| `LifeSpan` | `int` | `7200` | Token lifetime in seconds: the session length a sign-in gives. Registration refuses 0 or below; the scheme refuses a token without an `exp` and one past it |
| `NameClaimType` | `string` | `"name"` | Claim used as user name |
| `RoleClaimType` | `string` | `"role"` | Claim used as role |
| `AuthenticationScheme` | `string` | `"Bearer"` | Scheme name (`JwtBearerDefaults.AuthenticationScheme`) |
| `IncludeIssuedDate` | `bool` | `true` | Writes the issued-at time into each token |
| `UseJwtClaimTypes` | `bool` | `true` | Writes `sub`/`name`/`email` and reads `sub` back as `ClaimTypes.NameIdentifier` (process-wide claim maps) |

A `Secret` shorter than its algorithm allows throws `InvalidOperationException` from
`AddJwtAuthentication`, naming the byte count it got and the one it needs. Set `ValidateSecretLength = false`
only for a scheme that never issues tokens — when validating tokens signed elsewhere, the required key length
is whatever the issuer used, which `Algorithm` does not describe.

A missing or empty `Secret` throws `InvalidOperationException` from `AddJwtAuthentication` ("JwtTokenOptions.Secret
is not set: configure Authentication:Jwt:Secret (user-secrets in Development)."). In Development that means the
user-secrets were not loaded: the project has no `UserSecretsId`, or the assembly was built before
`dotnet user-secrets init` (rebuild; `dotnet run --no-build` keeps the old assembly).

A `Secret` holding a character outside ASCII throws `InvalidOperationException` from `AddJwtAuthentication` as well,
whatever `ValidateSecretLength` says. The signing key is the secret's ASCII bytes, where every other character becomes
`?`: such a secret signs with less than it appears to hold, and one made only of such characters is a key anyone can
guess from its length. Use an ASCII secret, such as the Base64 of 64 random bytes. `AddBearerAuthentication` holds its
`Secret` to the same rule.

**Give each application its own `Secret`.** No issuer is written or checked unless `Authority` is set, and no audience
is checked unless `Audience` (or `Audiences`) is set, so with neither, a token that another application signed with the
same secret is accepted here. Set `Authority` to any string of the application's own (a URL is customary; nothing is
fetched from it) and `Audience` to the SPA's `clientApp`, and a token from another application is refused even where a
secret is shared. Setting `Authority` on a running application refuses the tokens issued before it, which carry no
issuer, so its users sign in again.

### `ITokenHelper` — `Regira.Security.Authentication.Jwt.Abstraction`

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Jwt.Abstraction; // ITokenHelper
using Regira.Security.Authentication.Jwt.Models;      // JwtTokenOptions

string      Create(IEnumerable<Claim> claims, string? audience = null, int? lifeSpan = null); // seconds; null: LifeSpan; 0 or below throws
Task<bool>  Validate(string token);
```

### DI Registration

```csharp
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

> ⚠️ **Emit a plain `"role"` claim — not `ClaimTypes.Role`.** Regira points
> `TokenValidationParameters.RoleClaimType` at `RoleClaimType` (default `"role"`), and `UseJwtClaimTypes`
> (on by default) rebuilds the inbound maps of **both** token handlers so that **only `sub` and `email` are
> renamed** (to `ClaimTypes.NameIdentifier` / `ClaimTypes.Email`). Every other claim — `role`, `name`,
> `given_name`, … — reaches your code under the name the token carries, so read those by their JWT names
> rather than through `ClaimTypes.*`; the `User.Find*()` helpers below accept either spelling. Emit `ClaimTypes.Role` instead — or reset an inbound
> claim-type map yourself — and align `RoleClaimType` to match, because a mismatch never fails a build and has
> **two** symptoms: `[Authorize(Roles=…)]` answers 403, and anything reading the claim by hand (row-security
> filters, `ctx.User.FindFirst("role")`) sees nothing and quietly returns the rows a role-less user may see.
> A 403 is loud; fewer rows with a 200 is not. For tiers, prefer claim **policies** over `[Authorize(Roles=…)]`
> strings — but a policy that pins the type (`RequireClaim("role", …)`) holds only for JWT callers. If API keys
> also reach those endpoints, see *Claims emitted per scheme* below: the two schemes spell the role claim
> differently, and `RequireRole`/`IsInRole` is the one form both resolve.

### `ClaimsPrincipal` Extension Methods — `Regira.Security.Authentication.Jwt.Extensions`

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Jwt.Extensions;

string? userId = User.FindUserId();            // NameIdentifier / sub
string? name   = User.FindUserName();          // Identity.Name, then Name / name
string? email  = User.FindEmail();             // Email / email
IReadOnlyList<string> roles = User.FindRoles(); // every role, across all three spellings
bool canRead   = User.HasScope("api.read");    // splits the space-delimited scp / scope value
```

The namespace is `…Jwt.Extensions` for historical reasons — **these apply to every scheme**, not just JWT.

Two of them exist because the naive read is wrong:

- **`FindRoles()`** — roles reach a principal as `role`, `roles` (Entra app roles) or the `ClaimTypes.Role` URI
  (API key, ASP.NET Identity). Reading one spelling answers empty for the schemes using another.
- **`HasScope(scope)`** — scopes arrive as **one space-delimited string**, not one claim each
  (`"openid profile api.read"`). So `User.HasClaim("scp", "api.read")` is `false` against a token that plainly
  grants it.

---

## API Key Authentication

### `ApiKeyAuthenticationOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `ApiKeyHeaderName` | `string` | `"X-Api-Key"` | Request header name |
| `AuthenticationType` | `string` | `"ApiKey"` | Authentication type string |

### `IApiKeyOwnerService`

<!-- no-compile -->
```csharp
Task<ApiKeyOwner?> FindByOwner(string id);
Task<ApiKeyOwner?> FindByKey(string apiKey);
Task<bool>         Validate(string id, string apiKey);
```

### `ApiKeyOwner` Model

| Property | Type | Description |
|---|---|---|
| `OwnerId` | `string` | Owner identifier |
| `Key` | `string` | API key value |
| `Roles` | `ICollection<string>` | Roles assigned to this key |
| `Claims` | `ICollection<ApiKeyOwner.Claim>` | Extra `(Type, Value)` pairs, emitted verbatim |

### DI Registration

```csharp
// In-memory keys from code
services.AddApiKeyAuthentication()
        .AddInMemoryApiKeyAuthentication(new[]
        {
            // a long random key per client, from a secret store; never a literal in the source
            new ApiKeyOwner { OwnerId = "client-a", Key = Environment.GetEnvironmentVariable("CLIENT_A_API_KEY")!, Roles = ["read"] }
        });

// From appsettings.json
var keys = configuration.GetSection(AuthenticationSections.ApiKeys).ToApiKeyOwners();
services.AddApiKeyAuthentication()
        .AddInMemoryApiKeyAuthentication(keys);
```

`appsettings.json` shape — an **array**, each entry carrying its own `OwnerId`. `ToApiKeyOwners()` maps one
child section per owner and requires both fields, so a dictionary keyed by owner name (`"client-a": { … }`)
throws `InvalidOperationException: OwnerId is missing` at startup:

```json
"ApiKeys": [
  { "OwnerId": "client-a", "Roles": ["read", "write"] }
]
```

The keys themselves belong in user-secrets or the environment (`Authentication:ApiKeys:0:Key`), not in
`appsettings.json`; configuration merges the entries by index. A key never set throws at startup, naming the path to
set.

An API-key caller is an authenticated principal: a policy or filter that lets 'any signed-in user' read lets the key
read too.

### API keys from your own store

`AddApiKeyAuthentication()` registers no `IApiKeyOwnerService`; the handler resolves whichever is registered, and
`AddInMemoryApiKeyAuthentication` is one. For keys in your database, implement it over your `DbContext` and register
it instead:

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.ApiKey.Abstraction; // IApiKeyOwnerService

services.AddScoped<IApiKeyOwnerService, DbApiKeyOwnerService>();
services.AddApiKeyAuthentication();
```

- The handler calls only `FindByKey`, and `null` gives 401.
- Generate the key on the server from 32 or more random bytes, show it once, and store and look it up by its
  unsalted SHA-256: a key that random needs no salt, and a salted hash cannot be looked up.
- Revoke with a `RevokedAt` that `FindByKey` filters on.
- Do not also call `AddInMemoryApiKeyAuthentication`, since the last registration wins.

### ⚠️ Claims emitted per scheme — the two spellings

The schemes do **not** agree on the role claim type, which decides whether a `RequireClaim` policy holds for
one caller and 403s for the other. A policy that must accept both cannot pin a single type:

| Claim | JWT bearer | API key |
|---|---|---|
| Identity | `ClaimTypes.NameIdentifier` (`sub` is renamed by `UseJwtClaimTypes`) | `ClaimTypes.NameIdentifier` ← `OwnerId` |
| Role | **`"role"`** — the plain JWT name, per `RoleClaimType` above | **`ClaimTypes.Role`** — the long `schemas.microsoft.com/…/role` URI |
| Anything else | the name the token carries | `Claims` entries, verbatim |

`[Authorize(Roles = …)]` works on both (each scheme's `ClaimsIdentity` resolves roles through its own
`RoleClaimType`). A hand-written check does not: `RequireClaim("role", "Administrator")` silently excludes
every API-key caller. For a mixed API, assert over both spellings —
`p.RequireAssertion(c => c.User.IsInRole(role) || c.User.HasClaim("role", role))` — or use `User.IsInRole`,
which each scheme already resolves correctly.

### Claim normalization — `RegiraClaimTypes` / `ClaimsNormalizer`

`Regira.Security.Authentication.Core.Services` (`ClaimsNormalizer`); `RegiraClaimTypes` is in
`Regira.Security.Authentication.Core.Models`. The mechanism that stops the table above growing a row per scheme: a
handler hands its claims to `ClaimsNormalizer.Normalize(...)` and gets an identity carrying the canonical
spellings as well.

<!-- no-compile -->
```csharp
var identity = ClaimsNormalizer.Normalize(claims, authenticationType);   // ClaimNormalizationOptions optional
```

Canonical set — the JWT spellings, so a normalized principal is indistinguishable from a JWT one:
`sub`, `name`, `email`, `role` (`RegiraClaimTypes`).

**Additive, never substitutive.** Every source claim survives and a canonical copy is added only when missing.
Folding Entra's `roles` into `role` and dropping the original would break a consumer reading it directly; adding
a `role` copy cannot break anything except code that counts claims. On a normalized principal all three checks
agree, whichever spelling the provider used:

| Check | Un-normalized | Normalized |
|---|---|---|
| `[Authorize(Roles = …)]` | resolves via the identity's own `RoleClaimType` | ✅ |
| `User.IsInRole(role)` | same | ✅ |
| `RequireClaim("role", …)` | pins one spelling — 403s the other scheme | ✅ |

`ClaimNormalizationOptions` holds the ordered source list per canonical claim (`SubjectClaimTypes`,
`NameClaimTypes`, `EmailClaimTypes`, `RoleClaimTypes`); first non-empty match wins, roles take every match, and
values are de-duplicated. Defaults cover `oid`, `preferred_username`, `upn`, `unique_name`, `roles` and the
`ClaimTypes` URIs.

⚠️ **`oid`, not `sub`, is the stable user id on an Entra token** — Entra's `sub` is pairwise per application, so
two apps see different values for the same person. `SubjectClaimTypes` lists both; key a row on `oid` when the
issuer is Entra.

⚠️ Normalization is **idempotent** and belongs at ticket construction. Running it per-request instead (an
`IClaimsTransformation`) re-reads a cached cookie principal on every request, so it would have to clone and
short-circuit or accumulate duplicate role claims.

### Configuration sections — `AuthenticationSections`

`Regira.Security.Authentication.Core.Models`. Constants for the `Authentication:` root convention: `Root`,
`Jwt`, `RefreshTokens` (nested — `Authentication:Jwt:RefreshTokens`), `Bearer`, `ApiKeys`, `Cookie`, `Oidc`,
`EntraId`.

```csharp
services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o));
```

---

## Refresh Tokens (self-issued JWT)

`Regira.Security.Authentication.Jwt.*`. Opt-in, chained off `AddJwtAuthentication`. Closes the gap an SPA on the JWT
scheme hits: a 2-hour access token with no way to renew it. `@regira/modules` keeps one token and does not call
`auth/refresh-token`; an SPA on it renews through `auth/refresh` while the token is valid. With refresh tokens
registered, that renewal lasts while the sign-in's refresh token is active: it ends `LifeSpan` (14 days by default)
after sign-in for an SPA that never rotates its refresh token, at `AbsoluteLifeSpan` at the latest, and at a replayed
refresh token, a sign-out that revokes it, and a password change or reset.

```csharp
services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o))
        .AddRefreshTokens();                      // in-memory store — development only
```

**Nothing changes for a host that does not call it.** Without an `IRefreshTokenService` registered, `POST auth`
returns the same body it always did (the `refreshToken` and `expiresAt` fields are *absent*, not null) and
`POST auth/refresh-token` answers `404`.

### ⚠️ `auth/refresh` and `auth/refresh-token` are different endpoints

| Endpoint | Anon | Needs | Use |
|---|:---:|---|---|
| `POST auth/refresh` | | a **still-valid** bearer token | Pick up role changes mid-session, while the sign-in's refresh token is active |
| `POST auth/refresh-token` | ✅ | the refresh token | Renew **after** the access token expired |

`auth/refresh` cannot help at the one moment renewal matters: once the access token has expired it answers `401`. A
SPA could only use it by polling ahead of expiry, and a tab left closed past the lifespan loses the session.
`auth/refresh-token` is anonymous by necessity — the refresh token *is* the credential — so **rate-limit it**
(*Pre-built Auth Controllers* → *Rate-limiting the anonymous actions*).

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

### `RefreshTokenOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `LifeSpan` | `int` (s) | 14 days | One token's validity |
| `AbsoluteLifeSpan` | `int` (s) | 90 days | Ceiling on the whole rotation chain |
| `Rotate` | `bool` | `true` | Issue a new token on every use, revoking the presented one |
| `RevokeFamilyOnReuse` | `bool` | `true` | End the chain when an already-rotated token is presented again |
| `TokenByteLength` | `int` | `32` | Entropy of the generated token |
| `HashStoredTokens` | `bool` | `true` | Persist a hash rather than the token |

### The security model, and why each part is there

- **Opaque and random**, not a JWT — so it carries no claims that can go stale, and it cannot be read by its holder.
- **Rotated** on every use: a captured token is good for one call at most.
- **A replayed token ends the whole chain.** A rotated token should never appear twice, so a second presentation means
  two parties hold it and the server cannot tell which one is asking. Revoking the family also kills the *attacker's*
  freshly-minted token, not just the victim's.
- **Claims are re-read on every refresh**, via a resolver you supply. `IRefreshTokenService.Refresh` takes it as a
  required parameter precisely so it cannot be skipped: replaying the claims captured at sign-in keeps a role removed
  an hour ago in force, and a disabled account working, until the refresh token happens to expire. Return null from
  the resolver to refuse — which also revokes the chain.
- **A family begins only at a sign-in, and `AbsoluteLifeSpan` caps the chain.** Rotation and `auth/refresh` keep the
  family and extend nothing. Without the cap a token rotated often enough never expires and a session lives forever.
  `auth/refresh` renews only while the family's newest refresh token is active, so revoking the family, or leaving its
  refresh token unused past `LifeSpan`, ends it for the family's access tokens too.
- **Stored hashed** (unsalted SHA-256), so a leaked store yields nothing usable. Unsalted is deliberate: the store is
  looked up *by* the hash, which a per-token salt would make impossible, and a 256-bit random token has no guessable
  input for a slow KDF to protect. **That reasoning does not transfer to passwords** — use `IHasher` there.

### ⚠️ The in-memory store is development-only

`AddRefreshTokens()` falls back to `InMemoryRefreshTokenStore` when no store is registered. Two properties make it
unusable in production, and neither shows up on one developer machine: it **loses every session on restart**, and it
is **per-process** — so behind a load balancer a refresh lands on an instance that has never heard of the token and
users are signed out at random.

Implement `IRefreshTokenStore` over your own `DbContext` — six methods, of which `TryRevoke` and `Store` need care —
and register it first:

<!-- no-compile -->
```csharp
services.AddJwtAuthentication(…)
        .AddRefreshTokenStore<MyEfRefreshTokenStore>()
        .AddRefreshTokens();
```

`RevokeFamily` must reach tokens that are **already revoked** as well as active ones: it ends a chain, and a replayed
token is by definition one that was already revoked.

`Store` must have **written the record when it returns** — call `SaveChangesAsync` inside it, not in a later unit of
work. The service stores a successor before it claims the rotation, so that a concurrent refresh's `RevokeFamily`
reaches it; a successor still pending in a `DbContext` escapes that revocation and stays live. The token being rotated
is still live at that moment, so `Store` only inserts: no rule of one live token per family (a unique index on
`FamilyId` throws at every refresh), and no revoking of the family's other tokens (the refresh then reads as a replay).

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

### Abstractions

<!-- no-compile -->
```csharp
// IRefreshTokenService
Task<TokenPair>  Issue(string userId, IEnumerable<Claim> claims, string? audience = null, CancellationToken ct = default);
Task<TokenPair?> Refresh(string refreshToken, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken ct = default);
// auth/refresh: a new access token (no refresh token) while the family's newest refresh token is active, expiring
// no later than it; null otherwise, and a null from the resolver also revokes the family. Has a default (null).
// An implementation of your own also puts the family into every access token it mints, as the "sid" claim.
Task<TokenPair?> Renew(string familyId, string userId, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken ct = default);
Task             Revoke(string refreshToken, CancellationToken ct = default);
Task             RevokeAllForUser(string userId, CancellationToken ct = default);

// IRefreshTokenStore
Task<RefreshTokenRecord?> Find(string tokenKey, CancellationToken ct = default);
Task Store(RefreshTokenRecord record, CancellationToken ct = default);
Task<bool> TryRevoke(string tokenKey, string? replacedByTokenKey, DateTimeOffset revokedAt, CancellationToken ct = default);
Task RevokeFamily(string familyId, DateTimeOffset revokedAt, CancellationToken ct = default);
Task RevokeAllForUser(string userId, DateTimeOffset revokedAt, CancellationToken ct = default);
// the family's newest token not revoked, or null; has a default (null), so a store without it refuses auth/refresh (401)
Task<RefreshTokenRecord?> FindNewestUnrevokedInFamily(string familyId, CancellationToken ct = default);
```

⚠️ **`TryRevoke` must be atomic, and it is a test-and-set for that reason.** It revokes only if the token is not
already revoked, and returns whether *this* caller did it. Two concurrent refreshes of one token — a SPA firing two
calls after a single `401` as much as an attacker racing the legitimate client — would otherwise both read
`RevokedAt == null`, both succeed, and split the family into two live chains with no replay detected. Returning
`false` is what lets the service treat the loser as a replay.

Implement it as a **conditional write**, never read-then-write: in EF, `ExecuteUpdate` filtered on
`RevokedAt == null` with a row-count check; in SQL, `UPDATE … WHERE TokenKey = @k AND RevokedAt IS NULL` returning
whether one row changed.

`TokenPair` is `(AccessToken, AccessTokenExpiresAt, RefreshToken?, RefreshTokenExpiresAt?)`. `RefreshTokenRecord`
holds `TokenKey`, `FamilyId`, `UserId`, `Audience`, `CreatedAt`, `ExpiresAt`, `FamilyExpiresAt`, `RevokedAt`,
`ReplacedByTokenKey` — note it does **not** hold the token itself.

`PasswordControllerBase`'s change and reset call `RevokeAllForUser`; call it yourself when an account is disabled, and
on a password change of your own.

---

## External Bearer Authentication (OIDC / Entra ID)

`Regira.Security.Authentication.Jwt.*`. Validating tokens **something else issued**. Use this — not
`AddJwtAuthentication` — whenever the issuer is Entra ID, Auth0, Keycloak, Duende or Okta.

`AddJwtAuthentication` cannot do this at all: it requires a `Secret` and always derives a symmetric key, while an
external authority signs with rotating asymmetric keys published at a JWKS endpoint. `AddBearerAuthentication`
registers **no `ITokenHelper`** — it reads tokens, it does not mint them.

### DI Registration

```csharp
// Any OpenID Connect provider: an authority and an audience is the whole configuration.
services.AddBearerAuthentication(o =>
{
    o.Authority = "https://your-tenant.eu.auth0.com/";
    o.Audience  = "https://api.example.com";
});

// Entra ID, as the values an app registration gives you
services.AddEntraIdBearer(o =>
{
    o.TenantId = configuration["Authentication:EntraId:TenantId"]!;
    o.ClientId = configuration["Authentication:EntraId:ClientId"]!;
});

// or bind Authentication:Bearer / Authentication:EntraId
services.AddBearerAuthentication(configuration);
services.AddEntraIdBearer(configuration);
```

### `BearerValidationOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `AuthenticationScheme` | `string` | `"Bearer"` | |
| `Authority` | `string?` | `null` | Issuer base URL; signing keys discovered and refreshed from it |
| `MetadataAddress` | `string?` | `null` | Overrides the derived metadata URL |
| `Secret` | `string?` | `null` | Shared symmetric key, for an issuer that signs with HMAC. ASCII characters only, or registration throws |
| `Audience` / `Audiences` | | `null` | **Required**, one or the other, unless `AcceptAnyAudience`. `Audiences` wins when it names at least one; an empty list leaves `Audience` in force |
| `AcceptAnyAudience` | `bool` | `false` | ⚠️ Accepts a token issued for any audience. Refused beside `Audience`/`Audiences` |
| `ValidIssuers` | `ICollection<string>?` | `null` | Null ⇒ the discovery document's issuer |
| `RequireHttpsMetadata` | `bool` | `true` | |
| `SaveToken` | `bool` | `false` | Keep the raw token for calling a downstream API |
| `ValidateLifetime` | `bool` | `true` | |
| `ClockSkew` | `TimeSpan` | `Zero` | |
| `NameClaimType` / `RoleClaimType` | `string` | `"name"` / `"role"` | |
| `Claims` | `ClaimNormalizationOptions` | *(defaults)* | |
| `Configure` | `Action<JwtBearerOptions>?` | `null` | Applied before the normalization hook is chained on, so replacing `Events` cannot drop it |

**Exactly one source of signing keys** — either `Authority`/`MetadataAddress` or `Secret`. Both, or neither,
throws at registration naming which.

**An audience is required** — `Audience` or `Audiences`, the value this API's tokens carry in their `aud` claim (the
client id or App ID URI the issuer knows the API by). Without one, registration throws `InvalidOperationException`,
for an `Authority` and a `Secret` issuer alike: an issuer signs tokens for every application it serves, and the audience
is what tells this API's tokens apart. `AcceptAnyAudience = true` is the explicit opt-out, for an API meant to accept a
token issued for any application, or one whose issuer writes no `aud` claim; registration refuses it beside an
audience. The requirement is checked before `Configure` runs, so an audience set only on `TokenValidationParameters`
inside `Configure` does not count: put it in `Audience` or `Audiences`. `AcceptAnyAudience` sets `ValidateAudience` to
`false` before `Configure` runs, so a host that checks the audience itself in `Configure` (an `AudienceValidator`,
audiences per tenant) sets `TokenValidationParameters.ValidateAudience = true` there again, or its check never runs.
`Configure` can still change `TokenValidationParameters`. Parameters replaced wholesale keep the framework's default,
which validates the audience, so they need a `ValidAudience` or `ValidAudiences` of their own, or every token is refused.

### `EntraIdOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `TenantId` | `string` | *(required)* | Directory id, or `organizations` / `common` for multi-tenant |
| `ClientId` | `string` | *(required)* | This API's application id |
| `Instance` | `string` | `https://login.microsoftonline.com` | Sovereign clouds differ |
| `UseV2Endpoint` | `bool` | `true` | |
| `Audiences` | `ICollection<string>?` | `null` | Defaults to **both** `api://{ClientId}` and `{ClientId}`, as does an empty list |
| `AuthenticationScheme` | `string` | `"Bearer"` | |
| `SaveToken` | `bool` | `false` | |
| `Claims` | `ClaimNormalizationOptions` | *(defaults)* | |
| `Configure` | `Action<JwtBearerOptions>?` | `null` | |

Derived: `Authority` = `{Instance}/{TenantId}/v2.0` (no `/v2.0` when `UseV2Endpoint` is false);
`RoleClaimType` = `"roles"`; `ValidIssuers` = both the v2 and v1 spellings for a single tenant.

### ⚠️ Entra gotchas

1. **App roles arrive as `roles`, plural.** `role` singular matches nothing on an Entra token, so
   `[Authorize(Roles = "Admin")]` answers 403 against a token that visibly contains the role. `AddEntraIdBearer`
   sets `RoleClaimType = "roles"` and normalization adds a `role` copy, so both spellings work.
2. **`oid` is the stable user id; `sub` is not.** Entra's `sub` is *pairwise per application* — two apps see
   different values for the same person — so keying rows on `sub` silently fragments a user across apps.
3. **v1 vs v2 issuer.** A registration left at `accessTokenAcceptedVersion: null` issues **v1** tokens whose `iss`
   is `https://sts.windows.net/{tid}/`, not `{Instance}/{tid}/v2.0`. The mismatch surfaces as `IDX10205`, which
   names neither the version nor the setting. Both spellings are accepted for a single tenant, so this only bites
   if the audience form is also wrong.
4. **Multi-tenant has no fixed issuer.** With `organizations` or `common`, every tenant issues under its own id, so
   `ValidIssuers` is left unset and the issuer is validated against the token's own `tid` claim instead. Without
   that check the API accepts tokens from *any* directory — a valid token, just not from a tenant you agreed to
   trust. Signing in is also not authorization: a multi-tenant app must still decide whether a given tenant is
   entitled to anything.
5. **`groups` is object GUIDs, not names**, and above the token-size limit it is replaced entirely by
   `_claim_names`/`_claim_sources` — so a `groups`-based authorization model silently breaks for exactly the users
   who are in the most groups. Resolving it needs a Graph call, which is the case for taking
   `Microsoft.Identity.Web` directly.

### What these presets deliberately do not do

No `Microsoft.Identity.Web`, no MSAL. That covers protecting an API and signing users in, and stops there. It does
**not** cover: the on-behalf-of flow or any downstream call *as the user* (`ITokenAcquisition`), the MSAL token
cache, incremental consent and `MsalUiRequiredException`, Continuous Access Evaluation claims challenges,
managed-identity or certificate client credentials, or B2C / External ID user flows. If the app must call Graph or
another API on the user's behalf, take `Microsoft.Identity.Web` directly.

---

## Cookie Authentication

`Regira.Security.Authentication.Cookie.*`. For server-rendered apps, Blazor Server, and same-site SPAs served by
the API. No extra package — it is in the ASP.NET Core shared framework.

### DI Registration

```csharp
services.AddCookieAuthentication(o =>
{
    o.IsApi = true;                              // 401/403 instead of a 302 to LoginPath
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
});

// or bind Authentication:Cookie
services.AddCookieAuthentication(configuration);
```

### `CookieAuthOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `AuthenticationScheme` | `string` | `"Cookies"` | The framework's own name, so `SignInAsync` without a scheme resolves here |
| `CookieName` | `string` | `".Regira.Auth"` | |
| `IsApi` | `bool` | `false` | Answer `401`/`403` instead of redirecting |
| `ExpireTimeSpan` | `TimeSpan` | 8 h | |
| `SlidingExpiration` | `bool` | `true` | Measured from the last request |
| `LoginPath` / `LogoutPath` / `AccessDeniedPath` | `string` | `/login`, `/logout`, `/forbidden` | Ignored when `IsApi` |
| `ReturnUrlParameter` | `string` | `"returnUrl"` | |
| `SameSite` | `SameSiteMode` | `Lax` | |
| `SecurePolicy` | `CookieSecurePolicy` | `Always` | |
| `Domain` | `string?` | `null` | |
| `Claims` | `ClaimNormalizationOptions` | *(defaults)* | Source claim types folded into the canonical set |
| `Configure` | `Action<CookieAuthenticationOptions>?` | `null` | Applied last, for anything not exposed |

`HttpOnly` is always on and not configurable.

### Signing in and out

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Cookie.Extensions;

await HttpContext.SignInWithClaimsAsync(claims, isPersistent: true);   // normalizes first
await HttpContext.SignOutCookieAsync();
```

`SignInWithClaimsAsync` runs `ClaimsNormalizer` before signing in, so the canonical `sub`/`name`/`email`/`role`
spellings go **into the ticket** — normalization happens once, not per request. `expiresIn` overrides
`ExpireTimeSpan` for one session and only matters when `isPersistent` is set.

Called without a scheme, both helpers use the host's **default sign-in scheme**, which
`AddCookieAuthentication` sets (`DefaultSignInScheme` and `DefaultSignOutScheme`, `??=`, so an explicit choice
still wins). They deliberately never fall back to `DefaultScheme`: with `AddSchemeSelector` registered that is the
policy scheme, which forwards by credential and so cannot sign anyone in.

### ⚠️ Cookie gotchas

1. **`SecurePolicy.Always` means the cookie is never sent over plain HTTP.** The default, and correct — but over
   `http://` the effect is that sign-in *appears* to succeed and every subsequent request is anonymous: the cookie
   is issued, silently never returned, and the endpoint answers `401` as though the credentials were wrong. Serve
   dev over HTTPS, or set `SecurePolicy = SameAsRequest` for local development only.
2. **The cookie is Data Protection-encrypted.** A multi-instance or containerised host needs a **shared, persisted
   key ring** plus `SetApplicationName`, or every restart and every scale-out event invalidates every cookie. The
   symptom is "users get logged out at random" — never an error, and not reproducible on one machine.
3. **A cookie authenticates ambiently, so state-changing endpoints need antiforgery.** A bearer token does not,
   because the caller has to attach it. Moving from JWT to cookies inherits a vulnerability class the JWT scheme
   did not have. In ASP.NET Core: `services.AddAntiforgery(o => o.HeaderName = "X-XSRF-TOKEN")`, controllers
   registered with `AddControllersWithViews()` (the antiforgery filters are view services: with `AddControllers()`
   alone, `[AutoValidateAntiforgeryToken]` throws *No service for type AutoValidateAntiforgeryTokenAuthorizationFilter*),
   and `[AutoValidateAntiforgeryToken]` on the cookie-authenticated controllers, which checks every POST, PUT, PATCH
   and DELETE, the sign-in included. An anonymous `GET` hands the SPA its token,
   `antiforgery.GetAndStoreTokens(HttpContext).RequestToken`, which it sends back in `X-XSRF-TOKEN`. A token is bound
   to the user it was issued to: fetch a new one after sign-in and after sign-out. With `SameSite` `Lax` (the
   default) or `Strict`, current browsers send no cookie with a cross-site write, which stops classic CSRF; a sibling
   subdomain is same-site and still sends it, so keep antiforgery wherever other apps share the site, and always with
   `SameSite = None`. The complete controller: `security.examples` → *The same portal on cookie sessions*.
4. **Set `IsApi` for anything a script calls.** The framework default `302`s to an HTML login page, which `fetch`
   follows transparently — the caller gets `200` and a page of HTML where it expected JSON, and cross-origin it
   surfaces as an opaque CORS error.
5. **A cross-site SPA needs `SameSite = None`**, which browsers accept only together with `Secure` — so it cannot
   work over plain HTTP at all — plus a CORS policy with `AllowCredentials`.
6. **A cookie is a stale snapshot.** Role changes and account disablement do not take effect until it expires; for
   immediate revocation, validate against a security stamp in `Configure`'s `Events.OnValidatePrincipal`.

---

## Interactive Sign-in (OpenID Connect)

`Regira.Security.Authentication.OpenIdConnect.*`. Signing users in through a browser: authorization code + PKCE,
landing in a cookie session. Needs `Microsoft.AspNetCore.Authentication.OpenIdConnect` (already referenced).

This is always a **pair** of schemes — the OIDC handler runs the challenge and the code exchange, a cookie holds
the session — and `AddOidcAuthentication` registers both and wires their defaults.

### DI Registration

```csharp
// Entra ID
services.AddEntraIdSignIn(o =>
{
    o.TenantId     = configuration["Authentication:EntraId:TenantId"]!;
    o.ClientId     = configuration["Authentication:EntraId:ClientId"]!;
    o.ClientSecret = configuration["Authentication:EntraId:ClientSecret"]!;
});

// Any OpenID Connect provider
services.AddOidcAuthentication(o =>
{
    o.Authority    = "https://your-tenant.eu.auth0.com/";
    o.ClientId     = "…";
    o.ClientSecret = "…";
});
```

### Scheme pairing — what `AddOidcAuthentication` sets

| Default | Scheme | Why |
|---|---|---|
| `DefaultScheme` / `DefaultAuthenticateScheme` / `DefaultSignInScheme` | the **cookie** | the session, read on every request |
| `DefaultChallengeScheme` / `DefaultSignOutScheme` | the **OIDC** scheme | starts and ends the flow at the provider |

Getting this backwards is the usual reason a hand-rolled setup fails: an `[Authorize]` endpoint either tries to
validate an id_token it does not have, or redirects to the provider on every single request.

### `OidcAuthOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `AuthenticationScheme` | `string` | `"OpenIdConnect"` | |
| `SignInScheme` | `string?` | `null` | Defaults to `Cookie`'s scheme |
| `Authority` / `ClientId` | `string` | *(required)* | |
| `ClientSecret` | `string?` | `null` | Required for the confidential-client code exchange |
| `ResponseType` | `string` | `"code"` | |
| `Scopes` | `ICollection<string>` | `openid profile email` | **Replaces** the handler's defaults |
| `CallbackPath` | `string` | `/signin-oidc` | Must match a registered redirect URI exactly |
| `SignedOutCallbackPath` | `string` | `/signout-callback-oidc` | |
| `SignedOutRedirectUri` | `string?` | `null` | |
| `UsePkce` | `bool` | `true` | |
| `SaveTokens` | `bool` | `false` | Keeps the tokens in the cookie — and enlarges it |
| `GetClaimsFromUserInfoEndpoint` | `bool` | `true` | A lean id_token usually omits `email` |
| `RequireHttpsMetadata` | `bool` | `true` | |
| `NameClaimType` / `RoleClaimType` | `string` | `"name"` / `"role"` | |
| `ValidIssuers` | `ICollection<string>?` | `null` | Null ⇒ the discovery document's issuer |
| `Cookie` | `CookieAuthOptions` | *(defaults)* | The session half. Its `SecurePolicy` is `Always`, so over plain http the session cookie never comes back: *⚠️ Cookie gotchas* 1 |
| `Claims` | `ClaimNormalizationOptions` | *(defaults)* | |
| `Configure` | `Action<OpenIdConnectOptions>?` | `null` | Applied before the normalization hook is chained on |

`EntraIdSignInOptions` is the preset: `TenantId`, `ClientId`, `ClientSecret`, `Instance`, `UseV2Endpoint`,
`Scopes`, `CallbackPath`, `SignedOutCallbackPath`, `SignedOutRedirectUri`, `SaveTokens`, and a
`Configure` reaching the full `OidcAuthOptions`. It derives the authority, sets `RoleClaimType = "roles"`, and
handles single- vs multi-tenant issuer validation.

Claims are normalized in `OnTokenValidated`, **before** the principal is handed to the cookie — so the canonical
spellings are written into the ticket rather than recomputed per request.

### ⚠️ OIDC gotchas

1. **"Correlation failed" behind a reverse proxy.** A proxy that terminates TLS makes the handler build
   `redirect_uri` from the internal, plain-HTTP request. The provider rejects it as unregistered, or accepts it and
   returns the browser to the wrong origin, where the correlation cookie set on the original origin is not sent
   back. Configure `UseForwardedHeaders` **ahead of** the authentication middleware.
2. **Sign-out needs both halves.** `SignOutAsync` on the cookie scheme *and* on the OIDC scheme. Clearing only the
   cookie leaves the provider session intact, so the next challenge signs the user straight back in with no prompt
   and "log out" appears to do nothing.
3. **`CallbackPath` must match a registered redirect URI exactly** — scheme, host and port included.
4. **`SaveTokens = true` is required** for anything that later needs the access or refresh token, and it makes the
   cookie considerably larger. Leave it off unless a downstream call needs it.
5. **A multi-tenant sign-in has the same issuer hole as a multi-tenant API** — see the Entra notes above. It is
   closed automatically, and the check is chained *after* your `Configure` delegate so customization cannot drop it.
6. **An `email` claim is not an identity.** Key a local account or record on the issuer and `sub` (`tid` + `oid` on
   Entra ID), never on the address alone: a provider may send one it has not verified, and Entra ID sends no
   `email_verified` by default (*Sign-up with profile fields*).

**Not covered in-process:** the code exchange itself needs a live provider. The tests cover the challenge boundary
(authorize URL, PKCE, state, correlation cookie) and the option shaping; verify the full round trip against a real
tenant.

---

## Composing multiple schemes — `AddSchemeSelector`

`Regira.Security.Authentication.Core.Extensions`. Registers a policy scheme that forwards each request to the
scheme matching the credential it carries, and makes itself the default authenticate and challenge scheme.

```csharp
services.AddApiKeyAuthentication()
        .AddInMemoryApiKeyAuthentication(configuration.GetSection("Authentication:ApiKeys").ToApiKeyOwners());

services.AddJwtAuthentication(o => configuration.GetSection("Authentication:Jwt").Bind(o))
        .AddSchemeSelector();     // ⚠️ last
```

⚠️ **Call it last.** Every `Add…Authentication` sets its own default scheme, so without the selector the
*registration order* silently decides which handler an unattributed `[Authorize]` uses — and the symptom is a
401 for a caller holding a perfectly good credential of the other kind. `AddSchemeSelector` takes that decision
over, and a rule naming a scheme that is not registered is skipped, so the order stops mattering.

With the selector in place, **no `AddAuthorization` default policy is needed** to name the schemes:
`MapControllers().RequireAuthorization()` authenticates against the selector, which forwards.

### Built-in rules

Evaluated in ascending order, first match wins:

| Order | Forwards to | When |
|---|---|---|
| 20 | the bearer scheme | `Authorization: Bearer …` (scheme token matched case-insensitively) |
| 50 | `ApiKeyDefaults.AuthenticationScheme` | the scheme's `ApiKeyHeaderName` present **and non-empty** |
| 60 | the cookie scheme | the scheme's cookie is present (name read from its registered options) |
| — | `FallbackScheme` | no rule matched |

A **blank** API-key header deliberately does not match: `ApiKeyAuthenticationHandler` answers `NoResult` for a
blank key, so forwarding there would spend the request's one choice of handler and 401 without the bearer scheme
ever being offered.

**A scheme under a non-default name contributes its own rule.** The built-in rules can only name the defaults, so
`AddCookieAuthentication` registers a rule for whatever `AuthenticationScheme` it was given — without which a cookie
issued under a custom name authenticates as nobody, silently. Contributed rules are evaluated after any you added
explicitly and before the built-in ones.

`FallbackScheme` left unset resolves to the lowest-ordered registered rule — the bearer scheme for an API, which
gives an unauthenticated caller a `401` with `WWW-Authenticate: Bearer` rather than a bare `401`.

### `SchemeSelectorOptions`

| Property | Type | Default | Description |
|---|---|---|---|
| `AuthenticationScheme` | `string` | `"Smart"` | Name of the policy scheme |
| `DisplayName` | `string` | *(descriptive)* | Display name of the policy scheme |
| `FallbackScheme` | `string?` | `null` | Scheme for a request carrying no recognised credential |
| `ChallengeScheme` | `string?` | `null` | Scheme that answers a challenge; see below |
| `ForwardChallengeToSignInScheme` | `bool` | `true` | Use a registered OpenID Connect scheme for challenges |
| `Rules` | `IList<SchemeForwardRule>` | `[]` | Extra rules; added before the built-in ones |
| `UseDefaultRules` | `bool` | `true` | Whether to include the bearer, API-key and cookie rules |

Calling `AddSchemeSelector` **twice throws** — a second options instance would leave the expander describing schemes
the selector does not forward to.

### ⚠️ Challenges are not decided by the rules

The forwarding rules key on the credential a request **carries**, and a browser arriving at a guarded page carries
none. Left to the rules, a challenge therefore resolves to the lowest-ordered registered rule — a bearer `401` — which
in an app built around interactive sign-in makes login unreachable while nothing errors.

So the challenge is routed separately:

1. `ChallengeScheme`, if set.
2. Otherwise a registered **OpenID Connect** scheme, when `ForwardChallengeToSignInScheme` is on (the default).
   `AddOidcAuthentication` / `AddEntraIdSignIn` register themselves as that scheme.
3. Otherwise the rules — correct for an API, which wants `401` with `WWW-Authenticate`.

Only the *challenge* is delegated. Authenticate, sign-in and sign-out still route by credential, and **forbid**
deliberately stays with the rules: a forbidden caller is authenticated, so their credential identifies the scheme
that should render the refusal (an access-denied redirect for a cookie session, `403` for a bearer call).

A host serving **both** browsers and API clients should set `ChallengeScheme` deliberately — whichever it names, the
other kind of caller gets the wrong answer to a missing credential. Where the two must differ, name the scheme per
endpoint with `[Authorize(AuthenticationSchemes = …)]`.

Add a rule with `SchemeForwardRules.Bearer(scheme)` / `.ApiKey(scheme)` /
`.Cookie(scheme, cookieName)`, or construct `new SchemeForwardRule(order, scheme, context => …)`. A rule's
predicate decides *which handler gets the chance* — it must not authenticate anything, and a false positive
costs the request its other options.

### ⚠️ OpenAPI: two transformers, whatever the scheme count

```csharp
using Regira.Security.Authentication.Web.OpenApi.Transformers;   // package Regira.Security.Authentication.Web

services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<AuthenticationSchemeDocumentTransformer>();
    options.AddOperationTransformer<SecurityRequirementOperationTransformer>();
});
```

`AuthenticationSchemeDocumentTransformer` declares **every** registered scheme under
`components.securitySchemes`, from a descriptor each `Add…Authentication` contributes at registration — so adding
a scheme needs no transformer change. A descriptor naming a scheme that was never registered is skipped.

`SecurityRequirementOperationTransformer` marks each guarded operation. It is what stops the policy scheme
breaking the document: the selector's scheme authenticates nothing and is declared by nobody, so the transformer
resolves it to the schemes behind it through `IAuthenticationSchemeExpander` (registered by `AddSchemeSelector`)
and emits one requirement per real scheme — OR semantics, the caller needs any one of them.

Cookie has no dedicated OpenAPI security type — it is emitted as an API key with `in: cookie`, which is the
accepted convention.

---

## Add JWT authentication — wiring recipe

Users in the same DB, no roles — the happy path (details in the sections below):

1. `AppUser : IdentityUser`; make the app `DbContext : IdentityDbContext<AppUser>` (users in the same DB).
2. `services.AddIdentityCore<AppUser>().AddEntityFrameworkStores<AppDbContext>().AddSignInManager().AddDefaultTokenProviders();`
3. `services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o));` (`AuthenticationSections`: `using Regira.Security.Authentication.Core.Models;`) — set `Authentication:Jwt:Secret` (**≥ 64 ASCII characters for the HS512 default**, such as the Base64 of 64 random bytes: startup throws for a shorter one, and for a character outside ASCII) and **`Authentication:Jwt:Audience` = the SPA's `clientApp`**. `Authentication:Jwt:Authority` is optional for these self-issued tokens: it is written into each token as its issuer and checked on the way in, and left unset, tokens carry no issuer and none is checked. Give each application a secret of its own, and set `Authority` (any string of the application's own) so a token from another application is refused even where a secret is shared (*JWT Authentication* → `JwtTokenOptions`). Leave `Algorithm` unset (or `"HS512"`). Add `.AddRefreshTokens()` only for a client that calls `auth/refresh-token` (`@regira/modules` does not: it renews through `auth/refresh`), and `.AddSchemeSelector()` last if more than one scheme is registered.
4. Register an `IEmailSender` — the interface is **`Microsoft.AspNetCore.Identity.UI.Services.IEmailSender`** (ASP.NET Core shared framework, no package to add; not a Regira type). Use Regira's `IdentityMailer`, which needs a registered Regira `IMailService` and an `IdentityMailerOptions` (`Regira.Office` → `office.mail.instructions` → *ASP.NET Identity Integration*), or, **in Development only**, a sender that writes the link to the console (`Console.WriteLine`, not `ILogger`: the project template's Serilog File sink would keep every live token on disk under `logs/`): the body carries a live reset or confirmation token, so register it under `builder.Environment.IsDevelopment()` and give every other environment `IdentityMailer`. No `ISerializer` needed.
5. List the SPA's origin for the mailed links: bind `AccountEmailOptions` from `Authentication:AccountEmails`, validated on start, with `AllowedOrigins: [ "https://app.example.com" ]` and the app's `SiteName` — the snippet is in *Mailed links: allowed origins* below. ⚠️ Without an origin, password recovery throws.
6. Subclass the three base controllers with forwarding ctors (below).
7. `app.UseAuthentication()` **before** `app.UseAuthorization()`; `MapControllers().RequireAuthorization()` — the bases carry no `[Authorize]`, and without it `POST users` creates an account for any caller.
8. Seed the first user via `UserManager<AppUser>`, with its password from user-secrets (`Seeding:AdminPassword`), never from an `appsettings*.json` file, and never seed a known password outside Development.
9. **Front-end:** install `authPlugin` after router + axios and pass `clientApp: "<your audience>"` — the SPA's `login()` appends it as `?clientApp=`, so it must equal the API's `Jwt:Audience`. Leave `loginUrl` unset unless the login endpoint isn't `auth`.
10. **Dev cross-origin:** either proxy the SPA's `/api` through Vite (no CORS needed) or point the SPA straight at the API origin and add a CORS policy allowing that origin. The full recipe (proxy config, URL alignment, HTTPS-redirect trap) is in the front-end guide: `regira_modules.vue.entities` → `entities.setup` → *Calling the API in dev* / *The URL contract*.

## Roles end-to-end: Identity → JWT → SPA

<!-- how_to: key=roles-end-to-end aliases=roles,hasrole,role-claims,admin-role -->

The JWT wiring recipe (*Add JWT authentication — wiring recipe*) emits **no role claims** — `AddIdentityCore` alone registers the role-less claims
factory. To carry an Identity role into the token and through every gate:

1. **Store + emit.** Chain `.AddRoles<IdentityRole>()` (before `AddEntityFrameworkStores`, so the role store
   registers) and align the claim spelling with the JWT scheme:

   <!-- no-compile -->
   ```csharp
   // using Regira.Security.Authentication.Core.Models;   ← RegiraClaimTypes
   services.AddIdentityCore<AppUser>(o =>
       {
           // Identity's default RoleClaimType is the ClaimTypes.Role URI. The JWT scheme validates roles
           // against "role" (JwtTokenOptions.RoleClaimType) and runs no claims normalizer — without this
           // line, [Authorize(Roles=…)] answers 403 for every Identity-issued token.
           o.ClaimsIdentity.RoleClaimType = RegiraClaimTypes.Role; // "role"
       })
       .AddRoles<IdentityRole>()
       .AddEntityFrameworkStores<AppDbContext>()
       .AddSignInManager().AddDefaultTokenProviders();
   ```

   Seed roles with `RoleManager<IdentityRole>.CreateAsync(new IdentityRole("Administrator"))` and assign with
   `userManager.AddToRoleAsync(user, "Administrator")`. `"Administrator"` is the role the scaffolded SPA's
   `$isAdmin` checks, exact and case-sensitive.
2. **Token.** Nothing else to do: `AccountControllerBase` mints from the factory's claims, and the outbound
   map renames only `sub`/`name`/`email` — the roles land in the payload under `"role"` (one string, or an
   array for a multi-role user). It leaves out Identity's security stamp (`AspNet.Identity.SecurityStamp`): a
   JWT is readable by whoever holds it, and the stamp is the secret the email and phone token providers derive
   their one-time codes from. A subclass that mints its own claims goes through `CreateSuccessResponse` or
   `TokenClaims(claims)`, which drop it too. With refresh tokens registered, `sid` holds the token's refresh-token
   family and replaces a `sid` claim of your own.
3. **Server-side gates.** `[Authorize(Roles = "Administrator")]` and `User.IsInRole(...)` now work on the local JWT
   scheme. A handler that must also admit API-key callers (`ClaimTypes.Role`) or external bearer tokens
   (`roles`) reads roles with `principal.FindRoles()`, which probes all three spellings.
4. **SPA.** The front-end decodes the **raw** token, so it sees the payload spelling. Use
   `authStore.hasRole("Administrator")` (`regira_modules.vue.auth`) — it probes `role`, `roles` and the
   `ClaimTypes.Role` URI, mirroring `FindRoles()`. ⚠️ `hasPermission(...)` reads a `permissions` claim this
   recipe never mints — it is not a role check.
   Gate the UI on the same roles, or the SPA offers writes the API answers 403 for:
   `regira_modules.vue.entities` → `entities.patterns` → *Permission-gated UI*.
5. **Mid-session role changes** reach the SPA on the next `POST auth/refresh` (still-valid bearer): the token
   is re-minted from a fresh claims-factory run.

### A claim of your own in the token

The token carries what the claims factory emits, so a claim of your own comes from a factory subclass. With roles on,
derive from `UserClaimsPrincipalFactory<TUser, IdentityRole>`: the one-argument `UserClaimsPrincipalFactory<TUser>`
adds no roles, so the token loses them. Without roles, derive from that one-argument base. With refresh tokens
registered, `sid` is reserved: it holds the token's refresh-token family, and a `sid` claim the factory emits is
replaced, so give a session id of your own another claim type.

```csharp
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

public class AppUser : IdentityUser
{
    public int DepartmentId { get; set; }
}

public class AppClaimsPrincipalFactory(UserManager<AppUser> userManager, RoleManager<IdentityRole> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim("department_id", user.DepartmentId.ToString()));
        return identity;
    }
}
```

Register it with `.AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>()` **after** `.AddRoles<IdentityRole>()` in
the step 1 chain: `AddRoles` replaces any claims factory registered before it with the plain role-aware one. The
claim keeps its name in the token, and the SPA reads it with `useAuthStore().getClaimValue("department_id")`
(`string | string[] | undefined`). Like a role, a changed value reaches the SPA on the next refresh. Two claim names fill `authData` directly: `displayName` (or `display_name`) fills `displayName`, the account label, and `culture` (a BCP-47 tag such as `nl-BE`) fills `culture`. Add them here when the SPA shows the name or follows the account's language.

A value of the account's own, like `DepartmentId`, can live on `AppUser`. The domain record the account belongs to
(its party) is linked from the domain instead: `Regira.Entities` → `entities.blueprints` → *Linking a party to a user
account*. The factory looks that link up. It is registered scoped, so it can take the app's `DbContext`
(`db.Set<PartyUser>().Where(x => x.UserId == user.Id).Select(x => (int?)x.PartyId).FirstOrDefaultAsync()`), and it adds
the claim only when a link exists.

## Pre-built Auth Controllers (`Security.Authentication.Web`)

> ⚠️ **Custom JWT over a plain (non-`IdentityUser`) entity forgoes this whole account surface.** The recipe above
> and the controllers below sit on ASP.NET Identity (`IdentityUser` / `UserManager`). Minting tokens for a plain
> entity (an `Employee`-as-user) with `ITokenHelper.Create(claims, audience)` gets you **login only** — not
> `PasswordControllerBase` (change/recover/reset), `AccountControllerBase`, or `UserControllerBase`. Treat auth as a package:
> decide Identity-vs-custom **before** modelling the user, and if custom, implement change/forgot/reset yourself
> (or adopt the Identity-backed controllers wholesale). "Login works" is not "auth is done."

Three abstract base controllers over ASP.NET Core Identity's `UserManager<TUser>` — `Regira.Security.Authentication.Web.Controllers`. Subclass each with a closed `TUser : IdentityUser<string>` (`UserControllerBase` also needs `new()`). `[ApiController]` and the route templates live on the bases and are inherited — **do not add `[ApiController]`/`[Route]` to the subclass**:

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Web.Controllers;

public class AccountController(ITokenHelper tokenHelper, UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory, ILogger<AccountController> logger)
    : AccountControllerBase<AppUser>(tokenHelper, userManager, claimsFactory, logger);

public class PasswordController(UserManager<AppUser> userManager)
    : PasswordControllerBase<AppUser>(userManager);

public class UsersController(UserManager<AppUser> userManager)
    : UserControllerBase<AppUser>(userManager);
```

**Required services:** `AddIdentityCore<TUser>().AddEntityFrameworkStores<…>().AddDefaultTokenProviders()` (`AddDefaultTokenProviders` is mandatory — recover/confirm generate Identity tokens); `AddJwtAuthentication(…)` for `ITokenHelper`; an `IEmailSender` (Regira's `IdentityMailer`); `AccountEmailOptions` listing the origins the mailed links may point at (*Mailed links: allowed origins* below). Token payloads use `System.Text.Json` internally — no serializer registration needed.

**A second credential** (a PIN, a one-time code) goes in your `AccountControllerBase<TUser>` subclass, so it shares
the `auth` route and the response the SPA reads. An action that takes `clientApp` checks `IsAllowedAudience(clientApp)`
before it looks the user up and answers `400` when it is `false`, as `POST auth` does: `CreateSuccessResponse` writes
the audience it is given into the token. Then check `await IsBlocked(user)`, verify the
credential, and count a failure with `await OnPasswordRejected(user)`, the step the password uses, so a lockout policy
of the controller's own covers the credential too. The default step counts every failure, wrong guesses sent at once
included (`AccountSignInService.AccessFailed`, which retries an update the user store refuses for a concurrent one); an
override that counts in a store of its own makes sure its write is not lost the same way, since an uncounted failure
lets parallel guesses through. Once the credential checks,
`await CanSignIn(user)` applies the `SignIn.RequireConfirmed*` options, as `POST auth` does: refuse with
`StatusCode(401, CreateFailedResponse(false) with { IsNotAllowed = true })` when it is `false`. On success,
`await userManager.ResetAccessFailedCountAsync(user)` (`CreateSuccessResponse` does not clear the failed-access count),
then `return Ok(await CreateSuccessResponse((await claimsFactory.CreateAsync(user)).Claims, clientApp, user.Id));` (the
three-argument overload, which also issues a refresh token when they are on); on failure,
`Unauthorized(CreateFailedResponse(false))`, for a blocked account as well, unless the controller's `RevealsLockout` is
`true` (then `CreateFailedResponse(true, await userManager.GetLockoutEndDateAsync(user))`). Allow it only for the roles
that need it, and rate-limit the action. SPA side: `regira_modules.vue.auth` → `auth.instructions` → *A sign-in endpoint
of your own*.

**A renewal of the subclass's own**, an override of `Refresh` included, never calls `CreateSuccessResponse`: that
begins a new refresh-token family on every call. It calls the protected `CreateRenewalResponse()`, which renews the
signed-in caller's token within its family and reads the user through `ResolveUserClaims(userId)` (null for a user
who is gone, blocked or refused by the sign-in options), and answers `Unauthorized(new { isAuthenticated = false })`
when it returns null.

**A host without controllers** maps the same routes as minimal-API endpoints. Each runs the controller's own action, so
the requests, the action's answers, the lockout, the input limits and the revoked refresh tokens are the controllers',
and the tables below hold for both. A body that is no JSON (`400`) or has another content type (`415`) is refused before
the action, with an empty body where a controller sends a `ProblemDetails`; a request without a body answers `400`, where
a controller answers `415`. The required services are the same, less `AddControllers()`; add `AddAuthorization()`, which it registered:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Regira.Security.Authentication.Web.Endpoints;       // MapAccountEndpoints, MapUserEndpoints, AccountEndpoint

public static class AccountRoutes
{
    // services.AddAuthorization(o => o.AddPolicy("Administrators", p => p.RequireRole("Administrator")));
    // Program.cs: app.MapAccounts();
    public static void MapAccounts(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapAccountEndpoints<AppUser>(o =>             // auth, auth/password
        {
            o.RateLimitingPolicy = "account";             // null by default: no limit (Rate-limiting the anonymous actions)
            o.Exclude(AccountEndpoint.PersonalData);      // every endpoint is mapped by default
        });
        api.MapUserEndpoints<AppUser>("Administrators")   // users: the policy POST users requires
            .RequireRateLimiting("account");              // o.RateLimitingPolicy does not cover users/confirm-email
    }
}

public class AppUser : IdentityUser;   // stands for your app's own Identity user — don't declare a second one
```

- **Guarded by themselves:** the endpoints that act on the signed-in user require one without a global requirement: the
  default policy, and the host's fallback policy with it. An `IAuthorizationPolicyProvider` of your own is asked for
  that one on the app's first request, not at startup; while it throws, every request of the app fails, and the next one
  asks again. Its answer is kept for every later request, so it must not depend on the request. The anonymous
  endpoints are those of the controllers.
- **⚠️ Who may create accounts differs from the controller.** `UserControllerBase` lets any signed-in user until
  `CanCreateUser()` is overridden; `MapUserEndpoints` takes the policy as a required argument, and a blank or
  unregistered name throws at startup. `users/confirm-email` stays anonymous. Open sign-up is explicit:
  `api.MapUserEndpoints<AppUser>("Administrators").AllowAnonymous().RequireRateLimiting("account")`. ⚠️
  `AllowAnonymous()` on a parent group (`api` here) opens `POST users` too, whatever the policy: map the account
  endpoints outside such a group.
- **`o.RateLimitingPolicy`** covers sign-in, `refresh-token`, and the change, recovery and reset of a password; it needs
  `AddRateLimiter` and `app.UseRateLimiter()`. It does not cover the anonymous `users/confirm-email` of
  `MapUserEndpoints`: `.RequireRateLimiting("account")` on the returned group, as above, limits that and `POST users`.
  `o.RevealsLockout` is the controller's `RevealsLockout`.
- **An override has no counterpart.** A lockout policy of the app's own (`IsBlocked`, `OnPasswordRejected`) takes the
  controllers; a sign-up that fills columns of its own is an endpoint of the app's own on another route
  (`POST sign-up`), beside `MapUserEndpoints`, which keeps `users/confirm-email`.

**A sign-in endpoint of your own** (a second credential on a minimal-API host) reuses what the controller
decides through `AccountSignInService<TUser>` (`Regira.Security.Authentication.Web.Services`), the class
`AccountControllerBase` delegates to: `IsAllowedAudience(clientApp)` before the user is looked up (answer `400` when it
is `false`), `CanSignIn(user)` after the password check, then `userManager.ResetAccessFailedCountAsync(user)`
(`CreateSuccessResponse` does not clear the failed-access count, so without it separate typos add up to a lockout),
`CreateSuccessResponse(claims, clientApp, user.Id)` for the token after the credential checks (it begins a
refresh-token family when they are on),
`CreateRenewalResponse(User, claimsResolver)` for a renewal from a still-valid bearer token, never
`CreateSuccessResponse`, with a resolver that returns the user's token claims or null for a user who is gone or may not
sign in (null: answer `401`),
`TokenClaims(claims)` and the static
`CreateFailedResponse(isLockedOut, lockedOutEnd)`. Register it with `services.AddScoped<AccountSignInService<AppUser>>()`.
The lockout goes through it as in `POST auth`: for an unknown name, `await VerifyWithoutAccount(password)` and the
`401` `CreateFailedResponse(false)`; for an account `userManager.IsLockedOutAsync` blocks, `await
VerifyWithoutAccount(password, user)` and the `401` `CreateBlockedResponse(await userManager.GetLockoutEndDateAsync(user))`,
which reads as the unknown name's unless the service's `RevealsLockout` is set; for a wrong password, `await
AccessFailed(user)`, which counts wrong guesses sent at once each, and the `401` `CreateFailedResponse(false)`. So every
refusal checks one password and reads alike. A hasher that reads the user gets a stand-in with a random name for an
unknown name; one that throws there is logged once, the check is made with Identity's own `PasswordHasher` and the
host's `PasswordHasherOptions` instead, and the sign-in is refused. That check costs what Identity's hasher costs at
those options, which matches the host's hasher only when the two cost about the same. Two more timing gaps remain: an account
without a password (external sign-in only) answers at once, as Identity checks no hash for it, and an account whose hash
was written with fewer iterations (Identity before .NET 7) answers faster until its next sign-in rehashes it.

**What an endpoint of your own does not get.** The controllers, `MapAccountEndpoints` and `MapUserEndpoints` bring it
themselves. On an endpoint the app writes, the models' `[Required]` and maximum lengths run only with `services.AddValidation()` (.NET 10 and later; on an older target the endpoint validates its input itself), and
the 16 KB body limit only with `.WithMetadata(new RequestSizeLimitAttribute(16 * 1024))` (`Microsoft.AspNetCore.Mvc`)
on the group: without them an anonymous caller decides how much is read and hashed. Attach the rate limit with
`.RequireRateLimiting("account")` (*Rate-limiting the anonymous actions*). After a password change or reset call
`IRefreshTokenService.RevokeAllForUser(user.Id)` when refresh tokens are registered, and log the refusal of a blocked
account.

**An endpoint of your own that mails a token link** — a resend-confirmation action, a sign-up on a minimal-API host, or
an override that does not call the base —
reuses the request and token models in `Regira.Security.Authentication.Web.Models` (`AuthenticateInput`,
`RecoverPasswordInput`, `ResetPasswordInput`, `UserTokenModel`, …) and checks the page with `AccountLinks`, the check
the base actions run:

<!-- no-compile -->
```csharp
// using Regira.Security.Authentication.Web.Controllers;   ← AccountLinks
// using Regira.Security.Authentication.Web.Models;        ← AccountEmailOptions, UserTokenModel
var page = accountEmailOptions.Value.FindAllowedPage(input.SiteUrl);   // IOptions<AccountEmailOptions>; throws when no origin is listed
if (page == null) return Results.BadRequest(AccountLinks.NotAllowed);  // another origin: send nothing
var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(
    JsonSerializer.Serialize(new UserTokenModel { Token = resetToken, Username = user.UserName! })));
await emailSender.SendEmailAsync(user.Email!, subject, $"<a href=\"{page.WithToken(token)}\">Reset your password</a>");
```

Check the page before looking the user up, so the answer reveals no account.

### Authorization: guarded by default

**Rule: every endpoint requires an authenticated user unless it declares `[AllowAnonymous]`.** The controllers carry no `[Authorize]` — the host MUST apply a global requirement when mapping them:

```csharp
app.UseEndpoints(endpoints =>
{
    endpoints.MapControllers().RequireAuthorization(/* optional policy */);
});
```

`[AllowAnonymous]` endpoints (the only public ones): `POST auth`, `POST auth/refresh-token`,
`POST auth/password/recover`, `POST auth/password/reset`, `POST users/confirm-email`.

⚠️ **Without the global requirement every action an app adds to a subclass without an attribute of its own is open
to any caller.** `POST users` asks `CanCreateUser()` first, which by default refuses a caller without a user (`401`)
with the scheme's challenge (`401`) unless the action it reached allows anonymous callers (`[AllowAnonymous]` on the
action, as the self-registration override below is, or on its controller). The routes that act on the signed-in user (`auth/validate`,
`auth/refresh`, `auth/personal-data`, `POST auth/password`) answer `401` themselves for a request without one. The
bases stay without `[Authorize]` on purpose: the attribute would take these routes out of an app's fallback policy and
put them under its default policy, which is the weaker one where the fallback is stricter.

`auth/refresh-token` is public only when refresh tokens are registered — otherwise it answers `404` — and it is the
one that most needs rate-limiting, since the refresh token it accepts is itself the credential.

⚠️ **`POST users` (create user) requires a signed-in caller — any signed-in caller.** It carries no role check, so
in an app with roles every user can create accounts: override the protected `CanCreateUser()`
(`protected override Task<bool> CanCreateUser() => Task.FromResult(User.IsInRole("Administrator"));`, `403` for a
signed-in caller it refuses; `MapUserEndpoints` takes a policy instead), or put `[Authorize(Roles = …)]` on an override of `Create`. It resolves `IEmailSender` (`Microsoft.AspNetCore.Identity.UI.Services`, in the shared framework)
per request, to mail the confirmation link — register one, or the call fails at runtime rather than at startup.
For **self-registration**, override it:

```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;          // IEmailSender
using Microsoft.AspNetCore.Mvc;
using Regira.Security.Authentication.Web.Controllers;
using Regira.Security.Authentication.Web.Models;          // UserInput

public class UsersController : UserControllerBase<AppUser>
{
    // An explicit constructor with a field of its own: a primary-constructor parameter used in the body AND passed
    // to the base is captured twice (warning CS9107), and the base keeps its copy private.
    private readonly UserManager<AppUser> _userManager;

    public UsersController(UserManager<AppUser> userManager) : base(userManager) => _userManager = userManager;

    [AllowAnonymous]
    public override async Task<IActionResult> Create(UserInput model, [FromServices] IEmailSender mailer)
    {
        // The base creates the account before it mails the link, so a failed mail throws past any check on the
        // result. Assign in finally, and only to an account this call created.
        var isNew = await _userManager.FindByNameAsync(model.Username) == null;
        IActionResult? result = null;
        try
        {
            result = await base.Create(model, mailer);
            // a taken name answers as a new one does, so a stranger does not learn the address is registered
            return ModelState.ContainsKey("DuplicateUserName") || ModelState.ContainsKey("DuplicateEmail") ? Ok() : result;
        }
        finally
        {
            if (isNew && (result is null || result is OkResult))
            {
                await EnsureRole(model.Username);
            }
        }
    }

    // adds only what is missing
    private async Task EnsureRole(string username)
    {
        var user = await _userManager.FindByNameAsync(username);   // null: the base refused the input
        if (user != null && !await _userManager.IsInRoleAsync(user, "Customer"))
        {
            await _userManager.AddToRoleAsync(user, "Customer");
        }
    }
}

public class AppUser : IdentityUser;   // stands for your app's own Identity user — don't declare a second one
```

Open sign-up means anyone can create an account. The base's `400` with `DuplicateUserName` for a taken name would
tell any caller that the account exists, so the override answers `200` for it, creating and mailing nothing; a new
name still answers more slowly, since it waits for the mail (*Sign-up with profile fields*). Rate-limit it, and keep
any role/tenant assignment server-side rather than reading it from the payload.

### Sign-up with profile fields

`Create` binds `UserInput` only and saves `new TUser { UserName, Email }`, so on a user type with a required column
that has no default it fails with a database error. A sign-up that takes profile fields gets an action of its own with
its own input: it builds the user with every column filled and saves it through the protected
`Create(TUser user, string password, string? confirmEmailUrl, IEmailSender mailer)` overload, which validates the page,
creates the user and mails the link exactly as `POST users` does. `POST users` stays open to every signed-in user
(⚠️ above); close it with a role-gated override:
`[Authorize(Roles = "Administrator")] public override Task<IActionResult> Create(UserInput model, [FromServices] IEmailSender mailer) => base.Create(model, mailer);`
(the sign-up action calls the overload and keeps working). The SPA posts to `users/sign-up` and lists it in its
`credentialUrls`.

The action answers `200` for an address that already has an account, without creating or mailing anything: its
anonymous caller is anyone, and `Create`'s `400` with `DuplicateUserName` would tell them the address is registered.
The duplicate is found by `CreateAsync` itself, after the password is hashed, where a check with `FindByNameAsync`
first would answer at once. The timing still differs: a new address also gets its confirmation token and waits for the
mail to be sent, so it answers more slowly unless the app's `IEmailSender` queues the mail. Rate-limit the action, as
for `POST auth`.

<!-- no-compile -->
```csharp
public record SignUpInput
{
    [Required, MaxLength(256)] public string Username { get; set; } = null!;
    [Required, MaxLength(1024)] public string Password { get; set; } = null!;
    [MaxLength(2048)] public string? ConfirmEmailUrl { get; set; }
    [Required, MaxLength(100)] public string DisplayName { get; set; } = null!;
}

// in a UsersController whose Create is role-gated (above), with _userManager injected;
// AppUser.DisplayName is a required column without a default
[AllowAnonymous]   // the class carries [EnableRateLimiting("account")] (Rate-limiting the anonymous actions)
[HttpPost("sign-up")]
public async Task<IActionResult> SignUp(SignUpInput input, [FromServices] IEmailSender mailer)
{
    var user = new AppUser { UserName = input.Username, Email = input.Username, DisplayName = input.DisplayName };
    IActionResult? result = null;
    try
    {
        result = await Create(user, input.Password, input.ConfirmEmailUrl, mailer);
        // a taken address answers as a new one does (above); Identity's other refusals, such as a weak password, stay 400
        return ModelState.ContainsKey("DuplicateUserName") || ModelState.ContainsKey("DuplicateEmail") ? Ok() : result;
    }
    finally
    {
        // also when the mail failed: the account exists by then
        if (result is null or OkResult)
        {
            await EnsureRole(user.Id);
        }
    }
}

// adds only what is missing
private async Task EnsureRole(string userId)
{
    var user = await _userManager.FindByIdAsync(userId);
    if (user != null && !await _userManager.IsInRoleAsync(user, "Customer"))
    {
        await _userManager.AddToRoleAsync(user, "Customer");
    }
}
```

Profile data in a row of the app's own, beside the user, is added the same way as the role: after the account exists,
in the guarded `finally`, and only when it is missing.

A domain row that is the account's party is linked as `Regira.Entities` → `entities.blueprints` → *Linking a party to
a user account* describes. ⚠️ Link a new account to an existing record (a customer, an employee, a speaker) only by an
e-mail address the user has confirmed, or by a stored external login. Never link by an unconfirmed e-mail or an OIDC
e-mail claim without `email_verified`, or anyone can take over that record. So not at sign-up, where the address is
not yet confirmed: in a `ConfirmEmail` override (it is `virtual`), once `base.ConfirmEmail` answers `200` and the
user's `EmailConfirmed` is `true` (it answers `200` for an unknown user too), or by the stored login's issuer and `sub`
(`tid` + `oid` on Entra ID, which sends no `email_verified` by default). The override finds the user as the base does,
from the token: `JsonSerializer.Deserialize<UserTokenModel>(model.Token.Base64Decode())?.Username`
(`Regira.Security.Authentication.Web.Models`, `Regira.Utilities`), then `FindByNameAsync`.

### `AccountControllerBase<TUser>` — route `auth`

| Endpoint | Anon | Request | Success | Failure |
|---|:---:|---|---|---|
| `POST auth?clientApp=…` | ✅ | `{ username, password }` | `200 { isAuthenticated, token }` — plus `refreshToken`, `expiresAt` when refresh tokens are registered | `400` for a `clientApp` the API does not accept; `401 { isLockedOut: false }`, a locked-out account included unless the controller reveals lockout (below); `401 { isNotAllowed: true }` for an unconfirmed address or account (below) |
| `POST auth/validate` |  | *(bearer)* | `204` | `401` / `403` (user gone) |
| `POST auth/refresh` |  | *(bearer, **still valid**)* | `200 { isAuthenticated, token }`; with refresh tokens registered, `200 { isAuthenticated, token, expiresAt }` while the family's newest refresh token is active, never a refresh token | `401`, also for a locked-out account or one the sign-in options refuse (which with refresh tokens ends the family), and with refresh tokens for a token whose family is revoked, whose newest refresh token has expired, or that carries no family |
| `POST auth/refresh-token` | ✅ | `{ refreshToken }` | `200 { isAuthenticated, token, refreshToken, expiresAt }` | `401`, also for a locked-out account or one the sign-in options refuse, which ends the family; `404` when refresh tokens are not registered |
| `GET auth/personal-data` |  | *(bearer)* | `200 { given_name, family_name }` | `401` |

`clientApp` = token audience, an optional query-string parameter (`POST auth?clientApp=…`), never a JSON body field
(a body field is ignored: the body's members are `username` and `password` only) — **set the API's `Jwt:Audience` (or `Audiences`) equal to the
SPA's `clientApp`**. Without it (or with only whitespace) the token carries the configured `Jwt:Audience`, where a token
for that audience validates. An `Audiences` list that names an audience replaces `Audience` when a token is validated, so with only a list, or an
`Audience` the list leaves out, a sign-in without `clientApp` answers `400` "Name one of the API's audiences in
clientApp.". Sign-in answers `400`, a field error on `clientApp` as the body, for a value that is not one of the configured
audiences: compared case-sensitively and before the user is looked up, so the answer says nothing about the account,
and applications that share a signing secret cannot have this one mint a token for another. With no audience
configured, any `clientApp` is written into the token and none is checked. A token issued for an audience the API no
longer accepts (before `Audience` was set or changed) 401s on every call with `audience invalid`. Only sign-in checks
it: `ITokenHelper.Create(claims, audience)` writes the audience it is given, for code that mints a token for another
audience on purpose. Success resets the failed-access count; failure
increments it (Identity lockout). Both lockout steps are protected virtuals of the controller: `IsBlocked(user)`
(default `userManager.IsLockedOutAsync`) refuses an account before its password is checked, in `POST auth`,
`auth/refresh` and `auth/refresh-token`, and `OnPasswordRejected(user)` (default `AccountSignInService.AccessFailed`,
`userManager.AccessFailedAsync` with retries) runs on a wrong password; wrong passwords sent at once each count, as the default retries an update the user store refuses
for a concurrent one. Override both in your subclass for a policy of the app's own, such as slowing sign-ins down
instead of locking the account; the rest of each action is unchanged. A successful sign-in resets Identity's failed
count only, so a policy that counts failures in a store of its own lets them expire with time. An unknown user name and
a blocked account answer as a wrong password does (`isLockedOut: false`), and the refusal of a blocked account is logged
with Identity's lockout end. A client that tells its user when to try again overrides `protected virtual bool
RevealsLockout` to return `true`: a blocked account then answers `isLockedOut: true` with Identity's `lockedOutEnd`
in UTC (empty unless Identity locked it), which tells any caller that the name has an account. An unknown name and a blocked
account check the password against a hash no password matches, so every refusal costs one password hash and the
response time does not tell them apart from a wrong password. Rate-limit `auth` by client all the same.

An account the sign-in options refuse answers `401 { isNotAllowed: true }` once its password checks: an address not
confirmed under `SignIn.RequireConfirmedEmail`, a phone number under `RequireConfirmedPhoneNumber`, or an account the
registered `IUserConfirmation<TUser>` does not confirm under `RequireConfirmedAccount`, which the Identity templates
set (Identity's default confirmation checks the address). A user you seed, or create through `POST users` without
`confirmEmailUrl`, then needs `EmailConfirmed = true`, and `PhoneNumberConfirmed = true` under
`RequireConfirmedPhoneNumber`, or it can never sign in.

### `PasswordControllerBase<TUser>` — route `auth/password`

| Endpoint | Anon | Request | Success | Failure |
|---|:---:|---|---|---|
| `POST auth/password` |  | `{ currentPassword, newPassword }` | `200`; the user's refresh tokens are revoked | `400` identity errors, or `UserLockedOut` for a locked-out account; `401` without a signed-in user; `404` (user gone) |
| `POST auth/password/recover` | ✅ | `{ username, siteUrl }` | `200`, whether or not the user exists | `400` `siteUrl` not on an allowed origin |
| `POST auth/password/reset` | ✅ | `{ token, password }` | `200`; the user's refresh tokens are revoked | `400` malformed token / identity errors; a token for a name without an account answers `InvalidToken`, as a wrong token does |

`POST auth/password` acts on the account the token names by id (`sub`), never by name, which can change and pass to
another account. It guards the current password as `POST auth` guards a sign-in. A wrong one answers `400` with
Identity's `PasswordMismatch` and counts toward Identity's lockout; a locked-out account is refused before its password
is checked, with a `400` whose one error is keyed `UserLockedOut` (not a `401`, which a client reads as the end of its
session); a change that succeeds resets the count. A new password Identity refuses is no guess and counts for nothing.
The controller has the two protected virtuals of the account controller, `IsBlocked(user)` (default
`userManager.IsLockedOutAsync`) and `OnPasswordRejected(user)` (default `AccountSignInService.AccessFailed`), so an app with
a lockout policy of its own overrides them in both subclasses.

**A password change or reset ends the user's refresh tokens, not the access tokens.** Both revoke every refresh token
of the user, so nothing renews through `auth/refresh-token` after it. An access token issued before the change stays
valid until it expires (`JwtTokenOptions.LifeSpan`, 2 hours by default). Without refresh tokens, `auth/refresh` renews
a still-valid token for as long as its holder keeps calling it: a stolen access token outlives the change. Keep
`LifeSpan` short and register refresh tokens: `auth/refresh` then renews only within the family a change revokes, so
a stolen access token has minutes to be used and cannot be renewed after it. To end every session at the change itself, the app adds a claim of its own that holds a
fingerprint of Identity's security stamp (*A claim of your own in the token*) and compares it with the user's current
stamp in the JWT bearer scheme's `OnTokenValidated` event, behind a short cache: a new password changes the stamp, so
every token issued before it fails, that of the user who changed it included, who signs in again. The claim holds a
hash, never the stamp itself, which `TokenClaims` strips: a token is readable by whoever holds it, and the stamp is
the secret the email and phone token providers derive their codes from.

`recover` answers an unknown user alike; for a known one it emails a link — `siteUrl`, the reset **page**, with its query string set to `?token=<Base64 of the reset token and user name>` (a query `siteUrl` carried is dropped) — the Base64 of the UTF-8 JSON of a `UserTokenModel` (`{"Token":"…","Username":"…"}`, `System.Text.Json` defaults, so PascalCase keys; `reset` reads them case-sensitively), percent-encoded so any query parser (`URLSearchParams`, vue-router's `route.query`) reads it back intact. `reset` returns `400` on a malformed token. The body is plain English text, though `IEmailSender` calls it `htmlMessage`: `Follow link below to reset password`, the link, a blank line, `Token: <token>`. `POST users` sends `Welcome <username>,`, `Please follow link below to confirm email`, the link and the token, subject `Welcome`. By default `IdentityMailer` passes the body on unchanged as an HTML message (`MessageObject.IsHtml` defaults to `true`): it encodes nothing, and the line breaks collapse. The only user value in it is the welcome mail's user name, which Identity's default `UserOptions.AllowedUserNameCharacters` keeps free of `<`, `>`, `&` and `"`. Set `IdentityMailerOptions.FormatPlainText = true` to send the body as the plain text it is: `IdentityMailer` then HTML-encodes it, links the URL and keeps the line breaks, so a user name with wider characters writes no markup (`Regira.Office` → `office.mail.instructions` → *ASP.NET Identity Integration*).

`recover` is anonymous and mails the named account on every call, so a caller can flood that inbox and spend the app's mail quota: rate-limit it like `refresh-token`. Limit by client, not by account, so a `429` reveals no more than the `200` does. The
response time still tells a name exists, as `auth`'s does: a known user waits on the reset token and the mail send, so
it answers more slowly, and with a `500` when the send fails, unless the app's `IEmailSender` queues the mail.

#### Rate-limiting the anonymous actions

ASP.NET Core's rate limiter does it: a policy partitioned by client, and the middleware after routing (implicit in
minimal hosting), before `MapControllers`. Behind a reverse proxy, `UseForwardedHeaders` comes first, or every client
shares the proxy's address and its limit.

```csharp
using Microsoft.AspNetCore.Http;               // StatusCodes
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;   // the default answers 503
    o.AddPolicy("account", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",   // by client, never by the account named
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
// after builder.Build()
app.UseRateLimiter();
```

A policy attached to nothing limits nothing. On a subclass, `[EnableRateLimiting]` covers every action, the
inherited ones included; for some actions of a base only, override each one and limit the override, which inherits
its route and `[AllowAnonymous]`:

```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Abstraction;   // ITokenHelper
using Regira.Security.Authentication.Web.Controllers;
using Regira.Security.Authentication.Web.Models;        // AuthenticateInput, RefreshTokenInput

[EnableRateLimiting("account")]                         // recover, reset and change
public class PasswordController(UserManager<AppUser> userManager)
    : PasswordControllerBase<AppUser>(userManager);

[EnableRateLimiting("account")]                         // sign-up and confirm-email
public class UsersController(UserManager<AppUser> userManager)
    : UserControllerBase<AppUser>(userManager);

public class AccountController(ITokenHelper tokenHelper, UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory, ILogger<AccountController> logger)
    : AccountControllerBase<AppUser>(tokenHelper, userManager, claimsFactory, logger)
{
    [EnableRateLimiting("account")]                     // sign-in
    public override Task<IActionResult> Authenticate([FromBody] AuthenticateInput model, [FromQuery] string? clientApp = null)
        => base.Authenticate(model, clientApp);

    [EnableRateLimiting("account")]
    public override Task<IActionResult> RefreshToken([FromBody] RefreshTokenInput model)
        => base.RefreshToken(model);
}

public class AppUser : IdentityUser;   // stands for your app's own Identity user — don't declare a second one
```

**Check it:** the eleventh `POST auth/password/recover` from one client within a minute answers `429`, and a
signed-in `POST users` from a user without the role answers `403`.

### `UserControllerBase<TUser>` — route `users`

| Endpoint | Anon | Request | Success | Failure |
|---|:---:|---|---|---|
| `POST users` |  | `{ username, password, confirmEmailUrl? }` | `200` | `400` identity errors (a taken name: `DuplicateUserName`) / `confirmEmailUrl` not on an allowed origin; `401` / `403` for a caller `CanCreateUser` refuses |
| `POST users/confirm-email` | ✅ | `{ token }` | `200` | `400` malformed token / identity errors; a token for a name without an account answers `InvalidToken`, as a wrong token does |

`username` is used as both user name and email. With `confirmEmailUrl`, the new user is emailed that page with its query string set to `?token=<Base64 of the confirmation token and user name>`, percent-encoded like the reset link's. The confirm page posts `{ token }` to `users/confirm-email`: the link's `token` query value as the parser decoded it. The server reads the user from the token; `userName` is accepted and not read. A name that is taken answers `400` with Identity's `DuplicateUserName` error and leaves the existing account alone.

If the confirmation mail fails, `POST users` answers `500` with the user already created, and a repeat answers `400` (`DuplicateUserName`) without mailing. To resend, the app adds an endpoint of its own that mails a fresh link for the existing user (`UserManager.GenerateEmailConfirmationTokenAsync`), checking the page against `AllowedOrigins` with `AccountLinks.FindAllowedPage`, as the base action does.

A `400` comes in one of three bodies: an input that fails model validation gets ASP.NET Core's `ValidationProblemDetails` (errors under `errors`); identity errors, a page on another origin and a `clientApp` the API does not accept get the field errors as the body itself, an identity error keyed by its code (`{ "PasswordTooShort": ["..."] }`), as a locked-out account's `UserLockedOut` is; a malformed token gets a `ProblemDetails` without field errors. A client reads `errors` when present, else the body. The mapped endpoints answer a body that is no JSON with a fourth, an empty one.

**Input limits.** Every string the three controllers and the mapped endpoints read has a maximum length, and a longer one answers `400` from
model validation, before the action runs: 256 characters for a user name, 1024 for a password, 2048 for `siteUrl` and
`confirmEmailUrl`, 4096 for a token. A request body over 16 KB answers `413` before it is read: each base action that
takes a body carries `[RequestSizeLimit(16 * 1024)]`, which an override inherits and can replace with an attribute of
its own, and which the server applies (Kestrel, IIS, HTTP.sys; `TestServer` applies none). An action of the app's own,
such as a sign-up with profile fields, sets its own limits.

### Mailed links: allowed origins

The recover and confirmation mails carry a genuine token inside a link to the page the request names, so whoever
controls that page receives the token. A page must therefore be on an origin the application lists:

```csharp
using Regira.Security.Authentication.Web.Models;          // AccountEmailOptions

services.AddOptions<AccountEmailOptions>()
    .Bind(configuration.GetSection("Authentication:AccountEmails"))
    .Validate(o => o.AllowedOrigins.Count > 0, "Authentication:AccountEmails:AllowedOrigins lists no origin.")
    .ValidateOnStart();
```

```json
{
  "Authentication": {
    "AccountEmails": {
      "SiteName": "Example",
      "AllowedOrigins": [ "https://app.example.com" ]
    }
  }
}
```

- `AllowedPages` — the reset and confirm pages themselves, as absolute URLs (`https://app.example.com/reset-password`,
  or a hash route such as `https://app.example.com/#/reset-password`), each on an allowed origin. With any listed, a
  `siteUrl` or `confirmEmailUrl` must be one of them (same origin, same case-sensitive path, same fragment; the query
  is replaced by the token) or it answers `400`. Without it any page on an allowed origin gets a link, so list the two
  pages: a page that passes its query on, or reports it to an analytics service, would pass the token on. The one list
  serves both links, so a reset link may open the confirm page and the other way round: neither page may pass on a
  token it does not use.
- `AllowedOrigins` — scheme, host and port of the SPA serving the reset and confirm pages; add the dev SPA's
  (`http://localhost:5173`) in `appsettings.Development.json`. A `siteUrl` or `confirmEmailUrl` on any other origin
  answers `400` and sends nothing — checked before the user lookup, so it reveals no account — and `POST users`
  then creates no user.
- ⚠️ **With no origin listed, `recover` and a `POST users` with `confirmEmailUrl` throw** `InvalidOperationException`
  (500). Bound as above, the app stops at startup instead. An entry that is not an http(s) URL is reported, by name,
  when a link is first needed. A `POST users` without `confirmEmailUrl` needs nothing.
- `SiteName` starts the reset mail's subject ("Example Password Reset"); the request's `siteName` is ignored.
- ⚠️ **The check runs in the base actions.** An override of `RecoverPassword` or `Create` that mails a link of its
  own instead of calling the base must check the page itself, with `AccountLinks.FindAllowedPage`. To change only a mail's
  wording or layout, wrap the `IEmailSender`: it receives the subject and the plain-text body, link included.

---

## Namespace Quick Reference

> **AI Agent Rule**: Always use exact namespaces. Do NOT guess or invent namespaces.

### `Regira.Security` package

| Type | Namespace |
|---|---|
| `IHasher` | `Regira.Security.Abstractions` |
| `Hasher` (PBKDF2) | `Regira.Security.Hashing` |
| `SimpleHasher` (obsolete) | `Regira.Security.Hashing` |
| `IEncrypter` | `Regira.Security.Abstractions` (assembly `Regira.Common`, which `Regira.Security` brings) |
| `SymmetricEncrypter` (obsolete, decrypting only) | `Regira.Security.Encryption` |
| `AesEncrypter` | `Regira.Security.Encryption` |
| `CryptoOptions` | `Regira.Security.Core` |

### `Regira.Security.Hashing.BCryptNet` package

| Type | Namespace |
|---|---|
| `Hasher` (BCrypt) | `Regira.Security.Hashing.BCryptNet` |

### `Regira.Security.Authentication` package

| Type | Namespace |
|---|---|
| `ITokenHelper` | `Regira.Security.Authentication.Jwt.Abstraction` |
| `JwtTokenOptions` | `Regira.Security.Authentication.Jwt.Models` |
| `AddJwtAuthentication()` (extension) | `Regira.Security.Authentication.Jwt.Extensions` |
| `FindUserId()` / `FindUserName()` / `FindEmail()` / `FindRoles()` / `HasScope()` (extensions on `ClaimsPrincipal`) | `Regira.Security.Authentication.Jwt.Extensions` |
| `IApiKeyOwnerService` | `Regira.Security.Authentication.ApiKey.Abstraction` |
| `ApiKeyOwner` | `Regira.Security.Authentication.ApiKey.Models` |
| `ApiKeyAuthenticationOptions` | `Regira.Security.Authentication.ApiKey.Models` |
| `AddApiKeyAuthentication()` (extension) | `Regira.Security.Authentication.ApiKey.Extensions` |
| `RegiraClaimTypes` | `Regira.Security.Authentication.Core.Models` |
| `ClaimNormalizationOptions` | `Regira.Security.Authentication.Core.Models` |
| `AuthenticationSections` | `Regira.Security.Authentication.Core.Models` |
| `SchemeSelectorOptions` / `SchemeSelectorDefaults` | `Regira.Security.Authentication.Core.Models` |
| `SchemeForwardRule` / `SchemeForwardRules` | `Regira.Security.Authentication.Core.Models` |
| `ClaimsNormalizer` | `Regira.Security.Authentication.Core.Services` |
| `IAuthenticationSchemeExpander` / `ISecuritySchemeDescriptor` | `Regira.Security.Authentication.Core.Abstraction` |
| `SecuritySchemeDescriptor` / `SecuritySchemeKind` | `Regira.Security.Authentication.Core.Models` |
| `AddSchemeSelector()` (extension) | `Regira.Security.Authentication.Core.Extensions` |
| `IRefreshTokenService` / `IRefreshTokenStore` | `Regira.Security.Authentication.Jwt.Abstraction` |
| `RefreshTokenOptions` / `RefreshTokenRecord` / `TokenPair` | `Regira.Security.Authentication.Jwt.Models` |
| `RefreshTokenService` / `InMemoryRefreshTokenStore` | `Regira.Security.Authentication.Jwt.Services` |
| `AddRefreshTokens()` / `AddRefreshTokenStore<T>()` (extensions) | `Regira.Security.Authentication.Jwt.Extensions` |
| `BearerValidationOptions` | `Regira.Security.Authentication.Jwt.Models` |
| `EntraIdOptions` / `EntraIdOptionsBase` / `EntraIdDefaults` | `Regira.Security.Authentication.Jwt.Models` |
| `AddBearerAuthentication()` / `AddEntraIdBearer()` (extensions) | `Regira.Security.Authentication.Jwt.Extensions` |
| `OidcAuthOptions` / `EntraIdSignInOptions` | `Regira.Security.Authentication.OpenIdConnect.Models` |
| `AddOidcAuthentication()` / `AddEntraIdSignIn()` (extensions) | `Regira.Security.Authentication.OpenIdConnect.Extensions` |
| `CookieAuthOptions` / `CookieAuthDefaults` | `Regira.Security.Authentication.Cookie.Models` |
| `AddCookieAuthentication()` (extension) | `Regira.Security.Authentication.Cookie.Extensions` |
| `SignInWithClaimsAsync()` / `SignOutCookieAsync()` (extensions on `HttpContext`) | `Regira.Security.Authentication.Cookie.Extensions` |
