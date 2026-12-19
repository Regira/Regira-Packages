using System.Security.Cryptography;
using System.Text;
using Regira.Security.Core;
using Regira.Security.Encryption;

namespace Security.Testing;

/// <summary>
/// What <see cref="AesEncrypter"/> keeps and derives, counted with real PBKDF2 derivations in caches made small; and the
/// values an earlier version wrote that need care: empty ones and ones written with a blank secret.
/// </summary>
[TestFixture]
[NonParallelizable] // the caches and the derivation count belong to the process
public class AES_KeyCacheTests
{
    private const string Secret = "a-secret-from-configuration";
    private const string CurrentFormatVector = "aes1:8Yh5JHnwYpiwE8XOzw6XMvhaXk4QhQAZMjj42hzVS5dwNay9l6gzwzhknZHrLQoUsaGkB77eLwgk9ZyB2OK5EFRkgmw/kTVUXOQr0/UfchEZSC4VZB/dRVn8NpILMVld";
    private const string LegacyVector = "hT1+ZegMbSKnlVoTnQIIYzpA8gKeOKKW83kkaz9ozLRvkcQpTfmQ58w/XasC8MO1";
    // written by the Regira.Security 6.5.0 algorithm: with Secret = "" and " ", of an empty text, and of non-ASCII text
    private const string EmptySecretVector = "pqYHLI/VyIF+uM+tyJSYnWMo/BpOva3HMTd785HFg8w4D8fN9atbcJ/O9wWmcPdd";
    private const string BlankSecretVector = "nMrk/rqMOdzVDGwTEiTwI37GtDP+RWR0lNHzn4Rq7hsWmaXkPI1sBRpe0XQxN0Il";
    private const string EmptyTextVector = "EsG+gRNS6JLxTE6reA5PKQkbPYyYFx4NbtyjhjTLGUQ=";
    private const string NonAsciiVector = "0cm5sVz18f1c7Xrnx9ecdxGxcnosdQKrRJejU01Zd+o1SQ4L8XwaM3frlcmYCKvQ8Ozd4Kh9h9iRKxhpla2sVw==";
    private const string NonAscii = "héllo wörld € 日本語 🙂";

    private AesEncrypter.KeyCaches _saved = null!;
    [SetUp] public void SaveCaches() => _saved = AesEncrypter.Caches;
    [TearDown] public void RestoreCaches() => AesEncrypter.Caches = _saved;

    private static long Derivations(Action action)
    {
        var before = AesEncrypter.Derivations;
        action();
        return AesEncrypter.Derivations - before;
    }

    // the earlier format, as Regira.Security 6.5.0 wrote it
    private static string LegacyEncrypt(byte[] plain, string key, Encoding? encoding = null)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var derived = Rfc2898DeriveBytes.Pbkdf2((encoding ?? Encoding.UTF8).GetBytes(key), salt, 500_000, HashAlgorithmName.SHA512, 48);
        using var aes = Aes.Create();
        aes.Key = derived[..32];
        return Convert.ToBase64String([.. salt, .. aes.EncryptCbc(plain, derived[32..])]);
    }

    [Test]
    public void Reading_Earlier_Values_Never_Pushes_Out_The_Key_Encrypt_Needs()
    {
        AesEncrypter.Caches = new AesEncrypter.KeyCaches(ownKeys: 2, masterKeys: 2, legacyKeys: 2);
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = Secret });
        var legacy = Enumerable.Range(0, 4).Select(i => LegacyEncrypt(Encoding.UTF8.GetBytes($"row {i}"), Secret)).ToList();

        Assert.That(Derivations(() => legacy.ForEach(v => encrypter.Decrypt(v))), Is.EqualTo(4));
        Assert.That(Derivations(() => encrypter.Encrypt("first")), Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            // whatever was read before, encrypting and reading back new values derives nothing more
            Assert.That(Derivations(() =>
            {
                for (var i = 0; i < 20; i++) Assert.That(encrypter.Decrypt(encrypter.Encrypt($"value {i}")), Is.EqualTo($"value {i}"));
            }), Is.Zero);
            Assert.That(AesEncrypter.Caches.Legacy.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void A_Full_Master_Key_Cache_Evicts_Its_Oldest_Entry()
    {
        // three values with three key salts, as three processes write them
        var values = Enumerable.Range(0, 3).Select(i =>
        {
            AesEncrypter.Caches = new AesEncrypter.KeyCaches();
            return new AesEncrypter(new CryptoOptions { Secret = Secret }).Encrypt($"process {i}");
        }).ToList();
        AesEncrypter.Caches = new AesEncrypter.KeyCaches(ownKeys: 2, masterKeys: 2, legacyKeys: 2);
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = Secret });

        Assert.Multiple(() =>
        {
            Assert.That(Derivations(() => values.ForEach(v => decrypter.Decrypt(v))), Is.EqualTo(3));
            Assert.That(Derivations(() => decrypter.Decrypt(values[2])), Is.Zero);
            Assert.That(Derivations(() => decrypter.Decrypt(values[1])), Is.Zero);
            Assert.That(Derivations(() => decrypter.Decrypt(values[0])), Is.EqualTo(1));
            Assert.That(AesEncrypter.Caches.Master.Count, Is.EqualTo(2));
        });
    }

    // an earlier value is kept by its exact text: reading it again is free, a changed text pays its own derivation
    [Test]
    public void An_Earlier_Value_Is_Cached_By_Its_Exact_Text()
    {
        AesEncrypter.Caches = new AesEncrypter.KeyCaches();
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = Secret });
        var changed = Convert.FromBase64String(LegacyVector);
        changed[^17] ^= 0x80;

        Assert.Multiple(() =>
        {
            Assert.That(Derivations(() => decrypter.Decrypt(LegacyVector)), Is.EqualTo(1));
            Assert.That(Derivations(() => decrypter.Decrypt(LegacyVector)), Is.Zero);
            Assert.That(Derivations(() => Assert.Throws<CryptographicException>(() => decrypter.Decrypt(Convert.ToBase64String(changed)))), Is.EqualTo(1));
            Assert.That(Derivations(() => decrypter.Decrypt(LegacyVector)), Is.Zero);
        });
    }

    // a wrong key, or a changed text, decrypts to random bytes; the rare ones with valid padding are not valid text
    [Test]
    public void An_Earlier_Value_That_Is_Not_Valid_Text_Does_Not_Decrypt()
    {
        var invalid = LegacyEncrypt([0x61, 0xFF, 0xFE, 0x62], Secret);
        Assert.Throws<CryptographicException>(() => new AesEncrypter(new CryptoOptions { Secret = Secret }).Decrypt(invalid));
    }

    // the valid-text check runs where an encoding's own encoder never writes invalid bytes (UTF-8, ASCII); any other
    // encoding reads an earlier value as Regira.Security 6.5.0 did, replacing what it cannot decode
    [Test]
    public void An_Earlier_Value_Not_Valid_In_Unicode_Decrypts_With_Unicode_As_Before()
    {
        // three bytes, as UTF-8 writes "abc": UTF-16 has an odd byte left over and replaces it
        var stored = LegacyEncrypt("abc"u8.ToArray(), Secret, Encoding.Unicode);
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = Secret, Encoding = Encoding.Unicode });

        Assert.That(decrypter.Decrypt(stored), Is.EqualTo(Encoding.Unicode.GetString("abc"u8.ToArray())).And.EndsWith("\uFFFD"));
    }

    [Test]
    public void An_Earlier_Value_Read_As_Latin1_Decrypts_Whatever_Its_Bytes()
    {
        var stored = LegacyEncrypt([0x61, 0xFF, 0xFE, 0x62], Secret, Encoding.Latin1);
        Assert.That(new AesEncrypter(new CryptoOptions { Secret = Secret, Encoding = Encoding.Latin1 }).Decrypt(stored), Is.EqualTo("aÿþb"));
    }

    [Test]
    public void An_Earlier_Value_Not_Valid_In_Ascii_Does_Not_Decrypt_With_Ascii()
    {
        var stored = LegacyEncrypt([0x61, 0xC3, 0xA9], Secret, Encoding.ASCII);
        Assert.Throws<CryptographicException>(() => new AesEncrypter(new CryptoOptions { Secret = Secret, Encoding = Encoding.ASCII }).Decrypt(stored));
    }

    // the key each secret encrypts with stays while it is used, however many other secrets pass through
    [Test]
    public void A_Secret_In_Use_Keeps_Its_Key_While_Others_Pass_Through()
    {
        AesEncrypter.Caches = new AesEncrypter.KeyCaches(ownKeys: 2, masterKeys: 2, legacyKeys: 2);
        var encrypter = new AesEncrypter();

        Assert.Multiple(() =>
        {
            Assert.That(Derivations(() => { encrypter.Encrypt("x", "hot"); encrypter.Encrypt("x", "cold"); }), Is.EqualTo(2));
            Assert.That(Derivations(() => encrypter.Encrypt("x", "hot")), Is.Zero);
            Assert.That(Derivations(() => encrypter.Encrypt("x", "new")), Is.EqualTo(1));
            Assert.That(Derivations(() => encrypter.Encrypt("x", "hot")), Is.Zero);
            Assert.That(Derivations(() => encrypter.Encrypt("x", "cold")), Is.EqualTo(1));
            Assert.That(AesEncrypter.Caches.Own.Count, Is.EqualTo(2));
        });
    }

    [Test]
    public void The_Caches_Hold_Ten_Thousand_Entries_Each()
    {
        var caches = new AesEncrypter.KeyCaches();
        for (var i = 0; i < 10_050; i++)
        {
            caches.Own.Add($"{i}", new AesEncrypter.OwnKey(new byte[16], new byte[32]));
            caches.Master.Add($"{i}", new byte[32]);
            caches.Legacy.Add($"{i}", new byte[48]);
        }
        Assert.That(new[] { caches.Own.Count, caches.Master.Count, caches.Legacy.Count }, Is.All.EqualTo(10_000));
    }

    [Test]
    public void Earlier_Values_Of_Empty_And_NonAscii_Text_Decrypt()
    {
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = Secret });
        Assert.Multiple(() =>
        {
            Assert.That(decrypter.Decrypt(EmptyTextVector), Is.Empty);
            Assert.That(decrypter.Decrypt(NonAsciiVector), Is.EqualTo(NonAscii));
            Assert.That(decrypter.Decrypt(decrypter.Encrypt("")), Is.Empty);
            Assert.That(decrypter.Decrypt(decrypter.Encrypt(NonAscii)), Is.EqualTo(NonAscii));
        });
    }

    // an empty column holds no value: read as an empty string while the earlier format is accepted, refused without it
    [TestCase("")]
    [TestCase("   ")]
    public void An_Empty_Stored_Text_Reads_As_Empty(string stored)
    {
        Assert.Multiple(() =>
        {
            Assert.That(new AesEncrypter(new CryptoOptions { Secret = Secret }).Decrypt(stored), Is.Empty);
            Assert.Throws<CryptographicException>(() => new AesEncrypter(new CryptoOptions { Secret = Secret, AcceptLegacyFormat = false }).Decrypt(stored));
        });
    }

    // values Regira.Security 6.5.0 wrote with an empty or blank secret: the blank key, passed to the call, reads them
    [TestCase(EmptySecretVector, "", "written with Secret = \"\"")]
    [TestCase(BlankSecretVector, " ", "written with Secret = \" \"")]
    public void An_Earlier_Value_Written_With_A_Blank_Secret_Decrypts_With_That_Key_Passed(string stored, string blankKey, string plain)
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = Secret });
        Assert.Multiple(() =>
        {
            Assert.That(encrypter.Decrypt(stored, blankKey), Is.EqualTo(plain));
            // only there: not from the options, not for the current format, never to encrypt
            Assert.Throws<InvalidOperationException>(() => new AesEncrypter(new CryptoOptions { Secret = blankKey }).Decrypt(stored));
            Assert.Throws<InvalidOperationException>(() => encrypter.Decrypt(CurrentFormatVector, blankKey));
            Assert.Throws<InvalidOperationException>(() => encrypter.Encrypt(plain, blankKey));
            Assert.Throws<CryptographicException>(() => new AesEncrypter(new CryptoOptions { Secret = Secret, AcceptLegacyFormat = false }).Decrypt(stored, blankKey));
        });
    }
}
