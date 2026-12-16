using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Web.Models;
using System.Security.Claims;

namespace Regira.Security.Authentication.Web.Services;

/// <summary>
/// The sign-in checks and the token response of <c>AccountControllerBase</c>, for a host that maps its own account
/// endpoints (minimal APIs) or a second credential of its own. The controller delegates to it, so both answer alike.
/// <para>
/// Constructible by DI as it is (<c>services.AddScoped&lt;AccountSignInService&lt;AppUser&gt;&gt;()</c>): the optional
/// services — refresh tokens, a custom <see cref="IUserConfirmation{TUser}"/>, the Identity options — are read from
/// <paramref name="services"/>, the request's scope.
/// </para>
/// </summary>
public class AccountSignInService<TUser>(ITokenHelper tokenHelper, UserManager<TUser> userManager, IServiceProvider services)
    where TUser : IdentityUser<string>
{
    /// <summary>
    /// Whether <see cref="SignInOptions"/> let the user sign in, as <c>SignInManager.CanSignInAsync</c> decides: a
    /// confirmed email, phone number or account, where the options require one. The account is confirmed when the
    /// registered <see cref="IUserConfirmation{TUser}"/> says so, and by its address otherwise. Check it after the
    /// credential, before a token is issued.
    /// </summary>
    public async Task<bool> CanSignIn(TUser user)
    {
        var options = userManager.Options.SignIn;
        if (options.RequireConfirmedEmail && !await userManager.IsEmailConfirmedAsync(user))
        {
            return false;
        }
        if (options.RequireConfirmedPhoneNumber && !await userManager.IsPhoneNumberConfirmedAsync(user))
        {
            return false;
        }
        if (options.RequireConfirmedAccount)
        {
            var confirmation = services.GetService<IUserConfirmation<TUser>>() ?? new DefaultUserConfirmation<TUser>();
            return await confirmation.IsConfirmedAsync(userManager, user);
        }
        return true;
    }

    /// <summary>
    /// Whether a sign-in may name <paramref name="audience"/> for its token: one of the audiences the registered JWT
    /// scheme accepts (<see cref="JwtTokenOptions.Audiences"/>, or else <see cref="JwtTokenOptions.Audience"/>),
    /// compared ordinally; with several schemes registered, one of any of them. Any value passes when no audience is
    /// configured. No audience (<c>null</c> or whitespace) gives a token for the configured <see cref="JwtTokenOptions.Audience"/>,
    /// so it passes only where such a token validates: when no audience is configured, or when <c>Audience</c> is one of
    /// the audiences its scheme accepts; an API with only an <c>Audiences</c> list has its clients name one. With several
    /// schemes registered, a missing audience passes when any scheme's <c>Audience</c> validates, while the token carries
    /// the <c>Audience</c> of the last-registered scheme's token helper. Check it before the user is looked up, so a
    /// refusal says nothing about the account. <c>ITokenHelper.Create</c> itself writes whatever non-blank audience it
    /// is given, so a caller's value that skips this check can name another application's.
    /// </summary>
    public bool IsAllowedAudience(string? audience)
    {
        var schemes = services.GetServices<JwtTokenOptions>().ToArray();
        if (string.IsNullOrWhiteSpace(audience))
        {
            return schemes.All(options => AcceptedAudiences(options).Length == 0)
                || schemes.Any(options => !string.IsNullOrWhiteSpace(options.Audience) && AcceptedAudiences(options).Contains(options.Audience, StringComparer.Ordinal));
        }

        var audiences = schemes.SelectMany(AcceptedAudiences).ToArray();
        return audiences.Length == 0 || audiences.Contains(audience, StringComparer.Ordinal);
    }

    // as AddJwtAuthentication validates: an Audiences list replaces the single Audience
    private static string[] AcceptedAudiences(JwtTokenOptions options)
        => options.Audiences?.ToArray() ?? (!string.IsNullOrWhiteSpace(options.Audience) ? [options.Audience] : []);

    /// <summary>
    /// Mints the sign-in response, including a refresh token when an <c>IRefreshTokenService</c> is registered.
    /// Without one, the body is byte-identical to what it was before refresh tokens existed.
    /// </summary>
    public async Task<AuthenticateResponseDto> CreateSuccessResponse(IEnumerable<Claim> claims, string? audience, string userId)
    {
        var claimList = TokenClaims(claims).ToArray();

        var refreshTokenService = services.GetService<IRefreshTokenService>();
        if (refreshTokenService != null)
        {
            var pair = await refreshTokenService.Issue(userId, claimList, audience);
            return new AuthenticateResponseDto
            {
                IsAuthenticated = true,
                Token = pair.AccessToken,
                ExpiresAt = pair.AccessTokenExpiresAt,
                RefreshToken = pair.RefreshToken
            };
        }

        return new AuthenticateResponseDto
        {
            IsAuthenticated = true,
            Token = tokenHelper.Create(claimList, audience)
        };
    }

    /// <summary>The refused sign-in's response; <c>with { IsNotAllowed = true }</c> when <see cref="CanSignIn"/> refused it.</summary>
    public static AuthenticateResponseDto CreateFailedResponse(bool? isLockedOut = null, DateTimeOffset? lockedOutEnd = null)
        => new()
        {
            IsLockedOut = isLockedOut,
            // datetime without timezone
            LockedOutEnd = lockedOutEnd.HasValue ? new DateTime(lockedOutEnd.Value.Ticks) : null
        };

    /// <summary>
    /// The claims a token may carry: the principal's, less Identity's security stamp. A JWT is signed, not encrypted, so
    /// whoever holds one can read it — and the stamp is the secret Identity's email and phone token providers derive
    /// their one-time codes from. Nothing validates it on a bearer request either, so leaving it out costs nothing.
    /// </summary>
    public IEnumerable<Claim> TokenClaims(IEnumerable<Claim> claims)
    {
        var stampClaimType = services.GetService<IOptions<IdentityOptions>>()?.Value.ClaimsIdentity.SecurityStampClaimType
            ?? new ClaimsIdentityOptions().SecurityStampClaimType;
        return claims.Where(claim => claim.Type != stampClaimType);
    }
}
