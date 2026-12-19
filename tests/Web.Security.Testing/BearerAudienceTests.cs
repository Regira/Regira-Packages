using System.Net;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using System.Security.Claims;
using Shouldly;
using Web.Security.Testing.Infrastructure.Bearer;
using Xunit;
using Xunit.Abstractions;

namespace Web.Security.Testing;

/// <summary>
/// A bearer scheme for an external issuer validates the audience: registration requires one, or the explicit
/// <see cref="BearerValidationOptions.AcceptAnyAudience"/>, and an empty <c>Audiences</c> list names none.
/// The hosts use the fake authority's signing key through a static configuration, so no metadata is fetched.
/// </summary>
public class BearerAudienceTests(ITestOutputHelper output)
{
    private const string Orders = "api://orders";
    private const string Other = "api://some-other-app";

    private static async Task<WebApplication> StartHost(Action<BearerValidationOptions> configure)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorization();
        builder.Services.AddBearerAuthentication(o =>
        {
            o.Authority = FakeAuthority.V2Issuer();
            configure(o);
            var consumer = o.Configure;
            o.Configure = bearer =>
            {
                bearer.Configuration = EntraBearerStartup.StaticConfiguration(FakeAuthority.V2Issuer());
                consumer?.Invoke(bearer);
            };
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/protected", () => "ok").RequireAuthorization();
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpStatusCode> Get(WebApplication app, string audience)
    {
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", FakeAuthority.CreateToken(audience: audience));
        return (await client.GetAsync("/protected")).StatusCode;
    }

    [Fact]
    public void Registration_Without_An_Audience_Throws()
    {
        var authority = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o => o.Authority = "https://issuer.example"));
        var secret = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o => o.Secret = new string('s', 64)));
        var emptyList = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o =>
            {
                o.Authority = "https://issuer.example";
                o.Audiences = ["", " "];
            }));

        foreach (var exception in new[] { authority, secret, emptyList })
        {
            exception.Message.ShouldContain("needs an audience");
            exception.Message.ShouldContain(nameof(BearerValidationOptions.AcceptAnyAudience));
        }
    }

    // The requirement is checked at registration, before Configure runs: an audience named only on the validation
    // parameters inside Configure is not seen, so the host moves it to Audience or Audiences.
    [Fact]
    public void An_Audience_Set_Only_In_Configure_Is_Refused_At_Registration()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o =>
            {
                o.Authority = "https://issuer.example";
                o.Configure = bearer => bearer.TokenValidationParameters.ValidAudience = Orders;
            }));

        exception.Message.ShouldContain("needs an audience");
    }

    [Fact]
    public void Registration_With_An_Audience_And_AcceptAnyAudience_Throws()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o =>
            {
                o.Authority = "https://issuer.example";
                o.Audience = Orders;
                o.AcceptAnyAudience = true;
            }));

        exception.Message.ShouldContain(nameof(BearerValidationOptions.AcceptAnyAudience));
    }

    [Fact]
    public async Task Audience_Accepts_Its_Own_Tokens_Only()
    {
        await using var app = await StartHost(o => o.Audience = Orders);

        (await Get(app, Orders)).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Other)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Audiences_Accept_Each_Listed_Audience_Only()
    {
        await using var app = await StartHost(o => o.Audiences = [Orders, "orders"]);

        (await Get(app, Orders)).ShouldBe(HttpStatusCode.OK);
        (await Get(app, "orders")).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Other)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task An_Empty_Audiences_List_Leaves_The_Audience_In_Force()
    {
        await using var app = await StartHost(o =>
        {
            o.Audience = Orders;
            o.Audiences = [];
        });

        (await Get(app, Orders)).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Other)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AcceptAnyAudience_Accepts_A_Token_For_Any_Audience()
    {
        await using var app = await StartHost(o => o.AcceptAnyAudience = true);

        (await Get(app, Other)).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Configure_Can_Change_The_Validation_Parameters()
    {
        await using var app = await StartHost(o =>
        {
            o.Audience = Orders;
            o.Configure = bearer => bearer.TokenValidationParameters.ValidAudiences = [Other];
        });

        (await Get(app, Other)).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Orders)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    // parameters replaced wholesale carry the framework's defaults: the audience is validated, and without an
    // audience of their own no token passes
    [Fact]
    public async Task Validation_Parameters_Replaced_Wholesale_Fail_Closed()
    {
        await using var app = await StartHost(o =>
        {
            o.Audience = Orders;
            o.Configure = bearer => bearer.TokenValidationParameters = new TokenValidationParameters
            {
                ValidIssuer = FakeAuthority.V2Issuer()
            };
        });

        (await Get(app, Orders)).ShouldBe(HttpStatusCode.Unauthorized);
        (await Get(app, Other)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    // Binding an empty JSON array leaves Audiences null on every target, so it cannot reach the empty-list rule; a blank
    // entry does bind, as a one-entry list, and is the shape an empty deployment variable (Audiences__0) gives.
    [Fact]
    public void A_Bound_Blank_Audiences_Entry_Leaves_The_Audience_In_Force()
    {
        const string json = """
            { "Authentication": { "Bearer": { "Authority": "https://issuer.example", "Audience": "api://orders", "Audiences": [""] } } }
            """;
        var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

        var bound = new BearerValidationOptions();
        configuration.GetSection("Authentication:Bearer").Bind(bound);
        bound.Audiences.ShouldNotBeNull().Count.ShouldBe(1);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBearerAuthentication(configuration);
        using var provider = services.BuildServiceProvider();
        var parameters = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;

        parameters.ValidateAudience.ShouldBeTrue();
        parameters.ValidAudiences.ShouldBe([Orders]);
    }

    [Fact]
    public void A_Bound_Blank_Audiences_Entry_Alone_Is_Refused_Naming_The_Blank_List()
    {
        const string json = """
            { "Authentication": { "Bearer": { "Authority": "https://issuer.example", "Audiences": [""] } } }
            """;
        var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

        var message = Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddBearerAuthentication(configuration)).Message;

        message.ShouldContain("needs an audience");
        message.ShouldContain("lists only blank entries");
        message.ShouldContain("Authentication:Bearer:Audience");
    }

    [Fact]
    public void AcceptAnyAudience_Binds_From_Configuration()
    {
        const string json = """
            { "Authentication": { "Bearer": { "Authority": "https://issuer.example", "AcceptAnyAudience": true } } }
            """;
        var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthentication().AddBearerAuthentication(configuration);
        using var provider = services.BuildServiceProvider();
        var parameters = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;

        parameters.ValidateAudience.ShouldBeFalse();
    }

    // AcceptAnyAudience switches the check off before Configure runs: a callback that names an audience on the
    // parameters turns validation back on itself, as the guides say.
    [Fact]
    public async Task AcceptAnyAudience_With_An_Audience_In_Configure_Needs_ValidateAudience_Back_On()
    {
        await using var app = await StartHost(o =>
        {
            o.AcceptAnyAudience = true;
            o.Configure = bearer =>
            {
                bearer.TokenValidationParameters.ValidAudience = Orders;
                bearer.TokenValidationParameters.ValidateAudience = true;
            };
        });

        (await Get(app, Orders)).ShouldBe(HttpStatusCode.OK);
        (await Get(app, Other)).ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_Secret_Issuer_Accepts_Its_Own_Audience_Only()
    {
        const string issuer = "https://issuer.example";
        var secret = new string('s', 64);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddAuthorization();
        builder.Services.AddBearerAuthentication(o =>
        {
            o.Secret = secret;
            o.Audience = Orders;
            o.ValidIssuers = [issuer];
        });
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/protected", () => "ok").RequireAuthorization();
        await app.StartAsync();
        var helper = new JwtTokenHelper(new JwtTokenOptions { Secret = secret, Authority = issuer });

        (await GetWith(app, helper.Create([new Claim("sub", "1")], Orders))).ShouldBe(HttpStatusCode.OK);
        (await GetWith(app, helper.Create([new Claim("sub", "1")], Other))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static async Task<HttpStatusCode> GetWith(WebApplication app, string token)
    {
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return (await client.GetAsync("/protected")).StatusCode;
    }

    [Fact]
    public void A_Bound_Empty_Audiences_Array_Alone_Is_Refused()
    {
        const string json = """
            { "Authentication": { "Bearer": { "Authority": "https://issuer.example", "Audiences": [] } } }
            """;
        var configuration = new ConfigurationBuilder().AddJsonStream(new MemoryStream(Encoding.UTF8.GetBytes(json))).Build();

        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddBearerAuthentication(configuration))
            .Message.ShouldContain("needs an audience");
    }

    [Fact]
    public void Entra_An_Empty_Audiences_List_Derives_Both_Forms()
    {
        var entra = new EntraIdOptions
        {
            TenantId = FakeAuthority.TenantId,
            ClientId = FakeAuthority.ClientId,
            Audiences = []
        };
        var options = new BearerValidationOptions();

        EntraIdAuthenticationExtensions.ToBearerOptions(entra, options);

        options.Audiences.ShouldBe([FakeAuthority.ScopedAudience, FakeAuthority.ClientId], ignoreOrder: true);
    }
}
