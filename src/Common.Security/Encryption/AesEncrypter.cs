using System.Security.Cryptography;
using System.Text;
using Regira.Security.Abstractions;
using Regira.Security.Core;
using Regira.Security.Utilities;

namespace Regira.Security.Encryption;

/// <summary>
/// AES-256 with a random salt per value, so a value encrypts to a different text each time.
/// <para>
/// The costly step, PBKDF2 over the secret (<see cref="CryptoUtility.DefaultIterations"/> iterations, about 0.2 s), runs
/// once per secret and key salt; each value then derives its own AES key and IV from that master key and its random salt
/// with HKDF, in microseconds. The text is <c>aes1:</c> followed by the Base64 of the key salt, the value salt, the cipher
/// and an HMAC-SHA256 tag over the three, compared in constant time before anything is decrypted.
/// </para>
/// <para>
/// A text that does not decrypt throws <see cref="CryptographicException"/> with the same message, whatever the cause.
/// The time it takes is not the same: a malformed text is refused at once, a text with a key salt this process has not
/// seen first costs one PBKDF2 derivation.
/// </para>
/// <para>
/// A text without the prefix is the earlier format: a PBKDF2 derivation per value and no tag. It decrypts while
/// <see cref="CryptoOptions.AcceptLegacyFormat"/> is <c>true</c> (the default) and is refused with <c>false</c>. Without a
/// tag, a changed text is caught only by its padding and, in UTF-8 or ASCII, by its decrypted bytes having to be valid text, so while the
/// earlier format is accepted a client that can send texts to <see cref="Decrypt"/> and see whether they decrypt learns
/// something about earlier-format values with every attempt; see <see cref="CryptoOptions.AcceptLegacyFormat"/>.
/// <see cref="IsCurrentFormat"/> tells the two apart: decrypt an earlier value and encrypt it again to move it.
/// </para>
/// <para>
/// Derived keys are cached for the process, in three bounded caches that evict their oldest entry when full: the key each
/// secret encrypts with, the master keys of current-format values that decrypted, and the keys of earlier-format values
/// that decrypted, by the exact stored text; 10,000 entries each, the first keeping a secret in use. Together they hold at
/// most about 10 MiB.
/// </para>
/// Encrypting and decrypting need a secret: <see cref="CryptoOptions.Secret"/>, or a key passed to the call.
/// </summary>
public class AesEncrypter(CryptoOptions? options = null) : IEncrypter
{
    private const string FormatPrefix = "aes1:";
    private const int SaltSize = CryptoUtility.DefaultSaltSize;
    private const int BlockSize = 16;
    private const int TagSize = HMACSHA256.HashSizeInBytes;
    // the shortest aes1 value: two salts, one AES block (an empty text pads to one) and the tag
    private const int MinFormatSize = 2 * SaltSize + BlockSize + TagSize;
    private static readonly byte[] ValueKeyInfo = Encoding.ASCII.GetBytes("Regira.AesEncrypter.v1");

    /// <summary>The process's key caches; a test replaces them with smaller ones.</summary>
    internal static KeyCaches Caches { get; set; } = new();
    /// <summary>The PBKDF2 derivations this process ran, for tests that count them.</summary>
    internal static long Derivations => Interlocked.Read(ref _derivations);
    private static long _derivations;

    private readonly string? _secret = options?.Secret;
    private readonly Encoding _encoding = options?.Encoding ?? DefaultSecuritySettings.Encoding;
    // UTF-8 or ASCII, throwing on bytes that are not valid text instead of replacing them; null for any other encoding
    private readonly Encoding? _strictEncoding = StrictCopy(options?.Encoding ?? DefaultSecuritySettings.Encoding);
    private readonly bool _acceptLegacyFormat = options?.AcceptLegacyFormat ?? true;


    /// <summary>
    /// Whether a text is in the current, authenticated format (<c>aes1:</c>). A stored value for which this is <c>false</c>
    /// is in the earlier format: <c>encrypter.Encrypt(encrypter.Decrypt(value))</c> moves it.
    /// </summary>
    public static bool IsCurrentFormat(string? encryptedText) => encryptedText?.StartsWith(FormatPrefix, StringComparison.Ordinal) == true;

    /// <exception cref="InvalidOperationException">Neither <paramref name="key"/> nor <see cref="CryptoOptions.Secret"/> holds a secret</exception>
    public string Encrypt(string plainText, string? key = null)
    {
        var keyBytes = _encoding.GetBytes(RequireSecret(key, "encrypt"));
        var secretId = SecretId(keyBytes);
        var caches = Caches;
        // the key salt is the process's own, made here, so a client can neither choose it nor push it out of the cache
        if (!caches.Own.TryGet(secretId, out var own))
        {
            var keySalt = CryptoUtility.GenerateSalt(SaltSize);
            own = new OwnKey(keySalt, Derive(keyBytes, keySalt, 32));
            caches.Own.Add(secretId, own);
        }

        var valueSalt = CryptoUtility.GenerateSalt(SaltSize);
        var (aesKey, aesIV, macKey) = ValueKeys(own.MasterKey, valueSalt);
        var cipher = Transform(aesKey, aesIV, _encoding.GetBytes(plainText), encrypt: true);

        // encrypt-then-MAC: the tag covers both salts and the cipher
        byte[] body = [.. own.KeySalt, .. valueSalt, .. cipher];
        return FormatPrefix + Convert.ToBase64String([.. body, .. HMACSHA256.HashData(macKey, body)]);
    }
    /// <param name="encryptedText">A text <see cref="Encrypt"/> wrote, or a value in the earlier format.</param>
    /// <param name="key">
    /// The secret to decrypt with instead of <see cref="CryptoOptions.Secret"/>. An empty or blank key passed here reads
    /// earlier-format values that were written with an empty or blank secret, and nothing else.
    /// </param>
    /// <returns>
    /// The decrypted text. While <see cref="CryptoOptions.AcceptLegacyFormat"/> is <c>true</c>, an empty or blank text,
    /// a column that holds no value, gives an empty string.
    /// </returns>
    /// <exception cref="InvalidOperationException">Neither <paramref name="key"/> nor <see cref="CryptoOptions.Secret"/> holds a secret</exception>
    /// <exception cref="CryptographicException">
    /// The text does not decrypt: encrypted with another secret, changed, cut short, not Base64, or in the earlier format
    /// while <see cref="CryptoOptions.AcceptLegacyFormat"/> is <c>false</c>. One message for every cause.
    /// </exception>
    public string Decrypt(string encryptedText, string? key = null)
    {
        ArgumentNullException.ThrowIfNull(encryptedText);
        var caches = Caches;

        if (IsCurrentFormat(encryptedText))
        {
            var keyBytes = _encoding.GetBytes(RequireSecret(key, "decrypt"));
            var secretId = SecretId(keyBytes);
            var bytes = FromBase64(encryptedText[FormatPrefix.Length..]);
            if (bytes == null || bytes.Length < MinFormatSize || (bytes.Length - MinFormatSize) % BlockSize != 0) throw Failure();

            var body = bytes[..^TagSize];
            var keySalt = body[..SaltSize];
            var cacheKey = $"{secretId}:{Convert.ToBase64String(keySalt)}";
            byte[]? masterKey;
            bool cached;
            if (caches.Own.TryGet(secretId, out var own) && own.KeySalt.AsSpan().SequenceEqual(keySalt))
            {
                (masterKey, cached) = (own.MasterKey, true);
            }
            else
            {
                cached = caches.Master.TryGet(cacheKey, out masterKey);
            }
            masterKey ??= Derive(keyBytes, keySalt, 32);
            var (aesKey, aesIV, macKey) = ValueKeys(masterKey, body[SaltSize..(2 * SaltSize)]);
            // checked before decrypting, in constant time, so a changed text never reaches the padding check
            if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(macKey, body), bytes[^TagSize..])) throw Failure();
            var plain = TryTransform(aesKey, aesIV, body[(2 * SaltSize)..]) ?? throw Failure();
            // kept only once the tag held, so a client cannot add a key salt without a value this secret encrypted
            if (!cached) caches.Master.Add(cacheKey, masterKey);
            return _encoding.GetString(plain);
        }

        // the earlier format: the salt, then the cipher, with a key and IV derived from the secret and that salt
        var legacySecret = RequireSecret(key, "decrypt", allowBlankKey: true);
        if (!_acceptLegacyFormat) throw Failure();
        // an empty column holds no value; Encrypt never writes an empty text
        if (string.IsNullOrWhiteSpace(encryptedText)) return string.Empty;

        var allBytes = FromBase64(encryptedText);
        if (allBytes == null || allBytes.Length < SaltSize + BlockSize || (allBytes.Length - SaltSize) % BlockSize != 0) throw Failure();

        var legacyKeyBytes = _encoding.GetBytes(legacySecret);
        // by the exact text, not by its salt: reading a stored value again is free, a changed text pays its own derivation
        var legacyCacheKey = $"{SecretId(legacyKeyBytes)}:{Convert.ToBase64String(SHA256.HashData(allBytes))}";
        var legacyCached = caches.Legacy.TryGet(legacyCacheKey, out var derived);
        derived ??= Derive(legacyKeyBytes, allBytes[..SaltSize], 48); // 32 + 16
        var legacyPlain = TryTransform(derived[..32], derived[32..], allBytes[SaltSize..]) ?? throw Failure();
        // a text the secret did not write decrypts to random bytes, which are almost never valid UTF-8 or ASCII
        var text = TryDecodeStrict(legacyPlain) ?? throw Failure();
        if (!legacyCached) caches.Legacy.Add(legacyCacheKey, derived);
        return text;
    }

    private string RequireSecret(string? key, string action, bool allowBlankKey = false)
    {
        // a blank key passed to the call is the one way to read earlier values written with a blank secret
        if (allowBlankKey && key != null) return key;
        key ??= _secret;
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException(
                $"{nameof(AesEncrypter)} needs a secret to {action}: set {nameof(CryptoOptions)}.{nameof(CryptoOptions.Secret)} or pass a key. " +
                "The default key is published with the Regira source, so anyone could read what it encrypts.");
        }
        return key;
    }

    private static CryptographicException Failure()
        => new("The text does not decrypt: it was encrypted with another secret, changed or cut short, or it is not a value this encrypter accepts.");

    private static byte[]? FromBase64(string text)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // Only for UTF-8 and ASCII: their encoders never write bytes their decoders refuse, so every value written and read
    // in one of them passes, and random bytes almost never do. Random bytes are valid UTF-16 about 78% of the time and
    // always valid in a single-byte encoding, so there the check would protect little or nothing while refusing values
    // the earlier version read: any other encoding decodes as it did, replacing what it cannot read.
    private static Encoding? StrictCopy(Encoding encoding)
    {
        if (encoding.CodePage is not (65001 or 20127)) return null;
        var strict = (Encoding)encoding.Clone();
        strict.DecoderFallback = DecoderFallback.ExceptionFallback;
        return strict;
    }

    private string? TryDecodeStrict(byte[] bytes)
    {
        if (_strictEncoding == null) return _encoding.GetString(bytes);
        try
        {
            return _strictEncoding.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    // the cache knows a secret by its hash, so no other copy of it is kept
    private static string SecretId(byte[] keyBytes) => Convert.ToBase64String(SHA256.HashData(keyBytes));

    private static byte[] Derive(byte[] keyBytes, byte[] salt, int length)
    {
        Interlocked.Increment(ref _derivations);
        return CryptoUtility.DeriveBytes(keyBytes, length, salt, CryptoUtility.DefaultIterations);
    }

    // an AES key, an IV and an HMAC key of the value's own, from the master key and the value's random salt
    private static (byte[] Key, byte[] IV, byte[] MacKey) ValueKeys(byte[] masterKey, byte[] valueSalt)
    {
        var okm = HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, 80, valueSalt, ValueKeyInfo); // 32 + 16 + 32
        return (okm[..32], okm[32..48], okm[48..]);
    }

    private static byte[]? TryTransform(byte[] key, byte[] iv, byte[] input)
    {
        try
        {
            return Transform(key, iv, input, encrypt: false);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    // CBC with PKCS7 padding, as the earlier format was written
    private static byte[] Transform(byte[] key, byte[] iv, byte[] input, bool encrypt)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return encrypt ? aes.EncryptCbc(input, iv) : aes.DecryptCbc(input, iv);
    }

    internal sealed record OwnKey(byte[] KeySalt, byte[] MasterKey);

    /// <summary>
    /// The derived keys a process keeps, each cache bounded on its own so one kind can never push out another: what
    /// <see cref="Encrypt"/> needs stays however many values <see cref="Decrypt"/> reads.
    /// </summary>
    internal sealed class KeyCaches(int ownKeys = 10_000, int masterKeys = 10_000, int legacyKeys = 10_000)
    {
        /// <summary>The key salt and master key each secret encrypts with; a secret in use keeps its place.</summary>
        public BoundedCache<OwnKey> Own { get; } = new(ownKeys, refreshOnHit: true);
        /// <summary>Master keys of current-format values that decrypted, by secret and key salt.</summary>
        public BoundedCache<byte[]> Master { get; } = new(masterKeys);
        /// <summary>Keys of earlier-format values that decrypted, by secret and the exact stored text.</summary>
        public BoundedCache<byte[]> Legacy { get; } = new(legacyKeys);
    }

    /// <summary>
    /// A cache that holds at most its capacity and evicts its oldest entry to add another; with
    /// <paramref name="refreshOnHit"/>, the entry least recently read or added.
    /// </summary>
    internal sealed class BoundedCache<T>(int capacity, bool refreshOnHit = false) where T : class
    {
        private readonly Dictionary<string, LinkedListNode<(string Key, T Value)>> _items = new();
        private readonly LinkedList<(string Key, T Value)> _order = new(); // oldest first
        private readonly object _lock = new();

        public int Count
        {
            get { lock (_lock) return _items.Count; }
        }

        public bool TryGet(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
        {
            lock (_lock)
            {
                if (!_items.TryGetValue(key, out var node))
                {
                    value = null;
                    return false;
                }
                if (refreshOnHit)
                {
                    _order.Remove(node);
                    _order.AddLast(node);
                }
                value = node.Value.Value;
                return true;
            }
        }

        public void Add(string key, T value)
        {
            lock (_lock)
            {
                if (_items.ContainsKey(key)) return;
                _items[key] = _order.AddLast((key, value));
                while (_items.Count > capacity && _order.First is { } oldest)
                {
                    _order.RemoveFirst();
                    _items.Remove(oldest.Value.Key);
                }
            }
        }
    }
}
