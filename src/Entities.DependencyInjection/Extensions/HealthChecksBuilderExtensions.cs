using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Regira.Entities.DependencyInjection.Licensing;

namespace Regira.Entities.DependencyInjection.Extensions;

public static class HealthChecksBuilderExtensions
{
    /// <summary>
    /// Adds a health check that reports the Regira license state of this release of Regira Entities. In Production it is
    /// Healthy when a registered key covers the release, and Degraded when there is no key, the key expired before this
    /// release was built, or a lifetime key is for another major version; in every other environment it is Healthy. A
    /// host without an <c>IHostEnvironment</c> counts as Production. It is never Unhealthy, because a license never takes
    /// an instance out of service. The result's description is the same line the application logs at startup, and its
    /// data holds <c>state</c>, plus <c>tier</c> and <c>expiresAt</c> when the key has them.
    /// </summary>
    /// <param name="builder">The builder <c>services.AddHealthChecks()</c> returns.</param>
    /// <param name="name">The name the check reports under.</param>
    /// <param name="tags">Tags for filtering the check, e.g. in <c>MapHealthChecks</c>.</param>
    public static IHealthChecksBuilder AddRegiraLicense(this IHealthChecksBuilder builder, string name = "regira-license", IEnumerable<string>? tags = null)
    {
        builder.Services.TryAddSingleton(EntityLicenseValidator.For(builder.Services));
        return builder.AddCheck<EntityLicenseHealthCheck>(name, HealthStatus.Degraded, tags ?? []);
    }
}
