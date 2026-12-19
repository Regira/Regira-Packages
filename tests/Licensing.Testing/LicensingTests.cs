using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Licensing.DependencyInjection;
using Regira.Licensing.Models;
using Regira.Licensing.Services;
using System.Security.Cryptography;
using System.Text.Json;
using License = Regira.Licensing.Models.License;

namespace Licensing.Testing;

[TestFixture]
public class LicensingTests
{
    private RSA _rsa = null!;

    // one key for the fixture: generating a 2048-bit key took longer than the test using it
    [OneTimeSetUp]
    public void CreateKey()
    {
        _rsa = RSA.Create(2048);
    }

    [OneTimeTearDown]
    public void DisposeKey()
    {
        _rsa.Dispose();
    }

    [SetUp]
    public void Setup()
    {
        LicenseValidator.TestPublicKey = _rsa;
    }

    [TearDown]
    public void Teardown()
    {
        LicenseValidator.TestPublicKey = null;
    }

    // --- LicenseSigner ---

    [Test]
    public void Sign_ProducesTwoDotSeparatedBase64UrlSegments()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var parts = key.Split('.');
        Assert.That(parts, Has.Length.EqualTo(2));
        Assert.That(parts[0], Is.Not.Empty);
        Assert.That(parts[1], Is.Not.Empty);
    }

    [Test]
    public void Sign_PayloadRoundTripsAsJson()
    {
        var license = ValidLicense();
        var key = LicenseSigner.Sign(license, _rsa);
        var payloadBytes = LicenseParser.Base64UrlDecode(key.Split('.')[0]);
        var decoded = JsonSerializer.Deserialize<License>(payloadBytes)!;

        Assert.That(decoded.CustomerId, Is.EqualTo(license.CustomerId));
        Assert.That(decoded.Products, Is.EquivalentTo(license.Products));
        Assert.That(decoded.ExpiresAtUnix, Is.EqualTo(license.ExpiresAtUnix));
    }

    [Test]
    public void Sign_LimitsRoundTripAsJson()
    {
        var license = ValidLicense();
        license.Limits = new Dictionary<string, int> { ["entities.simple"] = 5, ["entities.complex"] = 2 };
        var key = LicenseSigner.Sign(license, _rsa);
        var payloadBytes = LicenseParser.Base64UrlDecode(key.Split('.')[0]);
        var decoded = JsonSerializer.Deserialize<License>(payloadBytes)!;

        Assert.That(decoded.Limits, Is.Not.Null);
        Assert.That(decoded.Limits!["entities.simple"], Is.EqualTo(5));
        Assert.That(decoded.Limits["entities.complex"], Is.EqualTo(2));
    }

    [Test]
    public void Sign_DifferentPayloads_ProduceDifferentKeys()
    {
        var key1 = LicenseSigner.Sign(ValidLicense("customer-a"), _rsa);
        var key2 = LicenseSigner.Sign(ValidLicense("customer-b"), _rsa);
        Assert.That(key1, Is.Not.EqualTo(key2));
    }

    // --- LicenseValidator.Validate ---

    [Test]
    public void Validate_ValidKey_ReturnsLicense()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var license = LicenseValidator.Validate(key, "regira.entities");
        Assert.That(license, Is.Not.Null);
        Assert.That(license.Products, Contains.Item("regira.entities"));
    }

    [Test]
    public void Validate_LicenseWithLimits_ReturnsCorrectLimits()
    {
        var original = ValidLicense();
        original.Limits = new Dictionary<string, int> { ["entities.simple"] = 5, ["entities.complex"] = 2 };
        var key = LicenseSigner.Sign(original, _rsa);
        var license = LicenseValidator.Validate(key, "regira.entities");
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["entities.simple"], Is.EqualTo(5));
        Assert.That(license.Limits["entities.complex"], Is.EqualTo(2));
    }

    [Test]
    public void Validate_NullKey_ThrowsLicenseException()
    {
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate((string?)null, "regira.entities"));
    }

    [Test]
    public void Validate_EmptyKey_ThrowsLicenseException()
    {
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate("  ", "regira.entities"));
    }

    [Test]
    public void Validate_WrongSegmentCount_ThrowsLicenseException()
    {
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate("one.two.three", "regira.entities"));
    }

    // A key for one product, rewritten to grant another. The payload stays valid JSON, so only the signature check
    // can refuse it.
    [Test]
    public void Validate_TamperedPayload_ThrowsLicenseException()
    {
        var license = ValidLicense();
        license.Products = ["regira.services"];
        var parts = LicenseSigner.Sign(license, _rsa).Split('.');
        var payload = System.Text.Encoding.UTF8.GetString(LicenseParser.Base64UrlDecode(parts[0]));
        var rewritten = payload.Replace("\"regira.services\"", "\"regira.entities\"");
        Assert.That(rewritten, Is.Not.EqualTo(payload));

        var tampered = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(rewritten)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(tampered + "." + parts[1], "regira.entities"));
    }

    [Test]
    public void Validate_SignedWithDifferentKey_ThrowsLicenseException()
    {
        using var otherRsa = RSA.Create(2048);
        var key = LicenseSigner.Sign(ValidLicense(), otherRsa);
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities"));
    }

    [Test]
    public void Validate_ExpiredKey_ThrowsWithExpiredMessage()
    {
        var license = new License
        {
            CustomerId = "test",
            Products = ["regira.entities"],
            IssuedAtUnix = DateTimeOffset.UtcNow.AddYears(-2).ToUnixTimeSeconds(),
            ExpiresAtUnix = DateTimeOffset.UtcNow.AddYears(-1).ToUnixTimeSeconds()
        };
        var key = LicenseSigner.Sign(license, _rsa);
        var ex = Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities"));
        Assert.That(ex!.Message, Does.Contain("expired"));
    }

    [Test]
    public void Validate_KeyExpiredWithinGracePeriod_ReturnsLicense()
    {
        var key = LicenseSigner.Sign(ExpiredLicense(LicenseValidator.ExpiryGracePeriod - TimeSpan.FromDays(1)), _rsa);
        var license = LicenseValidator.Validate(key, "regira.entities");
        Assert.That(license.Products, Contains.Item("regira.entities"));
    }

    [Test]
    public void Validate_KeyExpiredBeyondGracePeriod_ThrowsWithExpiredMessage()
    {
        var key = LicenseSigner.Sign(ExpiredLicense(LicenseValidator.ExpiryGracePeriod + TimeSpan.FromDays(1)), _rsa);
        var ex = Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities"));
        Assert.That(ex!.Message, Does.Contain("expired"));
    }

    // An expired key still covers the releases built before its expiry, so registering it is no error: the product
    // that reads it says what it covers.
    [Test]
    public void UseRegira_ExpiredKey_WritesNothingToConsoleError_AndRegistersTheKey()
    {
        var key = LicenseSigner.Sign(ExpiredLicense(LicenseValidator.ExpiryGracePeriod + TimeSpan.FromDays(1)), _rsa);
        var services = new ServiceCollection();
        var stderr = CaptureConsoleError(() => services.UseRegira(key));
        Assert.That(stderr, Is.Empty);
        Assert.That(services.Count(d => d.ServiceType == typeof(License)), Is.EqualTo(1));
    }

    [TestCase("not.a.valid.license")]
    [TestCase("only-one-segment")]
    public void UseRegira_MalformedKey_DoesNotThrow_WritesAnError_AndRegistersNoKey(string malformed)
    {
        var services = new ServiceCollection();
        var stderr = CaptureConsoleError(() => Assert.DoesNotThrow(() => services.UseRegira(malformed)));
        Assert.That(stderr, Does.Contain("[Regira] ERROR").And.Contain("could not be read").And.Contain("ignored"));
        Assert.That(stderr, Does.Not.Contain(malformed), "the key itself is never written out");
        Assert.That(services.Any(d => d.ServiceType == typeof(License)), Is.False);
    }

    [Test]
    public void UseRegira_KeySignedBySomeoneElse_DoesNotThrow_AndRegistersNoKey()
    {
        using var otherRsa = RSA.Create(2048);
        var key = LicenseSigner.Sign(ValidLicense(), otherRsa);
        var services = new ServiceCollection();
        var stderr = CaptureConsoleError(() => Assert.DoesNotThrow(() => services.UseRegira(key)));
        Assert.That(stderr, Does.Contain("signature is invalid"));
        Assert.That(services.Any(d => d.ServiceType == typeof(License)), Is.False);
    }

    [Test]
    public async Task UseRegira_HostStart_LogsAnUnreadableKeyAsAnError()
    {
        var services = new ServiceCollection();
        CaptureConsole(() => services.UseRegira("not.a.valid.license", LicenseSigner.Sign(ValidLicense(), _rsa)));
        var loggerFactory = new CapturingLoggerFactory();
        services.AddSingleton<ILoggerFactory>(loggerFactory);

        await using var provider = services.BuildServiceProvider();
        foreach (var hostedService in provider.GetServices<IHostedService>())
            await hostedService.StartAsync(CancellationToken.None);

        Assert.That(loggerFactory.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Message),
            Has.Exactly(1).Contains("could not be read"));
        Assert.That(loggerFactory.Entries.Where(e => e.Level == LogLevel.Information).Select(e => e.Message),
            Has.Exactly(1).StartsWith("[Regira] License"), "the readable key beside it still registers");
    }

    [Test]
    public void UseRegira_KeyExpiringWithinReminderPeriod_RemindsOnStandardOutput()
    {
        var key = LicenseSigner.Sign(ExpiredLicense(-(LicenseValidator.RenewalReminderPeriod - TimeSpan.FromDays(1))), _rsa);
        var (stdout, stderr) = CaptureConsole(() => new ServiceCollection().UseRegira(key));
        Assert.That(stdout, Does.Contain("Reminder").And.Contain("expires in 13 day(s)"));
        Assert.That(stderr, Is.Empty, "a key that is still valid must not start the application with an error-level line");
    }

    [Test]
    public void UseRegira_KeyExpiringAfterReminderPeriod_WritesNoReminder()
    {
        var key = LicenseSigner.Sign(ExpiredLicense(-(LicenseValidator.RenewalReminderPeriod + TimeSpan.FromDays(1))), _rsa);
        var (stdout, stderr) = CaptureConsole(() => new ServiceCollection().UseRegira(key));
        Assert.That(stdout, Does.Not.Contain("expires in"));
        Assert.That(stderr, Is.Empty);
    }

    [Test]
    public void UseRegira_TrialKeyForEntitiesAlone_WritesNoReminder_AsItGrantsNoLicenseToRenew()
    {
        var trial = ExpiredLicense(-(LicenseValidator.RenewalReminderPeriod - TimeSpan.FromDays(1)));
        trial.Tier = "trial";
        var (stdout, stderr) = CaptureConsole(() => new ServiceCollection().UseRegira(LicenseSigner.Sign(trial, _rsa)));
        Assert.That(stdout, Does.Contain("[Regira] License").And.Not.Contain("Reminder"));
        Assert.That(stderr, Is.Empty);
    }

    [Test]
    public void UseRegira_TrialKeyNamingAHostedProduct_StillReminds()
    {
        var trial = ExpiredLicense(-(LicenseValidator.RenewalReminderPeriod - TimeSpan.FromDays(1)));
        trial.Tier = "trial";
        trial.Products = ["regira.entities", "regira.services"];
        var (stdout, _) = CaptureConsole(() => new ServiceCollection().UseRegira(LicenseSigner.Sign(trial, _rsa)));
        Assert.That(stdout, Does.Contain("Reminder").And.Contain("expires in 13 day(s)"));
    }

    [Test]
    public void IsExpiringSoon_PerpetualLicense_ReturnsFalse()
    {
        Assert.That(LicenseValidator.IsExpiringSoon(new License { ExpiresAtUnix = null }, DateTimeOffset.UtcNow), Is.False);
    }

    [Test]
    public void UseRegira_ValidKey_WritesNothingToConsoleError()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var stderr = CaptureConsoleError(() => new ServiceCollection().UseRegira(key));
        Assert.That(stderr, Is.Empty);
    }

    [Test]
    public async Task UseRegira_HostStart_LogsTheConsoleLicenseLine()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var services = new ServiceCollection();
        var (stdout, _) = CaptureConsole(() => services.UseRegira(key));
        var loggerFactory = new CapturingLoggerFactory();
        services.AddSingleton<ILoggerFactory>(loggerFactory);

        await using var provider = services.BuildServiceProvider();
        foreach (var hostedService in provider.GetServices<IHostedService>())
            await hostedService.StartAsync(CancellationToken.None);

        var consoleLine = stdout.Split(Environment.NewLine).Single(l => l.StartsWith("[Regira] License"));
        Assert.That(loggerFactory.Messages, Is.EqualTo(new[] { ("Regira.Licensing", consoleLine) }));
        Assert.That(consoleLine, Does.Contain("| Version: 5 |"));
    }

    [Test]
    public void Validate_WrongProduct_ThrowsLicenseException()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.services"));
    }

    [Test]
    public void Validate_PerpetualLicense_DoesNotThrow()
    {
        var license = new License
        {
            CustomerId = "test",
            Products = ["regira.entities"],
            IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
            ExpiresAtUnix = null
        };
        var key = LicenseSigner.Sign(license, _rsa);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities"));
    }

    [Test]
    public void Validate_ProductCodeCaseInsensitive_DoesNotThrow()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "REGIRA.ENTITIES"));
    }

    // --- Trial tier ---

    [Test]
    public void Validate_TrialLicense_DoesNotThrow()
    {
        var key = LicenseSigner.Sign(TrialLicense(), _rsa);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities"));
    }

    [Test]
    public void Validate_TrialLicense_CanBeUsedMultipleTimes()
    {
        var key = LicenseSigner.Sign(TrialLicense(), _rsa);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities"));
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities"));
    }

    [Test]
    public void Validate_TrialLicense_IsPaid_ReturnsTrue()
    {
        var key = LicenseSigner.Sign(TrialLicense(), _rsa);
        var license = LicenseValidator.Validate(key, "regira.entities");
        Assert.That(license.IsPaid, Is.True);
    }

    [Test]
    public void IsTrialTier_NamesTheTrialTierOnly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LicenseDefaults.IsTrialTier("trial"), Is.True);
            Assert.That(LicenseDefaults.IsTrialTier("Trial"), Is.True);
            Assert.That(LicenseDefaults.IsTrialTier("paid"), Is.False);
            Assert.That(LicenseDefaults.IsTrialTier("community"), Is.False);
            Assert.That(LicenseDefaults.IsTrialTier("free"), Is.False);
            Assert.That(LicenseDefaults.IsTrialTier(null), Is.False);
        });
    }

    // --- LicenseParser.RawKey ---

    [Test]
    public void Parse_SetsRawKey()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var license = LicenseParser.Parse(key);
        Assert.That(license.RawKey, Is.EqualTo(key));
    }

    [Test]
    public void Validate_String_SetsRawKey()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var license = LicenseValidator.Validate(key, "regira.entities");
        Assert.That(license.RawKey, Is.EqualTo(key));
    }

    // --- License.IssuedAt / ExpiresAt ---

    [Test]
    public void IssuedAt_ComputedFromIssuedAtUnix()
    {
        var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var license = new License { IssuedAtUnix = unix };
        Assert.That(license.IssuedAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(unix)));
    }

    [Test]
    public void ExpiresAt_NullWhenExpiresAtUnixIsNull()
    {
        var license = new License { ExpiresAtUnix = null };
        Assert.That(license.ExpiresAt, Is.Null);
    }

    [Test]
    public void ExpiresAt_ComputedFromExpiresAtUnix()
    {
        var unix = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();
        var license = new License { ExpiresAtUnix = unix };
        Assert.That(license.ExpiresAt, Is.EqualTo(DateTimeOffset.FromUnixTimeSeconds(unix)));
    }

    // --- License.Developers ---

    [Test]
    public void Developers_DefaultsToOne()
    {
        var license = new License();
        Assert.That(license.Developers, Is.EqualTo(1));
    }

    [Test]
    public void Developers_RoundTripsThroughSignAndParse()
    {
        var license = ValidLicense();
        license.Developers = 5;
        var key = LicenseSigner.Sign(license, _rsa);
        var parsed = LicenseParser.Parse(key);
        Assert.That(parsed.Developers, Is.EqualTo(5));
    }

    // --- License.MajorVersion ---

    [Test]
    public void MajorVersion_ParsedFromVersionString()
    {
        Assert.That(new License { Version = "5.1.0" }.MajorVersion, Is.EqualTo(5));
        Assert.That(new License { Version = "6" }.MajorVersion, Is.EqualTo(6));
        Assert.That(new License { Version = null }.MajorVersion, Is.Null);
        Assert.That(new License { Version = "abc" }.MajorVersion, Is.Null);
    }

    // --- Version validation ---

    [Test]
    public void Validate_MatchingMajorVersion_DoesNotThrow()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa); // Version = "5"
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities", requiredMajorVersion: 5));
    }

    [Test]
    public void Validate_WrongMajorVersion_ThrowsLicenseException()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa); // Version = "5"
        var ex = Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities", requiredMajorVersion: 6));
        Assert.That(ex!.Message, Does.Contain("version"));
    }

    [Test]
    public void Validate_NullLicenseVersion_SkipsVersionCheck()
    {
        var license = ValidLicense();
        license.Version = null;
        var key = LicenseSigner.Sign(license, _rsa);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities", requiredMajorVersion: 6));
    }

    [Test]
    public void Validate_KeyForNewerMajor_ThrowsLicenseException()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa); // Version = "5"
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities", requiredMajorVersion: 4));
    }

    // a signed version nobody can read must not pass as a key without one
    [TestCase("abc")]
    [TestCase("v6")]
    [TestCase("")]
    [TestCase("99999999999")]
    public void Validate_UnreadableVersion_ThrowsLicenseException(string version)
    {
        var license = ValidLicense();
        license.Version = version;
        var key = LicenseSigner.Sign(license, _rsa);
        var ex = Assert.Throws<LicenseException>(() => LicenseValidator.Validate(key, "regira.entities", requiredMajorVersion: 6));
        Assert.That(ex!.Message, Does.Contain("version 6.x is required"));
    }

    [Test]
    public void GetStatus_UnreadableVersion_IsAVersionMismatch()
    {
        var license = ValidLicense();
        license.Version = "abc";
        var key = LicenseSigner.Sign(license, _rsa);
        var status = LicenseValidator.GetStatus(key, "regira.entities", 6);
        Assert.That(status.State, Is.EqualTo(LicenseState.VersionMismatch));
        Assert.That(status.Accepted, Is.False);
        Assert.That(status.Message, Does.Contain("is for an unreadable version"));
    }

    [Test]
    public void Validate_NoRequiredVersion_SkipsVersionCheck()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa); // Version = "5"
        Assert.DoesNotThrow(() => LicenseValidator.Validate(key, "regira.entities"));
    }

    // --- Validate(License, productCode) overload ---

    [Test]
    public void Validate_LicenseOverload_ValidatesViaRawKey()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var parsed = LicenseParser.Parse(key);
        var result = LicenseValidator.Validate(parsed, "regira.entities");
        Assert.That(result, Is.Not.Null);
    }

    [Test]
    public void Validate_LicenseOverload_WrongProduct_ThrowsLicenseException()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var parsed = LicenseParser.Parse(key);
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(parsed, "regira.services"));
    }

    [Test]
    public void Validate_LicenseOverload_NoRawKey_ThrowsLicenseException()
    {
        var license = new License { Products = ["regira.entities"] };
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(license, "regira.entities"));
    }

    [Test]
    public void Validate_LicenseOverload_MatchingMajorVersion_DoesNotThrow()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var parsed = LicenseParser.Parse(key);
        Assert.DoesNotThrow(() => LicenseValidator.Validate(parsed, "regira.entities", requiredMajorVersion: 5));
    }

    [Test]
    public void Validate_LicenseOverload_WrongMajorVersion_ThrowsLicenseException()
    {
        var key = LicenseSigner.Sign(ValidLicense(), _rsa);
        var parsed = LicenseParser.Parse(key);
        Assert.Throws<LicenseException>(() => LicenseValidator.Validate(parsed, "regira.entities", requiredMajorVersion: 6));
    }

    private static License ValidLicense(string customer = "test-customer") => new()
    {
        CustomerId = customer,
        Products = ["regira.entities"],
        Version = "5",
        IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds()
    };

    /// <summary>A negative <paramref name="expiredSince"/> yields a key that expires that far in the future.</summary>
    private static License ExpiredLicense(TimeSpan expiredSince) => new()
    {
        CustomerId = "test-customer",
        Products = ["regira.entities"],
        Version = "5",
        IssuedAtUnix = DateTimeOffset.UtcNow.AddYears(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = (DateTimeOffset.UtcNow - expiredSince).ToUnixTimeSeconds()
    };

    private static string CaptureConsoleError(Action action) => CaptureConsole(action).Stderr;

    private static (string Stdout, string Stderr) CaptureConsole(Action action)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try { action(); }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
        return (stdout.ToString(), stderr.ToString());
    }

    private static License TrialLicense(string customer = "test-customer") => new()
    {
        CustomerId = customer,
        Tier = "trial",
        Products = ["regira.entities"],
        Version = "5",
        IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds()
    };
}

/// <summary>Collects every message logged through it, with the logger's category and level.</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory, ILoggerProvider
{
    public List<(string Category, LogLevel Level, string Message)> Entries { get; } = [];
    public IEnumerable<(string Category, string Message)> Messages => Entries.Select(e => (e.Category, e.Message));

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);
    public void AddProvider(ILoggerProvider provider) { }
    public void Dispose() { }

    private sealed class CapturingLogger(CapturingLoggerFactory factory, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => factory.Entries.Add((category, logLevel, formatter(state, exception)));
    }
}
