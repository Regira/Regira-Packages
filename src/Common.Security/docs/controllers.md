# Regira Security — Pre-built Auth Controllers

The ready-made account, password and user controllers in `Regira.Security.Authentication.Web`, and what they require from the host application.

---

## Pre-built Auth Controllers (`Security.Authentication.Web`)

`Security.Authentication.Web` ships three abstract base controllers over ASP.NET Core Identity's `UserManager<TUser>`. Subclass each with a closed user type — `[ApiController]` and the route templates are declared on the base classes and inherited, so the concrete controllers need no attributes of their own:

<!-- no-compile -->
```csharp
public class AccountController(
    ITokenHelper tokenHelper,
    UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory,
    ILogger<AccountController> logger)
    : AccountControllerBase<AppUser>(tokenHelper, userManager, claimsFactory, logger);

public class PasswordController(UserManager<AppUser> userManager)
    : PasswordControllerBase<AppUser>(userManager);

public class UsersController(UserManager<AppUser> userManager)
    : UserControllerBase<AppUser>(userManager);
```

`TUser` must derive from `IdentityUser<string>` (`UserControllerBase` additionally requires `new()`).

### Required services

| Service | Provided by | Used for |
|---------|-------------|----------|
| `UserManager<TUser>` + user store | `AddIdentityCore<TUser>().AddEntityFrameworkStores<…>().AddDefaultTokenProviders()` | user lookup, password & token operations |
| `ITokenHelper` | `AddJwtAuthentication(…)` | issuing JWTs (`AccountController`) |
| `IUserClaimsPrincipalFactory<TUser>` | `AddIdentityCore` | building token claims (all but Identity's security stamp, which no token carries) |
| `IEmailSender` | Regira's `IdentityMailer` (over `Regira.Office.Mail`) or your own | recover / confirm emails |
| `AccountEmailOptions` | `services.Configure<AccountEmailOptions>(…)` | the origins the recover / confirm links may point at, and the reset mail's subject — see [Mailed links](#mailed-links-allowed-origins) |

`AddDefaultTokenProviders()` is required — recover and confirm-email generate Identity tokens. The confirm-email/reset token payloads are (de)serialized with `System.Text.Json` internally, so no serializer needs to be registered.

### Without controllers

A minimal-API host maps the same routes. Each endpoint runs the controller's own action, so the requests, the action's answers, the lockout, the input limits and the revoking of refresh tokens are the same. A body that is no JSON (`400`) or has another content type (`415`) is refused before the action, with an empty body where a controller sends a `ProblemDetails`; a request without a body answers `400`, where a controller answers `415`. The services are those above; `AddAuthorization()` takes the place of `AddControllers()`.

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Web.Endpoints;

services.AddAuthorization(o => o.AddPolicy("Administrators", p => p.RequireRole("Administrator")));

// "account" is a rate-limiting policy of the application: AddRateLimiter registers it, app.UseRateLimiter() applies it
var api = app.MapGroup("/api");
api.MapAccountEndpoints<AppUser>(o => o.RateLimitingPolicy = "account");   // auth, auth/password
api.MapUserEndpoints<AppUser>("Administrators").RequireRateLimiting("account");   // users
```

| Option of `MapAccountEndpoints` | Default | Purpose |
|--------|---------|---------|
| `RateLimitingPolicy` | `null` (no limit) | the policy of sign-in, `refresh-token`, and the change, recovery and reset of a password; it needs `AddRateLimiter` and `app.UseRateLimiter()`. It does not cover `users/confirm-email`, which `MapUserEndpoints` maps |
| `RevealsLockout` | `false` | tells a locked-out account so at sign-in, as the controller's `RevealsLockout` does |
| `Exclude(…)` | none | leaves out the `AccountEndpoint`s it names |

- The endpoints that act on the signed-in user require one without a global requirement: the default policy, and the host's fallback policy with it. An `IAuthorizationPolicyProvider` of the application's own is asked for that policy on the first request, not at startup; while it throws, every request of the application fails, and the next one asks again. Its answer is kept for every later request, so it must not depend on the request. The anonymous endpoints are those listed below.
- `MapUserEndpoints` differs from the controller. `UserControllerBase` lets any signed-in user create accounts until `CanCreateUser()` is overridden; here the authorization policy of `POST users` is a required argument, and a blank or unregistered name throws at startup. `users/confirm-email` stays anonymous, and `RateLimitingPolicy` does not limit it: `.RequireRateLimiting("account")` on the group the call returns, as above, limits that and `POST users`. Open sign-up is explicit, with `.AllowAnonymous()` on the group it returns: rate-limit it there with `.RequireRateLimiting("account")`. `AllowAnonymous()` on a parent group opens `POST users` too, whatever the policy, so map the account endpoints outside such a group.
- The controllers' overrides have no counterpart. An application with a lockout policy of its own keeps the controllers; one whose sign-up fills columns of its own maps that endpoint itself on another route, beside `MapUserEndpoints`, which keeps `users/confirm-email`.

### Authorization: guarded by default

The controllers carry no per-action `[Authorize]`. Instead, **the host applies a global authorization requirement when mapping them, so that every endpoint requires an authenticated user and only `[AllowAnonymous]` actions stay public:**

```csharp
var app = WebApplication.Create();

app.UseAuthentication();
app.UseAuthorization();

app.UseEndpoints(endpoints =>
{
    endpoints.MapControllers()
        .RequireAuthorization(/* optional policy */);
});
```

Without this global requirement every action a subclass adds without an attribute of its own is open to any caller. `POST users` asks the controller's `CanCreateUser()` first, which by default refuses a caller without a user with the scheme's challenge (`401`) unless the action it reached allows anonymous callers (`[AllowAnonymous]` on the action, as an open sign-up's override of `Create` is, or on its controller); override `CanCreateUser` for a rule of the application's own, such as `User.IsInRole("Administrator")`, which answers `403` to a signed-in caller it refuses. The routes that act on the signed-in user (`auth/validate`, `auth/refresh`, `auth/personal-data`, `POST auth/password`) answer `401` themselves for a request without one. The base classes stay without `[Authorize]` on purpose: the attribute would take these routes out of an application's fallback policy and put them under its default policy, which is the weaker one where the fallback is stricter. The endpoints that opt out with `[AllowAnonymous]` are:

| Endpoint | Why anonymous |
|----------|---------------|
| `POST auth` (authenticate) | the caller has no token yet |
| `POST auth/refresh-token` | the refresh token is the credential; `404` unless refresh tokens are registered |
| `POST auth/password/recover` | forgot-password entry point |
| `POST auth/password/reset` | authorized by the emailed token |
| `POST users/confirm-email` | authorized by the emailed token |

### `AccountControllerBase<TUser>` — route `auth`

| Endpoint | Anon | Request body | Success | Failure |
|----------|:----:|--------------|---------|---------|
| `POST auth?clientApp=…` | ✅ | `{ username, password }` | `200` `{ isAuthenticated: true, token }`, plus `refreshToken` and `expiresAt` when refresh tokens are registered | `400` for a `clientApp` the API does not accept; `401` `{ isLockedOut: false }`, also for a locked-out account unless the controller reveals lockout (below); `401` `{ isNotAllowed: true }` for an unconfirmed address or account (below) |
| `POST auth/validate` | | *(bearer)* | `204` | `401`, or `403` if the token is valid but the user is gone |
| `POST auth/refresh` | | *(bearer, **still valid**)* | `200` `{ isAuthenticated: true, token }`; with refresh tokens registered, `200` `{ isAuthenticated: true, token, expiresAt }` while the family's newest refresh token is active, never a refresh token | `401`, also for a locked-out account or one the sign-in options refuse (which with refresh tokens ends the family), and with refresh tokens for a token whose family is revoked, whose newest refresh token has expired, or that carries no family |
| `POST auth/refresh-token` | ✅ | `{ refreshToken }` | `200` `{ isAuthenticated: true, token, refreshToken, expiresAt }` | `401`, also for a locked-out account or one the sign-in options refuse, which ends the family; `404` when refresh tokens are not registered |
| `GET auth/personal-data` | | *(bearer)* | `200` `{ given_name, family_name }` | `401` |

`auth/refresh` needs a **still-valid** bearer token, so it cannot renew an expired one — use `auth/refresh-token` for
that. With refresh tokens registered it renews only while the family the sign-in began has an active refresh token,
so a client that never rotates its refresh token is signed out when that token's `LifeSpan` ends (14 days by
default), and its `expiresAt` can come before `JwtTokenOptions.LifeSpan`: see
[JWT Authentication → auth/refresh vs auth/refresh-token](jwt.md#authrefresh-vs-authrefresh-token). An override of
`Refresh`, or a renewal route a subclass adds, calls the protected `CreateRenewalResponse()` and answers `401` on null;
`CreateSuccessResponse` begins a new refresh-token family on every call, so it is for a checked credential only.

`clientApp` becomes the token audience. It is an optional query-string parameter (`POST auth?clientApp=…`), not a field of the JSON body, where it is ignored. Without it (or with only whitespace) the token carries the configured `Jwt:Audience`, where a token for that audience validates. An `Audiences` list that names an audience replaces `Audience` when a token is validated, so with only a list, or an `Audience` the list leaves out, a sign-in without `clientApp` answers `400` "Name one of the API's audiences in clientApp.". When the JWT scheme configures `Audience` or `Audiences`, it must be one of them: any other value answers `400` with a field error on `clientApp`, compared case-sensitively and before the user is looked up, so the answer says nothing about the account and applications that share a signing secret cannot have this one mint a token for another. With no audience configured, any value is written into the token and none is checked. A token issued for an audience the API no longer accepts answers `401` (`audience invalid`) on every call. `ITokenHelper.Create(claims, audience)` writes the audience it is given, for code that mints a token for another audience on purpose.

A successful authenticate resets the user's failed-access count; a failed one increments it and can trigger Identity lockout. Both steps are protected virtuals a subclass overrides for a policy of its own, such as slowing sign-ins down instead of locking the account: `IsBlocked(user)` (default `UserManager.IsLockedOutAsync`) refuses an account before its password is checked, in `auth`, `auth/refresh` and `auth/refresh-token`, and `OnPasswordRejected(user)` (default `AccountSignInService.AccessFailed`, `UserManager.AccessFailedAsync` with retries) runs on a wrong password. Wrong passwords sent at once each count: the default retries an update the user store refuses for a concurrent one. A blocked account answers as an unknown name and a wrong password do (`isLockedOut: false`), so the answer does not tell that the name exists, and the refusal is logged with Identity's lockout end; a controller whose client tells its user when to try again overrides `RevealsLockout` to return `true`, and a blocked account then answers `isLockedOut: true` with Identity's `lockedOutEnd` in UTC, at the cost of telling any caller which names have an account. A successful sign-in resets Identity's failed count only.

An account the sign-in options refuse answers `401` `{ isNotAllowed: true }` once its password checks: an address not confirmed under `SignIn.RequireConfirmedEmail`, a phone number under `RequireConfirmedPhoneNumber`, or an account the registered `IUserConfirmation<TUser>` does not confirm under `RequireConfirmedAccount`, which the Identity templates set (Identity's default confirmation checks the address). A user you seed, or create through `POST users` without `confirmEmailUrl`, then needs `EmailConfirmed = true`, and `PhoneNumberConfirmed = true` under `RequireConfirmedPhoneNumber`, or it can never sign in.

### `PasswordControllerBase<TUser>` — route `auth/password`

| Endpoint | Anon | Request body | Success | Failure |
|----------|:----:|--------------|---------|---------|
| `POST auth/password` | | `{ currentPassword, newPassword }` | `200`; the user's refresh tokens are revoked | `400` identity errors, or `UserLockedOut` for a locked-out account; `401` without a signed-in user; `404` when the user is gone |
| `POST auth/password/recover` | ✅ | `{ username, siteUrl }` | `200`, whether or not the user exists | `400` when `siteUrl` is not on an allowed origin |
| `POST auth/password/reset` | ✅ | `{ token, password }` | `200`; the user's refresh tokens are revoked | `400` malformed token or identity errors; a token for a name without an account answers Identity's `InvalidToken`, as a wrong token for an account does |

`POST auth/password` acts on the account the token names by id (`sub`), never by name: a name can change, and another account can take the old one. It guards the current password as `POST auth` guards a sign-in. A wrong one answers `400` with Identity's `PasswordMismatch` and counts toward Identity's lockout. A locked-out account is refused before its password is checked, with a `400` whose one error is keyed `UserLockedOut` rather than a `401`, which a client reads as the end of its session. A change that succeeds resets the count, and a new password Identity refuses counts for nothing. The controller has the two protected virtuals of the account controller, `IsBlocked(user)` and `OnPasswordRejected(user)`, so an application with a lockout policy of its own overrides them in both subclasses.

A password change or reset ends the user's refresh tokens, not the access tokens. Both revoke every refresh token of the user, so nothing renews through `auth/refresh-token` after it. An access token issued before the change stays valid until it expires (`JwtTokenOptions.LifeSpan`, 2 hours by default). Without refresh tokens, `auth/refresh` renews a still-valid token for as long as its holder keeps calling it, so a stolen access token outlives the change. Keep `LifeSpan` short and register refresh tokens: `auth/refresh` then renews only within the family a change revokes, so a stolen access token has minutes to be used and cannot be renewed after it. To end every session at the change itself, the application adds a claim of its own holding a fingerprint of Identity's security stamp and compares it with the user's current stamp in the JWT bearer scheme's `OnTokenValidated` event, behind a short cache. A new password changes the stamp, so every token issued before it fails, that of the user who changed it included, who signs in again. The claim holds a hash, never the stamp itself: a token is readable by whoever holds it, and the stamp is the secret Identity's email and phone token providers derive their codes from, which is why the controllers leave it out of every token.

`recover` answers the same for an unknown user, though a known one answers later: it waits on the reset token and the mail send, and answers `500` when the send fails, unless the application's `IEmailSender` queues the mail. Rate-limit `recover` by client. A known user is emailed a link: `siteUrl`, the reset page, with its query string set to `?token=…`, percent-encoded so any query parser (`URLSearchParams`, vue-router's `route.query`) reads it back intact; a query `siteUrl` carried is dropped. The token is a Base64 payload of the Identity reset token plus the username. `reset` decodes that payload and returns `400` when it is malformed.

### `UserControllerBase<TUser>` — route `users`

| Endpoint | Anon | Request body | Success | Failure |
|----------|:----:|--------------|---------|---------|
| `POST users` | | `{ username, password, confirmEmailUrl? }` | `200` | `400` identity errors, or `confirmEmailUrl` not on an allowed origin; `401` or `403` for a caller `CanCreateUser` refuses |
| `POST users/confirm-email` | ✅ | `{ token }` | `200` | `400` malformed token or identity errors; a token for a name without an account answers Identity's `InvalidToken`, as a wrong token for an account does |

`username` is used as both the user name and the email address. When `confirmEmailUrl` is supplied, the new user is emailed that page with its query string set to `?token=…`, percent-encoded like the reset link's: a Base64 payload of the Identity confirmation token plus the username. The confirm page posts that token back as `{ token }`; `confirm-email` reads the user from it and returns `400` on a malformed token. `userName` is accepted and not read, and `password` is accepted for overrides; the base implementation reads neither. A name that is taken answers `400` with Identity's `DuplicateUserName` error and leaves the existing account alone. An override that assigns a role or tenant does so only for an account this call created. A failed confirmation mail throws after the account exists, so it assigns in a `finally`, when the call answered `200` or threw: an override of `Create` that calls the base, guarded by a check that the name was free before the call; a sign-up action that builds its user for the protected overload, only to a user it finds by that user's own `Id`, which an account that existed before does not have.

`POST users` saves `new TUser { UserName, Email }`. A user type with a required column that has no default, or a sign-up action that takes profile fields, builds the user itself and saves it through the protected overload `Create(TUser user, string password, string? confirmEmailUrl, IEmailSender mailer)`, which checks the page, creates the user and mails the link as the action does.

If the confirmation mail fails, `POST users` answers `500` with the user already created, and a repeat answers `400` (`DuplicateUserName`) without mailing. To resend, the app adds an endpoint of its own that mails a fresh link for the existing user (`UserManager.GenerateEmailConfirmationTokenAsync`), checking the page against `AllowedOrigins` with `AccountLinks.FindAllowedPage`, as the base action does.

A `400` comes in one of three bodies: an input that fails model validation gets ASP.NET Core's `ValidationProblemDetails` (errors under `errors`); identity errors, a page on another origin and a `clientApp` the API does not accept get the field errors as the body itself, an identity error keyed by its code (`{ "PasswordTooShort": ["..."] }`), as a locked-out account's `UserLockedOut` is; a malformed token gets a `ProblemDetails` without field errors. A client reads `errors` when present, else the body.

### Input limits

Several of these endpoints are anonymous, so what they read is bounded before anything is done with it.

| Input | Limit | Over it |
|-------|-------|---------|
| `username`, `userName` | 256 characters | `400` from model validation |
| `password`, `currentPassword`, `newPassword` | 1024 characters | `400` from model validation |
| `siteUrl`, `confirmEmailUrl` | 2048 characters | `400` from model validation |
| `token`, `refreshToken` | 4096 characters | `400` from model validation |
| request body | 16 KB | `413`, before the body is read |

The body limit is a `[RequestSizeLimit(16 * 1024)]` on each base action that takes a body, so an action a subclass adds keeps the server's own limit. An override inherits the attribute and can replace it with one of its own. The server applies it (Kestrel, IIS, HTTP.sys); `TestServer` applies none.

### Mailed links: allowed origins

`recover`, and `POST users` with a `confirmEmailUrl`, mail a link to the page the request names, with `?token=…` as
its query string. Whoever controls that page receives the token when the link is followed, so the controllers mail a
link only to a page on an origin the application lists in `AccountEmailOptions`:

```csharp
using Regira.Security.Authentication.Web.Models;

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

| Option | Default | Purpose |
|--------|---------|---------|
| `AllowedOrigins` | empty | the origins (scheme, host and port) the reset and confirmation pages may be on |
| `AllowedPages` | empty | the reset and confirmation pages themselves, as absolute URLs (`https://app.example.com/reset-password`, or a hash route such as `https://app.example.com/#/reset-password`); with any listed, a link opens one of them only |
| `SiteName` | `null` | starts the reset mail's subject: "Example Password Reset" |

- With `AllowedPages` listed, a `siteUrl` or `confirmEmailUrl` must be one of those pages: the same origin, the same path (case-sensitive) and the same fragment; its query is replaced by the token. Without it, any page on an allowed origin gets a link, so list the two pages: a page of the origin that passes its query on, or reports it to an analytics service, would pass the token on. The one list serves both links, so a reset link may open the confirm page and the other way round: neither page may pass on a token it does not use.
- A `siteUrl` or `confirmEmailUrl` on any other origin — another host, scheme or port, or a URL carrying credentials — answers `400` and sends nothing, and `POST users` then creates no user. `recover` checks the page before it looks the user up, so its answer still reveals nothing about accounts.
- With no origin listed, `recover` and a `POST users` with `confirmEmailUrl` throw `InvalidOperationException`, a 500. The `ValidateOnStart()` above moves that failure to startup; an entry that is not an http(s) URL is reported, by name, when a link is first needed. A `POST users` without `confirmEmailUrl` needs no configuration.
- The request's `siteName` is ignored, so a caller cannot choose what the subject says.
- The check runs in the base actions. An override of `RecoverPassword` or `Create` that mails a link of its own instead of calling the base must check the page itself, with `AccountLinks.FindAllowedPage`. So must an endpoint of the application's own on a [minimal-API host](#without-controllers), which reuses the request and token models in `Regira.Security.Authentication.Web.Models` and the sign-in checks and token response in `AccountSignInService<TUser>` (`Regira.Security.Authentication.Web.Services`), which the controller delegates to. The input limits do not come with the models: on an endpoint the application writes, their `[Required]` and maximum lengths run only with `services.AddValidation()` (.NET 10 and later), and the 16 KB body limit only with `.WithMetadata(new RequestSizeLimitAttribute(16 * 1024))`. Revoking the refresh tokens after a password change or reset is the endpoint's own step too. `FindAllowedPage(url)` returns the page only when it is on an allowed origin, and `WithToken(token)` adds the percent-encoded token, the Base64 of the UTF-8 JSON of a `UserTokenModel` (`System.Text.Json` defaults, so PascalCase keys). To change only a mail's wording or layout, wrap the `IEmailSender`: it receives the subject and the body, link included.
- A development front-end's origin, such as `http://localhost:5173`, belongs in `appsettings.Development.json` only.

### OpenAPI document transformers (`Security.Authentication.Web`)

`Regira.Security.Authentication.Web.OpenApi.Transformers` describes the API's authentication in the generated
OpenAPI document (.NET 10). Two transformers are enough whatever the scheme count — the first declares the schemes,
which is what makes the Swagger/Scalar authentication prompt appear; the second records **which** operations need
one, without which a generated client cannot tell a public endpoint from a guarded one.

| Transformer | Registration | Emits |
|---|---|---|
| `AuthenticationSchemeDocumentTransformer` | `AddDocumentTransformer<…>()` | `components.securitySchemes` for **every** registered scheme, from the descriptor each contributes at registration |
| `SecurityRequirementOperationTransformer` | `AddOperationTransformer<…>()` | a per-operation `security` requirement, resolving a forwarding policy scheme to the schemes behind it |

Cookie has no dedicated OpenAPI security type; it is emitted as an API key with `in: cookie`, the accepted
convention. Adding a scheme needs no transformer change.

<!-- no-compile -->
```csharp
using Regira.Security.Authentication.Web.OpenApi.Transformers;   // package Regira.Security.Authentication.Web

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<AuthenticationSchemeDocumentTransformer>();
    options.AddOperationTransformer<SecurityRequirementOperationTransformer>();
});
```

An operation counts as guarded when its endpoint carries authorization metadata and no `[AllowAnonymous]` —
the same reading the authorization middleware performs, so a global
`MapControllers().RequireAuthorization()` with a few `[AllowAnonymous]` actions is described accurately. The
scheme named on `[Authorize(AuthenticationSchemes = …)]` wins; otherwise the default authenticate scheme is
used, and a guarded operation for which no scheme resolves is logged as a warning.

### Security notes

- **Apply the global auth requirement** when mapping the controllers (above) — they carry no `[Authorize]`, so without it an action a subclass adds is open to any caller. `POST users` refuses a caller without a user on its own, and any signed-in user may create accounts until `CanCreateUser` is overridden.
- **Give each application its own signing secret**, and set `Authority` and `Audience`: sign-in refuses a `clientApp` that is not a configured audience, and a token from another application is refused even where a secret is shared — see [JWT Authentication](jwt.md#jwttokenoptions).
- **A password change does not end issued access tokens** — keep `LifeSpan` short with refresh tokens registered (above).
- The authenticate failure response reads the same for an unknown user name, a locked-out account and a wrong password (`isLockedOut: false`) unless `RevealsLockout` is overridden, and each checks one password, so the time taken does not tell them apart either. Rate-limit `auth` by client.
- **List only your own front-end origins** in `AccountEmailOptions.AllowedOrigins`: a mailed link hands its token to the page it opens.
- **Rate-limit the anonymous endpoints that cost something:** `auth/refresh-token` (its token is the credential) and `auth/password/recover` (it mails the named account on every call, and answers a known name more slowly unless the `IEmailSender` queues the mail). Limit by client, not by account, so a `429` reveals no more than the `200` does.
- Recover / confirm tokens travel in the email body and in the `siteUrl` / `confirmEmailUrl` query string; query strings can surface in server logs, browser history and referrers, so prefer short token lifetimes.

---

## Overview

1. [Index](../README.md) — Overview, projects, and choosing a scheme
1. [Encryption & Hashing](cryptography.md) — Symmetric encryption, PBKDF2 and BCrypt password hashing
1. [JWT Authentication](jwt.md) — Self-issued bearer tokens, claims, and refresh tokens
1. [API Key Authentication](api-keys.md) — Key-based auth for machine callers
1. [External Identity Providers](external-auth.md) — Validating external bearer tokens; OpenID Connect sign-in
1. [Cookie Authentication](cookies.md) — Cookie-backed sessions
1. [Composing Multiple Schemes](schemes.md) — Running several schemes side by side
1. **[Pre-built Auth Controllers](controllers.md)** — Account, password and user endpoints
1. [Practical Examples](examples.md) — Complete implementation examples

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
