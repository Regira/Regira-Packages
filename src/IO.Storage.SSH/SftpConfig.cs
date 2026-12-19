namespace Regira.IO.Storage.SSH;

public class SftpConfig
{
    public string Host { get; set; } = null!;
    public int Port { get; set; } = 22;
    public string UserName { get; set; } = null!;
    public string? Password { get; set; }
    /// <summary>
    /// The server's SHA-256 host key fingerprint, as <c>ssh-keygen -lf</c> prints it (<c>SHA256:…</c>; the prefix is
    /// optional), or several separated by commas: one per key type, or the old and the new key while it is replaced.
    /// SSH.NET picks the key type: the server's Ed25519 key if it has one, else its ECDSA key, else its RSA key, so that
    /// key's fingerprint has to be among them. It is checked on every key exchange, before the password is sent, and a
    /// server presenting another key is refused with an <see cref="Renci.SshNet.Common.SshConnectionException"/> naming
    /// the key it presented. Left empty or blank, the communicator does not connect, unless <see cref="AllowAnyHostKey"/>
    /// is set. A value that is not a SHA-256 fingerprint (the prefix alone, an MD5 fingerprint) throws
    /// <see cref="ArgumentException"/> when the communicator is created. Read when the communicator is created.
    /// </summary>
    public string? HostKeyFingerprint { get; set; }
    /// <summary>
    /// Connect without checking the server's host key when <see cref="HostKeyFingerprint"/> is empty (default
    /// <c>false</c>). Any server that answers at the host's address then receives the password; a warning is logged once
    /// per communicator created with a logger, and nothing is said without one. A configured
    /// <see cref="HostKeyFingerprint"/> is always checked, whatever this is. Read when the communicator is created.
    /// </summary>
    public bool AllowAnyHostKey { get; set; }
    public string? ContainerName { get; set; } = "/";
    public bool Contained { get; set; } = true;
}