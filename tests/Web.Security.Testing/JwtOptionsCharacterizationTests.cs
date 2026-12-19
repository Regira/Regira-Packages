using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Regira.Security.Authentication.Jwt.Abstraction;
using Regira.Security.Authentication.Jwt.Extensions;
using Regira.Security.Authentication.Jwt.Models;
using Regira.Security.Authentication.Jwt.Services;
using Shouldly;
using System.Security.Claims;
using System.Text;
using Xunit;

namespace Web.Security.Testing;

/// <summary>
/// Pins the behaviour of <see cref="JwtAuthenticationServiceCollectionExtensions.AddJwtAuthentication"/> and
/// <see cref="JwtTokenHelper"/> as it actually is, not as it reads.
/// <para>
/// These are characterization tests: each one describes a quirk that is load-bearing for tokens already in
/// circulation, and that a well-intentioned tidy-up of the shared <see cref="JwtBearerOptions"/> path would
/// change without any other test noticing. A failure here is not necessarily a bug — it means a deliberate
/// behaviour change, which needs a version note rather than a green build.
/// </para>
/// </summary>
public class JwtOptionsCharacterizationTests
{
    /// <summary>A 66-character ASCII secret, over the 64 bytes HS512 requires.</summary>
    private const string Secret = "regira-jwt-options-characterization-secret-for-hs512-0123456789-ab";

    /// <summary>A 66-character secret — over the 64 bytes HS512 requires — carrying non-ASCII letters.</summary>
    private const string AccentedSecret = "régira-caractères-non-ascii-secret-pour-signature-hs512-0123456789";

    /// <summary>
    /// ⚠️ The secret is read with <see cref="Encoding.ASCII"/>, which maps every non-ASCII character to
    /// <c>?</c> (0x3F). Two secrets differing only outside ASCII therefore produce the *same* signing key, and
    /// a token issued under one validates under the other. Registration refuses such a secret for that reason
    /// (<see cref="Test_Secret_With_A_Non_Ascii_Character_Throws_At_Registration"/>); a <see cref="JwtTokenHelper"/>
    /// built by hand still folds it.
    /// <para>
    /// This test exists to make the obvious "fix" — switching to UTF-8 — fail loudly. That change is not
    /// backward compatible: it derives a different key from the same configured secret, so every token already
    /// issued stops validating and every session is signed out on deploy. If the encoding is ever widened, it
    /// has to be opt-in per scheme, not a silent correction.
    /// </para>
    /// </summary>
    [Fact]
    public async Task Test_Secret_Is_Read_As_Ascii_So_Non_Ascii_Characters_Collapse()
    {
        // What Encoding.ASCII actually preserves of the secret: accents become '?'.
        var asciiFolded = Encoding.ASCII.GetString(Encoding.ASCII.GetBytes(AccentedSecret));

        asciiFolded.ShouldNotBe(AccentedSecret);
        asciiFolded.ShouldBe("r?gira-caract?res-non-ascii-secret-pour-signature-hs512-0123456789");

        var token = CreateHelper(AccentedSecret).Create([new Claim("sub", "user-1")]);

        // A different configured secret, yet the same key — this is the characterized behaviour.
        (await CreateHelper(asciiFolded).Validate(token)).ShouldBeTrue();
    }

    /// <summary>The scheme checks every token's expiry, and refuses a token without one.</summary>
    [Fact]
    public void Test_ValidateLifetime_Is_Always_On()
    {
        var options = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.LifeSpan = 120;
        });

        options.TokenValidationParameters.ValidateLifetime.ShouldBeTrue();
        options.TokenValidationParameters.RequireExpirationTime.ShouldBeTrue();
    }

    // A token without an expiry is refused, and so is one past its expiry
    [Fact]
    public async Task Test_A_Token_Without_An_Expiry_Or_Past_It_Is_Refused()
    {
        var options = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.LifeSpan = 120;
        });
        var handler = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.ASCII.GetBytes(Secret)), SecurityAlgorithms.HmacSha512);
        var withoutExpiry = handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", "user-1")]),
            SigningCredentials = credentials
        });
        var expired = handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity([new Claim("sub", "user-1")]),
            NotBefore = DateTime.UtcNow.AddHours(-2),
            Expires = DateTime.UtcNow.AddHours(-1),
            SigningCredentials = credentials
        });

        (await handler.ValidateTokenAsync(withoutExpiry, options.TokenValidationParameters)).IsValid.ShouldBeFalse();
        (await handler.ValidateTokenAsync(expired, options.TokenValidationParameters)).IsValid.ShouldBeFalse();
    }

    // A lifespan of 0 or below is refused at startup: the message asks for the session length wanted
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Test_LifeSpan_Not_Above_Zero_Is_Refused(int lifeSpan)
    {
        var message = Should.Throw<InvalidOperationException>(() => ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.LifeSpan = lifeSpan;
        })).Message;
        message.ShouldContain("LifeSpan");
        message.ShouldContain("session");
        message.ShouldNotContain("AllowNonExpiringTokens");
    }

    // a token always carries an expiry: a lifespan of 0 or below is refused as at startup, not minted with a default
    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Test_TokenHelper_Refuses_A_LifeSpan_Of_Zero_Or_Below(int lifeSpan)
    {
        var helper = new JwtTokenHelper(new JwtTokenOptions { Secret = Secret });

        var ex = Should.Throw<ArgumentOutOfRangeException>(() => helper.Create([new Claim("sub", "user-1")], lifeSpan: lifeSpan));
        ex.Message.ShouldContain("lifeSpan");
        Should.Throw<ArgumentOutOfRangeException>(() => new JwtTokenHelper(new JwtTokenOptions { Secret = Secret, LifeSpan = 0 }).Create([new Claim("sub", "user-1")]));
    }

    // ITokenHelper.Validate accepts a token it minted itself on a host without an audience, as the scheme does
    [Fact]
    public async Task Test_TokenHelper_Validates_Its_Own_Token_Without_An_Audience()
    {
        var helper = new JwtTokenHelper(new JwtTokenOptions { Secret = Secret });

        (await helper.Validate(helper.Create([new Claim("sub", "user-1")]))).ShouldBeTrue();
    }

    /// <summary>
    /// Zero clock skew, against the framework's 5-minute default: tokens expire exactly when they say they do.
    /// Deliberate, and the reason the expiry test in <see cref="JwtAuthenticationTests"/> can rely on a 2-second
    /// lifespan.
    /// </summary>
    [Fact]
    public void Test_ClockSkew_Is_Zero()
    {
        var options = ResolveJwtBearerOptions(o => o.Secret = Secret);

        options.TokenValidationParameters.ClockSkew.ShouldBe(TimeSpan.Zero);
    }

    /// <summary>
    /// Issuer and audience validation are each enabled only by configuring them. A setup carrying nothing but a
    /// <c>Secret</c> validates the signature and the lifetime and accepts any issuer and any audience — which is
    /// why the guides insist on setting <c>Audience</c> for a real deployment.
    /// </summary>
    [Fact]
    public void Test_Issuer_And_Audience_Validation_Are_Off_Until_Configured()
    {
        var bare = ResolveJwtBearerOptions(o => o.Secret = Secret);

        bare.TokenValidationParameters.ValidateIssuer.ShouldBeFalse();
        bare.TokenValidationParameters.ValidateAudience.ShouldBeFalse();

        var configured = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.Authority = "https://issuer.example";
            o.Audience = "spa";
        });

        configured.TokenValidationParameters.ValidateIssuer.ShouldBeTrue();
        configured.TokenValidationParameters.ValidateAudience.ShouldBeTrue();
        configured.TokenValidationParameters.ValidIssuer.ShouldBe("https://issuer.example");
        configured.TokenValidationParameters.ValidAudiences.ShouldBe(["spa"]);
    }

    /// <summary>
    /// A single <c>Audience</c> is promoted to <c>ValidAudiences</c>, and an explicit <c>Audiences</c> list wins
    /// over it outright rather than being merged with it.
    /// </summary>
    [Fact]
    public void Test_Audiences_Collection_Replaces_Single_Audience()
    {
        var options = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.Audience = "ignored";
            o.Audiences = ["spa", "mobile"];
        });

        options.TokenValidationParameters.ValidAudiences.ShouldBe(["spa", "mobile"]);
    }

    /// <summary>A missing secret fails at registration, naming the property and the configuration key.</summary>
    [Fact]
    public void Test_Missing_Secret_Throws_At_Registration()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddJwtAuthentication(_ => { }));

        exception.Message.ShouldContain($"{nameof(JwtTokenOptions)}.{nameof(JwtTokenOptions.Secret)}");
        exception.Message.ShouldContain("Authentication:Jwt:Secret");
    }

    /// <summary>
    /// The HS512 default needs 64 bytes. A shorter secret used to pass startup and throw <c>IDX10720</c> from the
    /// first login; it now fails at registration, and the message names the remedies.
    /// </summary>
    [Fact]
    public void Test_Secret_Too_Short_For_Default_Algorithm_Throws_At_Registration()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddJwtAuthentication(o => o.Secret = new string('k', 63)));

        exception.Message.ShouldContain("63 bytes");
        exception.Message.ShouldContain("HS512");
        exception.Message.ShouldContain("64");
    }

    /// <summary>
    /// The rule follows the configured algorithm rather than the strictest one: 32 bytes is short for HS512 but
    /// exactly right for HS256, and a consumer who names HS256 is not forced to a longer key.
    /// </summary>
    [Theory]
    [InlineData("HS256", 32)]
    [InlineData("HS384", 48)]
    [InlineData("HS512", 64)]
    public void Test_Minimum_Secret_Length_Follows_The_Configured_Algorithm(string algorithm, int minimumBytes)
    {
        Should.NotThrow(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = new string('k', minimumBytes);
            o.Algorithm = algorithm;
        }));

        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = new string('k', minimumBytes - 1);
            o.Algorithm = algorithm;
        })).Message.ShouldContain(algorithm);
    }

    /// <summary>
    /// The XML-dsig URI spelling of an algorithm is the one <see cref="JwtTokenHelper"/> defaults to, so the rule
    /// has to recognise it — and report the JWA id, which is what the token header carries.
    /// </summary>
    [Fact]
    public void Test_Algorithm_Uri_Spelling_Is_Recognised_And_Reported_As_The_Jwa_Id()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddJwtAuthentication(o =>
            {
                o.Secret = new string('k', 16);
                o.Algorithm = SecurityAlgorithms.HmacSha256Signature;
            }));

        exception.Message.ShouldContain("HS256");
        exception.Message.ShouldNotContain("xmldsig");
    }

    /// <summary>
    /// An algorithm the rule does not know is left alone — rejecting it would break a working asymmetric or
    /// future-algorithm configuration on a guess.
    /// </summary>
    [Fact]
    public void Test_Unknown_Algorithm_Skips_The_Length_Check()
    {
        Should.NotThrow(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = "short";
            o.Algorithm = SecurityAlgorithms.RsaSha256;
        }));
    }

    /// <summary>
    /// The escape hatch for a validate-only scheme, where the length the local secret needs is whatever the
    /// external issuer signed with rather than anything <c>Algorithm</c> describes.
    /// </summary>
    [Fact]
    public void Test_Length_Check_Can_Be_Opted_Out_Of()
    {
        Should.NotThrow(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = "short";
            o.ValidateSecretLength = false;
        }));
    }

    /// <summary>
    /// A character outside ASCII becomes <c>?</c> in the key
    /// (<see cref="Test_Secret_Is_Read_As_Ascii_So_Non_Ascii_Characters_Collapse"/>), so the secret is weaker than it
    /// looks, and one made only of such characters is a key anyone can guess from its length. Registration refuses
    /// it, naming the option, whatever its length.
    /// </summary>
    [Theory]
    [InlineData(AccentedSecret)]
    [InlineData("ééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééééé")]
    [InlineData("short-é")]
    public void Test_Secret_With_A_Non_Ascii_Character_Throws_At_Registration(string secret)
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddJwtAuthentication(o => o.Secret = secret));

        exception.Message.ShouldContain($"{nameof(JwtTokenOptions)}.{nameof(JwtTokenOptions.Secret)}");
        exception.Message.ShouldContain("ASCII");
    }

    /// <summary>A scheme that only validates derives its key the same way, so opting out of the length check keeps this one.</summary>
    [Fact]
    public void Test_Non_Ascii_Secret_Is_Refused_Without_The_Length_Check_Too()
    {
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddJwtAuthentication(o =>
        {
            o.Secret = AccentedSecret;
            o.ValidateSecretLength = false;
        })).Message.ShouldContain("ASCII");
    }

    /// <summary>
    /// A bearer scheme validating an issuer's shared key reads it the same way, so its secret is held to the same
    /// rule, at registration. A scheme that discovers its keys from an authority has no secret to check.
    /// </summary>
    [Fact]
    public void Test_Bearer_Secret_With_A_Non_Ascii_Character_Throws_At_Registration()
    {
        var exception = Should.Throw<InvalidOperationException>(() =>
            new ServiceCollection().AddBearerAuthentication(o => o.Secret = AccentedSecret));

        exception.Message.ShouldContain($"{nameof(BearerValidationOptions)}.{nameof(BearerValidationOptions.Secret)}");
        exception.Message.ShouldContain("ASCII");

        Should.NotThrow(() => new ServiceCollection().AddBearerAuthentication(o =>
        {
            o.Secret = Secret;
            o.Audience = "api";
        }));
        Should.NotThrow(() => new ServiceCollection().AddBearerAuthentication(o =>
        {
            o.Authority = "https://issuer.example";
            o.Audience = "api";
        }));
    }

    /// <summary>
    /// The name and role claim types keep their JWT spellings. <c>role</c> in particular must not become
    /// <see cref="ClaimTypes.Role"/> here — the inbound claim-type map deliberately leaves it alone, so the two
    /// have to agree or <see cref="ClaimsPrincipal.IsInRole"/> resolves against a claim type nothing carries.
    /// </summary>
    [Fact]
    public void Test_Name_And_Role_Claim_Types_Keep_Their_Jwt_Spelling()
    {
        var options = ResolveJwtBearerOptions(o => o.Secret = Secret);

        options.TokenValidationParameters.NameClaimType.ShouldBe("name");
        options.TokenValidationParameters.RoleClaimType.ShouldBe("role");
    }

    /// <summary>
    /// An empty <c>Audiences</c> list names no audience, on the self-issued scheme too: a set <c>Audience</c> stays the
    /// one validated, and with neither (no list, or an empty one) the audience check stays off, as the scheme documents.
    /// A list holding only blank entries without an <c>Audience</c> is a host that meant to name one: registration throws.
    /// </summary>
    [Fact]
    public void Test_Empty_Audiences_Keeps_The_Single_Audience()
    {
        var withAudience = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.Audience = "spa";
            o.Audiences = [];
        });
        var withNeither = ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.Audiences = [];
        });

        withAudience.TokenValidationParameters.ValidateAudience.ShouldBeTrue();
        withAudience.TokenValidationParameters.ValidAudiences.ShouldBe(["spa"]);
        withNeither.TokenValidationParameters.ValidateAudience.ShouldBeFalse();
        Should.Throw<InvalidOperationException>(() => ResolveJwtBearerOptions(o =>
        {
            o.Secret = Secret;
            o.Audiences = [" "];
        })).Message.ShouldContain("lists only blank entries");
    }

    /// <summary><c>ITokenHelper</c> is registered transient, and resolves to the JWT implementation.</summary>
    [Fact]
    public void Test_TokenHelper_Is_Registered_Transient()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJwtAuthentication(o => o.Secret = Secret);

        var descriptor = services.Single(x => x.ServiceType == typeof(ITokenHelper));
        descriptor.Lifetime.ShouldBe(ServiceLifetime.Transient);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ITokenHelper>().ShouldBeOfType<JwtTokenHelper>();
    }

    private static JwtTokenHelper CreateHelper(string secret) => new(new JwtTokenOptions
    {
        Secret = secret,
        Authority = "https://issuer.example",
        Audience = "spa"
    });

    /// <summary>The <see cref="JwtBearerOptions"/> the scheme was registered with, without standing up a host.</summary>
    private static JwtBearerOptions ResolveJwtBearerOptions(Action<JwtTokenOptions> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJwtAuthentication(configure);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
    }
}
