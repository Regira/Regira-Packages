using Entities.DependencyInjection.Testing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Entities.DependencyInjection.Attachments;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Licensing;
using Regira.IO.Storage.FileSystem;
using Regira.Licensing.DependencyInjection;
using Regira.Licensing.Models;
using Regira.Licensing.Services;
using System.Security.Cryptography;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.DependencyInjection.Testing;

/// <summary>
/// A license never stops an application: no registration count and no key state throws. The license state only
/// chooses the log level (Production warns, every other environment informs) and the health status (Production reports
/// Degraded when no key covers the release; every other environment reports Healthy, with the state in the data).
/// Every row of that table is pinned here.
/// </summary>
// Sets and disposes the process-wide LicenseValidator.TestPublicKey, which the license-reading code
// every other fixture exercises reads, and the startup logger's static repeat interval. Kept out of the parallel shift.
[TestFixture]
[NonParallelizable]
public class LicenseReportingTests
{
    private static readonly int CurrentMajor = typeof(Regira.Entities.DependencyInjection.Extensions.ServiceCollectionExtensions).Assembly.GetName().Version!.Major;
    private static readonly DateOnly ReleaseDate = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(-6);

    private RSA _testRsa = null!;

    // one key for the fixture: generating a 2048-bit key took longer than the test using it
    [OneTimeSetUp]
    public void CreateKey()
    {
        _testRsa = RSA.Create(2048);
    }

    [OneTimeTearDown]
    public void DisposeKey()
    {
        _testRsa.Dispose();
    }

    [SetUp]
    public void Setup()
    {
        LicenseValidator.TestPublicKey = _testRsa;
    }

    [TearDown]
    public void Teardown()
    {
        LicenseValidator.TestPublicKey = null;
        EntityLicenseStartupLogger.RepeatInterval = TimeSpan.FromHours(24);
    }

    // --- No registration count and no key state throws ---

    [Test]
    public void ManyRegistrations_WithoutAKey_DoNotThrow()
    {
        var services = new ServiceCollection();
        Assert.DoesNotThrow(() => RegisterMany(services));
    }

    [Test]
    public void ManyRegistrations_WithAnExpiredKey_ALifetimeKeyForAnotherMajor_OrAnUnreadableKey_DoNotThrow()
    {
        foreach (var keys in new[] { new[] { Expired() }, [Lifetime(CurrentMajor - 1)], ["not.a.valid.license"] })
        {
            var services = new ServiceCollection();
            Assert.DoesNotThrow(() =>
            {
                services.UseRegira(keys);
                RegisterMany(services);
            });
        }
    }

    // --- The runtime behavior table: log level per environment, and health status ---

    [Test]
    public async Task ValidKey_LogsTheLicenseLine_AndIsHealthy([Values] bool production)
    {
        var report = await Report(production, Key(Dated(DateTimeOffset.UtcNow.AddYears(1))));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(report.Message, Does.StartWith("Regira.Entities: paid license. The license key is valid until"));
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task CommunityKey_LogsTheLicenseLine_AndIsHealthy([Values] bool production)
    {
        var report = await Report(production, Key(Community()));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(report.Message, Is.EqualTo("Regira.Entities: community license. The license key is valid and never expires."));
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task NoKey_WarnsInProduction_InformsElsewhere_AndIsDegradedInProductionOnly([Values] bool production)
    {
        var report = await Report(production);
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(production ? LogLevel.Warning : LogLevel.Information));
            Assert.That(report.Message, Does.Contain("Community terms").And.Contain("https://regira.com/licensing"));
            Assert.That(report.Health, Is.EqualTo(production ? HealthStatus.Degraded : HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task NoKey_InDevelopment_IsHealthy_AndTheDataKeepsTheState()
    {
        var report = await Report(production: false);
        Assert.Multiple(() =>
        {
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
            Assert.That(report.Message, Does.Contain("no license key is registered"));
            Assert.That(report.Data["state"], Is.EqualTo(nameof(LicenseState.Missing)));
            Assert.That(report.Data.Keys, Is.EquivalentTo(new[] { "state" }));
        });
    }

    [Test]
    public async Task ExpiredKey_InDevelopment_IsHealthy_AndTheDataKeepsTheStateTierAndExpiry()
    {
        var report = await Report(production: false, Expired());
        Assert.Multiple(() =>
        {
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
            Assert.That(report.Data["state"], Is.EqualTo(nameof(LicenseState.Expired)));
            Assert.That(report.Data["tier"], Is.EqualTo("paid"));
            Assert.That(report.Data["expiresAt"], Is.EqualTo(ReleaseDate.AddDays(-10).ToString("yyyy-MM-dd")));
        });
    }

    [Test]
    public async Task KeyExpiringSoon_Informs_AndIsHealthy([Values] bool production)
    {
        var report = await Report(production, Key(Dated(DateTimeOffset.UtcNow.AddDays(5))));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(report.Message, Does.Contain("keep receiving new releases"));
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task ExpiredKey_CoveringThisRelease_Informs_AndIsHealthy([Values] bool production)
    {
        var report = await Report(production, Key(Dated(new DateTimeOffset(ReleaseDate.AddDays(10), TimeOnly.MinValue, TimeSpan.Zero))));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(LogLevel.Information));
            Assert.That(report.Message, Does.Contain("this one included"));
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task ExpiredKey_BeforeThisRelease_WarnsInProduction_InformsElsewhere_AndIsDegradedInProductionOnly([Values] bool production)
    {
        var report = await Report(production, Expired());
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(production ? LogLevel.Warning : LogLevel.Information));
            Assert.That(report.Message, Does.Contain("before this release was built"));
            Assert.That(report.Health, Is.EqualTo(production ? HealthStatus.Degraded : HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task LifetimeKey_ForAnotherMajor_WarnsInProduction_InformsElsewhere_AndIsDegradedInProductionOnly([Values] bool production)
    {
        var report = await Report(production, Lifetime(CurrentMajor - 1));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(production ? LogLevel.Warning : LogLevel.Information));
            Assert.That(report.Message, Does.Contain($"version {CurrentMajor}.x"));
            Assert.That(report.Health, Is.EqualTo(production ? HealthStatus.Degraded : HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task TrialKey_WarnsInProduction_InformsElsewhere_AndIsDegradedInProductionOnly([Values] bool production)
    {
        var report = await Report(production, Key(Trial()));
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(production ? LogLevel.Warning : LogLevel.Information));
            Assert.That(report.Message, Does.StartWith("Regira.Entities: The license key is a trial key, which grants no license for production use."));
            Assert.That(report.Message, Does.Contain("Community terms").And.Contain("https://regira.com/licensing"));
            Assert.That(report.Health, Is.EqualTo(production ? HealthStatus.Degraded : HealthStatus.Healthy));
            Assert.That(report.Data["state"], Is.EqualTo(nameof(LicenseState.NotAccepted)));
            Assert.That(report.Data["tier"], Is.EqualTo("trial"));
        });
    }

    [Test]
    public async Task ATrialKey_NeverWinsOverACommunityKey_OrALapsedCommercialKey([Values] bool trialFirst)
    {
        var trial = Key(Trial());
        var community = Key(Community());
        var lapsed = Expired();
        var withCommunity = trialFirst ? await Report(production: true, trial, community) : await Report(production: true, community, trial);
        var withLapsed = trialFirst ? await Report(production: true, trial, lapsed) : await Report(production: true, lapsed, trial);
        Assert.Multiple(() =>
        {
            Assert.That(withCommunity.Health, Is.EqualTo(HealthStatus.Healthy));
            Assert.That(withCommunity.Data["tier"], Is.EqualTo("community"));
            Assert.That(withLapsed.Health, Is.EqualTo(HealthStatus.Degraded));
            Assert.That(withLapsed.Message, Does.Contain("before this release was built"), "renewing is the advice that helps");
        });
    }

    [Test]
    public async Task LifetimeKey_ForThisMajor_IsHealthy()
    {
        var report = await Report(production: true, Lifetime(CurrentMajor));
        Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
    }

    [Test]
    public async Task DatedKey_ForAnotherMajor_IsHealthy_TheReleaseDateDecides()
    {
        var license = Dated(DateTimeOffset.UtcNow.AddYears(1), version: (CurrentMajor - 1).ToString());
        var report = await Report(production: true, Key(license));
        Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
    }

    [Test]
    public async Task UnreadableKey_LogsAnError_AndCountsAsNoKey([Values] bool production)
    {
        var report = await Report(production, "not.a.valid.license");
        Assert.Multiple(() =>
        {
            Assert.That(report.Entries, Has.Some.Matches<LogEntry>(e => e!.Level == LogLevel.Error && e.Message.Contains("could not be read")));
            Assert.That(report.Level, Is.EqualTo(production ? LogLevel.Warning : LogLevel.Information));
            Assert.That(report.Message, Does.Contain("Community terms"));
            Assert.That(report.Health, Is.EqualTo(production ? HealthStatus.Degraded : HealthStatus.Healthy));
        });
    }

    [Test]
    public async Task AHostWithoutAnEnvironment_CountsAsProduction()
    {
        var report = await Report(production: null);
        Assert.Multiple(() =>
        {
            Assert.That(report.Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(report.Health, Is.EqualTo(HealthStatus.Degraded));
            Assert.That(report.Data["state"], Is.EqualTo(nameof(LicenseState.Missing)));
        });
    }

    [Test]
    public async Task ACommercialKey_WinsOverACommunityKey([Values] bool communityFirst)
    {
        var commercial = Key(Dated(DateTimeOffset.UtcNow.AddYears(1)));
        var community = Key(Community());
        var report = communityFirst
            ? await Report(production: true, community, commercial)
            : await Report(production: true, commercial, community);
        Assert.Multiple(() =>
        {
            Assert.That(report.Data["tier"], Is.EqualTo("paid"));
            Assert.That(report.Data.ContainsKey("expiresAt"), Is.True);
        });
    }

    [Test]
    public async Task AKeyCoveringThisRelease_WinsOverOneThatDoesNot()
    {
        var report = await Report(production: true, Lifetime(CurrentMajor - 1), Key(Dated(DateTimeOffset.UtcNow.AddYears(1))));
        Assert.That(report.Health, Is.EqualTo(HealthStatus.Healthy));
    }

    [Test]
    public async Task ProductionWarning_Repeats_WhileTheHostRuns()
    {
        EntityLicenseStartupLogger.RepeatInterval = TimeSpan.FromMilliseconds(20);
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Environments.Production));
        services.UseEntities<ContosoContext>().For<Course>();
        var loggers = new CapturingLoggerFactory();
        services.AddSingleton<ILoggerFactory>(loggers);

        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().ToList();
        foreach (var service in hosted)
        {
            await service.StartAsync(CancellationToken.None);
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Warnings() < 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        foreach (var service in hosted)
        {
            await service.StopAsync(CancellationToken.None);
        }

        Assert.That(Warnings(), Is.GreaterThanOrEqualTo(3));

        int Warnings() => loggers.Snapshot().Count(e => e.Level == LogLevel.Warning);
    }

    // --- The registration tally ---

    [Test]
    public async Task Tally_NamesTheRegisteredEntities_ForEveryCount()
    {
        var services = new ServiceCollection();
        RegisterMany(services);

        var report = await Report(services, production: false);

        Assert.That(report.Tally, Is.EqualTo(
            "Regira.Entities: 6 simple / 3 complex registered " +
            "(simple: Course, Department, Enrollment, Instructor, OfficeAssignment, Student; complex: Person, Instructor, Department)"));
    }

    [Test]
    public async Task Tally_CountsAnAttachmentOwnerAndItsJoinEntityOnce_AndNotTheSharedBase()
    {
        // The shared Attachment base (registered via WithAttachments) is framework infrastructure and is not counted;
        // the per-owner join entity (registered via HasAttachments) counts once, though it is registered twice
        // internally; the owner counts as itself.
        var services = new ServiceCollection();
        services.UseEntities<ContosoContext>()
            .WithAttachments(_ => new BinaryFileService(new FileSystemOptions()))
            .For<Course, int, CourseSearchObject>(e => e.HasAttachments(item => item.Attachments))
            .For<Department>();

        var report = await Report(services, production: false);

        Assert.That(report.Tally, Does.StartWith("Regira.Entities: 3 simple / 0 complex registered (simple: Course, CourseAttachment, Department;"));
    }

    [Test]
    public async Task Tally_IsSharedAcrossUseEntitiesCalls()
    {
        var services = new ServiceCollection();
        services.UseEntities<ContosoContext>().For<Course>().For<Department>();
        services.UseEntities<ContosoContext>().For<Enrollment>();

        var report = await Report(services, production: false);

        Assert.That(report.Tally, Does.StartWith("Regira.Entities: 3 simple / 0 complex registered"));
    }

    // --- Helpers ---

    private static void RegisterMany(IServiceCollection services)
        => services.UseEntities<ContosoContext>()
            .For<Course>()
            .For<Department>()
            .For<Enrollment>()
            .For<Instructor>()
            .For<OfficeAssignment>()
            .For<Student>()
            .For<Person, CourseSearchObject, CourseSortBy, CourseIncludes>()
            .For<Instructor, CourseSearchObject, CourseSortBy, CourseIncludes>()
            .For<Department, CourseSearchObject, CourseSortBy, CourseIncludes>();

    private static Task<LicenseReport> Report(bool? production, params string[] keys)
    {
        var services = new ServiceCollection();
        if (keys.Length > 0)
        {
            var error = Console.Error;
            Console.SetError(TextWriter.Null); // UseRegira writes an unreadable key to the console's error stream too
            try { services.UseRegira(keys); }
            finally { Console.SetError(error); }
        }
        services.UseEntities<ContosoContext>().For<Course>();
        return Report(services, production);
    }

    private string Key(License license) => LicenseSigner.Sign(license, _testRsa);

    // Starts the registered hosted services and runs the health check; production null registers no environment.
    private static async Task<LicenseReport> Report(IServiceCollection services, bool? production)
    {
        EntityLicenseValidator.For(services).ReleaseDate = ReleaseDate;
        if (production is { } isProduction)
        {
            services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(isProduction ? Environments.Production : Environments.Development));
        }
        services.AddLogging();
        services.AddHealthChecks().AddRegiraLicense();
        var loggers = new CapturingLoggerFactory();
        services.AddSingleton<ILoggerFactory>(loggers);

        await using var provider = services.BuildServiceProvider();
        var hosted = provider.GetServices<IHostedService>().ToList();
        foreach (var service in hosted)
        {
            await service.StartAsync(CancellationToken.None);
        }
        var health = await provider.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        foreach (var service in hosted)
        {
            await service.StopAsync(CancellationToken.None);
        }

        var entries = loggers.Snapshot();
        var line = entries.Single(e => e.Category == "Regira.Licensing" && e.Message.StartsWith("Regira.Entities"));
        var tally = entries.Single(e => e.Category == "Regira.Entities").Message;
        var entry = health.Entries["regira-license"];
        Assert.That(entry.Description, Is.EqualTo(line.Message), "the health check describes the state as the log line does");
        return new LicenseReport(line.Level, line.Message, entry.Status, entry.Data, tally, entries);
    }

    private static License Dated(DateTimeOffset expiresAt, string? version = null) => new()
    {
        CustomerId = "test-customer",
        Products = ["regira.entities"],
        Tier = "paid",
        Version = version,
        IssuedAtUnix = expiresAt.AddYears(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = expiresAt.ToUnixTimeSeconds()
    };

    private string Expired()
        => Key(Dated(new DateTimeOffset(ReleaseDate.AddDays(-10), TimeOnly.MinValue, TimeSpan.Zero)));

    private string Lifetime(int major) => LicenseSigner.Sign(new License
    {
        CustomerId = "test-customer",
        Products = ["regira.entities"],
        Tier = "paid",
        Version = major.ToString(),
        IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds()
    }, _testRsa);

    // as the website issued it: 30 days, running when this release was built
    private static License Trial() => new()
    {
        CustomerId = "test-customer",
        Products = ["regira.entities"],
        Tier = "trial",
        IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = DateTimeOffset.UtcNow.AddDays(29).ToUnixTimeSeconds()
    };

    private static License Community() => new()
    {
        CustomerId = "someone@example.com",
        Products = ["regira.entities"],
        Tier = "community",
        IssuedAtUnix = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds()
    };

    private sealed record LicenseReport(LogLevel Level, string Message, HealthStatus Health, IReadOnlyDictionary<string, object> Data, string Tally, IReadOnlyList<LogEntry> Entries);

    private sealed record LogEntry(string Category, LogLevel Level, string Message);

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Entities.DependencyInjection.Testing";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class CapturingLoggerFactory : ILoggerFactory
    {
        private readonly List<LogEntry> _entries = [];
        public IReadOnlyList<LogEntry> Snapshot()
        {
            lock (_entries)
            {
                return _entries.ToList();
            }
        }
        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
        public void AddProvider(ILoggerProvider provider) { }
        public void Dispose() { }

        private sealed class Logger(CapturingLoggerFactory owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._entries)
                {
                    owner._entries.Add(new LogEntry(category, logLevel, formatter(state, exception)));
                }
            }
        }
    }
}
