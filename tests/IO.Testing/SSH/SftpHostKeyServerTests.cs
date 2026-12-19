using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Regira.IO.Storage.SSH;
using Renci.SshNet.Common;

namespace IO.Testing.SSH;

// The host key check against a real SSH server: what connects, what is refused, and whether the password was offered,
// read from the server's own log.
[TestFixture]
[NonParallelizable] // counts the server's log lines between calls
[Category("Containers")]
public class SftpHostKeyServerTests
{
    private const string OtherKey = "SHA256:AAAAVZEXGWo6Ez8GSEJQ9WpafgLFsOfLOtGGQCQo6Og";
    private SftpServer? _server;

    [OneTimeSetUp]
    public async Task OneTimeSetUp() => _server = await SftpServer.StartAsync();
    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_server != null) await _server.DisposeAsync();
    }

    // sshd logs each password it is offered, accepted or failed
    private async Task<int> PasswordsOffered() => Regex.Matches(await _server!.LogAsync(), "password for", RegexOptions.IgnoreCase).Count;

    private async Task<(Exception? Error, int Passwords)> List(SftpCommunicator communicator)
    {
        var before = await PasswordsOffered();
        Exception? error = null;
        try
        {
            await new SftpService(communicator).List();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        await Task.Delay(300); // the server writes its log line after the client has its answer
        return (error, await PasswordsOffered() - before);
    }

    private SftpConfig Config(string? fingerprint, bool allowAnyHostKey = false)
    {
        var config = _server!.Config();
        config.HostKeyFingerprint = fingerprint;
        config.AllowAnyHostKey = allowAnyHostKey;
        return config;
    }

    [Test]
    public async Task The_Matching_Key_Connects_Again_After_A_Disconnect()
    {
        using var communicator = new Reconnecting(Config(_server!.HostKeyFingerprint));
        var first = await List(communicator);
        await communicator.Disconnect();
        var second = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(first.Error, Is.Null);
            Assert.That(second.Error, Is.Null);
            Assert.That(first.Passwords + second.Passwords, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task Another_Key_Is_Refused_Before_The_Password_Is_Sent()
    {
        using var communicator = new SftpCommunicator(Config(OtherKey));
        var (error, passwords) = await List(communicator);
        var again = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<SshConnectionException>());
            Assert.That(error!.Message, Does.Contain(_server!.HostKeyFingerprint).And.Contain(nameof(SftpConfig.HostKeyFingerprint)));
            Assert.That(((SshConnectionException)error).DisconnectReason, Is.EqualTo(Renci.SshNet.Messages.Transport.DisconnectReason.HostKeyNotVerifiable));
            Assert.That(passwords, Is.Zero);
            // every connect is checked, not only the first
            Assert.That(again.Error, Is.TypeOf<SshConnectionException>());
            Assert.That(again.Passwords, Is.Zero);
        });
    }

    [Test]
    public async Task Without_A_Fingerprint_Nothing_Is_Sent()
    {
        using var communicator = new SftpCommunicator(Config(null));
        var (error, passwords) = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<InvalidOperationException>());
            Assert.That(passwords, Is.Zero);
        });
    }

    // the fingerprint wins: setting the opt-out as well never weakens a configured check
    [Test]
    public async Task A_Fingerprint_Is_Checked_Even_With_AllowAnyHostKey()
    {
        using var communicator = new SftpCommunicator(Config(OtherKey, allowAnyHostKey: true));
        var (error, passwords) = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<SshConnectionException>());
            Assert.That(passwords, Is.Zero);
        });
    }

    [Test]
    public async Task AllowAnyHostKey_Connects_And_Warns_Once()
    {
        var logger = new RecordingLogger();
        using var communicator = new Reconnecting(Config(null, allowAnyHostKey: true), logger);
        var first = await List(communicator);
        await communicator.Disconnect();
        var second = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(first.Error, Is.Null);
            Assert.That(second.Error, Is.Null);
            Assert.That(logger.Warnings, Has.Count.EqualTo(1));
            Assert.That(logger.Warnings[0], Does.Contain(nameof(SftpConfig.AllowAnyHostKey)).And.Contain(_server!.HostKeyFingerprint));
        });
    }

    // SSH.NET picks the key type, Ed25519 before ECDSA before RSA: the server's own RSA fingerprint alone is refused
    [Test]
    public async Task The_Fingerprint_Of_A_Key_Type_SSHNET_Does_Not_Pick_Is_Refused()
    {
        var rsa = await RsaFingerprint();
        using var communicator = new SftpCommunicator(Config(rsa));
        var (error, passwords) = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<SshConnectionException>());
            Assert.That(error!.Message, Does.Contain(_server!.HostKeyFingerprint));
            Assert.That(passwords, Is.Zero);
        });
    }

    // one fingerprint per key type: whichever SSH.NET picks is among them
    [Test]
    public async Task One_Of_Several_Fingerprints_Connects()
    {
        using var communicator = new SftpCommunicator(Config($"{await RsaFingerprint()},{_server!.HostKeyFingerprint}"));
        var (error, passwords) = await List(communicator);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(passwords, Is.EqualTo(1));
        });
    }

    // an empty value from configuration is not set: the opt-out applies
    [Test]
    public async Task An_Empty_Fingerprint_With_AllowAnyHostKey_Connects()
    {
        using var communicator = new SftpCommunicator(Config("", allowAnyHostKey: true));
        var (error, _) = await List(communicator);

        Assert.That(error, Is.Null);
    }

    // the opt-out is read when the communicator is created: withdrawing it during the connect changes nothing, and
    // granting it after creation does not open a communicator created without it
    [Test]
    public async Task The_Opt_Out_Is_Read_When_The_Communicator_Is_Created()
    {
        var optedOut = Config(null, allowAnyHostKey: true);
        using var connecting = new SftpCommunicator(optedOut);
        var during = List(connecting);
        optedOut.AllowAnyHostKey = false;
        var (duringError, _) = await during;

        var notOptedOut = Config(null);
        using var refused = new SftpCommunicator(notOptedOut);
        notOptedOut.AllowAnyHostKey = true;
        var (afterError, passwords) = await List(refused);

        Assert.Multiple(() =>
        {
            Assert.That(duringError, Is.Null);
            Assert.That(afterError, Is.TypeOf<InvalidOperationException>());
            Assert.That(passwords, Is.Zero);
        });
    }

    private async Task<string> RsaFingerprint()
        => Regex.Match(await _server!.ExecAsync("ssh-keygen -lf /etc/ssh/ssh_host_rsa_key.pub"), @"SHA256:\S+").Value;

    private sealed class Reconnecting(SftpConfig config, ILogger<SftpCommunicator>? logger = null) : SftpCommunicator(config, logger)
    {
        public Task Disconnect() => Close();
    }

    private sealed class RecordingLogger : ILogger<SftpCommunicator>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }
}
