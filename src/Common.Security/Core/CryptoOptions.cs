using System.Text;

namespace Regira.Security.Core;

public class CryptoOptions
{
    public string? AlgorithmType { get; set; }
    public string? Secret { get; set; }
    public int? Iterations { get; set; }
    public Encoding? Encoding { get; set; }
    /// <summary>
    /// <see cref="Encryption.AesEncrypter"/> only: decrypt a text without the <c>aes1:</c> prefix, the earlier format, which
    /// carries no tag, and read an empty or blank text as an empty string (default <c>true</c>, so stored values in that
    /// format stay readable).
    /// <para>
    /// While it is <c>true</c>, a client that can send texts to <c>Decrypt</c> and see whether they decrypt learns
    /// something about earlier-format values with every attempt, and with enough attempts may read them or make new ones
    /// that decrypt: each attempt costs a PBKDF2 derivation and must decrypt to valid text, which slows this down but does
    /// not prevent it. Set it to <c>false</c> on every path where <c>Decrypt</c> reads text a client sends, and everywhere
    /// once stored values are encrypted again in the current format.
    /// </para>
    /// <para>
    /// The valid-text check uses <see cref="Encoding"/> and runs only for UTF-8 (the default) and ASCII, where a changed
    /// text rarely passes it. With any other encoding (UTF-16, Latin1, a code page) an earlier-format value decodes
    /// replacing what it cannot read, and only the padding and the cost of the derivation stand in the way. An
    /// earlier-format value whose bytes are not valid UTF-8 or ASCII, such as one written under another encoding, throws
    /// when read in that encoding.
    /// </para>
    /// </summary>
    public bool AcceptLegacyFormat { get; set; } = true;
}