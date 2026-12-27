using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Web.Endpoints;
using Regira.Security.Authentication.Web.Models;

namespace Web.Security.Testing.Infrastructure.Identity;

// Hosts the three Security.Authentication.Web base controllers over a real ASP.NET Core Identity
// stack (EF Core in-memory store) so the endpoints are exercised end-to-end.
public class IdentityStartup(IConfiguration configuration)
{
    /// <summary>A setting that maps the controllers without the global authorization requirement.</summary>
    public const string WithoutGlobalRequirement = "Testing:WithoutGlobalRequirement";
    /// <summary>A setting naming the users controller this host maps in place of <see cref="TestUsersController"/>.</summary>
    public const string UsersController = "Testing:UsersController";
    /// <summary>A setting naming the account controller this host maps in place of <see cref="TestAccountController"/>.</summary>
    public const string AccountController = "Testing:AccountController";

    /// <summary>
    /// A setting that maps the account endpoints (<c>MapAccountEndpoints</c>, <c>MapUserEndpoints</c>) in place of the
    /// controllers, without MVC and without a global authorization requirement. The controller settings above select the
    /// option or policy that stands for the subclass.
    /// </summary>
    public const string MappedEndpoints = "Testing:MappedEndpoints";
    private bool IsMapped => configuration[MappedEndpoints] == "true";

    // Fixed secret so tokens issued by /auth validate on subsequent requests within the same app.
    // Must be >= 64 bytes: HMAC-SHA512 (the JwtTokenHelper default) requires a >= 512-bit key.
    private const string JwtSecret = "regira-web-security-testing-identity-signing-secret-key-0123456789-abcdefghijklmnop";

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDbContext<TestDbContext>(o => o.UseInMemoryDatabase($"Web.Security.Testing.Identity{(IsMapped ? ".Mapped" : "")}"));

        services
            .AddIdentityCore<TestUser>(o =>
            {
                // relax password rules so tests can use simple passwords
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredLength = 4;
                // enable lockout tracking so AccessFailedCount is persisted
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.User.RequireUniqueEmail = false;
                o.SignIn.RequireConfirmedAccount = false;
            })
            .AddEntityFrameworkStores<TestDbContext>()
            .AddDefaultTokenProviders();

        // Password reset / email confirmation tokens are protected with data protection.
        services.AddDataProtection();
        // hash strength is not under test: one PBKDF2 round instead of 100,000 per stored or checked password
        services.Configure<PasswordHasherOptions>(o => o.IterationCount = 1);

        // JWT bearer is the only authentication scheme; /auth issues the tokens.
        services.AddJwtAuthentication(o =>
        {
            o.Secret = JwtSecret;
            o.LifeSpan = 3600;
        });

        services.AddSingleton<SentEmailStore>();
        services.AddTransient<IEmailSender, FakeEmailSender>();
        // The reset and confirmation pages are on the SPA's origin; a link to any other is refused.
        services.Configure<AccountEmailOptions>(o =>
        {
            o.SiteName = "Example";
            o.AllowedOrigins.Add("https://app.example.com");
        });

        if (IsMapped)
        {
            services.AddAuthorization(o =>
            {
                o.AddPolicy("SignedIn", p => p.RequireAuthenticatedUser());
                o.AddPolicy("Administrators", p => p.RequireRole("Administrator"));
            });
            return;
        }

        var usersController = configuration[UsersController] is { Length: > 0 } name
            ? typeof(IdentityStartup).Assembly.GetType(name, throwOnError: true)!
            : typeof(TestUsersController);
        var accountController = configuration[AccountController] is { Length: > 0 } accountName
            ? typeof(IdentityStartup).Assembly.GetType(accountName, throwOnError: true)!
            : typeof(TestAccountController);
        services.AddControllersFor(
            accountController,
            typeof(TestPasswordController),
            usersController);
    }

    public void Configure(IApplicationBuilder app, IHostEnvironment env)
    {
        if (env.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        app.UseEndpoints(endpoints =>
        {
            if (IsMapped)
            {
                endpoints.MapAccountEndpoints<TestUser>(o => o.RevealsLockout = configuration[AccountController] == typeof(TestRevealingAccountController).FullName);
                var users = endpoints.MapUserEndpoints<TestUser>(
                    configuration[UsersController] == typeof(TestAdminOnlyUsersController).FullName ? "Administrators" : "SignedIn");
                if (configuration[UsersController] == typeof(TestSignUpUsersController).FullName)
                {
                    users.AllowAnonymous();
                }
                return;
            }

            var controllers = endpoints.MapControllers();
            if (configuration[WithoutGlobalRequirement] != "true")
            {
                // Guarded-by-default: every endpoint requires an authenticated user unless the action
                // opts out with [AllowAnonymous] (recover, reset, confirm-email, and authenticate itself).
                controllers.RequireAuthorization();
            }
        });
    }
}
