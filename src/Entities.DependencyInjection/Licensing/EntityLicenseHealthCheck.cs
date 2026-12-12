using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Regira.Licensing.Models;

namespace Regira.Entities.DependencyInjection.Licensing;

/// <summary>
/// Reports the Regira license state of this release: Healthy when a registered key covers it, Degraded otherwise.
/// Never Unhealthy, so an orchestrator or load balancer never restarts or removes an instance over a license.
/// Registered by <c>AddRegiraLicense()</c>.
/// </summary>
internal sealed class EntityLicenseHealthCheck(
    EntityLicenseValidator validator,
    IEnumerable<License> licenses,
    IHostEnvironment? environment = null) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var status = validator.GetStatus(licenses);
        var (_, message) = EntityLicenseReport.Describe(status, environment?.IsProduction() ?? true);
        var data = new Dictionary<string, object> { ["state"] = status.State.ToString() };
        if (status.Tier is { } tier)
        {
            data["tier"] = tier;
        }
        if (status.ExpiresAt is { } expiresAt)
        {
            data["expiresAt"] = expiresAt.ToString("yyyy-MM-dd");
        }
        return Task.FromResult(new HealthCheckResult(EntityLicenseReport.Health(status), message, data: data));
    }
}
