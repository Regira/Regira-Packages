using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using Regira.Security.Authentication.Web.Services;
using Shouldly;
using System.IdentityModel.Tokens.Jwt;
using Web.Security.Testing.Infrastructure;
using Web.Security.Testing.Infrastructure.Identity;
using Xunit;

namespace Web.Security.Testing;

// What AccountControllerBase decides, for a host that maps its own account endpoints: the service is built by DI from
// the request's scope, as `services.AddScoped<AccountSignInService<AppUser>>()` would build it.
public class AccountSignInServiceTests : IClassFixture<TestingWebApplicationFactory<IdentityStartup>>
{
    private readonly WebApplicationFactory<IdentityStartup> _factory;

    public AccountSignInServiceTests(TestingWebApplicationFactory<IdentityStartup> factory)
    {
        _factory = factory.WithWebHostBuilder(builder => builder
            .UseSolutionRelativeContentRoot("tests")
            .ConfigureTestServices(services => services.PostConfigure<IdentityOptions>(o => o.SignIn.RequireConfirmedEmail = true)));
    }

    [Fact]
    public async Task CanSignIn_FollowsTheSignInOptions()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, userManager) = Resolve(scope);

        var unconfirmed = await Seed(userManager, "signin-unconfirmed@test.local", emailConfirmed: false);
        var confirmed = await Seed(userManager, "signin-confirmed@test.local", emailConfirmed: true);

        (await service.CanSignIn(unconfirmed)).ShouldBeFalse();
        (await service.CanSignIn(confirmed)).ShouldBeTrue();
    }

    [Fact]
    public async Task CreateSuccessResponse_IssuesAToken_WithoutTheSecurityStamp()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, userManager) = Resolve(scope);
        var user = await Seed(userManager, "signin-token@test.local", emailConfirmed: true);
        var claims = (await scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<TestUser>>().CreateAsync(user)).Claims.ToArray();
        var stampType = scope.ServiceProvider.GetRequiredService<IOptions<IdentityOptions>>().Value.ClaimsIdentity.SecurityStampClaimType;

        var response = await service.CreateSuccessResponse(claims, "test", user.Id);

        response.IsAuthenticated.ShouldBeTrue();
        response.Token.ShouldNotBeNullOrWhiteSpace();
        claims.ShouldContain(x => x.Type == stampType);
        service.TokenClaims(claims).ShouldNotContain(x => x.Type == stampType);
    }

    // The audience a sign-in may name is one the registered JWT scheme accepts: the token helper writes whatever
    // audience it is given, and applications that share a signing secret are told apart by nothing else.
    [Fact]
    public void IsAllowedAudience_FollowsTheConfiguredAudiences()
    {
        var none = WithJwtSchemes(_ => { });
        var single = WithJwtSchemes(o => o.Audience = "spa");
        var list = WithJwtSchemes(o =>
        {
            o.Audience = "ignored";
            o.Audiences = ["spa", "mobile"];
        });
        var twoSchemes = WithJwtSchemes(o => o.Audience = "spa", o =>
        {
            o.AuthenticationScheme = "Admin";
            o.Audience = "admin";
        });

        none.IsAllowedAudience("anything").ShouldBeTrue();
        single.IsAllowedAudience("spa").ShouldBeTrue();
        single.IsAllowedAudience("SPA").ShouldBeFalse();
        single.IsAllowedAudience("admin").ShouldBeFalse();
        single.IsAllowedAudience(null).ShouldBeTrue("the token then carries the configured audience");
        single.IsAllowedAudience(" ").ShouldBeTrue("whitespace names no audience either");
        none.IsAllowedAudience(null).ShouldBeTrue();
        list.IsAllowedAudience("mobile").ShouldBeTrue();
        list.IsAllowedAudience("ignored").ShouldBeFalse("an Audiences list replaces the single Audience");
        list.IsAllowedAudience(null).ShouldBeFalse("a token for the configured Audience would not validate");
        twoSchemes.IsAllowedAudience(null).ShouldBeTrue();
        twoSchemes.IsAllowedAudience("spa").ShouldBeTrue();
        twoSchemes.IsAllowedAudience("admin").ShouldBeTrue();
        twoSchemes.IsAllowedAudience("mobile").ShouldBeFalse();
    }

    // an empty Audiences list names no audience: the single Audience stays the one a sign-in may name
    [Fact]
    public void IsAllowedAudience_AnEmptyAudiencesList_KeepsTheAudience()
    {
        var service = WithJwtSchemes(o =>
        {
            o.Audience = "spa";
            o.Audiences = [];
        });

        service.IsAllowedAudience("spa").ShouldBeTrue();
        service.IsAllowedAudience("admin").ShouldBeFalse("an empty list does not mean any audience");
        service.IsAllowedAudience(null).ShouldBeTrue("the token then carries the configured audience");
    }

    // a whitespace audience names none, for every caller of the token helper: the token carries the configured one
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void TokenHelper_WithoutAnAudience_WritesTheConfiguredOne(string? audience)
    {
        var helper = new JwtTokenHelper(new JwtTokenOptions { Secret = new string('s', 64), Audience = "spa" });

        new JwtSecurityTokenHandler().ReadJwtToken(helper.Create([], audience)).Audiences.ShouldBe(["spa"]);
    }

    // The service over a host that registered these JWT schemes; the audience check reads nothing else.
    // The service owns the lockout: it counts a wrong password and answers a blocked account
    [Fact]
    public async Task AccessFailed_CountsTowardLockout()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, userManager) = Resolve(scope);
        var user = await Seed(userManager, "signin-access-failed@test.local", emailConfirmed: true);

        await service.AccessFailed(user);
        await service.AccessFailed(user);

        (await userManager.GetAccessFailedCountAsync(user)).ShouldBe(2);
    }

    [Fact]
    public void CreateBlockedResponse_HidesTheLockout_UnlessTheServiceRevealsIt()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, _) = Resolve(scope);
        var end = DateTimeOffset.UtcNow.AddMinutes(5);

        var hidden = service.CreateBlockedResponse(end);
        service.RevealsLockout = true;
        var revealed = service.CreateBlockedResponse(end);

        hidden.ShouldBe(AccountSignInService<TestUser>.CreateFailedResponse(false));
        revealed.IsLockedOut.ShouldBe(true);
        revealed.LockedOutEnd.ShouldNotBeNull();
    }

    // A cookie host has no ITokenHelper: the lockout members work without one, and DI picks that constructor
    [Fact]
    public async Task WithoutATokenHelper_TheLockoutMembersWork()
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        var services = new ServiceCollection();
        services.AddSingleton(userManager);
        services.AddScoped<AccountSignInService<TestUser>>();
        using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<AccountSignInService<TestUser>>();
        var user = await Seed(userManager, "signin-cookie@test.local", emailConfirmed: true);

        (await service.VerifyWithoutAccount("anything")).ShouldBeFalse();
        await service.AccessFailed(user);

        (await userManager.GetAccessFailedCountAsync(user)).ShouldBe(1);
        Should.Throw<InvalidOperationException>(() => service.CreateSuccessResponse([], null, user.Id));
    }

    // For an unknown name and a blocked account: one password check, as a wrong password costs, and never a match
    [Fact]
    public async Task VerifyWithoutAccount_ChecksOnePasswordAndRefusesIt()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, _) = Resolve(scope);

        (await service.VerifyWithoutAccount("anything")).ShouldBeFalse();
        (await service.VerifyWithoutAccount(null)).ShouldBeFalse();
    }

    // a hasher salted with the user name, as a legacy-migration hasher may be; it records the users it is given
    private sealed class NameSaltedHasher : IPasswordHasher<TestUser>
    {
        public List<string> UserNames { get; } = [];
        public string HashPassword(TestUser user, string password)
        {
            UserNames.Add(user.UserName!);
            return user.UserName!.ToLowerInvariant() + ":" + password;
        }
        public PasswordVerificationResult VerifyHashedPassword(TestUser user, string hashedPassword, string providedPassword)
            => HashPassword(user, providedPassword) == hashedPassword ? PasswordVerificationResult.Success : PasswordVerificationResult.Failed;
    }

    private sealed class FailingHasher : IPasswordHasher<TestUser>
    {
        public string HashPassword(TestUser user, string password) => throw new InvalidOperationException("broken hasher");
        public PasswordVerificationResult VerifyHashedPassword(TestUser user, string hashedPassword, string providedPassword) => throw new InvalidOperationException("broken hasher");
    }

    // a hasher that reads the user gets one with a name, the account's own for a blocked account; one that throws refuses
    [Fact]
    public async Task VerifyWithoutAccount_GivesTheHasherAUserAndRefusesWhenItThrows()
    {
        using var scope = _factory.Services.CreateScope();
        var (service, userManager) = Resolve(scope);
        var user = await Seed(userManager, "signin-salted@test.local", emailConfirmed: true);
        var hasher = new NameSaltedHasher();
        userManager.PasswordHasher = hasher;

        (await service.VerifyWithoutAccount("anything")).ShouldBeFalse();
        (await service.VerifyWithoutAccount("anything", user)).ShouldBeFalse();
        hasher.UserNames.ShouldContain(user.UserName!);
        hasher.UserNames.ShouldAllBe(name => !string.IsNullOrEmpty(name));

        userManager.PasswordHasher = new FailingHasher();
        (await service.VerifyWithoutAccount("anything")).ShouldBeFalse();
        (await service.VerifyWithoutAccount("anything", user)).ShouldBeFalse();
    }

    // a host hasher that throws for the stand-in still costs one password check: Identity's own, with the host's options
    [Fact]
    public async Task VerifyWithoutAccount_FallsBackToIdentitysHasherWhenTheHostsThrows()
    {
        const int iterations = 200_000;
        using var scope = _factory.Services.CreateScope();
        var (_, userManager) = Resolve(scope);
        userManager.PasswordHasher = new FailingHasher();
        var options = new ServiceCollection().Configure<PasswordHasherOptions>(o => o.IterationCount = iterations).BuildServiceProvider();
        var service = new AccountSignInService<TestUser>(null!, userManager, options);
        await service.VerifyWithoutAccount("warm-up");

        var identity = new PasswordHasher<TestUser>(Options.Create(new PasswordHasherOptions { IterationCount = iterations }));
        var someone = new TestUser { UserName = "someone" };
        var hash = identity.HashPassword(someone, "secret");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        identity.VerifyHashedPassword(someone, hash, "wrong");
        var wrongPassword = watch.Elapsed;
        watch.Restart();
        (await service.VerifyWithoutAccount("anything")).ShouldBeFalse();
        var unknownName = watch.Elapsed;

        unknownName.ShouldBeGreaterThan(wrongPassword / 3, $"a wrong password took {wrongPassword.TotalMilliseconds:N1} ms");
    }

    private static AccountSignInService<TestUser> WithJwtSchemes(params Action<JwtTokenOptions>[] schemes)
    {
        var services = new ServiceCollection();
        foreach (var configure in schemes)
        {
            services.AddJwtAuthentication(o =>
            {
                o.Secret = "sign-in-service-tests-secret-long-enough-for-the-hs512-default-0123";
                configure(o);
            });
        }
        return new AccountSignInService<TestUser>(null!, null!, services.BuildServiceProvider());
    }

    [Fact]
    public void CreateFailedResponse_CarriesTheLockout()
    {
        var response = AccountSignInService<TestUser>.CreateFailedResponse(true, new DateTimeOffset(2026, 1, 2, 5, 4, 5, TimeSpan.FromHours(2)));

        response.IsAuthenticated.ShouldBeFalse();
        response.IsLockedOut.ShouldBe(true);
        response.LockedOutEnd.ShouldBe(new DateTime(2026, 1, 2, 3, 4, 5));
        // DateTime equality ignores the kind; without it the JSON has no Z and a browser reads the end as local time
        response.LockedOutEnd!.Value.Kind.ShouldBe(DateTimeKind.Utc);
    }

    private static (AccountSignInService<TestUser> Service, UserManager<TestUser> UserManager) Resolve(IServiceScope scope)
        => (ActivatorUtilities.CreateInstance<AccountSignInService<TestUser>>(scope.ServiceProvider),
            scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>());

    private static async Task<TestUser> Seed(UserManager<TestUser> userManager, string username, bool emailConfirmed)
    {
        var user = await userManager.FindByNameAsync(username);
        if (user != null)
        {
            return user;
        }
        user = new TestUser { UserName = username, Email = username, EmailConfirmed = emailConfirmed };
        var result = await userManager.CreateAsync(user, "pass1");
        result.Succeeded.ShouldBeTrue(result.Errors.FirstOrDefault()?.Description);
        return user;
    }
}
