using System.Security.Cryptography;
using System.Text;
using Regira.Security.Abstractions;
using Regira.Security.Core;
using Regira.Security.Utilities;

namespace Regira.Security.Encryption;

/// <summary>
/// Kept to decrypt what it encrypted. Its key and vector come from the secret alone, so a value always encrypts to the
/// same text, and nothing authenticates the result. <see cref="Encrypt"/> refuses the key derived from the secret the
/// library publishes (<see cref="DefaultSecuritySettings.SaltKey"/> as shipped), which is also the key without a secret:
/// anyone can decrypt with it, and the key of an empty or blank secret, which anyone can derive as well.
/// <see cref="Decrypt"/> still reads what those keys encrypted.
/// </summary>
[Obsolete("Its key and vector come from the secret alone, so a value always encrypts to the same text. Encrypt with AesEncrypter; keep this class only to decrypt what it encrypted. Will be removed in v7.")]
public class SymmetricEncrypter : IEncrypter
{
    /// <summary>The value <see cref="DefaultSecuritySettings.SaltKey"/> ships with, published with the library.</summary>
    private const string PublishedSecret = "38F81F41-DC54-4323-BED4-9434EB364C04";

    private readonly bool _usesPublicSecret;
    private readonly byte[] _defaultKey = new byte[32];
    private readonly byte[] _defaultVector = new byte[16];
    private readonly Encoding _encoding;
    private readonly string _algorithm;
    public SymmetricEncrypter(CryptoOptions? options = null)
    {
        _encoding = options?.Encoding ?? DefaultSecuritySettings.Encoding;
        _algorithm = options?.AlgorithmType ?? DefaultSecuritySettings.HashAlgorithm;
        var secret = options?.Secret ?? DefaultSecuritySettings.SaltKey;
        _usesPublicSecret = IsPublic(secret);
        GenerateKey(secret, ref _defaultKey, ref _defaultVector);
    }


    public string Encrypt(string plainText, string? secret = null)
    {
        if (secret == null ? _usesPublicSecret : IsPublic(secret))
        {
            throw new InvalidOperationException("SymmetricEncrypter will not encrypt with the key of the secret the library publishes, " +
                "which is also its key without a secret, nor with the key of an empty or blank secret: anyone could decrypt the result. " +
                "Encrypt with AesEncrypter and a secret of the application's own (CryptoOptions.Secret); SymmetricEncrypter still decrypts what those keys encrypted.");
        }

        var key = _defaultKey;
        var vector = _defaultVector;
        if (secret != null)
        {
            // a key of its own: the instance's key stays the one its options gave it
            key = new byte[_defaultKey.Length];
            vector = new byte[_defaultVector.Length];
            GenerateKey(secret, ref key, ref vector);
        }

        using var crypto = Aes.Create();
        if (crypto.LegalBlockSizes.Any() && crypto.LegalKeySizes.Any())
        {
            crypto.BlockSize = crypto.LegalBlockSizes[0].MaxSize;
            crypto.KeySize = crypto.LegalKeySizes[0].MaxSize;
        }
        crypto.Key = key;
        crypto.IV = vector;
        using var encryptor = crypto.CreateEncryptor(crypto.Key, crypto.IV);
        using var memoryStream = new MemoryStream();
        using var crptoStream = new CryptoStream(memoryStream, encryptor, CryptoStreamMode.Write);
        using (var sw = new StreamWriter(crptoStream))
        {
            // Don't convert to 'using' declaration !!
            sw.Write(plainText);
        }
        return Convert.ToBase64String(memoryStream.ToArray());
    }
    // the published secret, and an empty or blank one: keys anyone can derive
    private static bool IsPublic(string secret) => string.IsNullOrWhiteSpace(secret) || secret == PublishedSecret;

    public string Decrypt(string encryptedText, string? secret = null)
    {
        var key = _defaultKey;
        var vector = _defaultVector;
        if (secret != null)
        {
            // a key of its own: the instance's key stays the one its options gave it
            key = new byte[_defaultKey.Length];
            vector = new byte[_defaultVector.Length];
            GenerateKey(secret, ref key, ref vector);
        }

        using var crypto = Aes.Create();
        if (crypto.LegalBlockSizes.Any() && crypto.LegalKeySizes.Any())
        {
            crypto.BlockSize = crypto.LegalBlockSizes[0].MaxSize;
            crypto.KeySize = crypto.LegalKeySizes[0].MaxSize;
        }
        crypto.Key = key;
        crypto.IV = vector;
        using var decryptor = crypto.CreateDecryptor(crypto.Key, crypto.IV);
        var cipher = Convert.FromBase64String(encryptedText);
        using var memoryStream = new MemoryStream(cipher);
        using var cryptoStream = new CryptoStream(memoryStream, decryptor, CryptoStreamMode.Read);
        using var sr = new StreamReader(cryptoStream);
        return sr.ReadToEnd();
    }

    private void GenerateKey(string secret, ref byte[] key, ref byte[] vector)
    {
        var hasher = CryptoUtility.CreateHasher(_algorithm);
        var hashedBytes = hasher.ComputeHash(_encoding.GetBytes(secret));

        Array.Copy(hashedBytes, 0, key, 0, key.Length - 1);
        Array.Copy(hashedBytes, key.Length - 1, vector, 0, vector.Length - 1);
    }
}