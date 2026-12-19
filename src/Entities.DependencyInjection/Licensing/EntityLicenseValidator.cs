using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Attachments.Abstractions;
using Regira.Licensing.Models;
using Regira.Licensing.Services;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Regira.Entities.DependencyInjection.Licensing;

/// <summary>
/// Counts the entity types registered through <c>For&lt;&gt;()</c> and reads what the registered license keys make of
/// this release. It never limits a registration and never throws: the counts are information, and the license state
/// only chooses the log level (<see cref="EntityLicenseStartupLogger"/>) and the health status
/// (<see cref="EntityLicenseHealthCheck"/>).
/// </summary>
internal class EntityLicenseValidator
{
    internal const string ReleaseDateMetadataKey = "RegiraReleaseDate";

    // One validator per IServiceCollection instance; weak-keyed so it doesn't prevent GC.
    private static readonly ConditionalWeakTable<IServiceCollection, EntityLicenseValidator> Validators = new();

    internal static EntityLicenseValidator For(IServiceCollection services)
        => Validators.GetOrCreateValue(services);

    // DI registration is startup single-threaded; no locking needed.
    // An entity *type* counts once, not a registration call: the same type may be registered more than once
    // internally (e.g. an attachment entity is registered both as a plain service and with a search object). The
    // shared Attachment base table is framework infrastructure (registered once via WithAttachments and reused by
    // every owner) and is not counted.
    private readonly List<Type> _simpleEntities = [];
    private readonly List<Type> _complexEntities = [];
    private LicenseStatus? _status;

    internal int SimpleCount => _simpleEntities.Count;
    internal int ComplexCount => _complexEntities.Count;
    internal string SimpleNames => FormatNames(_simpleEntities);
    internal string ComplexNames => FormatNames(_complexEntities);

    /// <summary>
    /// The date this release was built, stamped into the assembly at pack time; null for a build without one (a
    /// source build or a project reference), which every key with an expiry date covers.
    /// </summary>
    internal DateOnly? ReleaseDate { get; set; } = ReadReleaseDate(typeof(EntityLicenseValidator).Assembly);

    /// <summary>The major version this release runs as; only a key without an expiry date is held to it.</summary>
    internal int MajorVersion { get; set; } = typeof(EntityLicenseValidator).Assembly.GetName().Version!.Major;

    internal void TrackSimple(Type entityType) => Track(_simpleEntities, entityType);

    internal void TrackComplex(Type entityType) => Track(_complexEntities, entityType);

    /// <summary>
    /// What the best registered key for <c>regira.entities</c> makes of this release, read once: the keys do not
    /// change once the container is built. A key that covers the release wins over one that does not, then a
    /// Commercial key over a Community key over a free or trial one, then the key that expires last. A trial key
    /// covers no release. Without a signed key the state is <see cref="LicenseState.Missing"/>.
    /// </summary>
    internal LicenseStatus GetStatus(IEnumerable<License> licenses, DateTimeOffset? now = null)
        => _status ??= Resolve(licenses, now ?? DateTimeOffset.UtcNow);

    private LicenseStatus Resolve(IEnumerable<License> licenses, DateTimeOffset now)
    {
        var product = LicenseDefaults.Products.Entities;
        return licenses
            .Where(l => !string.IsNullOrWhiteSpace(l.RawKey)
                && l.Products.Any(p => string.Equals(p, product, StringComparison.OrdinalIgnoreCase)))
            .Select(l => (License: l, Status: LicenseValidator.GetReleaseStatus(l.RawKey, product, ReleaseDate, MajorVersion, now)))
            .OrderByDescending(x => x.Status.Accepted)
            .ThenByDescending(x => Rank(x.License))
            .ThenByDescending(x => x.License.ExpiresAtUnix ?? long.MaxValue)
            .Select(x => x.Status)
            .FirstOrDefault()
            ?? LicenseValidator.GetReleaseStatus(null, product, ReleaseDate, MajorVersion, now);
    }

    // Community is a paid tier to IsPaid (it is named and not "free"), and it never expires, so without its own rank
    // it would outrank a Commercial key on expiry alone. A trial is paid to IsPaid too and grants no license, so
    // among keys that do not cover the release, a lapsed Commercial key is the one reported.
    private static int Rank(License license)
        => !license.IsPaid || LicenseDefaults.IsTrialTier(license.Tier) ? 0
            : string.Equals(license.Tier, "community", StringComparison.OrdinalIgnoreCase) ? 1
            : 2;

    private static void Track(List<Type> entities, Type entityType)
    {
        if (!IsSharedAttachmentBase(entityType) && !entities.Contains(entityType))
        {
            entities.Add(entityType);
        }
    }

    // The shared attachment base implements IAttachment (it carries the file). The per-owner join entity
    // implements IEntityAttachment only, so it still counts; owners implement neither.
    private static bool IsSharedAttachmentBase(Type entityType)
        => typeof(IAttachment).IsAssignableFrom(entityType);

    private static DateOnly? ReadReleaseDate(Assembly assembly)
        => assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == ReleaseDateMetadataKey)?.Value is { } value
            && DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : null;

    private static string FormatNames(List<Type> names)
        => names.Count == 0 ? "none" : string.Join(", ", names.Select(t => t.Name));
}
