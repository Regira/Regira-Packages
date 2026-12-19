using Microsoft.Extensions.Logging;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;

namespace Regira.IO.Storage.SSH;

/// <summary>
/// One SFTP connection, opened on first use. The server's host key is checked on every key exchange, the first and every
/// re-key, against <see cref="SftpConfig.HostKeyFingerprint"/>, before the password is sent; without a fingerprint the
/// communicator refuses to connect unless <see cref="SftpConfig.AllowAnyHostKey"/> is set. The host, the fingerprints and
/// the opt-out are read from the config when the communicator is created; a later change to the config has no effect.
/// Opting out without a logger is silent.
/// </summary>
public class SftpCommunicator : IDisposable
{
    private readonly SftpConfig _config;
    private readonly SftpClient _client;
    private readonly ILogger<SftpCommunicator>? _logger;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    // read once, when the communicator is created: the server it connects to and how its key is checked
    private readonly string _host;
    // the configured fingerprints as SSH.NET reports one: unpadded base64, no prefix; null when none is configured
    private readonly string[]? _expectedFingerprints;
    private readonly bool _allowAnyHostKey;
    private string? _refusedFingerprint;
    private int _warned;
    internal string ContainerName => $"/{_config.ContainerName?.TrimStart('/')}";
    internal bool Contained => _config.Contained;

    /// <exception cref="ArgumentException"><see cref="SftpConfig.HostKeyFingerprint"/> is set but is not a list of SHA-256 fingerprints</exception>
    public SftpCommunicator(SftpConfig config)
        : this(config, null)
    {
    }
    /// <param name="config">The server, the credentials and the host key fingerprints, read now.</param>
    /// <param name="logger">Warned once when <see cref="SftpConfig.AllowAnyHostKey"/> lets a connection through unverified.</param>
    /// <exception cref="ArgumentException"><see cref="SftpConfig.HostKeyFingerprint"/> is set but is not a list of SHA-256 fingerprints</exception>
    public SftpCommunicator(SftpConfig config, ILogger<SftpCommunicator>? logger)
    {
        _config = config;
        _logger = logger;
        _host = config.Host;
        // blank means not set: the opt-out decides, as it does for null
        _expectedFingerprints = string.IsNullOrWhiteSpace(config.HostKeyFingerprint)
            ? null
            : config.HostKeyFingerprint.Split(',').Select(NormalizeFingerprint).ToArray();
        _allowAnyHostKey = config.AllowAnyHostKey;
        _client = new SftpClient(_host, config.Port, config.UserName, config.Password ?? string.Empty);
        // SSH.NET raises this during every key exchange of a session, the first and every re-key, before any authentication
        _client.HostKeyReceived += (_, e) => e.CanTrust = TrustHostKey(e.FingerPrintSHA256);
    }

    // the one decision on a key: a configured fingerprint, else the opt-out, both as they were when the communicator was created
    internal bool TrustHostKey(string presented)
    {
        if (_expectedFingerprints != null)
        {
            if (_expectedFingerprints.Contains(presented.TrimEnd('='), StringComparer.Ordinal))
            {
                return true;
            }
            _refusedFingerprint = presented;
            return false;
        }
        if (!_allowAnyHostKey)
        {
            return false;
        }
        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            _logger?.LogWarning("SFTP host key of {Host} is not verified ({Setting} is set); it presented SHA256:{Fingerprint}.",
                _host, nameof(SftpConfig.AllowAnyHostKey), presented);
        }
        return true;
    }

    /// <summary>
    /// The SHA-256 fingerprint as SSH.NET reports one, unpadded base64 without a prefix, from a configured value with or
    /// without its <c>SHA256:</c> prefix (in any case), padding and surrounding spaces.
    /// </summary>
    /// <exception cref="ArgumentException">The value is not the canonical base64 of a 32-byte SHA-256 hash</exception>
    protected internal static string NormalizeFingerprint(string configured)
    {
        var fingerprint = configured.Trim();
        if (fingerprint.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
        {
            fingerprint = fingerprint["SHA256:".Length..];
        }
        fingerprint = fingerprint.TrimEnd('=');
        var bytes = new byte[32];
        // canonical: the hash re-encodes to the same text, so every runtime refuses a value whose last character
        // leaves bits over, which some runtimes' decoders accept
        if (fingerprint.Length != 43
            || !Convert.TryFromBase64String(fingerprint + "=", bytes, out var written) || written != 32
            || !string.Equals(Convert.ToBase64String(bytes).TrimEnd('='), fingerprint, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"{nameof(SftpConfig)}.{nameof(SftpConfig.HostKeyFingerprint)} is not a SHA-256 host key fingerprint: expected SHA256: followed by " +
                "43 base64 characters, as 'ssh-keygen -lf' prints it, several separated by commas (an MD5 fingerprint is not accepted; " +
                "check the value for invisible characters).", nameof(configured));
        }
        return fingerprint;
    }

    /// <summary>
    /// Whether a configured fingerprint, in any spelling <see cref="NormalizeFingerprint"/> accepts, is the one presented;
    /// a configured value that is not a SHA-256 fingerprint matches nothing.
    /// </summary>
    protected internal static bool MatchesFingerprint(string expected, string presented)
    {
        try
        {
            return string.Equals(NormalizeFingerprint(expected), presented.TrimEnd('='), StringComparison.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // before any network traffic, on the same settings the key check uses: a connection whose host key nothing checks is
    // refused unless the config opted out
    private void EnsureVerifiable()
    {
        if (_expectedFingerprints == null && !_allowAnyHostKey)
        {
            throw new InvalidOperationException(
                $"SFTP connection to {_host} refused: set {nameof(SftpConfig)}.{nameof(SftpConfig.HostKeyFingerprint)} to the server's SHA-256 host key fingerprint, " +
                "obtained from the server's administrator or on the server itself ('ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub'), " +
                $"so a server presenting another key is refused before the password is sent. To connect without checking the host key, set {nameof(SftpConfig)}.{nameof(SftpConfig.AllowAnyHostKey)} = true. " +
                "Both are read when the communicator is created.");
        }
    }

    protected internal async Task<SftpClient> Open()
    {
        if (!_client.IsConnected)
        {
            EnsureVerifiable();
            // concurrent first calls connect once
            await _connectLock.WaitAsync();
            try
            {
                if (!_client.IsConnected)
                {
                    _refusedFingerprint = null;
                    try
                    {
                        await _client.ConnectAsync(CancellationToken.None);
                    }
                    catch (SshConnectionException ex) when (_refusedFingerprint != null)
                    {
                        throw new SshConnectionException(
                            $"SFTP connection to {_host} refused before authentication: the server presented host key SHA256:{_refusedFingerprint}, " +
                            $"not one {nameof(SftpConfig)}.{nameof(SftpConfig.HostKeyFingerprint)} names. If the server's key was replaced, confirm the new " +
                            "fingerprint with its administrator rather than copying it from this message.",
                            DisconnectReason.HostKeyNotVerifiable, ex);
                    }
                }
            }
            finally
            {
                _connectLock.Release();
            }
        }
        return _client;
    }
    protected internal Task Close()
    {
        _client.Disconnect();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (_client.IsConnected)
        {
            _client.Disconnect();
        }
        _client.Dispose();
    }
}
