using Duende.IdentityModel.Client;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Web.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Regira.Utilities;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Web.Security.Testing.Infrastructure;
using Web.Security.Testing.Infrastructure.Identity;
using Xunit;

namespace Web.Security.Testing;

// What the account endpoints tell a caller about other accounts, who may create one, and which account a signed-in
// call acts on.
public class AccountHardeningTests : IClassFixture<TestingWebApplicationFactory<IdentityStartup>>
{
    private readonly WebApplicationFactory<IdentityStartup> _factory;

    public AccountHardeningTests(TestingWebApplicationFactory<IdentityStartup> factory) : this(factory, mapped: false)
    {
    }

    /// <summary>The same scenarios over the mapped endpoints: <see cref="MappedAccountHardeningTests"/>.</summary>
    protected AccountHardeningTests(TestingWebApplicationFactory<IdentityStartup> factory, bool mapped)
    {
        _factory = factory.WithWebHostBuilder(builder => builder.UseSolutionRelativeContentRoot("tests")
            .UseSetting(IdentityStartup.MappedEndpoints, mapped ? "true" : "false"));
    }

    // --- POST users -----------------------------------------------------------------------------

    // A host that maps the controllers without the global requirement does not let a stranger create accounts.
    [Fact]
    public async Task CreateUser_Anonymously_WithoutTheGlobalRequirement_AnswersUnauthorized()
    {
        var factory = WithSettings((IdentityStartup.WithoutGlobalRequirement, "true"));
        const string username = "anon-create@test.local";

        var response = await factory.CreateClient().PostAsJsonAsync("users", new { username, password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await FindUser(username, factory)).ShouldBeNull();
    }

    // The refusal is the scheme's challenge, as the global requirement's 401 is: it names the scheme to sign in with.
    [Fact]
    public async Task CreateUser_Anonymously_AnswersTheSchemesChallenge()
    {
        var factory = WithSettings((IdentityStartup.WithoutGlobalRequirement, "true"));

        var response = await factory.CreateClient().PostAsJsonAsync("users", new { username = "anon-challenged@test.local", password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.Select(x => x.Scheme).ShouldContain("Bearer");
    }

    [Fact]
    public async Task CreateUser_SignedIn_WithoutTheGlobalRequirement_Creates()
    {
        var factory = WithSettings((IdentityStartup.WithoutGlobalRequirement, "true"));
        await SeedUser("signed-in-creator@test.local", "AdminPass1", factory);
        var client = factory.CreateClient();
        client.SetBearerToken(await Authenticate(client, "signed-in-creator@test.local", "AdminPass1"));
        const string username = "signed-in-created@test.local";

        var response = await client.PostAsJsonAsync("users", new { username, password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await FindUser(username, factory)).ShouldNotBeNull();
    }

    // Open sign-up keeps working: the guide's override of Create is marked [AllowAnonymous]
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateUser_Anonymously_ThroughAnAllowAnonymousOverride_Creates(bool withoutGlobalRequirement)
    {
        var factory = WithSettings(
            (IdentityStartup.UsersController, typeof(TestSignUpUsersController).FullName!),
            (IdentityStartup.WithoutGlobalRequirement, withoutGlobalRequirement ? "true" : "false"));
        var username = $"sign-up-{withoutGlobalRequirement}@test.local";

        var response = await factory.CreateClient().PostAsJsonAsync("users", new { username, password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await FindUser(username, factory)).ShouldNotBeNull();
    }

    [Fact]
    public async Task CreateUser_RefusedByCanCreateUser_AnswersForbidden()
    {
        var factory = WithSettings((IdentityStartup.UsersController, typeof(TestAdminOnlyUsersController).FullName!));
        await SeedUser("not-an-admin@test.local", "pass1", factory);
        var client = factory.CreateClient();
        client.SetBearerToken(await Authenticate(client, "not-an-admin@test.local", "pass1"));
        const string username = "admin-only-created@test.local";

        var response = await client.PostAsJsonAsync("users", new { username, password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await FindUser(username, factory)).ShouldBeNull();
    }

    // --- reset and confirm-email: a token for an unknown name answers as a wrong token for a known one ---------------

    [Fact]
    public async Task ResetPassword_UnknownUser_AnswersAsAWrongTokenForAKnownOne()
    {
        const string known = "reset-known@test.local";
        await SeedUser(known, "pass1");
        var client = _factory.CreateClient();

        var knownUser = await client.PostAsJsonAsync("auth/password/reset", new { token = Token("not-a-reset-token", known), password = "NewPass2" });
        var unknownUser = await client.PostAsJsonAsync("auth/password/reset", new { token = Token("not-a-reset-token", "reset-unknown@test.local"), password = "NewPass2" });

        knownUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        unknownUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await unknownUser.Content.ReadAsStringAsync()).ShouldBe(await knownUser.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ConfirmEmail_UnknownUser_AnswersAsAWrongTokenForAKnownOne()
    {
        const string known = "confirm-known@test.local";
        await SeedUser(known, "pass1");
        var client = _factory.CreateClient();

        var knownUser = await client.PostAsJsonAsync("users/confirm-email", new { token = Token("not-a-confirm-token", known) });
        var unknownUser = await client.PostAsJsonAsync("users/confirm-email", new { token = Token("not-a-confirm-token", "confirm-unknown@test.local") });

        knownUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        unknownUser.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await unknownUser.Content.ReadAsStringAsync()).ShouldBe(await knownUser.Content.ReadAsStringAsync());
    }

    // --- POST auth/password acts on the account the token was issued to ---------------------------------------------

    // The token names its user by id and by name. A name can change, and another account can take the old one: the
    // change of password still acts on the account that signed in.
    [Fact]
    public async Task ChangePassword_AfterARename_ActsOnTheSignedInAccount_NotOnTheNewHolderOfItsOldName()
    {
        const string original = "renamed@test.local";
        await SeedUser(original, "Original1");
        var client = _factory.CreateClient();
        client.SetBearerToken(await Authenticate(client, original, "Original1"));
        await Rename(original, "renamed-to@test.local");
        await SeedUser(original, "Newcomer1");

        // the newcomer's password, sent with the first account's token
        var response = await client.PostAsJsonAsync("auth/password", new { currentPassword = "Newcomer1", newPassword = "Taken2" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CheckPassword(original, "Newcomer1")).ShouldBeTrue();
        (await CheckPassword("renamed-to@test.local", "Original1")).ShouldBeTrue();
    }

    [Fact]
    public async Task ChangePassword_AfterARename_ChangesTheSignedInAccountsPassword()
    {
        const string original = "renamed-own@test.local";
        await SeedUser(original, "Original1");
        var client = _factory.CreateClient();
        client.SetBearerToken(await Authenticate(client, original, "Original1"));
        await Rename(original, "renamed-own-to@test.local");

        var response = await client.PostAsJsonAsync("auth/password", new { currentPassword = "Original1", newPassword = "Changed2" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await CheckPassword("renamed-own-to@test.local", "Changed2")).ShouldBeTrue();
    }

    // --- a body that holds no input ---------------------------------------------------------------------------------

    [Theory]
    [InlineData("auth", "null")]
    [InlineData("auth", "")]
    [InlineData("auth/password/recover", "null")]
    [InlineData("users/confirm-email", "null")]
    public async Task ANullOrEmptyBody_AnswersAValidationProblem(string url, string body)
    {
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        var response = await _factory.CreateClient().PostAsync(url, content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        problem.RootElement.TryGetProperty("errors", out _).ShouldBeTrue();
    }

    // --- sign-in: lockout --------------------------------------------------------------------------------------------

    // A locked-out account answers as an unknown name and a wrong password do, so the answer does not tell that the
    // name exists.
    [Fact]
    public async Task Authenticate_LockedOutAccount_AnswersAsAnUnknownName()
    {
        const string username = "locked-quiet@test.local";
        await SeedUser(username, "pass1");
        var client = _factory.CreateClient();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" });
        }
        (await IsLockedOut(username)).ShouldBeTrue();

        var locked = await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" });
        var unknown = await client.PostAsJsonAsync("auth?clientApp=test", new { username = "locked-unknown@test.local", password = "wrong" });

        locked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await locked.Content.ReadAsStringAsync()).ShouldBe(await unknown.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Authenticate_LockedOutAccount_WhereTheControllerRevealsLockout_SaysSo()
    {
        var factory = WithSettings((IdentityStartup.AccountController, typeof(TestRevealingAccountController).FullName!));
        const string username = "locked-revealed@test.local";
        await SeedUser(username, "pass1", factory);
        var client = factory.CreateClient();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" });
        }

        var locked = await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" });

        locked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var body = JsonDocument.Parse(await locked.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("isLockedOut").GetBoolean().ShouldBeTrue();
        body.RootElement.GetProperty("lockedOutEnd").ValueKind.ShouldBe(JsonValueKind.String);
    }

    // Every refusal checks one password, so an unknown name and a locked-out account take as long as a wrong password.
    private sealed class CountingHasher : IPasswordHasher<TestUser>
    {
        private readonly PasswordHasher<TestUser> _inner = new(Options.Create(new PasswordHasherOptions { IterationCount = 1 }));
        public int Verified;
        public string HashPassword(TestUser user, string password) => _inner.HashPassword(user, password);
        public PasswordVerificationResult VerifyHashedPassword(TestUser user, string hashedPassword, string providedPassword)
        {
            Interlocked.Increment(ref Verified);
            return _inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
        }
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("wrong")]
    [InlineData("locked")]
    public async Task Authenticate_EveryRefusal_ChecksOnePassword(string kind)
    {
        var hasher = new CountingHasher();
        var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<IPasswordHasher<TestUser>>(hasher)));
        var username = $"one-hash-{kind}@test.local";
        var client = factory.CreateClient();
        if (kind != "unknown")
        {
            await SeedUser(username, "pass1", factory);
        }
        if (kind == "locked")
        {
            for (var attempt = 1; attempt <= 5; attempt++)
            {
                await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" });
            }
            (await IsLockedOut(username)).ShouldBeTrue();
        }
        var before = hasher.Verified;

        var response = await client.PostAsJsonAsync("auth?clientApp=test", new { username, password = "pass1-wrong" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (hasher.Verified - before).ShouldBe(1);
    }

    // Wrong passwords sent at once each count: the store refuses all but one of the concurrent updates of the count.
    [Fact]
    public async Task Authenticate_WrongPasswordsAtOnce_EachCountTowardLockout()
    {
        const string username = "parallel-guesses@test.local";
        await SeedUser(username, "pass1");

        // IdentityStartup locks an account after five failed attempts: four leave it open, with a count of four
        var guesses = Enumerable.Range(0, 4)
            .Select(_ => _factory.CreateClient().PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" }))
            .ToArray();
        await Task.WhenAll(guesses);

        (await GetAccessFailedCount(username)).ShouldBe(4);
    }

    [Fact]
    public async Task Authenticate_WrongPasswordsAtOnce_LockTheAccount()
    {
        const string username = "parallel-lockout@test.local";
        await SeedUser(username, "pass1");

        var guesses = Enumerable.Range(0, 5)
            .Select(_ => _factory.CreateClient().PostAsJsonAsync("auth?clientApp=test", new { username, password = "wrong" }))
            .ToArray();
        await Task.WhenAll(guesses);

        (await IsLockedOut(username)).ShouldBeTrue();
    }

    // --- POST auth/validate and the token's lifetime ---------------------------------------------------------------

    // A token without a user id, or with a blank one, names no account: 401, as POST auth/password answers it
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task Validate_ATokenWithoutAUserId_AnswersUnauthorized(string? sub)
    {
        string token;
        using (var scope = _factory.Services.CreateScope())
        {
            Claim[] claims = sub == null ? [new Claim("name", "no-user-id")] : [new Claim("name", "no-user-id"), new Claim("sub", sub)];
            token = scope.ServiceProvider.GetRequiredService<ITokenHelper>().Create(claims);
        }
        var client = _factory.CreateClient();
        client.SetBearerToken(token);

        var response = await client.PostAsync("auth/validate", null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // The token a sign-in returns expires after JwtTokenOptions.LifeSpan (IdentityStartup: 3600 seconds)
    [Fact]
    public async Task Authenticate_IssuesATokenThatExpiresAfterTheLifeSpan()
    {
        const string username = "lifespan@test.local";
        await SeedUser(username, "pass1");

        var token = new JwtSecurityTokenHandler().ReadJwtToken(await Authenticate(_factory.CreateClient(), username, "pass1"));

        token.Payload.Expiration.ShouldNotBeNull();
        (DateTimeOffset.FromUnixTimeSeconds(token.Payload.Expiration!.Value) - DateTimeOffset.UtcNow).TotalSeconds.ShouldBeInRange(3500, 3600);
    }

    // --- helpers --------------------------------------------------------------------------------

    private WebApplicationFactory<IdentityStartup> WithSettings(params (string Key, string Value)[] settings)
        => _factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });

    private static string Token(string token, string username)
        => JsonSerializer.Serialize(new UserTokenModel { Token = token, Username = username }).Base64Encode();

    private static async Task<string> Authenticate(HttpClient client, string username, string password)
    {
        var response = await client.PostAsJsonAsync("auth?clientApp=test", new { username, password });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("token").GetString()!;
    }

    private async Task SeedUser(string username, string password, WebApplicationFactory<IdentityStartup>? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        if (await userManager.FindByNameAsync(username) != null)
        {
            return;
        }
        var result = await userManager.CreateAsync(new TestUser { UserName = username, Email = username }, password);
        result.Succeeded.ShouldBeTrue(result.Errors.FirstOrDefault()?.Description);
    }

    private async Task Rename(string username, string newName)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        var user = (await userManager.FindByNameAsync(username))!;
        (await userManager.SetUserNameAsync(user, newName)).Succeeded.ShouldBeTrue();
    }

    private async Task<TestUser?> FindUser(string username, WebApplicationFactory<IdentityStartup>? factory = null)
    {
        using var scope = (factory ?? _factory).Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>().FindByNameAsync(username);
    }

    private async Task<bool> CheckPassword(string username, string password)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        return await userManager.CheckPasswordAsync((await userManager.FindByNameAsync(username))!, password);
    }

    private async Task<int> GetAccessFailedCount(string username)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        return await userManager.GetAccessFailedCountAsync((await userManager.FindByNameAsync(username))!);
    }

    private async Task<bool> IsLockedOut(string username)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TestUser>>();
        return await userManager.IsLockedOutAsync((await userManager.FindByNameAsync(username))!);
    }
}
