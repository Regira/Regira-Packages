using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Web.Endpoints;
using Regira.Security.Authentication.Web.Models;
using Shouldly;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Web.Security.Testing.Infrastructure;
using Web.Security.Testing.Infrastructure.Identity;
using Xunit;

namespace Web.Security.Testing;

// The controllers' scenarios, over the mapped endpoints: a host without MVC and without a global authorization requirement.
public class MappedIdentityEndpointTests(TestingWebApplicationFactory<IdentityStartup> factory) : IdentityControllerTests(factory, mapped: true);

public class MappedAccountHardeningTests(TestingWebApplicationFactory<IdentityStartup> factory) : AccountHardeningTests(factory, mapped: true);

public class MappedRefreshTokenEndpointTests(TestingWebApplicationFactory<RefreshTokenStartup> withRefresh, TestingWebApplicationFactory<IdentityStartup> withoutRefresh)
    : RefreshTokenEndpointTests(withRefresh, withoutRefresh, mapped: true);

/// <summary>What <c>MapAccountEndpoints</c> and <c>MapUserEndpoints</c> add to the controllers' behaviour, or decide themselves.</summary>
public class MappedAccountEndpointTests(TestingWebApplicationFactory<IdentityStartup> factory) : IClassFixture<TestingWebApplicationFactory<IdentityStartup>>
{
    // --- the same surface as the controllers ------------------------------------------------------------------------

    [Fact]
    public void The_Routes_The_Anonymous_Ones_And_The_Body_Limits_Are_The_Controllers()
    {
        var mapped = Surface(mapped: true);

        mapped.ShouldBe(Surface(mapped: false));
        mapped.Length.ShouldBe(10);
    }

    private string[] Surface(bool mapped)
    {
        using var host = factory.WithWebHostBuilder(builder => builder.UseSolutionRelativeContentRoot("tests")
            .UseSetting(IdentityStartup.MappedEndpoints, mapped ? "true" : "false"));
        return host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => $"{e.Metadata.GetMetadata<IHttpMethodMetadata>()!.HttpMethods.Single()} {e.RoutePattern.RawText!.Trim('/')} " +
                         $"anonymous: {e.Metadata.GetMetadata<IAllowAnonymous>() != null} limit: {e.Metadata.GetMetadata<IRequestSizeLimitMetadata>()?.MaxRequestBodySize}")
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    // A required body that is null or absent leaves the input null, and the endpoint filters still run. On a host in
    // Production: in Development the framework throws before them.
    [Theory]
    [InlineData("null")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_Null_Empty_Or_Missing_Body_Answers_BadRequest(string? body)
    {
        await using var app = Host();
        app.MapAccountEndpoints<TestUser>();
        app.MapUserEndpoints<TestUser>("Everyone");
        await app.StartAsync();
        // the endpoints that take input are those with a body limit
        var urls = app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IRequestSizeLimitMetadata>() != null)
            .Select(e => e.RoutePattern.RawText!.Trim('/'))
            .ToArray();
        urls.Length.ShouldBe(7);

        var answers = new List<string>();
        foreach (var url in urls)
        {
            var content = body == null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            var response = await Client(app, "someone").PostAsync(url, content);
            answers.Add($"{url} {(int)response.StatusCode} {response.Content.Headers.ContentType?.MediaType}");
        }

        answers.ShouldBe(urls.Select(url => $"{url} 400 application/problem+json"));
    }

    // The answers that differ from the controllers', which send a ProblemDetails: refused before the filters and the action.
    [Theory]
    [InlineData("application/json", HttpStatusCode.BadRequest)]
    [InlineData("text/plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task A_Body_That_Is_No_Json_Is_Refused_With_An_Empty_Body(string contentType, HttpStatusCode expected)
    {
        await using var app = Host();
        app.MapAccountEndpoints<TestUser>();
        await app.StartAsync();

        var response = await Client(app).PostAsync("auth", new StringContent("{ no json", System.Text.Encoding.UTF8, contentType));

        response.StatusCode.ShouldBe(expected);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
    }

    // --- who may create an account ----------------------------------------------------------------------------------

    // Unlike the controller, which lets any signed-in user create accounts by omission.
    [Fact]
    public void MapUserEndpoints_Cannot_Leave_The_Policy_Out()
        => typeof(AccountEndpointRouteBuilderExtensions).GetMethods()
            .Where(m => m.Name == nameof(AccountEndpointRouteBuilderExtensions.MapUserEndpoints))
            .ShouldAllBe(m => m.GetParameters().Any(p => p.Name == "createPolicy" && !p.IsOptional));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MapUserEndpoints_With_A_Blank_Policy_Throws(string? policy)
    {
        await using var app = Host();

        Should.Throw<ArgumentException>(() => app.MapUserEndpoints<TestUser>(policy!));
    }

    [Fact]
    public async Task MapUserEndpoints_With_An_Unknown_Policy_Throws()
    {
        await using var app = Host();

        Should.Throw<InvalidOperationException>(() => app.MapUserEndpoints<TestUser>("Adminstrators")).Message.ShouldContain("Adminstrators");
    }

    [Fact]
    public async Task CreateUser_Asks_The_Policy_And_ConfirmEmail_Stays_Anonymous()
    {
        await using var app = Host();
        app.MapUserEndpoints<TestUser>("Administrators");
        await app.StartAsync();
        var input = new { username = "policy-created@test.local", password = "Created1" };

        (await Client(app).PostAsJsonAsync("users", input)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Client(app, "someone").PostAsJsonAsync("users", input)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client(app, "admin", "Administrator").PostAsJsonAsync("users", input)).StatusCode.ShouldBe(HttpStatusCode.OK);
        // refused for its token, not for its caller
        (await Client(app).PostAsJsonAsync("users/confirm-email", new { token = "no-token" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // a policy that lets everyone in still creates nothing for a caller without a user
    [Fact]
    public async Task CreateUser_Requires_A_Signed_In_User_Besides_The_Policy()
    {
        await using var app = Host();
        app.MapUserEndpoints<TestUser>("Everyone");
        await app.StartAsync();

        var response = await Client(app).PostAsJsonAsync("users", new { username = "everyone@test.local", password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // AllowAnonymous wins over every policy, on the returned group (open sign-up) and on a parent alike, as the guide warns
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AllowAnonymous_On_The_Group_Or_A_Parent_Opens_CreateUser(bool onParent)
    {
        await using var app = Host();
        if (onParent)
        {
            app.MapGroup("").AllowAnonymous().MapUserEndpoints<TestUser>("Administrators");
        }
        else
        {
            app.MapUserEndpoints<TestUser>("Administrators").AllowAnonymous();
        }
        await app.StartAsync();

        var response = await Client(app).PostAsJsonAsync("users", new { username = "open@test.local", password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // --- authorization ----------------------------------------------------------------------------------------------

    // authorization metadata takes an endpoint out of the fallback policy, which may be the stricter one
    [Theory]
    [InlineData("auth/validate")]
    [InlineData("auth/refresh")]
    [InlineData("auth/password")]
    [InlineData("users")]
    public async Task A_Stricter_Fallback_Policy_Still_Applies(string url)
    {
        await using var app = Host(services => services.Configure<AuthorizationOptions>(o =>
            o.FallbackPolicy = new AuthorizationPolicyBuilder().RequireClaim("mfa").Build()));
        app.MapAccountEndpoints<TestUser>();
        app.MapUserEndpoints<TestUser>("Everyone");
        await app.StartAsync();

        var response = await Client(app, "no-mfa").PostAsJsonAsync(url,
            new { currentPassword = "a", newPassword = "b", username = "fallback@test.local", password = "Created1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

#if NET10_0_OR_GREATER
    [Fact]
    public async Task The_OpenApi_Document_Tells_The_Guarded_Endpoints_From_The_Anonymous_Ones()
    {
        await using var app = Host(services => services.AddOpenApi(o =>
        {
            o.AddDocumentTransformer<Regira.Security.Authentication.Web.OpenApi.Transformers.AuthenticationSchemeDocumentTransformer>();
            o.AddOperationTransformer<Regira.Security.Authentication.Web.OpenApi.Transformers.SecurityRequirementOperationTransformer>();
        }));
        app.MapOpenApi();
        app.MapAccountEndpoints<TestUser>();
        app.MapUserEndpoints<TestUser>("Administrators");
        await app.StartAsync();

        using var document = System.Text.Json.JsonDocument.Parse(await Client(app).GetStringAsync("openapi/v1.json"));

        document.RootElement.GetProperty("paths").EnumerateObject()
            .Where(path => path.Value.EnumerateObject().Any(operation => operation.Value.TryGetProperty("security", out _)))
            .Select(path => path.Name.TrimEnd('/'))
            .ShouldBe(["/auth/validate", "/auth/refresh", "/auth/personal-data", "/auth/password", "/users"], ignoreOrder: true);
    }
#endif

    private sealed class FallbackProvider(Microsoft.Extensions.Options.IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options), IAuthorizationPolicyProvider
    {
        public new Task<AuthorizationPolicy?> GetFallbackPolicyAsync()
        {
            Calls++;
            return Failure != null ? throw Failure : Task.FromResult<AuthorizationPolicy?>(new AuthorizationPolicyBuilder().RequireClaim("mfa").Build());
        }

        public int Calls { get; private set; }
        public Exception? Failure { get; set; }
    }

    [Fact]
    public async Task A_Fallback_Policy_Of_The_Apps_Own_Provider_Still_Applies()
    {
        await using var app = Host(services => services.AddSingleton<IAuthorizationPolicyProvider, FallbackProvider>());
        app.MapAccountEndpoints<TestUser>();
        await app.StartAsync();

        (await Client(app, "no-mfa").PostAsync("auth/refresh", null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        // the anonymous endpoints stay out of it
        (await Client(app).PostAsJsonAsync("auth", new { username = "nobody", password = "wrong" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task The_Fallback_Policy_Is_Asked_Once_Per_Mapping_Call_And_Not_At_Startup()
    {
        await using var app = Host(services => services.AddSingleton<IAuthorizationPolicyProvider, FallbackProvider>());
        var provider = (FallbackProvider)app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        app.MapAccountEndpoints<TestUser>();
        app.MapUserEndpoints<TestUser>("Everyone");
        await app.StartAsync();
        provider.Calls.ShouldBe(0);

        // the guarded endpoints only: for an endpoint without authorization metadata the middleware asks the provider itself
        foreach (var url in new[] { "auth/validate", "auth/refresh", "auth/validate" })
        {
            (await Client(app, "no-mfa").PostAsync(url, null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        provider.Calls.ShouldBe(2);
    }

    // such as a provider that reads a database which the app creates between mapping and running, or that is down
    [Fact]
    public async Task A_Provider_That_Cannot_Answer_Fails_The_Request_And_Never_Drops_The_Policy()
    {
        await using var app = Host(services => services.AddSingleton<IAuthorizationPolicyProvider, FallbackProvider>());
        var provider = (FallbackProvider)app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        provider.Failure = new TimeoutException("no database");
        app.MapAccountEndpoints<TestUser>();
        await app.StartAsync();

        // twice: the failure is not kept, nor the endpoints without the policy
        for (var i = 0; i < 2; i++)
        {
            // the test server hands the exception to the caller; a server answers 500
            (await Should.ThrowAsync<TimeoutException>(() => Client(app, "no-mfa").PostAsync("auth/refresh", null))).Message.ShouldBe("no database");
        }

        provider.Failure = null;
        (await Client(app, "no-mfa").PostAsync("auth/refresh", null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client(app, "no-mfa").PostAsync("auth/validate", null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // --- options ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Exclude_Leaves_Out_Only_What_It_Names()
    {
        await using var app = Host();
        app.MapGroup("/api").MapAccountEndpoints<TestUser>(o => o.Exclude(AccountEndpoint.PersonalData, AccountEndpoint.Validate));
        await app.StartAsync();

        (await Client(app).GetAsync("api/auth/personal-data")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Client(app).PostAsync("api/auth/validate", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Client(app).PostAsync("api/auth/refresh", null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Client(app).PostAsJsonAsync("api/auth", new { username = "nobody", password = "wrong" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("auth", true)]
    [InlineData("auth/refresh-token", true)]
    [InlineData("auth/password", true)]
    [InlineData("auth/password/recover", true)]
    [InlineData("auth/password/reset", true)]
    [InlineData("auth/validate", false)]
    [InlineData("auth/refresh", false)]
    public async Task The_Rate_Limiting_Policy_Covers_The_Endpoints_That_Take_A_Credential(string url, bool limited)
    {
        await using var app = Host(services => services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("account", _ => RateLimitPartition.GetFixedWindowLimiter("all", _ => new FixedWindowRateLimiterOptions { PermitLimit = 1, Window = TimeSpan.FromHours(1) }));
        }));
        app.UseRateLimiter();
        app.MapAccountEndpoints<TestUser>(o => o.RateLimitingPolicy = "account");
        await app.StartAsync();

        // signed in: without a user, auth/password answers 401 before the limiter counts the request
        (await Client(app, "someone").PostAsJsonAsync(url, new { })).StatusCode.ShouldNotBe(HttpStatusCode.TooManyRequests);
        var second = (await Client(app, "someone").PostAsJsonAsync(url, new { })).StatusCode;

        (second == HttpStatusCode.TooManyRequests).ShouldBe(limited);
    }

    // --- a host without tokens --------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_A_Token_Helper_Mapping_Throws_Unless_The_Token_Endpoints_Are_Excluded()
    {
        await using var app = Host(services => services.Remove(services.Single(x => x.ServiceType == typeof(ITokenHelper))));

        Should.Throw<InvalidOperationException>(() => app.MapAccountEndpoints<TestUser>()).Message.ShouldContain("AddJwtAuthentication");
        app.MapAccountEndpoints<TestUser>(o => o.Exclude(AccountEndpoint.SignIn, AccountEndpoint.Refresh));
    }

    // --- helpers ----------------------------------------------------------------------------------------------------

    private static WebApplication Host(Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var database = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<TestDbContext>(o => o.UseInMemoryDatabase(database));
        builder.Services.AddIdentityCore<TestUser>(o => o.Password = new PasswordOptions { RequireNonAlphanumeric = false })
            .AddEntityFrameworkStores<TestDbContext>().AddDefaultTokenProviders();
        builder.Services.Configure<PasswordHasherOptions>(o => o.IterationCount = 1);
        builder.Services.AddJwtAuthentication(o => o.Secret = new string('s', 64));
        builder.Services.AddSingleton<SentEmailStore>();
        builder.Services.AddTransient<IEmailSender, FakeEmailSender>();
        builder.Services.Configure<AccountEmailOptions>(o => o.AllowedOrigins.Add("https://app.example.com"));
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("Administrators", p => p.RequireRole("Administrator"))
            .AddPolicy("Everyone", p => p.RequireAssertion(_ => true));
        configure?.Invoke(builder.Services);
        return builder.Build();
    }

    private static HttpClient Client(WebApplication app, string? userId = null, params string[] roles)
    {
        var client = app.GetTestClient();
        if (userId != null)
        {
            using var scope = app.Services.CreateScope();
            var token = scope.ServiceProvider.GetRequiredService<ITokenHelper>()
                .Create([new Claim("sub", userId), .. roles.Select(role => new Claim("role", role))]);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }
}
