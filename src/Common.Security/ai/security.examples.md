# Security — Example: Staff Portal Authentication

> Context: A back-office web API. Staff sign in with a password and get a JWT; a CI/CD integration authenticates
> with an API key. Later sections show the same portal moved onto cookie sessions or Entra ID.

## DI Registration

```csharp
using Regira.Security.Abstractions; // IHasher

services.AddSingleton<IHasher, Regira.Security.Hashing.BCryptNet.Hasher>();

services.AddApiKeyAuthentication()
        .AddInMemoryApiKeyAuthentication(
            configuration.GetSection(AuthenticationSections.ApiKeys).ToApiKeyOwners());

services.AddJwtAuthentication(o => configuration.GetSection(AuthenticationSections.Jwt).Bind(o))
        .AddRefreshTokens()      // in-memory store — development only
        .AddSchemeSelector();    // ⚠️ last: it forwards per credential and owns the default scheme
```

`AddSchemeSelector()` goes **last**. Every `Add…Authentication` sets its own default scheme, so without it the
registration order decides which handler an unattributed `[Authorize]` uses — and the symptom is a 401 for a caller
holding a perfectly good credential of the other kind.

`appsettings.json` — `ApiKeys` is an **array**, each entry carrying its own `OwnerId`:

```json
{
  "Authentication": {
    "ApiKeys": [
      { "OwnerId": "ci-pipeline", "Roles": ["read"] }
    ],
    "Jwt": {
      "Authority": "https://portal.example",
      "Audience": "staff-spa",
      "LifeSpan": 3600
    }
  }
}
```

The secrets stay out of the file — user-secrets in development, a key vault or the environment in production —
so startup fails until they are set:

```bash
dotnet user-secrets init
dotnet user-secrets set "Authentication:Jwt:Secret" "<64 or more random characters>"
dotnet user-secrets set "Authentication:ApiKeys:0:Key" "<a new GUID>"
```

`Authentication:Jwt:Secret` must be ≥ 64 bytes for the `HS512` default (≥ 48 for `HS384`, ≥ 32 for `HS256`) — a
shorter one throws from `AddJwtAuthentication` at startup, and so does one holding a character outside ASCII: the
signing key is the secret's ASCII bytes. `Authentication:Jwt:Audience` must equal the SPA's `clientApp`, or sign-in
answers `400`; a sign-in without `clientApp` gets a token for `Jwt:Audience`.

## Register a new staff member

<!-- no-compile -->
```csharp
public async Task Register(string email, string plainPassword)
{
    var stored = _hasher.Hash(plainPassword);
    await _userRepository.Add(new StaffUser { Email = email, PasswordHash = stored });
}
```

## Login and issue a token pair

<!-- no-compile -->
```csharp
public async Task<TokenPair?> Login(string email, string plainPassword)
{
    var user = await _userRepository.FindByEmail(email);
    if (user == null || !_hasher.Verify(plainPassword, user.PasswordHash!))
        return null;

    var claims = new[]
    {
        new Claim(RegiraClaimTypes.Subject, user.Id.ToString()),
        new Claim(RegiraClaimTypes.Name,    user.DisplayName ?? email),
        new Claim(RegiraClaimTypes.Email,   email),
        // ⚠️ the plain "role" claim, not ClaimTypes.Role — JwtTokenOptions.RoleClaimType is "role",
        // so the long URI would reach the principal under a type nothing resolves against.
        new Claim(RegiraClaimTypes.Role,    user.Role)
    };

    return await _refreshTokenService.Issue(user.Id.ToString(), claims);
}
```

Without `AddRefreshTokens()` this is `_tokenHelper.Create(claims)` returning the access token alone.

## Renew an expired access token

<!-- no-compile -->
```csharp
// POST auth/refresh-token  { "refreshToken": "…" }
var pair = await _refreshTokenService.Refresh(refreshToken, async userId =>
{
    var user = await _userRepository.Find(userId);
    // Returning null refuses the refresh and revokes the whole chain.
    return user is { IsActive: true } ? BuildClaims(user) : null;
});
```

The resolver is required, and re-reads the user on purpose: replaying the claims captured at sign-in would keep a role
removed an hour ago in force until the refresh token expired.

## The same portal on cookie sessions

<!-- no-compile -->
```csharp
services.AddCookieAuthentication(o =>
{
    o.IsApi = true;                             // 401/403 rather than a 302 to an HTML login page
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
});

// sign-in and sign-out: the session controller below
```

A complete session controller: sign-in, the current user, sign-out, and the antiforgery token the SPA sends back
(gotcha 3 in `security.instructions.md`):

<!-- no-compile -->
```csharp
// services.AddIdentityCore<AppUser>(…).AddSignInManager();
// services.AddScoped<AccountSignInService<AppUser>>();   // Regira.Security.Authentication.Web.Services; no JWT needed
// services.AddAntiforgery(o => o.HeaderName = "X-XSRF-TOKEN");
// services.AddControllersWithViews();   // [AutoValidateAntiforgeryToken] needs the view services
[ApiController, Route("session"), Authorize, AutoValidateAntiforgeryToken]
public class SessionController(UserManager<AppUser> users, SignInManager<AppUser> signIn, AccountSignInService<AppUser> accounts,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory, IAntiforgery antiforgery) : ControllerBase
{
    // the token for X-XSRF-TOKEN; fetch it again after Start and End, since it is bound to the user
    [AllowAnonymous, HttpGet("antiforgery")]
    public IActionResult Token() => Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [AllowAnonymous, HttpPost]
    public async Task<IActionResult> Start([FromBody] AuthenticateInput input)   // Regira.Security.Authentication.Web.Models
    {
        var user = await users.FindByNameAsync(input.Username);
        if (user == null || await users.IsLockedOutAsync(user))
        {
            // one password check and the same answer for every refusal: neither tells that the name has an account
            await accounts.VerifyWithoutAccount(input.Password, user);
            return Unauthorized(new { isAuthenticated = false });
        }
        if (!await users.CheckPasswordAsync(user, input.Password))
        {
            await accounts.AccessFailed(user);   // wrong guesses sent at once each count toward lockout
            return Unauthorized(new { isAuthenticated = false });
        }
        if (!await signIn.CanSignInAsync(user))
        {
            return Unauthorized(new { isAuthenticated = false, isNotAllowed = true });
        }
        await users.ResetAccessFailedCountAsync(user);
        var principal = await claimsFactory.CreateAsync(user);
        await HttpContext.SignInWithClaimsAsync(principal.Claims, isPersistent: true);
        return Ok(new { isAuthenticated = true });
    }

    [HttpGet]
    public IActionResult Current() => Ok(new { isAuthenticated = true, name = User.Identity?.Name });

    [AllowAnonymous, HttpDelete]
    public async Task<IActionResult> End()
    {
        await HttpContext.SignOutCookieAsync();
        return NoContent();
    }
}
```

Two things a library cannot do for you: serve over **HTTPS** (the cookie is `Secure` by default, so over plain HTTP
it is issued and never sent back — sign-in looks fine and every later request 401s), and persist a **shared Data
Protection key ring** with `SetApplicationName` (without it, every restart and scale-out event logs everyone out).

## Protect the same API with Entra ID

```csharp
services.AddEntraIdBearer(o =>
{
    o.TenantId = configuration["Authentication:EntraId:TenantId"]!;
    o.ClientId = configuration["Authentication:EntraId:ClientId"]!;
});
```

Entra app roles arrive as **`roles`** (plural), and both `api://{clientId}` and `{clientId}` are accepted as the
audience. Key your rows on **`oid`**, not `sub` — Entra's `sub` is pairwise per application.

## Sign staff in with Entra ID

```csharp
services.AddEntraIdSignIn(o =>
{
    o.TenantId     = configuration["Authentication:EntraId:TenantId"]!;
    o.ClientId     = configuration["Authentication:EntraId:ClientId"]!;
    o.ClientSecret = configuration["Authentication:EntraId:ClientSecret"]!;
});
```

Registers the cookie + OIDC pair. Sign-out needs **both** schemes, or the next challenge silently signs the user
straight back in.

## Read the caller, whatever signed them in

<!-- no-compile -->
```csharp
string? userId = User.FindUserId();
IReadOnlyList<string> roles = User.FindRoles();   // covers "role", "roles" and ClaimTypes.Role
bool canRead = User.HasScope("api.read");         // splits the space-delimited scp / scope value
```

`FindRoles()` and `HasScope()` exist because the naive read is wrong: roles reach a principal under three spellings,
and scopes arrive as one space-delimited string rather than one claim each.

## Encrypt a third-party API key at rest

<!-- no-compile -->
```csharp
// AesEncrypter produces a different ciphertext each call — safe for stored secrets
var enc = new AesEncrypter(new CryptoOptions { Secret = configuration["Crypto:Secret"] });

string stored = enc.Encrypt(apiKey);   // store in DB
string plain  = enc.Decrypt(stored);   // retrieve when needed
```
