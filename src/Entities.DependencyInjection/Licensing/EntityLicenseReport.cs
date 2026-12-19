using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Regira.Licensing.Models;

namespace Regira.Entities.DependencyInjection.Licensing;

/// <summary>
/// The one translation of a Regira Entities <see cref="LicenseStatus"/> into a log line and a health status, read by
/// both <see cref="EntityLicenseStartupLogger"/> and <see cref="EntityLicenseHealthCheck"/>. Only Production warns and
/// reports Degraded; every other environment informs and reports Healthy. Nothing here changes what the application does.
/// </summary>
internal static class EntityLicenseReport
{
    private const string Terms =
        "Production use is free under the Community terms (individuals, open source, education, non-profits and small organizations) " +
        "and needs a plan above them: https://regira.com/licensing";

    /// <summary>The log level and the line for <paramref name="status"/>, in Production or any other environment.</summary>
    internal static (LogLevel Level, string Message) Describe(LicenseStatus status, bool isProduction) => status.State switch
    {
        LicenseState.Valid or LicenseState.ExpiringSoon
            => (LogLevel.Information, $"Regira.Entities: {status.Tier ?? "paid"} license. {status.Message}"),
        LicenseState.Expired or LicenseState.VersionMismatch
            => (isProduction ? LogLevel.Warning : LogLevel.Information, $"Regira.Entities: {status.Message}"),
        // a trial key: keys for another product never get here
        LicenseState.NotAccepted
            => (isProduction ? LogLevel.Warning : LogLevel.Information, $"Regira.Entities: {status.Message} {Terms}."),
        _ => isProduction
            ? (LogLevel.Warning, $"Regira.Entities runs in Production without a license key. {Terms}. Register a key with UseRegira(configuration).")
            : (LogLevel.Information, $"Regira.Entities: no license key is registered, which development and testing don't need. {Terms}.")
    };

    /// <summary>
    /// Healthy when a registered key covers this release or the application runs outside Production; Degraded in
    /// Production otherwise; never Unhealthy.
    /// </summary>
    internal static HealthStatus Health(LicenseStatus status, bool isProduction)
        => status.Accepted || !isProduction ? HealthStatus.Healthy : HealthStatus.Degraded;
}
