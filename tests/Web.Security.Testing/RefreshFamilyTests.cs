using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using Regira.Security.Authentication.Web.Models;
using Shouldly;
using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Web.Security.Testing.Infrastructure;
using Web.Security.Testing.Infrastructure.Identity;
using Xunit;

namespace Web.Security.Testing;

/// <summary>
/// A refresh-token family begins only at a sign-in, and everything renewed from it ends with it. With refresh tokens
/// registered, <c>POST auth/refresh</c> renews an access token only while the family's newest refresh token is active:
/// it returns no refresh token, extends nothing, and answers <c>401</c> once the family is revoked (replay, sign-out,
/// password change, a blocked user) or its newest refresh token has expired. Without refresh tokens it renews as before.
/// </summary>
public class RefreshFamilyTests : IClassFixture<TestingWebApplicationFactory<RefreshTokenStartup>>, IClassFixture<TestingWebApplicationFactory<IdentityStartup>>
{
    private const string Password = "Pass1";

    private readonly WebApplicationFactory<RefreshTokenStartup> _withRefresh;
    private readonly WebApplicationFactory<IdentityStartup> _withoutRefresh;

    public RefreshFamilyTests(TestingWebApplicationFactory<RefreshTokenStartup> withRefresh, TestingWebApplicationFactory<IdentityStartup> withoutRefresh)
    {
        _withRefresh = withRefresh.WithWebHostBuilder(b => b.UseSolutionRelativeContentRoot("tests"));
        _withoutRefresh = withoutRefresh.WithWebHostBuilder(b => b.UseSolutionRelativeContentRoot("tests"));
    }

    // --- an access token renews within its family, and starts none ---------------------------------------------------

    [Fact]
    public async Task An_Access_Token_Renews_Within_Its_Family_And_Gets_No_Refresh_Token()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var family = await Record(signedIn.RefreshToken!);
        Family(signedIn.Token!).ShouldBe(family.FamilyId);

        var renewed = await RefreshWithAccessToken(_withRefresh, signedIn.Token!);

        renewed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = JsonDocument.Parse(await renewed.Content.ReadAsStringAsync()).RootElement;
        json.TryGetProperty("refreshToken", out _).ShouldBeFalse();
        var token = json.GetProperty("token").GetString()!;
        Family(token).ShouldBe(family.FamilyId);
        (await Validate(_withRefresh, token)).ShouldBe(HttpStatusCode.NoContent);
        // the renewed token renews too, still within the same family
        var again = await RefreshWithAccessToken(_withRefresh, token);
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        Family((await again.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!.Token!).ShouldBe(family.FamilyId);
    }

    [Fact]
    public async Task Rotation_Keeps_The_Family_And_Its_Absolute_Expiry()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var family = await Record(signedIn.RefreshToken!);

        var rotated = await RefreshWithRefreshToken(signedIn.RefreshToken!);

        rotated.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await rotated.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
        var successor = await Record(body.RefreshToken!);
        successor.FamilyId.ShouldBe(family.FamilyId);
        successor.FamilyExpiresAt.ShouldBe(family.FamilyExpiresAt);
        Family(body.Token!).ShouldBe(family.FamilyId);
    }

    [Fact]
    public async Task No_Access_Token_Outlives_Its_Family()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        // a whole second, so the token's exp (whole seconds) compares without rounding
        var familyEnds = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds());
        (await Record(signedIn.RefreshToken!)).FamilyExpiresAt = familyEnds;

        var renewed = await RefreshWithAccessToken(_withRefresh, signedIn.Token!);
        var rotated = await RefreshWithRefreshToken(signedIn.RefreshToken!);

        foreach (var response in new[] { renewed, rotated })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = (await response.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
            body.ExpiresAt!.Value.ShouldBeLessThanOrEqualTo(familyEnds);
            new DateTimeOffset(new JwtSecurityTokenHandler().ReadJwtToken(body.Token).ValidTo).ShouldBeLessThanOrEqualTo(familyEnds);
        }
    }

    // --- an ended family renews nothing ------------------------------------------------------------------------------

    [Fact]
    public async Task Nothing_Renews_Past_The_Absolute_Lifetime()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        (await Record(signedIn.RefreshToken!)).FamilyExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);

        (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("replay")]
    [InlineData("sign-out")]
    [InlineData("password")]
    [InlineData("reset")]
    public async Task Nothing_Renews_After_The_Family_Was_Revoked(string by)
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);

        await Revoke(by, username, signedIn);

        (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>A token issued without a family (before refresh tokens were registered, or by code of the app's own).</summary>
    [Fact]
    public async Task An_Access_Token_Without_A_Family_Is_Refused()
    {
        var username = await NewUser(_withRefresh);
        await SignIn(_withRefresh, username);
        var token = Mint([new Claim("sub", await UserId(username))]);

        (await Validate(_withRefresh, token)).ShouldBe(HttpStatusCode.NoContent);
        (await RefreshWithAccessToken(_withRefresh, token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_Access_Token_Naming_Another_Users_Family_Is_Refused()
    {
        var victim = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var other = await NewUser(_withRefresh);
        var token = Mint([new Claim("sub", await UserId(other)), new Claim(RefreshTokenService.FamilyClaimType, Family(victim.Token!))]);

        (await RefreshWithAccessToken(_withRefresh, token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // --- stolen tokens ------------------------------------------------------------------------------------------------

    /// <summary>A stolen access token buys no refresh token, and ends with the session it was stolen from.</summary>
    [Fact]
    public async Task A_Stolen_Access_Token_Gets_No_Family_And_Ends_With_The_Victims()
    {
        var username = await NewUser(_withRefresh);
        var victim = await SignIn(_withRefresh, username);

        var stolen = await RefreshWithAccessToken(_withRefresh, victim.Token!);
        stolen.StatusCode.ShouldBe(HttpStatusCode.OK);
        var thief = (await stolen.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
        thief.RefreshToken.ShouldBeNull();

        await Revoke("sign-out", username, victim);

        (await RefreshWithAccessToken(_withRefresh, thief.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// The thief uses a stolen refresh token first, so holds the live successor; the victim's next refresh is a replay,
    /// which ends the family, and with it everything the thief got from it.
    /// </summary>
    [Fact]
    public async Task A_Replayed_Refresh_Token_Ends_What_The_Thief_Moved_On_To()
    {
        var victim = await SignIn(_withRefresh, await NewUser(_withRefresh));

        var thiefRotation = await RefreshWithRefreshToken(victim.RefreshToken!);
        thiefRotation.StatusCode.ShouldBe(HttpStatusCode.OK);
        var thief = (await thiefRotation.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
        var thiefRenewal = await RefreshWithAccessToken(_withRefresh, thief.Token!);
        thiefRenewal.StatusCode.ShouldBe(HttpStatusCode.OK);
        var thiefRenewed = (await thiefRenewal.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;

        (await RefreshWithRefreshToken(victim.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        (await RefreshWithRefreshToken(thief.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, thief.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, thiefRenewed.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, victim.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // --- without refresh tokens, unchanged ----------------------------------------------------------------------------

    [Fact]
    public async Task Without_Refresh_Tokens_An_Access_Token_Renews_As_Before()
    {
        var token = (await SignIn(_withoutRefresh, await NewUser(_withoutRefresh))).Token!;
        for (var i = 0; i < 3; i++)
        {
            var renewed = await RefreshWithAccessToken(_withoutRefresh, token);
            renewed.StatusCode.ShouldBe(HttpStatusCode.OK);
            var json = JsonDocument.Parse(await renewed.Content.ReadAsStringAsync()).RootElement;
            json.TryGetProperty("refreshToken", out _).ShouldBeFalse();
            json.TryGetProperty("expiresAt", out _).ShouldBeFalse();
            token = json.GetProperty("token").GetString()!;
            new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.ShouldNotContain(c => c.Type == RefreshTokenService.FamilyClaimType);
        }
    }

    // --- the newest refresh token decides (the sliding lifetime ends an abandoned session) ---------------------------

    [Fact]
    public async Task Renewal_Ends_When_The_Newest_Refresh_Token_Has_Expired_Within_The_Family()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var record = await Record(signedIn.RefreshToken!);
        record.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        record.FamilyExpiresAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow);

        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_Renewal_Expires_No_Later_Than_The_Refresh_Token_And_Extends_Nothing()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var record = await Record(signedIn.RefreshToken!);
        var refreshEnds = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds());
        record.ExpiresAt = refreshEnds;
        var familyEnds = record.FamilyExpiresAt;

        var renewed = await RefreshWithAccessToken(_withRefresh, signedIn.Token!);

        renewed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = (await renewed.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
        // shorter than JwtTokenOptions.LifeSpan (2 hours): a client reads expiresAt
        body.ExpiresAt!.Value.ShouldBeLessThanOrEqualTo(refreshEnds);
        new DateTimeOffset(new JwtSecurityTokenHandler().ReadJwtToken(body.Token).ValidTo).ShouldBeLessThanOrEqualTo(refreshEnds);
        record.ExpiresAt.ShouldBe(refreshEnds);
        record.FamilyExpiresAt.ShouldBe(familyEnds);
    }

    /// <summary>
    /// Mid-rotation the successor is stored before the presented token is revoked, so two tokens of the family are
    /// unrevoked: the newer one decides, either way.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task During_A_Rotation_The_Newest_Unrevoked_Token_Decides(bool successorActive)
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var presented = await Record(signedIn.RefreshToken!);
        await _withRefresh.Services.GetRequiredService<IRefreshTokenStore>().Store(new RefreshTokenRecord
        {
            TokenKey = Guid.NewGuid().ToString("N"),
            FamilyId = presented.FamilyId,
            UserId = presented.UserId,
            Audience = presented.Audience,
            CreatedAt = presented.CreatedAt.AddSeconds(1),
            ExpiresAt = successorActive ? presented.ExpiresAt : DateTimeOffset.UtcNow.AddSeconds(-1),
            FamilyExpiresAt = presented.FamilyExpiresAt
        });
        if (successorActive)
        {
            presented.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        }

        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode
            .ShouldBe(successorActive ? HttpStatusCode.OK : HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task After_A_Rotation_The_Successor_Decides_For_Every_Access_Token_Of_The_Family()
    {
        var signedIn = await SignIn(_withRefresh, await NewUser(_withRefresh));
        var rotated = (await (await RefreshWithRefreshToken(signedIn.RefreshToken!)).Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;

        // the sign-in's access token still renews: the family's newest token is active
        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await Record(rotated.RefreshToken!)).ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);

        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(_withRefresh, rotated.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_Rotation_Renewal_Ends_With_The_One_Refresh_Token()
    {
        var host = Host(services => services.AddSingleton(new RefreshTokenOptions { Rotate = false }));
        var signedIn = await SignIn(host, await NewUser(host));
        var record = await Record(host, signedIn.RefreshToken!);
        var refreshEnds = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds());
        record.ExpiresAt = refreshEnds;

        var exchanged = await RefreshWithRefreshToken(host, signedIn.RefreshToken!);
        exchanged.StatusCode.ShouldBe(HttpStatusCode.OK);
        var exchangedBody = (await exchanged.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
        exchangedBody.RefreshToken.ShouldBe(signedIn.RefreshToken);
        exchangedBody.ExpiresAt!.Value.ShouldBeLessThanOrEqualTo(refreshEnds);
        var renewed = await RefreshWithAccessToken(host, signedIn.Token!);
        renewed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await renewed.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!.ExpiresAt!.Value.ShouldBeLessThanOrEqualTo(refreshEnds);

        record.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);

        (await RefreshWithRefreshToken(host, signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(host, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_In_Memory_Store_Finds_The_Newest_Unrevoked_Token_Of_A_Family()
    {
        var store = new InMemoryRefreshTokenStore();
        var start = DateTimeOffset.UtcNow;
        RefreshTokenRecord Row(string key, int second, bool revoked = false, string family = "f") => new()
        {
            TokenKey = key, FamilyId = family, UserId = "u", CreatedAt = start.AddSeconds(second),
            ExpiresAt = start.AddDays(1), FamilyExpiresAt = start.AddDays(2), RevokedAt = revoked ? start : null
        };
        foreach (var row in new[] { Row("old", 0), Row("newest", 2), Row("middle", 1), Row("revoked", 3, revoked: true), Row("other", 4, family: "g") })
        {
            await store.Store(row);
        }

        (await store.FindNewestUnrevokedInFamily("f"))!.TokenKey.ShouldBe("newest");
        (await store.FindNewestUnrevokedInFamily("none")).ShouldBeNull();
        await store.RevokeFamily("f", start);
        (await store.FindNewestUnrevokedInFamily("f")).ShouldBeNull();
    }

    // --- a revocation or a rotation while a renewal resolves the user's claims ----------------------------------------

    [Fact]
    public async Task A_Renewal_Whose_Family_Is_Revoked_While_It_Resolves_The_Claims_Is_Refused()
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);
        var userId = await UserId(username);
        using var scope = _withRefresh.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IRefreshTokenService>();

        var renewed = await service.Renew(Family(signedIn.Token!), userId, async id =>
        {
            await service.RevokeAllForUser(id); // a password change, while the claims are read
            return [new Claim(ClaimTypes.NameIdentifier, id)];
        });

        renewed.ShouldBeNull();
    }

    [Fact]
    public async Task A_Renewal_Whose_Family_Rotates_While_It_Resolves_The_Claims_Answers()
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);
        var userId = await UserId(username);
        using var scope = _withRefresh.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IRefreshTokenService>();

        var renewed = await service.Renew(Family(signedIn.Token!), userId, async id =>
        {
            // the same client refreshes its refresh token meanwhile: the family lives on in the successor
            (await service.Refresh(signedIn.RefreshToken!, uid => Task.FromResult<IEnumerable<Claim>?>([new Claim(ClaimTypes.NameIdentifier, uid)]))).ShouldNotBeNull();
            return [new Claim(ClaimTypes.NameIdentifier, id)];
        });

        renewed.ShouldNotBeNull();
    }

    // --- a blocked or deleted user ends the session on both routes ---------------------------------------------------

    [Theory]
    [InlineData("auth/refresh")]
    [InlineData("auth/refresh-token")]
    public async Task A_Blocked_User_Ends_The_Family_On_Either_Route(string route)
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);

        await SetLockout(username, DateTimeOffset.UtcNow.AddDays(1));
        var refused = route == "auth/refresh"
            ? await RefreshWithAccessToken(_withRefresh, signedIn.Token!)
            : await RefreshWithRefreshToken(signedIn.RefreshToken!);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await SetLockout(username, null);

        // unblocked, the session it held stays ended: the user signs in again
        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Record(signedIn.RefreshToken!)).RevokedAt.ShouldNotBeNull();
        await SignIn(_withRefresh, username);
    }

    [Fact]
    public async Task A_Deleted_User_Renews_Nothing()
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);
        using (var scope = _withRefresh.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
            (await userManager.DeleteAsync((await userManager.FindByNameAsync(username))!)).Succeeded.ShouldBeTrue();
        }

        (await RefreshWithAccessToken(_withRefresh, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // --- an app's own store, service, claims and controller ---------------------------------------------------------

    /// <summary>
    /// A store written before the family lookup existed keeps <c>auth/refresh-token</c> working; <c>auth/refresh</c>
    /// refuses, and the log says why, once.
    /// </summary>
    [Fact]
    public async Task A_Store_Without_The_Family_Lookup_Refuses_Renewal_And_Warns_Once()
    {
        var logs = new CapturingLoggerProvider();
        var host = Host(services =>
        {
            services.AddSingleton<IRefreshTokenStore, StoreWithoutFamilyLookup>();
            services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
        });
        var signedIn = await SignIn(host, await NewUser(host));

        (await RefreshWithAccessToken(host, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(host, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithRefreshToken(host, signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var warnings = logs.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains(nameof(IRefreshTokenStore.FindNewestUnrevokedInFamily))).ToList();
        warnings.Count.ShouldBe(1);
        warnings[0].Message.ShouldContain(nameof(StoreWithoutFamilyLookup));
        logs.Entries.Count(e => e.Level == LogLevel.Debug && e.Message.StartsWith("POST auth/refresh refused")).ShouldBe(2);
    }

    [Fact]
    public async Task A_Service_Without_Renew_Refuses_Renewal_And_Warns_Once()
    {
        var logs = new CapturingLoggerProvider();
        var host = Host(services =>
        {
            services.AddScoped<IRefreshTokenService, ServiceWithoutRenew>();
            services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
        });
        var signedIn = await SignIn(host, await NewUser(host));

        (await RefreshWithAccessToken(host, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await RefreshWithAccessToken(host, signedIn.Token!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        logs.Entries.Count(e => e.Level == LogLevel.Warning && e.Message.Contains($"{nameof(IRefreshTokenService)}.{nameof(IRefreshTokenService.Renew)}")).ShouldBe(1);
    }

    /// <summary>An app's own <c>sid</c> claim gives way to the family on a host with refresh tokens.</summary>
    [Fact]
    public async Task An_Apps_Own_Sid_Claim_Is_Replaced_By_The_Family()
    {
        var host = Host(services => services.AddScoped<IUserClaimsPrincipalFactory<TestUser>, SidClaimsFactory>());
        var signedIn = await SignIn(host, await NewUser(host));
        var family = (await Record(host, signedIn.RefreshToken!)).FamilyId;

        var sids = new JwtSecurityTokenHandler().ReadJwtToken(signedIn.Token).Claims.Where(c => c.Type == RefreshTokenService.FamilyClaimType).ToList();
        sids.Count.ShouldBe(1);
        sids[0].Value.ShouldBe(family);

        var renewed = await RefreshWithAccessToken(host, signedIn.Token!);
        renewed.StatusCode.ShouldBe(HttpStatusCode.OK);
        Family((await renewed.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!.Token!).ShouldBe(family);
    }

    /// <summary>An override of <c>Refresh</c> renews through the protected <c>CreateRenewalResponse</c>, within the family.</summary>
    [Fact]
    public async Task An_Overridden_Refresh_Renews_Within_The_Family()
    {
        var username = await NewUser(_withRefresh);
        var signedIn = await SignIn(_withRefresh, username);
        using var scope = _withRefresh.Services.CreateScope();
        var services = scope.ServiceProvider;
        var controller = new AuditedAccountController(services.GetRequiredService<ITokenHelper>(), services.GetRequiredService<UserManager<TestUser>>(),
            services.GetRequiredService<IUserClaimsPrincipalFactory<TestUser>>(), services.GetRequiredService<ILogger<TestAccountController>>())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services, User = Bearer(signedIn.Token!) } }
        };

        var renewed = (await controller.Refresh()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AuthenticateResponseDto>();
        renewed.RefreshToken.ShouldBeNull();
        Family(renewed.Token!).ShouldBe(Family(signedIn.Token!));

        await Revoke("sign-out", username, signedIn);

        (await controller.Refresh()).ShouldBeOfType<UnauthorizedObjectResult>();
        controller.Renewals.ShouldBe(2);
    }

    private sealed class AuditedAccountController(ITokenHelper tokenHelper, UserManager<TestUser> userManager,
        IUserClaimsPrincipalFactory<TestUser> claimsFactory, ILogger<TestAccountController> logger)
        : TestAccountController(tokenHelper, userManager, claimsFactory, logger)
    {
        public int Renewals { get; private set; }

        public override async Task<IActionResult> Refresh()
        {
            Renewals++;
            var renewed = await CreateRenewalResponse();
            return renewed == null ? Unauthorized(new { isAuthenticated = false }) : Ok(renewed);
        }
    }

    /// <summary>A store written against the five members before the family lookup, forwarding to the in-memory one.</summary>
    private sealed class StoreWithoutFamilyLookup : IRefreshTokenStore
    {
        private readonly InMemoryRefreshTokenStore _inner = new();
        public Task<RefreshTokenRecord?> Find(string tokenKey, CancellationToken cancellationToken = default) => _inner.Find(tokenKey, cancellationToken);
        public Task Store(RefreshTokenRecord record, CancellationToken cancellationToken = default) => _inner.Store(record, cancellationToken);
        public Task<bool> TryRevoke(string tokenKey, string? replacedByTokenKey, DateTimeOffset revokedAt, CancellationToken cancellationToken = default)
            => _inner.TryRevoke(tokenKey, replacedByTokenKey, revokedAt, cancellationToken);
        public Task RevokeFamily(string familyId, DateTimeOffset revokedAt, CancellationToken cancellationToken = default) => _inner.RevokeFamily(familyId, revokedAt, cancellationToken);
        public Task RevokeAllForUser(string userId, DateTimeOffset revokedAt, CancellationToken cancellationToken = default) => _inner.RevokeAllForUser(userId, revokedAt, cancellationToken);
    }

    /// <summary>A service written before <c>Renew</c>, forwarding everything else to the shipped one.</summary>
    private sealed class ServiceWithoutRenew(ITokenHelper tokenHelper, IRefreshTokenStore store, JwtTokenOptions jwtOptions, RefreshTokenOptions options) : IRefreshTokenService
    {
        private readonly RefreshTokenService _inner = new(tokenHelper, store, jwtOptions, options);
        public Task<TokenPair> Issue(string userId, IEnumerable<Claim> claims, string? audience = null, CancellationToken cancellationToken = default)
            => _inner.Issue(userId, claims, audience, cancellationToken);
        public Task<TokenPair?> Refresh(string refreshToken, Func<string, Task<IEnumerable<Claim>?>> claimsResolver, CancellationToken cancellationToken = default)
            => _inner.Refresh(refreshToken, claimsResolver, cancellationToken);
        public Task Revoke(string refreshToken, CancellationToken cancellationToken = default) => _inner.Revoke(refreshToken, cancellationToken);
        public Task RevokeAllForUser(string userId, CancellationToken cancellationToken = default) => _inner.RevokeAllForUser(userId, cancellationToken);
    }

    /// <summary>A claims factory of the app's own that puts a session id of its own into the token.</summary>
    private sealed class SidClaimsFactory(UserManager<TestUser> userManager, IOptions<IdentityOptions> options)
        : UserClaimsPrincipalFactory<TestUser>(userManager, options)
    {
        protected override async Task<ClaimsIdentity> GenerateClaimsAsync(TestUser user)
        {
            var identity = await base.GenerateClaimsAsync(user);
            identity.AddClaim(new Claim(RefreshTokenService.FamilyClaimType, "app-session-42"));
            return identity;
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(CapturingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => provider.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    /// <summary>The principal the bearer scheme gives for a token of this host: its claims, with <c>sub</c> as the name identifier.</summary>
    private static ClaimsPrincipal Bearer(string token)
    {
        var claims = new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.ToList();
        claims.Add(new Claim(ClaimTypes.NameIdentifier, claims.Single(c => c.Type == "sub").Value));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }

    private WebApplicationFactory<RefreshTokenStartup> Host(Action<IServiceCollection> configure)
        => _withRefresh.WithWebHostBuilder(builder => builder.ConfigureTestServices(configure));

    private async Task SetLockout(string username, DateTimeOffset? until)
    {
        using var scope = _withRefresh.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        (await userManager.SetLockoutEndDateAsync((await userManager.FindByNameAsync(username))!, until)).Succeeded.ShouldBeTrue();
    }

    private async Task Revoke(string by, string username, AuthenticateResponseDto signedIn)
    {
        var client = _withRefresh.CreateClient();
        switch (by)
        {
            case "replay":
                (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.OK);
                (await RefreshWithRefreshToken(signedIn.RefreshToken!)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
                break;
            case "sign-out":
                using (var scope = _withRefresh.Services.CreateScope())
                {
                    await scope.ServiceProvider.GetRequiredService<IRefreshTokenService>().Revoke(signedIn.RefreshToken!);
                }
                break;
            case "password":
                client.DefaultRequestHeaders.Authorization = new("Bearer", signedIn.Token);
                (await client.PostAsJsonAsync("auth/password", new { currentPassword = Password, newPassword = "Pass2" })).StatusCode.ShouldBe(HttpStatusCode.OK);
                break;
            default:
                using (var scope = _withRefresh.Services.CreateScope())
                {
                    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
                    var resetToken = await userManager.GeneratePasswordResetTokenAsync((await userManager.FindByNameAsync(username))!);
                    var token = Regira.Utilities.StringUtility.Base64Encode(JsonSerializer.Serialize(new UserTokenModel { Token = resetToken, Username = username }));
                    (await client.PostAsJsonAsync("auth/password/reset", new { token, password = "Pass2" })).StatusCode.ShouldBe(HttpStatusCode.OK);
                }
                break;
        }
    }

    private Task<HttpResponseMessage> RefreshWithRefreshToken(string refreshToken) => RefreshWithRefreshToken(_withRefresh, refreshToken);

    private static Task<HttpResponseMessage> RefreshWithRefreshToken<TStartup>(WebApplicationFactory<TStartup> factory, string refreshToken) where TStartup : class
        => factory.CreateClient().PostAsJsonAsync("auth/refresh-token", new { refreshToken });

    private static async Task<HttpResponseMessage> RefreshWithAccessToken<TStartup>(WebApplicationFactory<TStartup> factory, string token) where TStartup : class
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return await client.PostAsync("auth/refresh", null);
    }

    private static async Task<HttpStatusCode> Validate<TStartup>(WebApplicationFactory<TStartup> factory, string token) where TStartup : class
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return (await client.PostAsync("auth/validate", null)).StatusCode;
    }

    private static string Family(string token)
        => new JwtSecurityTokenHandler().ReadJwtToken(token).Claims.Single(c => c.Type == RefreshTokenService.FamilyClaimType).Value;

    /// <summary>A token signed by the host, with the claims given and nothing else.</summary>
    private string Mint(Claim[] claims)
    {
        using var scope = _withRefresh.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ITokenHelper>().Create(claims, "test");
    }

    /// <summary>The in-memory store's live record of a refresh token, looked up by its hash as the service stores it.</summary>
    private Task<RefreshTokenRecord> Record(string refreshToken) => Record(_withRefresh, refreshToken);

    private static async Task<RefreshTokenRecord> Record<TStartup>(WebApplicationFactory<TStartup> factory, string refreshToken) where TStartup : class
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(refreshToken))).ToLowerInvariant();
        return (await factory.Services.GetRequiredService<IRefreshTokenStore>().Find(key))!;
    }

    private async Task<string> UserId(string username)
    {
        using var scope = _withRefresh.Services.CreateScope();
        return (await scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>().FindByNameAsync(username))!.Id;
    }

    private static async Task<AuthenticateResponseDto> SignIn<TStartup>(WebApplicationFactory<TStartup> factory, string username) where TStartup : class
    {
        var response = await factory.CreateClient().PostAsJsonAsync("auth?clientApp=test", new { username, password = Password });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<AuthenticateResponseDto>())!;
    }

    private static async Task<string> NewUser<TStartup>(WebApplicationFactory<TStartup> factory) where TStartup : class
    {
        var username = $"family-{Guid.NewGuid():N}";
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        (await userManager.CreateAsync(new TestUser { UserName = username, Email = $"{username}@example.com" }, Password)).Succeeded.ShouldBeTrue();
        return username;
    }
}
