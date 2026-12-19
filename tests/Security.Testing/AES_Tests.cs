using Regira.Security.Core;
using Regira.Security.Encryption;

namespace Security.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class AES_Tests
{
    [TestCase(LoremIpsum.Value, LoremIpsum.Value)]
    [TestCase("password", "secret")]
    [TestCase("123456", "secret")]
    public void Decrypt_Encrypted_Success(string plaintext, string? secret)
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        var encrypted = encrypter.Encrypt(plaintext);
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        var decrypted = decrypter.Decrypt(encrypted);
        Assert.That(decrypted, Is.EqualTo(plaintext));
    }
    // the default key is published with the source, so encrypting with it protects nothing
    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase(" ", null)]
    [TestCase(null, "")]
    [TestCase(null, " ")]
    public void Encrypt_Without_A_Secret_Throws(string? secret, string? key)
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        Assert.Throws<InvalidOperationException>(() => encrypter.Encrypt("password", key));
    }
    [Test]
    public void Encrypt_With_A_Key_Needs_No_Secret()
    {
        var encrypter = new AesEncrypter();
        var encrypted = encrypter.Encrypt("password", "secret");
        Assert.That(encrypter.Decrypt(encrypted, "secret"), Is.EqualTo("password"));
    }
    // decrypting never falls back to the published default key: a value built with it is not taken as valid
    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase(" ", null)]
    [TestCase(null, "")]
    [TestCase(null, " ")]
    public void Decrypt_Without_A_Secret_Throws(string? secret, string? key)
    {
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        Assert.Throws<InvalidOperationException>(() => decrypter.Decrypt(CurrentFormatVector, key));
        if (key == null)
        {
            Assert.Throws<InvalidOperationException>(() => decrypter.Decrypt(DefaultKeyValue));
        }
    }
    // what an application encrypted without a secret stays readable by passing the default key, to encrypt it again
    // with its own secret: the ciphertext comes from Regira.Security 6.5.0
    private const string DefaultKeyValue = "qFoyP6+Y4L9woVv7jsYfWLyD2jJUteufD4WdNA4QJP+Y+PeoNMKveqte6ZbKTJoq6BoOXZHBemBI6GS5Py9Y2Q==";
    [Test]
    public void A_Value_The_Default_Key_Encrypted_Moves_To_The_Apps_Secret()
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "the app's own secret" });
        var plain = encrypter.Decrypt(DefaultKeyValue, DefaultSecuritySettings.SaltKey);
        var moved = encrypter.Encrypt(plain);

        Assert.Multiple(() =>
        {
            Assert.That(plain, Is.EqualTo("32087901-04E0-47EB-959E-A3A7EBB36DCD"));
            Assert.That(AesEncrypter.IsCurrentFormat(moved), Is.True);
            Assert.That(encrypter.Decrypt(moved), Is.EqualTo(plain));
        });
    }

    // the earlier format, a key derived per value with no version prefix, stays readable: the ciphertext comes from
    // the AesEncrypter that ran the full key derivation on every call
    [TestCase("BE71096123456769", "a-secret-from-configuration", "hT1+ZegMbSKnlVoTnQIIYzpA8gKeOKKW83kkaz9ozLRvkcQpTfmQ58w/XasC8MO1")]
    public void Decrypt_Reads_The_Earlier_Format(string plaintext, string secret, string encrypted)
    {
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        Assert.That(decrypter.Decrypt(encrypted), Is.EqualTo(plaintext));
    }
    [Test]
    public void Encrypt_Writes_The_Versioned_Format()
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "secret" });
        Assert.That(encrypter.Encrypt("password"), Does.StartWith("aes1:"));
    }
    [Test]
    public void Encrypting_Twice_Gives_Different_Texts()
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "secret" });
        Assert.That(encrypter.Encrypt("password"), Is.Not.EqualTo(encrypter.Encrypt("password")));
    }
    [Test]
    public void Another_Instance_With_The_Same_Secret_Decrypts()
    {
        var encrypted = new AesEncrypter(new CryptoOptions { Secret = "secret" }).Encrypt("password");
        Assert.That(new AesEncrypter(new CryptoOptions { Secret = "secret" }).Decrypt(encrypted), Is.EqualTo("password"));
    }
    // the tag tells another secret apart, where an unauthenticated CBC text could decrypt to garbage
    [Test]
    public void Another_Secret_Throws()
    {
        var encrypted = new AesEncrypter(new CryptoOptions { Secret = "secret" }).Encrypt("password");
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = "another secret" });
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => decrypter.Decrypt(encrypted));
    }
    // a changed byte anywhere (salts, cipher or tag) is refused before the cipher is decrypted
    [TestCase(0)]
    [TestCase(20)]
    [TestCase(40)]
    [TestCase(-1)]
    public void A_Changed_Value_Throws(int index)
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "secret" });
        var bytes = Convert.FromBase64String(encrypter.Encrypt("password")["aes1:".Length..]);
        bytes[index < 0 ? bytes.Length + index : index] ^= 0x01;
        var changed = "aes1:" + Convert.ToBase64String(bytes);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => encrypter.Decrypt(changed));
    }
    [Test]
    public void A_Truncated_Value_Throws()
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "secret" });
        var bytes = Convert.FromBase64String(encrypter.Encrypt("password")["aes1:".Length..]);
        var truncated = "aes1:" + Convert.ToBase64String(bytes[..40]);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => encrypter.Decrypt(truncated));
    }
    // a column too short cuts the text to a length that is not Base64, which a caller's catch of the documented
    // exception must still see
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void A_Value_Cut_To_No_Base64_Throws(int cut)
    {
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "secret" });
        var encrypted = encrypter.Encrypt("password");
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => encrypter.Decrypt(encrypted[..^cut]));
    }
    // the key derivation (about 0.2 s) runs once per secret, not per value: an EF value converter decrypts every row it
    // reads, and 50 rows took 10 s
    [Test]
    public void Decrypting_Many_Values_Derives_The_Key_Once()
    {
        var values = Enumerable.Range(0, 50).Select(i => $"BE{i:D14}").ToList();
        var encrypter = new AesEncrypter(new CryptoOptions { Secret = "a secret for 50 rows" });
        var encrypted = values.Select(v => encrypter.Encrypt(v)).ToList();

        var decrypter = new AesEncrypter(new CryptoOptions { Secret = "a secret for 50 rows" });
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var decrypted = encrypted.Select(v => decrypter.Decrypt(v)).ToList();
        stopwatch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(decrypted, Is.EqualTo(values));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(3)));
        });
    }
    // a value in the earlier format pays the derivation when it is first read, not on every read
    [TestCase("BE71096123456769", "a-secret-from-configuration", "hT1+ZegMbSKnlVoTnQIIYzpA8gKeOKKW83kkaz9ozLRvkcQpTfmQ58w/XasC8MO1")]
    public void Reading_An_Earlier_Value_Again_Is_Cached(string plaintext, string secret, string encrypted)
    {
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = secret });
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var decrypted = Enumerable.Range(0, 30).Select(_ => decrypter.Decrypt(encrypted)).Distinct().ToList();
        stopwatch.Stop();

        Assert.Multiple(() =>
        {
            Assert.That(decrypted, Is.EqualTo(new[] { plaintext }));
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(2)));
        });
    }

    // written by AesEncrypter in Regira.Security 6.7.0, before every failure got one message
    private const string CurrentFormatVector = "aes1:8Yh5JHnwYpiwE8XOzw6XMvhaXk4QhQAZMjj42hzVS5dwNay9l6gzwzhknZHrLQoUsaGkB77eLwgk9ZyB2OK5EFRkgmw/kTVUXOQr0/UfchEZSC4VZB/dRVn8NpILMVld";
    private const string LegacyVector = "hT1+ZegMbSKnlVoTnQIIYzpA8gKeOKKW83kkaz9ozLRvkcQpTfmQ58w/XasC8MO1";
    private const string VectorSecret = "a-secret-from-configuration";
    private const string VectorPlain = "BE71096123456769";
    private const string FailureMessage = "The text does not decrypt: it was encrypted with another secret, changed or cut short, or it is not a value this encrypter accepts.";

    private static AesEncrypter Vectors(bool acceptLegacy = true)
        => new(new CryptoOptions { Secret = VectorSecret, AcceptLegacyFormat = acceptLegacy });

    [Test]
    public void Values_The_Published_Version_Wrote_Still_Decrypt()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Vectors().Decrypt(CurrentFormatVector), Is.EqualTo(VectorPlain));
            Assert.That(Vectors().Decrypt(LegacyVector), Is.EqualTo(VectorPlain));
            Assert.That(Vectors(acceptLegacy: false).Decrypt(CurrentFormatVector), Is.EqualTo(VectorPlain));
        });
    }

    [Test]
    public void Refusing_The_Earlier_Format_Refuses_A_Text_Without_The_Prefix()
    {
        var ex = Assert.Throws<System.Security.Cryptography.CryptographicException>(() => Vectors(acceptLegacy: false).Decrypt(LegacyVector));
        Assert.That(ex!.Message, Is.EqualTo(FailureMessage));
    }

    [Test]
    public void IsCurrentFormat_Tells_The_Formats_Apart()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AesEncrypter.IsCurrentFormat(CurrentFormatVector), Is.True);
            Assert.That(AesEncrypter.IsCurrentFormat(LegacyVector), Is.False);
            Assert.That(AesEncrypter.IsCurrentFormat(null), Is.False);
        });
    }

    // every way a text fails gives the same exception and message. That alone does not hide a padding failure: while the
    // earlier format is accepted, which texts decrypt and how long a refusal takes still tell a caller something
    private static IEnumerable<TestCaseData> FailingTexts()
    {
        var bytes = Convert.FromBase64String(CurrentFormatVector["aes1:".Length..]);
        byte[] Flip(byte[] b, int i) { var c = (byte[])b.Clone(); c[i] ^= 1; return c; }
        var legacy = Convert.FromBase64String(LegacyVector);
        yield return new TestCaseData(CurrentFormatVector["aes1:".Length..], true).SetName("Prefix removed");
        yield return new TestCaseData("aes1:" + Convert.ToBase64String(Flip(bytes, 40)), true).SetName("Changed byte, prefix");
        yield return new TestCaseData(Convert.ToBase64String(Flip(bytes, 40)), true).SetName("Changed byte, prefix removed");
        yield return new TestCaseData(Convert.ToBase64String(Flip(legacy, legacy.Length - 17)), true).SetName("Earlier format, changed padding");
        yield return new TestCaseData("aes1:" + Convert.ToBase64String(bytes[..40]), true).SetName("Current format cut short");
        yield return new TestCaseData("aes1:" + Convert.ToBase64String([.. bytes, 0]), true).SetName("Current format, a byte too many");
        yield return new TestCaseData("aes1:", true).SetName("Prefix alone");
        yield return new TestCaseData("aes1:not base64!", true).SetName("Current format, not Base64");
        yield return new TestCaseData("not base64!", true).SetName("Not Base64");
        foreach (var n in new[] { 1, 16, 17, 31, 32, 33 })
        {
            yield return new TestCaseData(Convert.ToBase64String(new byte[n]), true).SetName($"{n} bytes");
        }
        yield return new TestCaseData(LegacyVector, false).SetName("Earlier format refused");
        yield return new TestCaseData("", false).SetName("Empty, earlier format refused");
        yield return new TestCaseData("  ", false).SetName("Blank, earlier format refused");
    }

    [TestCaseSource(nameof(FailingTexts))]
    public void A_Text_That_Does_Not_Decrypt_Throws_One_Exception(string text, bool acceptLegacy)
    {
        var ex = Assert.Throws<System.Security.Cryptography.CryptographicException>(() => Vectors(acceptLegacy).Decrypt(text));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(FailureMessage));
            Assert.That(ex.InnerException, Is.Null);
        });
    }

    // the length is checked before any key derivation, so a short or malformed text costs nothing
    [Test]
    public void A_Malformed_Text_Is_Refused_Without_A_Key_Derivation()
    {
        var decrypter = new AesEncrypter(new CryptoOptions { Secret = "malformed " + Guid.NewGuid() });
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var n in new[] { 1, 16, 17, 31, 33 })
        {
            Assert.Throws<System.Security.Cryptography.CryptographicException>(() => decrypter.Decrypt(Convert.ToBase64String(new byte[n])));
        }
        // the shortest aes1 value is 80 bytes, and grows by whole blocks
        foreach (var n in new[] { 0, 1, 64, 79, 81, 95 })
        {
            Assert.Throws<System.Security.Cryptography.CryptographicException>(() => decrypter.Decrypt("aes1:" + Convert.ToBase64String(new byte[n])));
        }
        Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromMilliseconds(100)));
    }

    // a key salt that failed is not cached, so texts made up by a client never fill the cache or push out good keys;
    // each one pays its own derivation
    [Test]
    public void A_Key_Salt_That_Failed_Is_Not_Cached()
    {
        var decrypter = Vectors();
        var bytes = Convert.FromBase64String(CurrentFormatVector["aes1:".Length..]);
        bytes[0] ^= 0x55;
        var forged = "aes1:" + Convert.ToBase64String(bytes);
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => decrypter.Decrypt(forged));

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Throws<System.Security.Cryptography.CryptographicException>(() => decrypter.Decrypt(forged));
        stopwatch.Stop();
        Assert.That(stopwatch.Elapsed, Is.GreaterThan(TimeSpan.FromMilliseconds(20)));
    }
}
