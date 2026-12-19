using System.Net;
using System.Net.Sockets;
using Regira.IO.Storage.SSH;

namespace IO.Testing.SSH;

// How a configured host key fingerprint is read and compared, and what happens without one; no server is needed.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class SftpHostKeyTests
{
    // the form SSH.NET reports: unpadded base64, without the "SHA256:" prefix
    private const string Presented = "ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og";

    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    [TestCase("sha256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    [TestCase("ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    [TestCase("ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og=")]
    [TestCase("  SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og ")]
    public void Trusts_The_Configured_Fingerprint(string configured)
        => Assert.That(Probe.Matches(configured, Presented), Is.True);

    // base64 is case-sensitive: a valid fingerprint that differs in case or in one character is another key
    [TestCase("SHA256:OhD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    [TestCase("SHA256:AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    public void Refuses_Any_Other_Key(string configured)
        => Assert.That(Probe.Matches(configured, Presented), Is.False);

    // a subclass comparing a value it was given: one that is not a fingerprint matches nothing, without throwing
    [TestCase("")]
    [TestCase("SHA256:")]
    [TestCase("MD5:97:70:33:82:fd:29:3a:73:39:af:6a:07:ad:f8:80:49")]
    public void MatchesFingerprint_Matches_Nothing_For_A_Value_That_Is_Not_A_Fingerprint(string configured)
        => Assert.That(Probe.Matches(configured, Presented), Is.False);

    // a value that cannot be a SHA-256 fingerprint is a configuration error, never one that matches nothing or anything
    [TestCase("SHA256:")]
    [TestCase("SHA256:   ")]
    [TestCase("MD5:97:70:33:82:fd:29:3a:73:39:af:6a:07:ad:f8:80:49")]
    [TestCase("97:70:33:82:fd:29:3a:73:39:af:6a:07:ad:f8:80:49")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6O")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6OgA")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9Wpaf!LFsOfLOtGGQCQo6Og")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9Wpaf LFsOfLOtGGQCQo6Og")]
    // not canonical: the last of 43 characters carries 2 bits a 32-byte hash leaves zero, so a hash never re-encodes to
    // these; some runtimes' decoders accept them, so the check re-encodes and compares, the same on every target
    [TestCase("SHA256:OHD8VZEXGWO6EZ8GSEJQ9WPAFGLFSOFLOTGGQCQO6OG")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Oh")]
    // a list holds fingerprints only
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og,")]
    [TestCase("SHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og; SHA256:AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    [TestCase("\uFEFFSHA256:ohD8VZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og")]
    public void A_Fingerprint_That_Cannot_Be_Valid_Is_Refused_When_The_Communicator_Is_Created(string configured)
    {
        var ex = Assert.Throws<ArgumentException>(() => new SftpCommunicator(Config(configured)));
        Assert.That(ex!.Message, Does.Contain(nameof(SftpConfig.HostKeyFingerprint)));
    }

    // refused before a socket opens: the listener never sees a connection
    [Test]
    public async Task Without_A_Fingerprint_No_Connection_Is_Attempted()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var communicator = new SftpCommunicator(new SftpConfig { Host = "127.0.0.1", Port = port, UserName = "user", Password = "secret" });

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new SftpService(communicator).List());
            Assert.Multiple(() =>
            {
                Assert.That(ex!.Message, Does.Contain(nameof(SftpConfig.HostKeyFingerprint)).And.Contain("ssh-keygen").And.Contain(nameof(SftpConfig.AllowAnyHostKey)));
                Assert.That(listener.Pending(), Is.False);
            });
        }
        finally
        {
            listener.Stop();
        }
    }

    // blank counts as not set: without the opt-out nothing connects, with it the communicator is created
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task A_Blank_Fingerprint_Is_Not_Set(string? configured)
    {
        using var refused = new SftpCommunicator(Config(configured));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SftpService(refused).List());

        var config = Config(configured);
        config.AllowAnyHostKey = true;
        using var optedOut = new SftpCommunicator(config);
        Assert.That(optedOut.TrustHostKey(Presented), Is.True);
    }

    // one per key type, or the old and the new key while it is replaced
    [Test]
    public void Any_Of_Several_Fingerprints_Is_Trusted()
    {
        const string other = "AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og";
        using var communicator = new SftpCommunicator(Config($"SHA256:{other}, sha256:{Presented}="));

        Assert.Multiple(() =>
        {
            Assert.That(communicator.TrustHostKey(Presented), Is.True);
            Assert.That(communicator.TrustHostKey(other), Is.True);
            Assert.That(communicator.TrustHostKey("BBBBVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og"), Is.False);
        });
    }

    // the handler decides every key exchange, the first and every re-key, on the settings the communicator was created with
    [Test]
    public void Without_A_Fingerprint_Or_The_Opt_Out_The_Handler_Refuses_Every_Key()
    {
        var config = Config(null);
        using var communicator = new SftpCommunicator(config);
        config.AllowAnyHostKey = true;

        Assert.That(communicator.TrustHostKey(Presented), Is.False);
    }

    [Test]
    public async Task The_Opt_Out_Is_Read_When_The_Communicator_Is_Created()
    {
        var config = Config(null);
        config.AllowAnyHostKey = true;
        using var communicator = new SftpCommunicator(config);
        config.AllowAnyHostKey = false;
        config.HostKeyFingerprint = "SHA256:AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og";

        // a re-key on a session opened with the opt-out is trusted as the first exchange was
        Assert.That(communicator.TrustHostKey(Presented), Is.True);

        var withdrawn = Config(null);
        using var refused = new SftpCommunicator(withdrawn);
        withdrawn.AllowAnyHostKey = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => new SftpService(refused).List());
    }

    [Test]
    public async Task A_Fingerprint_Set_After_Creation_Is_Not_Read_And_The_Message_Says_So()
    {
        var config = Config(null);
        using var communicator = new SftpCommunicator(config);
        config.HostKeyFingerprint = $"SHA256:{Presented}";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new SftpService(communicator).List());
        Assert.That(ex!.Message, Does.Contain("read when the communicator is created"));
    }

    [Test]
    public void A_Fingerprint_Cleared_After_Creation_Is_Still_Checked()
    {
        var config = Config($"SHA256:{Presented}");
        using var communicator = new SftpCommunicator(config);
        config.HostKeyFingerprint = null;
        config.AllowAnyHostKey = true;

        Assert.That(communicator.TrustHostKey("AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og"), Is.False);
    }

    // the host named is the one the communicator connects to
    [Test]
    public async Task Messages_Name_The_Host_The_Communicator_Was_Created_For()
    {
        var config = Config(null);
        config.Host = "sftp-a.invalid";
        using var communicator = new SftpCommunicator(config);
        config.Host = "sftp-b.invalid";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new SftpService(communicator).List());
        Assert.That(ex!.Message, Does.Contain("sftp-a.invalid").And.Not.Contain("sftp-b.invalid"));
    }

    private static SftpConfig Config(string? fingerprint) => new() { Host = "localhost", UserName = "user", HostKeyFingerprint = fingerprint };

    private sealed class Probe(SftpConfig config) : SftpCommunicator(config)
    {
        public static bool Matches(string expected, string presented) => MatchesFingerprint(expected, presented);
    }
}
