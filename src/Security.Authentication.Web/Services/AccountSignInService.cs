using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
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
    /// For a host that issues no JWT (a cookie session): the sign-in checks and the lockout members only;
    /// <see cref="CreateSuccessResponse"/> and <see cref="CreateRenewalResponse"/> throw <see cref="InvalidOperationException"/>.
    /// DI picks it where no <see cref="ITokenHelper"/> is registered.
    /// </summary>
    public AccountSignInService(UserManager<TUser> userManager, IServiceProvider services)
        : this(NoTokenHelper.Instance, userManager, services)
    {
    }

    private sealed class NoTokenHelper : ITokenHelper
    {
        public static readonly NoTokenHelper Instance = new();
        private static InvalidOperationException NoTokens()
            => new($"This {nameof(AccountSignInService<TUser>)} was built without an {nameof(ITokenHelper)}: register AddJwtAuthentication to issue tokens.");
        public string Create(IEnumerable<Claim> claims, string? audience = null, int? lifeSpan = null) => throw NoTokens();
        public Task<bool> Validate(string token) => throw NoTokens();
    }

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

    // as AddJwtAuthentication validates: the non-blank entries of Audiences replace the single Audience, and an
    // Audiences list naming none leaves Audience in force
    private static string[] AcceptedAudiences(JwtTokenOptions options)
    {
        var listed = options.Audiences?.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() ?? [];
        return listed.Length > 0 ? listed : !string.IsNullOrWhiteSpace(options.Audience) ? [options.Audience] : [];
    }

    /// <summary>
    /// Mints the sign-in response, including a refresh token when an <c>IRefreshTokenService</c> is registered.
    /// Without one, the body is byte-identical to what it was before refresh tokens existed.
    /// <para>
    /// With refresh tokens it begins a new family, with a new absolute lifetime: call it only after a sign-in that
    /// proved the user's credential. A renewal from an access token goes through <see cref="CreateRenewalResponse"/>.
    /// </para>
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

    /// <summary>
    /// Renews the access token of <paramref name="caller"/>, the principal of a still-valid bearer token, for the user
    /// it names (<c>POST auth/refresh</c>). <paramref name="claimsResolver"/> reads that user's claims as they are now,
    /// or null when the user is gone or may not sign in (a lockout, <see cref="CanSignIn"/>), which refuses the renewal.
    /// <para>
    /// Without an <c>IRefreshTokenService</c>, a new token for the caller's audience. With one, the caller's
    /// refresh-token family decides: a new access token, without a refresh token, while the family's newest refresh
    /// token is active, expiring no later than it; null for a token without a family, or a family whose newest refresh
    /// token is revoked or expired. A user the resolver refuses ends the family, as at <c>auth/refresh-token</c>.
    /// Answer <c>401</c> on null. A renewal never goes through <see cref="CreateSuccessResponse"/>, which begins a new
    /// family each time.
    /// </para>
    /// </summary>
    public async Task<AuthenticateResponseDto?> CreateRenewalResponse(ClaimsPrincipal caller, Func<string, Task<IEnumerable<Claim>?>> claimsResolver)
    {
        var userId = caller.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(userId))
        {
            return null;
        }

        var refreshTokenService = services.GetService<IRefreshTokenService>();
        if (refreshTokenService == null)
        {
            var claims = await claimsResolver(userId);
            return claims == null
                ? null
                : new AuthenticateResponseDto
                {
                    IsAuthenticated = true,
                    Token = tokenHelper.Create(TokenClaims(claims), caller.FindFirstValue("aud"))
                };
        }

        var familyId = caller.FindFirstValue(RefreshTokenService.FamilyClaimType);
        var renewed = string.IsNullOrWhiteSpace(familyId)
            ? null
            : await refreshTokenService.Renew(familyId, userId, async id => await claimsResolver(id) is { } claims ? TokenClaims(claims).ToArray() : null);
        if (renewed == null)
        {
            LogRefusedRenewal(refreshTokenService, userId, familyId);
            return null;
        }

        return new AuthenticateResponseDto
        {
            IsAuthenticated = true,
            Token = renewed.AccessToken,
            ExpiresAt = renewed.AccessTokenExpiresAt
        };
    }

    private static readonly ConcurrentDictionary<Type, bool> WarnedMissingMembers = new();

    /// <summary>
    /// The refusal stays the client's ordinary <c>401</c>; the log says why. A service or store of the app's own that
    /// predates the renewal leaves its member on the interface's default, which refuses every renewal: warned once per
    /// type, naming the member.
    /// </summary>
    private void LogRefusedRenewal(IRefreshTokenService refreshTokenService, string userId, string? familyId)
    {
        var logger = services.GetService<ILoggerFactory>()?.CreateLogger<AccountSignInService<TUser>>();
        if (logger == null)
        {
            return;
        }

        var missing = UsesInterfaceDefault(refreshTokenService.GetType(), typeof(IRefreshTokenService), nameof(IRefreshTokenService.Renew))
            ? (Type: refreshTokenService.GetType(), Member: $"{nameof(IRefreshTokenService)}.{nameof(IRefreshTokenService.Renew)}")
            : refreshTokenService is RefreshTokenService && services.GetService<IRefreshTokenStore>() is { } store
                && UsesInterfaceDefault(store.GetType(), typeof(IRefreshTokenStore), nameof(IRefreshTokenStore.FindNewestUnrevokedInFamily))
                ? (Type: store.GetType(), Member: $"{nameof(IRefreshTokenStore)}.{nameof(IRefreshTokenStore.FindNewestUnrevokedInFamily)}")
                : default;
        if (missing.Type != null && WarnedMissingMembers.TryAdd(missing.Type, true))
        {
            logger.LogWarning("POST auth/refresh refuses every renewal: {Type} does not implement {Member}, so its default refuses. " +
                "Implement it; POST auth/refresh-token is unaffected.", missing.Type.FullName, missing.Member);
        }

        logger.LogDebug("POST auth/refresh refused for user {UserId}: the token carries no refresh-token family, or the family's newest refresh token is not active ({FamilyId}).",
            userId, familyId);
    }

    /// <summary>Whether <paramref name="type"/> leaves <paramref name="method"/> of <paramref name="contract"/> on its default implementation.</summary>
    private static bool UsesInterfaceDefault(Type type, Type contract, string method)
    {
        if (!contract.IsAssignableFrom(type) || type.IsInterface)
        {
            return false;
        }
        var map = type.GetInterfaceMap(contract);
        var index = Array.FindIndex(map.InterfaceMethods, m => m.Name == method);
        return index >= 0 && map.TargetMethods[index].DeclaringType == contract;
    }

    /// <summary>
    /// Whether <see cref="CreateBlockedResponse"/> tells a blocked account it is locked out: <c>isLockedOut: true</c> and
    /// Identity's <c>lockedOutEnd</c>. <c>false</c> by default, so a blocked account answers as an unknown name and a
    /// wrong password do, and the answer does not tell that the name exists. Set it for a client that tells its user when
    /// to try again, at the cost of telling any caller which names have an account. <c>AccountControllerBase</c> sets it
    /// from its own <c>RevealsLockout</c>.
    /// </summary>
    public bool RevealsLockout { get; set; }

    /// <summary>
    /// Counts a wrong password toward Identity's lockout (<c>UserManager.AccessFailedAsync</c>), so that wrong passwords
    /// sent at once each count: an update the store refuses for a concurrent one (<c>ConcurrencyFailure</c>) is retried
    /// on the user as stored, read in a scope of its own, outside any transaction of the request, so the count stays
    /// when the request rolls back. Call it for every wrong password of an account that is not blocked.
    /// </summary>
    public Task AccessFailed(TUser user) => LockoutCounter.AccessFailed(userManager, user, services);

    /// <summary>
    /// The <c>401</c> body for a blocked account: as for an unknown name and a wrong password
    /// (<c>CreateFailedResponse(false)</c>) unless <see cref="RevealsLockout"/>, then <c>isLockedOut: true</c> with
    /// <paramref name="lockedOutEnd"/>.
    /// </summary>
    public AuthenticateResponseDto CreateBlockedResponse(DateTimeOffset? lockedOutEnd)
        => RevealsLockout ? CreateFailedResponse(true, lockedOutEnd) : CreateFailedResponse(false);

    // per hasher type and Identity's hasher options, so a host with another iteration count makes its own
    private static readonly ConcurrentDictionary<(Type Hasher, int Iterations, PasswordHasherCompatibilityMode Mode), string> DummyHashes = new();
    private static readonly ConcurrentDictionary<Type, bool> WarnedFailingHashers = new();

    /// <summary>
    /// Checks <paramref name="password"/> against a hash no password matches, made once per process for the configured
    /// <c>IPasswordHasher</c> and its options, and returns <c>false</c>. Call it for an unknown name, and for a blocked
    /// account with that account as <paramref name="user"/>, so every refused sign-in costs one password check, as a
    /// wrong password does: otherwise a caller who measures the answer tells an open account, and one that just locked,
    /// from an unknown name. Without <paramref name="user"/> the hasher gets a stand-in user with a random name and email.
    /// A hasher that throws is logged once per type, the check is made again with Identity's own
    /// <c>PasswordHasher</c> and the host's <c>PasswordHasherOptions</c>, so the refusal still costs one password check,
    /// and the answer stays <c>false</c>.
    /// </summary>
    /// <remarks>
    /// Three gaps remain, which it does not close: an account without a password (external sign-in only) answers a wrong
    /// password at once, as Identity checks no hash for it; an account whose hash was written with fewer iterations
    /// (Identity before .NET 7 wrote 10,000) answers faster until its next successful sign-in rehashes it; and after a
    /// hasher threw, the check costs what Identity's hasher costs at the host's options, which matches the host's
    /// hasher only when the two cost about the same.
    /// </remarks>
    public Task<bool> VerifyWithoutAccount(string? password, TUser? user = null)
    {
        var hasher = userManager.PasswordHasher;
        user ??= DummyUser();
        var options = services.GetService<IOptions<PasswordHasherOptions>>()?.Value;
        try
        {
            CheckAgainstDummy(hasher, options, user, password);
        }
        catch (Exception ex)
        {
            if (WarnedFailingHashers.TryAdd(hasher.GetType(), true))
            {
                services.GetService<ILoggerFactory>()?.CreateLogger<AccountSignInService<TUser>>()
                    .LogWarning(ex, "{Hasher} threw on a password check for a refused sign-in; the sign-in is refused all the same, after a check with Identity's own hasher.", hasher.GetType().FullName);
            }
            // Identity's own hasher with the host's options, so the refusal still costs one password check
            CheckAgainstDummy(new PasswordHasher<TUser>(options != null ? Options.Create(options) : null), options, user, password);
        }
        return Task.FromResult(false);
    }

    private static void CheckAgainstDummy(IPasswordHasher<TUser> hasher, PasswordHasherOptions? options, TUser user, string? password)
    {
        var key = (hasher.GetType(), options?.IterationCount ?? 0, options?.CompatibilityMode ?? default);
        var hash = DummyHashes.GetOrAdd(key, _ => hasher.HashPassword(user, Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))));
        hasher.VerifyHashedPassword(user, hash, password ?? string.Empty);
    }

    private static TUser DummyUser()
    {
        TUser user;
        try
        {
            user = (TUser)Activator.CreateInstance(typeof(TUser), nonPublic: true)!;
        }
        catch (Exception ex) when (ex is MissingMethodException or System.Reflection.TargetInvocationException or MemberAccessException)
        {
            user = (TUser)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(TUser));
        }
        // a hasher may read the user, as one salted with the name does: a stand-in with values, like any account
        var name = "u" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        user.Id ??= Guid.NewGuid().ToString();
        user.UserName = name;
        user.NormalizedUserName = name.ToUpperInvariant();
        user.Email = name + "@invalid";
        user.NormalizedEmail = user.Email.ToUpperInvariant();
        user.SecurityStamp ??= Guid.NewGuid().ToString();
        return user;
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
