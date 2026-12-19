using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Regira.Licensing.Models;
using Regira.Licensing.Services;
using Regira.Licensing.Utilities;

namespace Regira.Licensing.DependencyInjection;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Reads license keys from <c>configuration["Regira:LicenseKeys"]</c> and registers each parsed
    /// <see cref="License"/> as a singleton, writing its settings to the console and, once the host starts, to the
    /// <c>Regira.Licensing</c> logger.
    /// </summary>
    public static IServiceCollection UseRegira(this IServiceCollection services, IConfiguration configuration)
    {
        var keys = new[] { configuration["Regira:LicenseKey"] } // legacy singular key, still honoured
            .Concat(configuration.GetSection("Regira:LicenseKeys")
            .GetChildren().Select(s => s.Value))
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .OfType<string>()
            .ToArray();
        return services.UseRegira(keys);
    }

    /// <summary>
    /// Parses and registers each Regira license key as a singleton, writing its settings to the console and, once the
    /// host starts, to the <c>Regira.Licensing</c> logger, so a file sink holds the line too.
    /// A key that expires within <see cref="LicenseValidator.RenewalReminderPeriod"/> additionally writes a renewal
    /// reminder to the console, unless it is a trial key for Regira Entities alone, which grants no license to renew.
    /// A key that cannot be read (a malformed key or one whose signature does not verify)
    /// never throws: it writes an error to the console's error stream and the logger, and counts as no key.
    /// A null or empty key registers a free-tier <see cref="License"/> with the default limits from
    /// <see cref="LicenseDefaults"/>; calling with no keys registers nothing.
    /// A single key can cover multiple products; pass several keys to combine them — they coexist and
    /// each product picks the key that serves it best.
    /// </summary>
    public static IServiceCollection UseRegira(this IServiceCollection services, params string?[] licenseKeys)
    {
        foreach (var licenseKey in licenseKeys)
        {
            License license;
            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                license = LicenseUtility.CreateFree();
            }
            else
            {
                try
                {
                    license = LicenseParser.Parse(licenseKey);
                }
                catch (LicenseException ex)
                {
                    var error = new LicenseKeyError(DescribeUnreadableKey(ex));
                    Console.Error.WriteLine($"[Regira] ERROR: {error.Message}");
                    services.AddSingleton(error);
                    continue;
                }
            }

            var (customerId, products, version, issuedAt, expiresAt, limits) = Describe(license);

            Console.WriteLine($"[Regira] License — Customer: {customerId} | Products: {products} | Version: {version} | Issued: {issuedAt} | Expires: {expiresAt} | Limits: {limits}");

            var now = DateTimeOffset.UtcNow;
            if (LicenseValidator.IsExpiringSoon(license, now) && !IsEntitiesTrial(license))
            {
                // Standard output on purpose: collectors file stderr as error level, and a healthy application
                // with days left on its key should not start with an error line.
                var daysLeft = Math.Max(0, (int)Math.Ceiling((license.ExpiresAt!.Value - now).TotalDays));
                Console.WriteLine($"[Regira] Reminder: the license for {products} expires in {daysLeft} day(s), on {expiresAt}. Renew now at https://regira.com/licensing");
            }

            services.AddSingleton(license);
        }

        // The console lines above are written while services are registered, before any logger exists;
        // this repeats them through ILogger at host start, so a logging pipeline (a file sink) holds them too.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, LicenseStartupLogger>());

        return services;
    }

    /// <summary>
    /// A trial key that names no product but Regira Entities. It grants no license there, so nothing about it is
    /// renewed; a trial key that also names a hosted product keeps its reminder.
    /// </summary>
    private static bool IsEntitiesTrial(License license)
        => LicenseDefaults.IsTrialTier(license.Tier)
            && license.Products.All(p => string.Equals(p, LicenseDefaults.Products.Entities, StringComparison.OrdinalIgnoreCase));

    /// <summary>The error line for a key that could not be read. Never quotes the key itself.</summary>
    private static string DescribeUnreadableKey(LicenseException ex)
        => $"A Regira license key could not be read ({ex.Message.TrimEnd('.')}) and is ignored, as if no key were registered. Verify the key at https://regira.com/licensing";

    /// <summary>The fields of the startup line, formatted as the console and the logger both write them.</summary>
    internal static (string CustomerId, string Products, string Version, string IssuedAt, string ExpiresAt, string Limits) Describe(License license) =>
    (
        license.CustomerId ?? "(none)",
        string.Join(", ", license.Products),
        license.Version == null ? "any" : license.MajorVersion?.ToString() ?? "unreadable",
        license.IssuedAt.ToString("yyyy-MM-dd"),
        license.ExpiresAt?.ToString("yyyy-MM-dd") ?? "never",
        license.Limits?.Count > 0
            ? string.Join(", ", license.Limits.Select(kv => $"{kv.Key}={kv.Value}"))
            : "(none)"
    );
}

/// <summary>A license key <c>UseRegira</c> could not read, kept so the startup logger can report it.</summary>
internal sealed record LicenseKeyError(string Message);
