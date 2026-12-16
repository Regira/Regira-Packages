// The free Entities limits are obsolete (nothing reads them) but still describe a free License until 7.0.
#pragma warning disable CS0618
using Regira.Licensing.Models;
using Regira.Licensing.Utilities;

namespace Licensing.Testing;

[TestFixture]
public class LicenseUtilityTests
{
    // Mirrors the key generator's limits configuration (product -> tier -> limitKey -> value).
    private static readonly Dictionary<string, Dictionary<string, Dictionary<string, int>>> LimitsConfig = new()
    {
        ["regira.services"] = new()
        {
            ["paid"] = new()
            {
                ["services.ratelimit.permit"] = 200,
                ["services.ratelimit.window"] = 60,
                ["services.ratelimit.queue"] = 20
            }
        },
        ["regira.mcp"] = new()
        {
            ["paid"] = new()
            {
                ["mcp.ratelimit.permit"] = 200,
                ["mcp.ratelimit.window"] = 60,
                ["mcp.ratelimit.queue"] = 20
            }
        }
    };

    private static License Bake(string? tier, params string[] products) =>
        LicenseUtility.ApplyLimits(new License { Tier = tier, Products = products }, LimitsConfig);

    // --- Free tier: entities ---

    [Test]
    public void Free_Entities_SetsEntityLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Entities);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["entities.simple"], Is.EqualTo(LicenseDefaults.EntityFreeLimits["entities.simple"]));
        Assert.That(license.Limits["entities.complex"], Is.EqualTo(LicenseDefaults.EntityFreeLimits["entities.complex"]));
    }

    [Test]
    public void Free_Entities_DoesNotSetServiceLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Entities);
        Assert.That(license.Limits!.ContainsKey("services.ratelimit.permit"), Is.False);
    }

    // --- Free tier: services ---

    [Test]
    public void Free_Services_SetsFreeLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Services);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["services.ratelimit.permit"], Is.EqualTo(LicenseDefaults.ServiceFreeLimits["services.ratelimit.permit"]));
        Assert.That(license.Limits["services.ratelimit.window"], Is.EqualTo(LicenseDefaults.ServiceFreeLimits["services.ratelimit.window"]));
    }

    [Test]
    public void Free_Services_DoesNotSetEntityLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Services);
        Assert.That(license.Limits!.ContainsKey("entities.simple"), Is.False);
    }

    // --- Free tier: mcp ---

    [Test]
    public void Free_Mcp_SetsFreeLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Mcp);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["mcp.ratelimit.permit"], Is.EqualTo(LicenseDefaults.McpFreeLimits["mcp.ratelimit.permit"]));
        Assert.That(license.Limits["mcp.ratelimit.window"], Is.EqualTo(LicenseDefaults.McpFreeLimits["mcp.ratelimit.window"]));
        Assert.That(license.Limits["mcp.ratelimit.queue"], Is.EqualTo(LicenseDefaults.McpFreeLimits["mcp.ratelimit.queue"]));
    }

    // --- Free tier: all products ---

    [Test]
    public void Free_AllProducts_SetsAllLimits()
    {
        var license = Bake("free", LicenseDefaults.Products.Entities, LicenseDefaults.Products.Services, LicenseDefaults.Products.Mcp);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!.ContainsKey("entities.simple"), Is.True);
        Assert.That(license.Limits.ContainsKey("services.ratelimit.permit"), Is.True);
        Assert.That(license.Limits.ContainsKey("mcp.ratelimit.permit"), Is.True);
    }

    // --- Paid tier: from config ---

    [Test]
    public void Paid_Services_SetsConfiguredLimits()
    {
        var license = Bake("paid", LicenseDefaults.Products.Services);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["services.ratelimit.permit"], Is.EqualTo(200));
        Assert.That(license.Limits["services.ratelimit.queue"], Is.EqualTo(20));
    }

    [Test]
    public void Paid_Mcp_SetsConfiguredLimits()
    {
        var license = Bake("paid", LicenseDefaults.Products.Mcp);
        Assert.That(license.Limits, Is.Not.Null);
        Assert.That(license.Limits!["mcp.ratelimit.permit"], Is.EqualTo(200));
        Assert.That(license.Limits["mcp.ratelimit.queue"], Is.EqualTo(20));
    }

    [Test]
    public void Paid_Entities_HasNoConfiguredLimits()
    {
        // Entities are not paid-rate-limited; no config entry => no limits.
        var license = Bake("paid", LicenseDefaults.Products.Entities);
        Assert.That(license.Limits, Is.Null);
    }

    // --- Commercial / unmapped tiers: no limits ---

    [Test]
    public void Commercial_NullTier_SetsNoLimits()
    {
        var license = Bake(null, LicenseDefaults.Products.Services);
        Assert.That(license.Limits, Is.Null);
    }

    [Test]
    public void Commercial_Mcp_SetsNoLimits()
    {
        var license = Bake(null, LicenseDefaults.Products.Mcp);
        Assert.That(license.Limits, Is.Null);
    }

    // --- Resolve ---

    // a renewal appended after the key it renews, or the old key kept under the legacy setting (listed first), still wins
    [Test]
    public void Resolve_Prefers_The_Paid_Key_That_Expires_Last()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = new License { Tier = "paid", Products = [LicenseDefaults.Products.Entities], ExpiresAtUnix = now.AddDays(-30).ToUnixTimeSeconds() };
        var renewed = new License { Tier = "paid", Products = [LicenseDefaults.Products.Entities], ExpiresAtUnix = now.AddYears(1).ToUnixTimeSeconds() };
        var free = LicenseUtility.CreateFree();

        Assert.That(LicenseUtility.Resolve([free, expired, renewed], LicenseDefaults.Products.Entities), Is.SameAs(renewed));
        Assert.That(LicenseUtility.Resolve([renewed, expired], LicenseDefaults.Products.Entities), Is.SameAs(renewed));
    }

    [Test]
    public void Resolve_Prefers_A_Key_For_The_Required_Major_Over_A_Lifetime_Key_For_Another()
    {
        var lifetimeOld = new License { Tier = "paid", Version = "6", Products = [LicenseDefaults.Products.Entities] };
        var current = new License { Tier = "paid", Version = "7", Products = [LicenseDefaults.Products.Entities], ExpiresAtUnix = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds() };

        Assert.That(LicenseUtility.Resolve([lifetimeOld, current], LicenseDefaults.Products.Entities, 7), Is.SameAs(current));
        Assert.That(LicenseUtility.Resolve([lifetimeOld, current], LicenseDefaults.Products.Entities), Is.SameAs(lifetimeOld));
    }

    [Test]
    public void Resolve_Counts_A_Key_Without_A_Version_As_Valid_And_An_Unreadable_One_As_Not()
    {
        var versionless = new License { Tier = "paid", Products = [LicenseDefaults.Products.Entities], ExpiresAtUnix = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds() };
        var unreadable = new License { Tier = "paid", Version = "abc", Products = [LicenseDefaults.Products.Entities] };

        Assert.That(LicenseUtility.Resolve([unreadable, versionless], LicenseDefaults.Products.Entities, 7), Is.SameAs(versionless));
    }

    // only a matching free key beats a paid key for another major: the paid key would be refused outright
    [Test]
    public void Resolve_Prefers_A_Free_Key_For_The_Required_Major_Over_A_Paid_Key_For_Another()
    {
        var paidOld = new License { Tier = "paid", Version = "6", Products = [LicenseDefaults.Products.Entities] };
        var freeCurrent = new License { Tier = "free", Version = "7", Products = [LicenseDefaults.Products.Entities] };

        Assert.That(LicenseUtility.Resolve([paidOld, freeCurrent], LicenseDefaults.Products.Entities, 7), Is.SameAs(freeCurrent));
    }

    [Test]
    public void ResolveLatest_Prefers_The_Highest_Major_Over_A_Lifetime_Key_For_An_Earlier_One()
    {
        var lifetimeOld = new License { Tier = "paid", Version = "6", Products = [LicenseDefaults.Products.Services] };
        var current = new License { Tier = "paid", Version = "7", Products = [LicenseDefaults.Products.Services], ExpiresAtUnix = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds() };

        Assert.That(LicenseUtility.ResolveLatest([lifetimeOld, current], LicenseDefaults.Products.Services), Is.SameAs(current));
    }

    [Test]
    public void ResolveLatest_Ignores_Keys_For_Other_Products_And_Handles_None()
    {
        var other = new License { Tier = "paid", Version = "7", Products = [LicenseDefaults.Products.Entities] };
        var services = new License { Tier = "paid", Version = "6", Products = [LicenseDefaults.Products.Services] };

        Assert.That(LicenseUtility.ResolveLatest([other, services], LicenseDefaults.Products.Services), Is.SameAs(services));
        Assert.That(LicenseUtility.ResolveLatest([other], LicenseDefaults.Products.Services), Is.Null);
        Assert.That(LicenseUtility.ResolveLatest([], LicenseDefaults.Products.Services), Is.Null);
    }

    [Test]
    public void Resolve_Returns_The_Key_For_Another_Major_When_No_Other_Exists()
    {
        var old = new License { Tier = "paid", Version = "6", Products = [LicenseDefaults.Products.Entities] };

        Assert.That(LicenseUtility.Resolve([old], LicenseDefaults.Products.Entities, 7), Is.SameAs(old));
    }
}
