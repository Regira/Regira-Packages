using Regira.Licensing.Models;
using Regira.Licensing.Services;
using System.Security.Cryptography;
using License = Regira.Licensing.Models.License;

namespace Licensing.Testing;

/// <summary>
/// <see cref="LicenseValidator.GetReleaseStatus"/> decides what an in-process product makes of a key: a key with an
/// expiry date covers every release built on or before that date, whatever its major; a lifetime key covers its own
/// major; a trial key covers none. The wall clock never decides coverage. Every row is pinned here on signed keys.
/// </summary>
[TestFixture]
public class ReleaseStatusTests
{
    private const string Product = "regira.entities";
    private const int Major = 6;
    private static readonly DateTimeOffset Now = new(2026, 9, 2, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Released = new(2026, 6, 1);

    private RSA _rsa = null!;

    // one key for the fixture: generating a 2048-bit key took longer than the test using it
    [OneTimeSetUp]
    public void CreateKey()
    {
        _rsa = RSA.Create(2048);
    }

    [OneTimeTearDown]
    public void DisposeKey()
    {
        _rsa.Dispose();
    }

    [SetUp]
    public void Setup()
    {
        LicenseValidator.TestPublicKey = _rsa;
    }

    [TearDown]
    public void Teardown()
    {
        LicenseValidator.TestPublicKey = null;
    }

    [Test]
    public void Missing_Unreadable_And_Foreign_Keys_Are_Read_As_GetStatus_Reads_Them()
    {
        var foreign = Key(Dated(Now.AddYears(1)), products: ["regira.services"]);
        Assert.Multiple(() =>
        {
            Assert.That(Status(null).State, Is.EqualTo(LicenseState.Missing));
            Assert.That(Status("not-a-key").State, Is.EqualTo(LicenseState.Invalid));
            Assert.That(Status(foreign).State, Is.EqualTo(LicenseState.NotAccepted));
            Assert.That(Status(foreign).Accepted, Is.False);
        });
    }

    [Test]
    public void Valid_Key_Is_Valid()
    {
        var status = Status(Key(Dated(Now.AddYears(1))));
        Assert.That(status.State, Is.EqualTo(LicenseState.Valid));
        Assert.That(status.Accepted, Is.True);
        Assert.That(status.Message, Is.EqualTo("The license key is valid until 2027-09-02."));
    }

    [Test]
    public void Key_Expiring_Soon_Asks_To_Renew_For_New_Releases()
    {
        var status = Status(Key(Dated(Now.AddDays(5))));
        Assert.That(status.State, Is.EqualTo(LicenseState.ExpiringSoon));
        Assert.That(status.Accepted, Is.True);
        Assert.That(status.Message, Does.Contain("expires in 5 days").And.Contain("keep receiving new releases"));
    }

    [Test]
    public void Expired_Key_Covers_A_Release_Built_Before_Its_Expiry()
    {
        var status = Status(Key(Dated(new DateTimeOffset(2026, 7, 1, 0, 0, 0, TimeSpan.Zero))));
        Assert.That(status.State, Is.EqualTo(LicenseState.Valid), "the wall clock never decides coverage");
        Assert.That(status.Accepted, Is.True);
        Assert.That(status.DaysUntilExpiry, Is.Negative);
        Assert.That(status.Message, Does.Contain("expired on 2026-07-01").And.Contain("this one included"));
    }

    [Test]
    public void Key_Covers_A_Release_Built_On_Its_Expiry_Day()
    {
        var status = Status(Key(Dated(new DateTimeOffset(2026, 6, 1, 0, 0, 1, TimeSpan.Zero))));
        Assert.That(status.Accepted, Is.True);
    }

    [Test]
    public void Expired_Key_Does_Not_Cover_A_Release_Built_After_Its_Expiry_And_Has_No_Grace()
    {
        var status = Status(Key(Dated(new DateTimeOffset(2026, 5, 31, 0, 0, 0, TimeSpan.Zero))));
        Assert.That(status.State, Is.EqualTo(LicenseState.Expired));
        Assert.That(status.Accepted, Is.False);
        Assert.That(status.Message, Does.Contain("expired on 2026-05-31").And.Contain("(2026-06-01)").And.Contain("https://regira.com/licensing"));
    }

    [Test]
    public void Build_Without_A_Release_Date_Is_Covered()
    {
        var status = LicenseValidator.GetReleaseStatus(Key(Dated(Now.AddYears(-3))), Product, null, Major, Now);
        Assert.That(status.Accepted, Is.True);
    }

    [Test]
    public void Dated_Key_Ignores_Its_Major_Version()
    {
        var license = Dated(Now.AddYears(1));
        license.Version = "5";
        var status = Status(Key(license));
        Assert.That(status.State, Is.EqualTo(LicenseState.Valid), "the release date limits a dated key, not its major");
    }

    [Test]
    public void Lifetime_Key_Covers_Its_Own_Major()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Status(Key(Lifetime("6"))).State, Is.EqualTo(LicenseState.Valid));
            Assert.That(Status(Key(Lifetime(null))).State, Is.EqualTo(LicenseState.Valid), "a lifetime key without a major covers every major");
        });
    }

    [Test]
    public void Lifetime_Key_For_Another_Major_Is_A_Version_Mismatch()
    {
        var status = Status(Key(Lifetime("5")));
        Assert.That(status.State, Is.EqualTo(LicenseState.VersionMismatch));
        Assert.That(status.Accepted, Is.False);
        Assert.That(status.Message, Does.Contain("version 5.x").And.Contain("version 6.x"));
    }

    [Test]
    public void Community_Key_Is_Valid_And_Never_Expires()
    {
        var community = Lifetime(null);
        community.Tier = "community";
        var status = Status(Key(community));
        Assert.That(status.State, Is.EqualTo(LicenseState.Valid));
        Assert.That(status.Tier, Is.EqualTo("community"));
        Assert.That(status.Message, Is.EqualTo("The license key is valid and never expires."));
    }

    [Test]
    public void Trial_Key_Grants_No_License_Whatever_Its_Expiry()
    {
        var beforeTheRelease = new DateTimeOffset(Released.AddDays(-1), TimeOnly.MinValue, TimeSpan.Zero);
        foreach (var trial in new[] { Dated(Now.AddDays(30)), Dated(Now.AddYears(1)), Dated(beforeTheRelease), Lifetime("6") })
        {
            trial.Tier = "Trial";
            var status = Status(Key(trial));
            Assert.Multiple(() =>
            {
                Assert.That(status.State, Is.EqualTo(LicenseState.NotAccepted));
                Assert.That(status.Accepted, Is.False);
                Assert.That(status.Tier, Is.EqualTo("Trial"));
                Assert.That(status.Message, Is.EqualTo("The license key is a trial key, which grants no license for production use."));
            });
        }
    }

    [Test]
    public void Trial_Key_For_Another_Product_Reads_As_A_Foreign_Key()
    {
        var trial = Dated(Now.AddDays(30));
        trial.Tier = "trial";
        var status = Status(Key(trial, products: ["regira.services"]));
        Assert.That(status.State, Is.EqualTo(LicenseState.NotAccepted));
        Assert.That(status.Message, Does.Contain("does not cover 'regira.entities'"));
    }

    // --- Keys the website issues, as releases with the previous validator read them ---
    // Those releases throw on a key they refuse, so every key issued from now on must pass the checks they make.

    [Test]
    public void Released_Validators_Accept_A_Key_Without_A_Major_Version_On_Every_Major()
    {
        var key = Dated(Now.AddYears(1));
        key.Version = null;
        Assert.That(key.IsValidForMajor(6) && key.IsValidForMajor(7), Is.True);
    }

    [Test]
    public void Released_Validators_Never_Refuse_A_Key_Without_An_Expiry_Date()
    {
        Assert.That(LicenseValidator.IsRefusedAsExpired(Lifetime(null), DateTimeOffset.MaxValue), Is.False);
    }

    [Test]
    public void Released_Validators_Count_The_Community_Tier_As_Paid()
    {
        // what lifts the registration limit of the releases that still enforce it
        Assert.That(LicenseDefaults.IsPaidTier("community"), Is.True);
    }

    private LicenseStatus Status(string? key) => LicenseValidator.GetReleaseStatus(key, Product, Released, Major, Now);

    private string Key(License license, string[]? products = null)
    {
        if (products != null)
        {
            license.Products = products;
        }
        return LicenseSigner.Sign(license, _rsa);
    }

    private static License Dated(DateTimeOffset expiresAt) => new()
    {
        CustomerId = "acme",
        Tier = "paid",
        Products = [Product],
        IssuedAtUnix = Now.AddYears(-1).ToUnixTimeSeconds(),
        ExpiresAtUnix = expiresAt.ToUnixTimeSeconds()
    };

    private static License Lifetime(string? version) => new()
    {
        CustomerId = "acme",
        Tier = "paid",
        Products = [Product],
        Version = version,
        IssuedAtUnix = Now.AddYears(-1).ToUnixTimeSeconds()
    };
}
