using Regira.Licensing.Models;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

[assembly: InternalsVisibleTo("Licensing.Testing")]
[assembly: InternalsVisibleTo("Entities.DependencyInjection.Testing")]

namespace Regira.Licensing.Services;

/// <summary>
/// Validates offline RSA-signed Regira license keys against a product code and expiry.
/// For raw decoding only, use <see cref="LicenseParser.Parse"/>.
/// </summary>
public static class LicenseValidator
{
    /// <summary>
    /// How long a hosted product (<see cref="GetStatus"/>) keeps accepting a key after its expiry date, so a late
    /// renewal does not drop a production integration to the free tier on the day itself. In-process products read
    /// <see cref="GetReleaseStatus"/>, where the release date decides and no grace period applies. That a grace
    /// period exists is public; its length is deliberately neither documented nor configurable, so it can change
    /// between versions without becoming part of the license terms.
    /// </summary>
    internal static readonly TimeSpan ExpiryGracePeriod = TimeSpan.FromDays(30);

    /// <summary>
    /// Overrides the embedded public key during testing. Set via InternalsVisibleTo in test assemblies.
    /// Always reset to null after the test.
    /// </summary>
    internal static RSA? TestPublicKey
    {
        get => LicenseParser.TestPublicKey;
        set => LicenseParser.TestPublicKey = value;
    }

    /// <summary>
    /// How far ahead of the expiry date a key is reported as <see cref="LicenseState.ExpiringSoon"/>.
    /// </summary>
    public static readonly TimeSpan RenewalReminderPeriod = TimeSpan.FromDays(14);

    /// <summary>The license has an expiry date and it has passed (grace period not considered).</summary>
    internal static bool IsPastExpiry(License license, DateTimeOffset now)
        => license.ExpiresAt is { } expiresAt && expiresAt < now;

    /// <summary>
    /// The license is still valid but expires within <see cref="RenewalReminderPeriod"/>. Consumers read
    /// <see cref="LicenseState.ExpiringSoon"/> from <see cref="GetStatus"/> rather than this predicate.
    /// </summary>
    internal static bool IsExpiringSoon(License license, DateTimeOffset now)
        => license.ExpiresAt is { } expiresAt && now <= expiresAt && expiresAt - now <= RenewalReminderPeriod;

    /// <summary>The license expired and the <see cref="ExpiryGracePeriod"/> after it has run out too.</summary>
    internal static bool IsRefusedAsExpired(License license, DateTimeOffset now)
        => license.ExpiresAt is { } expiresAt && expiresAt + ExpiryGracePeriod < now;

    /// <summary>
    /// Whether <paramref name="license"/> covers the release built on <paramref name="releaseDate"/> of a product
    /// running as <paramref name="majorVersion"/>. A key with an expiry date covers every release built on or before
    /// that date, whatever its major version; a key without one (a lifetime key) covers its own major. A build
    /// without a release date is covered.
    /// </summary>
    internal static bool CoversRelease(License license, DateOnly? releaseDate, int majorVersion)
        => license.ExpiresAt is { } expiresAt
            ? releaseDate is not { } released || released <= DateOnly.FromDateTime(expiresAt.UtcDateTime)
            : license.IsValidForMajor(majorVersion);

    /// <summary>
    /// Validates a DI-resolved <see cref="License"/> for the given product code.
    /// Uses the stored <see cref="License.RawKey"/> to re-verify the RSA signature.
    /// Throws <see cref="LicenseException"/> if the key is missing, invalid, wrong product, or expired.
    /// </summary>
    public static License Validate(License license, string productCode, int? requiredMajorVersion = null)
    {
        if (string.IsNullOrWhiteSpace(license.RawKey))
            throw new LicenseException(BuildMissingKeyMessage(productCode));
        return Validate(license.RawKey, productCode, requiredMajorVersion);
    }

    /// <summary>
    /// Validates a Regira license key for the given product code and returns the decoded license payload.
    /// Throws <see cref="LicenseException"/> if the key is missing, invalid, wrong product, or expired.
    /// </summary>
    public static License Validate(string? licenseKey, string productCode, int? requiredMajorVersion = null)
        => Validate(licenseKey, productCode, requiredMajorVersion, DateTimeOffset.UtcNow);

    /// <summary>
    /// <see cref="Validate(string?, string, int?)"/> against an explicit clock, so tests can pin the expiry and
    /// grace boundaries to a date instead of to the day they happen to run on.
    /// </summary>
    internal static License Validate(string? licenseKey, string productCode, int? requiredMajorVersion, DateTimeOffset now)
    {
        var (state, license, _) = Evaluate(licenseKey, productCode, requiredMajorVersion, now);
        return state switch
        {
            LicenseState.Missing => throw new LicenseException(BuildMissingKeyMessage(productCode)),
            LicenseState.Invalid => throw new LicenseException(BuildInvalidKeyMessage(productCode)),
            LicenseState.NotAccepted => throw new LicenseException($"The Regira license key is not valid for '{productCode}'. Verify your license at {RenewUrl}"),
            LicenseState.Expired => throw new LicenseException($"The Regira license key for '{productCode}' expired on {license!.ExpiresAt!.Value:yyyy-MM-dd}. Renew at {RenewUrl}"),
            LicenseState.VersionMismatch => throw new LicenseException($"The Regira license key for '{productCode}' is for {DescribeVersion(license!)}, but version {requiredMajorVersion!.Value}.x is required. Renew at {RenewUrl}"),
            _ when IsAccepted(state) => license!,
            _ => throw new LicenseException(BuildInvalidKeyMessage(productCode))
        };
    }

    /// <summary>
    /// Describes what a hosted product (an API, the MCP server) makes of <paramref name="licenseKey"/> without
    /// throwing: a missing, unreadable, foreign, expired or valid key each map to a <see cref="LicenseState"/> with a
    /// one-sentence message. Products expose this so a consumer can ask about a key that no longer works.
    /// <paramref name="requiredMajorVersion"/> mirrors the same argument of <see cref="Validate(string?, string, int?)"/>:
    /// pass it where the product passes it, so the two views of one key agree. The message describes the key only;
    /// what a host does with a key it does not accept (fall back to the free tier) is the host's to add.
    /// In-process products read <see cref="GetReleaseStatus"/> instead.
    /// </summary>
    public static LicenseStatus GetStatus(string? licenseKey, string productCode, int? requiredMajorVersion = null, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var (state, license, parseError) = Evaluate(licenseKey, productCode, requiredMajorVersion, at);
        var status = Describe(productCode, state, license, parseError, at);
        if (license == null)
        {
            return status;
        }

        var expiry = license.ExpiresAt?.ToString("yyyy-MM-dd");
        status.Message = state switch
        {
            LicenseState.NotAccepted => NotAcceptedMessage(productCode),
            LicenseState.Expired => $"The license key expired on {expiry} and is no longer accepted. Renew at {RenewUrl}",
            LicenseState.VersionMismatch => $"The license key is for {DescribeVersion(license)} but version {requiredMajorVersion!.Value}.x is required. Renew at {RenewUrl}",
            LicenseState.ExpiredInGrace => $"The license key expired on {expiry}. It is still accepted for a grace period but will stop working soon. Renew now at {RenewUrl}",
            LicenseState.ExpiringSoon => $"{ExpiresIn(status, expiry)} Renew now at {RenewUrl}",
            _ => ValidMessage(expiry)
        };
        return status;
    }

    /// <summary>
    /// Describes what an in-process product makes of <paramref name="licenseKey"/> for the release it runs: the
    /// release built on <paramref name="releaseDate"/>, as major version <paramref name="majorVersion"/>. A key with an
    /// expiry date covers every release built on or before that date, so the result never changes while an
    /// application runs; <paramref name="now"/> only marks a key as <see cref="LicenseState.ExpiringSoon"/>.
    /// A key without an expiry date (a lifetime key) covers its own major version. A trial key
    /// (<see cref="LicenseDefaults.IsTrialTier"/>) grants no license and covers no release. No grace period applies,
    /// and the states this method returns are <see cref="LicenseState.Missing"/>, <see cref="LicenseState.Invalid"/>,
    /// <see cref="LicenseState.NotAccepted"/> (a key for another product, or a trial key),
    /// <see cref="LicenseState.Expired"/> (the release was built after the expiry date),
    /// <see cref="LicenseState.VersionMismatch"/> (a lifetime key for another major),
    /// <see cref="LicenseState.ExpiringSoon"/> and <see cref="LicenseState.Valid"/>.
    /// </summary>
    public static LicenseStatus GetReleaseStatus(string? licenseKey, string productCode, DateOnly? releaseDate, int majorVersion, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.UtcNow;
        var (read, license, parseError) = Read(licenseKey, productCode);
        var isTrial = read is null && LicenseDefaults.IsTrialTier(license!.Tier);
        var state = read ?? (isTrial ? LicenseState.NotAccepted
            : !CoversRelease(license!, releaseDate, majorVersion)
                ? license!.ExpiresAt is null ? LicenseState.VersionMismatch : LicenseState.Expired
            : IsExpiringSoon(license!, at) ? LicenseState.ExpiringSoon
            : LicenseState.Valid);
        var status = Describe(productCode, state, license, parseError, at);
        if (license == null)
        {
            return status;
        }

        var expiry = license.ExpiresAt?.ToString("yyyy-MM-dd");
        status.Message = state switch
        {
            LicenseState.NotAccepted when isTrial => TrialMessage,
            LicenseState.NotAccepted => NotAcceptedMessage(productCode),
            LicenseState.Expired => $"The license key expired on {expiry}, before this release was built ({releaseDate:yyyy-MM-dd}). It covers releases up to {expiry}; renew at {RenewUrl} to use this one.",
            LicenseState.VersionMismatch => $"The license key is for {DescribeVersion(license)} and does not cover version {majorVersion}.x. Renew at {RenewUrl}",
            LicenseState.ExpiringSoon => $"{ExpiresIn(status, expiry)} Renew at {RenewUrl} by then to keep receiving new releases.",
            _ when IsPastExpiry(license, at) => $"The license key expired on {expiry}. It covers every release built up to that date, this one included; renew at {RenewUrl} for newer releases.",
            _ => ValidMessage(expiry)
        };
        return status;
    }

    private const string RenewUrl = "https://regira.com/licensing";

    private static string DescribeVersion(License license)
        => license.MajorVersion is { } major ? $"version {major}.x" : "an unreadable version";

    private static string NotAcceptedMessage(string productCode)
        => $"The license key does not cover '{productCode}'. Verify your license at {RenewUrl}";

    private const string TrialMessage = "The license key is a trial key, which grants no license for production use.";

    private static string ExpiresIn(LicenseStatus status, string? expiry)
        => $"The license key expires in {status.DaysUntilExpiry} day{(status.DaysUntilExpiry == 1 ? "" : "s")}, on {expiry}.";

    private static string ValidMessage(string? expiry)
        => expiry is null ? "The license key is valid and never expires." : $"The license key is valid until {expiry}.";

    /// <summary>The states a product accepts a key in, the one list both <see cref="Validate(string?, string, int?)"/> and <see cref="GetStatus"/> read.</summary>
    private static bool IsAccepted(LicenseState state)
        => state is LicenseState.ExpiredInGrace or LicenseState.ExpiringSoon or LicenseState.Valid;

    /// <summary>
    /// The status fields both <see cref="GetStatus"/> and <see cref="GetReleaseStatus"/> fill the same way: the state,
    /// what the key says about itself, and the message of a key that could not be read.
    /// </summary>
    private static LicenseStatus Describe(string productCode, LicenseState state, License? license, string? parseError, DateTimeOffset at)
    {
        var status = new LicenseStatus { ProductCode = productCode, State = state };
        if (license == null)
        {
            status.Message = state == LicenseState.Missing
                ? "No license key was presented."
                : $"The license key could not be read ({parseError!.TrimEnd('.')}).";
            return status;
        }

        status.Accepted = IsAccepted(state);
        status.CustomerId = license.CustomerId;
        status.Tier = license.Tier;
        status.Products = license.Products.ToArray();
        status.IssuedAt = license.IssuedAt;
        status.ExpiresAt = license.ExpiresAt;
        status.Limits = license.Limits is null ? null : new Dictionary<string, int>(license.Limits);
        if (license.ExpiresAt is { } expiresAt)
        {
            var days = (expiresAt - at).TotalDays;
            status.DaysUntilExpiry = (int)(days >= 0 ? Math.Ceiling(days) : Math.Floor(days));
        }
        return status;
    }

    /// <summary>
    /// Reads <paramref name="licenseKey"/> for <paramref name="productCode"/>: the state when the key is missing,
    /// unreadable or for another product, or null with the license when it is genuine and covers the product.
    /// </summary>
    private static (LicenseState? State, License? License, string? ParseError) Read(string? licenseKey, string productCode)
    {
        if (string.IsNullOrWhiteSpace(licenseKey))
        {
            return (LicenseState.Missing, null, null);
        }

        License license;
        try
        {
            license = LicenseParser.Parse(licenseKey);
        }
        catch (LicenseException ex)
        {
            return (LicenseState.Invalid, null, ex.Message);
        }

        return license.Products.Any(p => string.Equals(p, productCode, StringComparison.OrdinalIgnoreCase))
            ? (null, license, null)
            : (LicenseState.NotAccepted, license, null);
    }

    /// <summary>
    /// The one reading of a key that <see cref="Validate(string?, string, int?)"/> and <see cref="GetStatus"/> share:
    /// its state for the product, and the license when the key could be read, or why it could not.
    /// </summary>
    private static (LicenseState State, License? License, string? ParseError) Evaluate(string? licenseKey, string productCode, int? requiredMajorVersion, DateTimeOffset now)
    {
        var (read, license, parseError) = Read(licenseKey, productCode);
        if (read is { } readState)
        {
            return (readState, license, parseError);
        }

        var state = IsRefusedAsExpired(license!, now) ? LicenseState.Expired
            // a key that only just expired is still accepted for a while, so a late renewal does not cut a host off
            : !license!.IsValidForMajor(requiredMajorVersion) ? LicenseState.VersionMismatch
            : IsPastExpiry(license, now) ? LicenseState.ExpiredInGrace
            : IsExpiringSoon(license, now) ? LicenseState.ExpiringSoon
            : LicenseState.Valid;
        return (state, license, null);
    }

    private static string BuildMissingKeyMessage(string productCode) => $"""
        A Regira license key is required to use '{productCode}'.
        Obtain a license at https://regira.com/licensing and register it once at startup:
        services.UseRegira(configuration)
        """;

    private static string BuildInvalidKeyMessage(string productCode) => $"""
        The Regira license key is not valid for '{productCode}'.
        Verify the key or obtain a new one at https://regira.com/licensing
        """;
}
