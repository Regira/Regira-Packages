using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Regira.Licensing.Models;

namespace Regira.Entities.DependencyInjection.Licensing;

/// <summary>
/// Reports the Regira license state of this release: Healthy when a registered key covers it, Degraded otherwise in
/// Production, and Healthy in every other environment, where the data still carries the state. A host without an
/// <see cref="IHostEnvironment"/> counts as Production. Never Unhealthy, so an orchestrator or load balancer never
/// restarts or removes an instance over a license. Registered by <c>AddRegiraLicense()</c>.
/// </summary>
internal sealed class EntityLicenseHealthCheck(
    EntityLicenseValidator validator,
    IEnumerable<License> licenses,
    IHostEnvironment? environment = null) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = validator.GetStatus(licenses);
        var isProduction = environment?.IsProduction() ?? true;
        var (_, message) = EntityLicenseReport.Describe(status, isProduction);
        var data = new Dictionary<string, object> { ["state"] = status.State.ToString() };
        if (status.Tier is { } tier)
        {
            data["tier"] = tier;
        }
        if (status.ExpiresAt is { } expiresAt)
        {
            data["expiresAt"] = expiresAt.ToString("yyyy-MM-dd");
        }
        return Task.FromResult(new HealthCheckResult(EntityLicenseReport.Health(status, isProduction), message, data: data));
    }
}
