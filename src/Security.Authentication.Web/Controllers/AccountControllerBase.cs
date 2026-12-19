using Duende.IdentityModel;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Web.Constants;
using Regira.Security.Authentication.Web.Models;
using Regira.Security.Authentication.Web.Services;
using Regira.Web.Utilities;
using System.Security.Claims;

namespace Regira.Security.Authentication.Web.Controllers;

[ApiController]
[Route("auth")]
public abstract class AccountControllerBase<TUser>(ITokenHelper tokenHelper, UserManager<TUser> userManager, IUserClaimsPrincipalFactory<TUser> claimsFactory, ILogger? logger = null) : ControllerBase
    where TUser : IdentityUser<string>
{
    /// <summary>
    /// Resolved per request rather than injected, so the constructor signature every consumer already calls stays
    /// unchanged — and so a host that never registered refresh tokens is indistinguishable from before.
    /// </summary>
    private IRefreshTokenService? RefreshTokenService => HttpContext.RequestServices.GetService<IRefreshTokenService>();

    private static readonly IServiceProvider NoServices = new ServiceCollection().BuildServiceProvider();
    /// <summary>
    /// The sign-in checks and token response, shared with a minimal-API host; built per request from its services, so
    /// the constructor stays unchanged.
    /// </summary>
    private AccountSignInService<TUser> SignInService => new(tokenHelper, userManager, HttpContext?.RequestServices ?? NoServices) { RevealsLockout = RevealsLockout };

    /// <inheritdoc cref="AccountSignInService{TUser}.CanSignIn"/>
    /// <remarks>A sign-in action of a subclass (a second credential) checks it before it issues a token, as the actions here do.</remarks>
    protected Task<bool> CanSignIn(TUser user) => SignInService.CanSignIn(user);

    /// <inheritdoc cref="AccountSignInService{TUser}.IsAllowedAudience"/>
    /// <remarks>A sign-in action of a subclass that takes <c>clientApp</c> checks it first, as <c>Authenticate</c> does.</remarks>
    protected bool IsAllowedAudience(string? audience) => SignInService.IsAllowedAudience(audience);

    /// <summary>
    /// Whether the account is refused before its password is checked: <c>Authenticate</c> answers it as locked out, and
    /// <c>Refresh</c> and <c>RefreshToken</c> renew nothing for it. Identity's lockout by default
    /// (<c>UserManager.IsLockedOutAsync</c>). Override it, with <see cref="OnPasswordRejected"/>, for a policy of the
    /// app's own, such as slowing sign-ins down instead of locking the account. The refusal still answers and logs
    /// Identity's lockout end (<c>GetLockoutEndDateAsync</c>), and a successful sign-in resets Identity's failed count
    /// only, so a policy that counts failures in a store of its own lets them expire with time.
    /// </summary>
    protected virtual Task<bool> IsBlocked(TUser user) => userManager.IsLockedOutAsync(user);

    /// <summary>
    /// Runs when <c>Authenticate</c> receives a wrong password for an account that is not blocked. Counts a failed
    /// attempt toward Identity's lockout by default (<see cref="AccountSignInService{TUser}.AccessFailed"/>); wrong
    /// passwords sent at once each count, as an update the store refuses for a concurrent one is retried on the user as
    /// stored.
    /// </summary>
    protected virtual Task OnPasswordRejected(TUser user) => SignInService.AccessFailed(user);

    /// <summary>
    /// Whether <c>Authenticate</c> tells a blocked account it is locked out: <c>isLockedOut: true</c> and Identity's
    /// <c>lockedOutEnd</c> in the <c>401</c>. <c>false</c> by default, so a blocked account answers as an unknown name
    /// and a wrong password do, and the answer does not tell that the name exists; the refusal is still logged.
    /// Override it to return <c>true</c> for a client that tells its user when to try again, at the cost of telling
    /// any caller which names have an account. It sets <see cref="AccountSignInService{TUser}.RevealsLockout"/>, whose
    /// <see cref="AccountSignInService{TUser}.CreateBlockedResponse"/> builds the answer.
    /// </summary>
    protected virtual bool RevealsLockout => false;

    [AllowAnonymous]
    [HttpPost]
    [Route("", Name = RouteNames.Authenticate)]
    [RequestSizeLimit(AccountInputLimits.RequestBody)]
    public virtual async Task<IActionResult> Authenticate([FromBody] AuthenticateInput model, [FromQuery] string? clientApp = null)
    {
        // optional: without it the token carries the configured audience (Jwt:Audience), where a token for that one
        // validates. Checked before the user is looked up, so the answer says nothing about the account
        clientApp = string.IsNullOrWhiteSpace(clientApp) ? null : clientApp;
        if (!IsAllowedAudience(clientApp))
        {
            ModelState.AddModelError(nameof(clientApp), clientApp == null
                ? "Name one of the API's audiences in clientApp."
                : "The client application is not an audience of this API.");
            return BadRequest(ModelState);
        }

        bool? isLockedOut = null;
        DateTimeOffset? lockedOutEnd = null;

        var signIn = SignInService;
        var user = await userManager.FindByNameAsync(model.Username);
        if (user == null)
        {
            // one password check for every refusal, so the time taken does not tell an unknown name from a wrong password
            await signIn.VerifyWithoutAccount(model.Password);
        }
        else
        {
            isLockedOut = await IsBlocked(user);
            if (isLockedOut == false)
            {
                bool isAuthenticated = await userManager.CheckPasswordAsync(user, model.Password);
                // checked after the password: only a caller who knows it learns why the account is refused
                if (isAuthenticated && !await CanSignIn(user))
                {
                    return StatusCode(StatusCodes.Status401Unauthorized, CreateFailedResponse(false) with { IsNotAllowed = true });
                }
                if (isAuthenticated)
                {
                    // clear any previously accumulated failed-attempt count (no-op when already 0)
                    await userManager.ResetAccessFailedCountAsync(user);
                    var principal = await claimsFactory.CreateAsync(user);
                    return Ok(await CreateSuccessResponse(principal.Claims, clientApp, user.Id));
                }
                // authentication failed
                await OnPasswordRejected(user);
            }
            else
            {
                // nor a blocked account from an open one
                await signIn.VerifyWithoutAccount(model.Password, user);
                lockedOutEnd = await userManager.GetLockoutEndDateAsync(user);
                logger?.LogWarning("User {UserId} {IpAddress} locked out until {LockoutEnd:HH:mm:ss}", user.Id, Request.GetIPAddress(), lockedOutEnd);
            }
        }

        // false for an unknown name too, so the body does not tell it apart from a wrong password; a blocked account
        // answers alike unless RevealsLockout
        return isLockedOut == true
            ? StatusCode(StatusCodes.Status401Unauthorized, signIn.CreateBlockedResponse(lockedOutEnd))
            : StatusCode(StatusCodes.Status401Unauthorized, CreateFailedResponse(false));
    }

    [HttpPost("validate")]
    public virtual async Task<IActionResult> Validate()
    {
        if (User.Identity?.IsAuthenticated ?? false)
        {
            // a token without a user id, or with a blank one, names no account
            if (User.FindUserId() is not { } userId || string.IsNullOrWhiteSpace(userId))
            {
                return Unauthorized();
            }
            var exists = await userManager.FindByIdAsync(userId) != null;
            return exists ? NoContent() : Forbid();
        }

        return Unauthorized();
    }
    /// <summary>
    /// Renews a <em>still-valid</em> access token with the user's claims as they are now. Without refresh tokens, a new
    /// token for the same audience. With refresh tokens registered, a new access token only while the newest refresh
    /// token of the family the token was issued with is active: not revoked (a replayed refresh token, a sign-out, a
    /// password change, a blocked user) and not expired. It returns no refresh token and extends nothing; a token
    /// without a family, or whose family has ended, answers <c>401</c>. An override renews through
    /// <see cref="CreateRenewalResponse()"/>.
    /// </summary>
    [HttpPost("refresh")]
    public virtual async Task<IActionResult> Refresh()
    {
        var renewed = await CreateRenewalResponse();
        if (renewed == null)
        {
            return Unauthorized(new
            {
                isAuthenticated = false
            });
        }
        return Ok(renewed);
    }

    /// <summary>
    /// Exchanges a refresh token for a new access token. Distinct from <see cref="Refresh"/>, which renews a token that
    /// is <em>still valid</em> and so cannot help once the access token has expired — the one moment a refresh is
    /// actually needed.
    /// <para>
    /// Anonymous by necessity: the refresh token <b>is</b> the credential, and the expired access token that came with
    /// it would fail authentication. Rate-limit this endpoint.
    /// </para>
    /// <para>
    /// Answers <c>404</c> when no <c>IRefreshTokenService</c> is registered, so a host that has not opted in exposes
    /// nothing new rather than a route that 500s.
    /// </para>
    /// </summary>
    [AllowAnonymous]
    [HttpPost("refresh-token")]
    [RequestSizeLimit(AccountInputLimits.RequestBody)]
    public virtual async Task<IActionResult> RefreshToken([FromBody] RefreshTokenInput model)
    {
        var refreshTokenService = RefreshTokenService;
        if (refreshTokenService == null)
        {
            return NotFound();
        }

        // Re-read the user on every refresh: a role removed an hour ago must not still be in force, and a disabled
        // account, or one the sign-in options now refuse, must not keep working until its refresh token happens to expire.
        var pair = await refreshTokenService.Refresh(model.RefreshToken, ResolveUserClaims);

        if (pair == null)
        {
            return StatusCode(StatusCodes.Status401Unauthorized, CreateFailedResponse());
        }

        return Ok(new AuthenticateResponseDto
        {
            IsAuthenticated = true,
            Token = pair.AccessToken,
            ExpiresAt = pair.AccessTokenExpiresAt,
            RefreshToken = pair.RefreshToken
        });
    }


    [HttpGet("personal-data")]
    public virtual async Task<IActionResult> GetPersonalData()
    {
        // a host without a global authorization requirement lets a request in that carries no user
        var userId = User.Identity?.IsAuthenticated == true ? User.FindUserId() : null;
        var user = string.IsNullOrEmpty(userId) ? null : await userManager.FindByIdAsync(userId);
        if (user == null)
        {
            return Unauthorized();
        }
        var principal = await claimsFactory.CreateAsync(user);
        var personalDataClaimTypes = new[]
        {
            JwtClaimTypes.GivenName, JwtClaimTypes.FamilyName
        };
        var personalData = principal.Claims.Where(c => personalDataClaimTypes.Contains(c.Type))
            .ToDictionary(x => x.Type, x => x.Value);
        return Ok(personalData);
    }


    protected AuthenticateResponseDto CreateFailedResponse(bool? isLockedOut = null, DateTimeOffset? lockedOutEnd = null)
        => AccountSignInService<TUser>.CreateFailedResponse(isLockedOut, lockedOutEnd);
    /// <inheritdoc cref="AccountSignInService{TUser}.CreateSuccessResponse"/>
    /// <remarks>
    /// <paramref name="userId"/> is deliberately required — a refresh token has to be tied to a user, and an optional
    /// parameter here would make the two overloads ambiguous at two arguments and let a caller silently take the path
    /// that issues no refresh token.
    /// </remarks>
    protected Task<AuthenticateResponseDto> CreateSuccessResponse(IEnumerable<Claim> claims, string? audience, string userId)
        => SignInService.CreateSuccessResponse(claims, audience, userId);

    /// <summary>
    /// The original signature, kept source-compatible for a subclass that calls it. Issues no refresh token — there is
    /// no user id here to tie one to.
    /// </summary>
    protected AuthenticateResponseDto CreateSuccessResponse(IEnumerable<Claim> claims, string? audience = null)
        => new()
        {
            IsAuthenticated = true,
            Token = tokenHelper.Create(TokenClaims(claims), audience)
        };

    /// <summary>
    /// The renewal of <c>Refresh</c>, for an override of it or a renewal route of the subclass's own: the signed-in
    /// caller's access token renewed with the user's claims as they are now (<see cref="ResolveUserClaims"/>), within
    /// the caller's refresh-token family when refresh tokens are registered. Null refuses it: answer <c>401</c>. A
    /// renewal never calls <c>CreateSuccessResponse</c>, which begins a new refresh-token family each time.
    /// </summary>
    protected Task<AuthenticateResponseDto?> CreateRenewalResponse() => SignInService.CreateRenewalResponse(User, ResolveUserClaims);

    /// <summary>
    /// The token claims of the user with this id as they are now, or null when the user is gone, blocked
    /// (<see cref="IsBlocked"/>) or refused by the sign-in options (<see cref="CanSignIn"/>). Both renewals read the
    /// user through it on every call, and a null ends the refresh-token family.
    /// </summary>
    protected async Task<IEnumerable<Claim>?> ResolveUserClaims(string userId)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user == null || await IsBlocked(user) || !await CanSignIn(user))
        {
            return null;
        }

        return TokenClaims((await claimsFactory.CreateAsync(user)).Claims);
    }

    /// <inheritdoc cref="AccountSignInService{TUser}.TokenClaims"/>
    protected IEnumerable<Claim> TokenClaims(IEnumerable<Claim> claims) => SignInService.TokenClaims(claims);
}
