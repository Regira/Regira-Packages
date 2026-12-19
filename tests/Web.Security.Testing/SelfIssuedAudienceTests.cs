using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using Regira.Security.Authentication.Web.Services;
using Shouldly;
using Web.Security.Testing.Infrastructure.Identity;
using Xunit;

namespace Web.Security.Testing;

/// <summary>
/// The self-issued scheme (<c>AddJwtAuthentication</c>) by real request: the audience it validates, the helper's own
/// <c>Validate</c>, and sign-in, which must never let through a <c>clientApp</c> whose token the same host refuses.
/// </summary>
public class SelfIssuedAudienceTests
{
    private const string Secret = "self-issued-audience-tests-secret-long-enough-for-the-hs512-default-0123";
    private const string Issuer = "https://issuer.example";

    private static async Task<WebApplication> StartHost(Action<JwtTokenOptions> configure)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorization();
        builder.Services.AddJwtAuthentication(o =>
        {
            o.Secret = Secret;
            configure(o);
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/protected", () => "ok").RequireAuthorization();
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpStatusCode> Get(WebApplication app, string token)
    {
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return (await client.GetAsync("/protected")).StatusCode;
    }

    private static string Token(ITokenHelper helper, string? audience) => helper.Create([new Claim("sub", "1")], audience);

    [Fact]
    public async Task An_Empty_Audiences_List_Leaves_The_Audience_In_Force()
    {
        await using var app = await StartHost(o =>
        {
            o.Audience = "spa";
            o.Audiences = [];
        });
        var helper = app.Services.GetRequiredService<ITokenHelper>();

        (await Get(app, Token(helper, "spa"))).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Token(helper, "other"))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    // A blank Audience is a host that meant to name one and got an empty value, as the external scheme reads it
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void A_Blank_Audience_Throws_At_Registration(string audience)
    {
        var message = Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = Secret;
            o.Audience = audience;
        })).Message;

        message.ShouldContain("Audience is blank");
    }

    // Unset, or beside an Audiences list that names one, it stays as it was
    [Fact]
    public void An_Unset_Audience_Or_A_Blank_One_Beside_A_List_Registers()
    {
        Should.NotThrow(() => new ServiceCollection().AddJwtAuthentication(o => o.Secret = Secret));
        Should.NotThrow(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = Secret;
            o.Audience = "";
            o.Audiences = ["spa"];
        }));
    }

    [Fact]
    public void A_Blank_Only_Audiences_List_Without_An_Audience_Throws_At_Registration()
    {
        foreach (string[] blank in new[] { new[] { "" }, new[] { " ", "\t" } })
        {
            var message = Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJwtAuthentication(o =>
            {
                o.Secret = Secret;
                o.Audiences = blank;
            })).Message;

            message.ShouldContain("Audiences lists only blank entries");
            message.ShouldContain("remove the list");
        }
    }

    [Fact]
    public async Task TokenHelper_Validate_With_An_Empty_Audiences_List_Keeps_The_Audience()
    {
        var helper = new JwtTokenHelper(new JwtTokenOptions { Secret = Secret, Authority = Issuer, Audience = "spa", Audiences = [] });

        (await helper.Validate(Token(helper, "spa"))).ShouldBeTrue();
        (await helper.Validate(Token(helper, "other"))).ShouldBeFalse();
    }

    // Each clientApp sign-in allows gets a token the same host accepts; the two copies of the audience rule agree.
    [Theory]
    [InlineData(null, null)]
    [InlineData("a", null)]
    [InlineData("a", "")]
    [InlineData("a", " ")]
    [InlineData(null, "a,b")]
    [InlineData("c", "a,b")]
    [InlineData("a", "a,b")]
    public async Task SignIn_Allows_Only_Audiences_The_Host_Accepts(string? audience, string? audiences)
    {
        await using var app = await StartHost(o =>
        {
            o.Audience = audience;
            o.Audiences = audiences?.Split(',');
        });
        var helper = app.Services.GetRequiredService<ITokenHelper>();
        var signIn = new AccountSignInService<TestUser>(null!, null!, app.Services);

        foreach (var clientApp in new[] { null, "a", "b", "c", "other" })
        {
            if (signIn.IsAllowedAudience(clientApp))
            {
                (await Get(app, Token(helper, clientApp))).ShouldBe(HttpStatusCode.OK, $"clientApp {clientApp ?? "(none)"}");
            }
        }
    }
}
