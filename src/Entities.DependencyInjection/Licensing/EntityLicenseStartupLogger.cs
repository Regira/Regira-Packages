using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Licensing.Models;

namespace Regira.Entities.DependencyInjection.Licensing;

/// <summary>
/// On host start, logs the entity-registration tally (category <c>Regira.Entities</c>) and the license line for this
/// release (category <c>Regira.Licensing</c>), at the level <see cref="EntityLicenseReport"/> gives it. Runs on host
/// start (web, console and worker hosts); the counts are final by then because all <c>For&lt;&gt;()</c>
/// registrations run during DI configuration. A host without an <see cref="IHostEnvironment"/> counts as Production.
/// A Production warning repeats every <see cref="RepeatInterval"/> while the host runs, and the application never
/// stops over it.
/// <para>
/// The tally names the entities, not just the counts, so a reader can see which types a registration produced —
/// owned children and attachment join entities included — and, on a machine running several apps, that the line is
/// theirs.
/// </para>
/// </summary>
internal sealed class EntityLicenseStartupLogger(
    EntityLicenseValidator validator,
    IEnumerable<License> licenses,
    ILoggerFactory loggerFactory,
    IHostEnvironment? environment = null) : IHostedService, IDisposable
{
    /// <summary>How often a Production warning repeats while the host runs.</summary>
    internal static TimeSpan RepeatInterval { get; set; } = TimeSpan.FromHours(24);

    private CancellationTokenSource? _repeat;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // One line each, no embedded newlines: a structured sink renders the template verbatim.
        loggerFactory.CreateLogger("Regira.Entities").LogInformation(
            "Regira.Entities: {Simple} simple / {Complex} complex registered (simple: {SimpleNames}; complex: {ComplexNames})",
            validator.SimpleCount, validator.ComplexCount, validator.SimpleNames, validator.ComplexNames
        );

        var logger = loggerFactory.CreateLogger("Regira.Licensing");
        var (level, message) = EntityLicenseReport.Describe(validator.GetStatus(licenses), environment?.IsProduction() ?? true);
        logger.Log(level, "{Message}", message);

        if (level >= LogLevel.Warning)
        {
            _repeat = new CancellationTokenSource();
            _ = RepeatAsync(logger, level, message, _repeat.Token);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _repeat?.Cancel();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _repeat?.Cancel();
        _repeat?.Dispose();
    }

    private static async Task RepeatAsync(ILogger logger, LogLevel level, string message, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(RepeatInterval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                logger.Log(level, "{Message}", message);
            }
        }
        catch (OperationCanceledException)
        {
            // the host is stopping
        }
    }
}
