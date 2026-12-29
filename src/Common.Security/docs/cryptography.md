# Regira Security — Encryption & Hashing

Symmetric encryption and password hashing from `Regira.Security`, plus the BCrypt hasher in `Regira.Security.Hashing.BCryptNet`. Both families are interface-first, so a consumer depends on `IEncrypter` / `IHasher` and picks the implementation at registration.

---

## Encryption

Two `IEncrypter` implementations:

```csharp
public interface IEncrypter
{
    string Encrypt(string plainText, string? key = null);
    string Decrypt(string encryptedText, string? key = null);
}
```

### SymmetricEncrypter

Obsolete, and removed in v7. AES-256 with a key and vector derived from `CryptoOptions.Secret` alone, so a value always
encrypts to the same ciphertext, and nothing authenticates it. Keep it only to decrypt what it encrypted, and re-encrypt
those values with `AesEncrypter`. Without a secret it uses the built-in key, which is published with the source:
`Decrypt` still reads what that key encrypted, and `Encrypt` with it (no secret, or the published one) throws
`InvalidOperationException`. A `secret` passed to one call is that call's; the instance keeps its own key.

<!-- no-compile -->
```csharp
var legacy = new SymmetricEncrypter(new CryptoOptions { Secret = Environment.GetEnvironmentVariable("APP_CRYPTO_SECRET")! });
string plain = legacy.Decrypt(storedCipher);
```

### AesEncrypter

AES-256 with a random salt per value, so it produces different ciphertext on each call — recommended for stored secrets.
The costly step, PBKDF2 over the secret (about 0.2 s), runs once per secret and key salt and is cached for the process
once a value with that key salt has decrypted; each value then gets a key of its own from its salt with HKDF, in
microseconds. The process keeps derived keys in three caches, each bounded and evicting its oldest entry when full: the
key it encrypts with, per secret (10,000 secrets, a secret in use keeping its place); the master keys of `aes1:` values that decrypted (10,000); and the keys
of earlier-format values that decrypted, by the exact stored text (10,000). Together they hold at most about 10 MiB, and
reading earlier values never pushes out the key `Encrypt` uses. A process picks one key salt per secret for what it encrypts, so it pays the step once for its own values
and once for each earlier process lifetime or other instance whose values it reads: decrypting in an EF value converter
stays cheap, and the first read after a restart costs about 0.2 s per earlier writer. The
text is `aes1:` and Base64, 64 bytes longer than the cipher: 32 of salt and a 32-byte HMAC-SHA256 tag, checked in
constant time before anything is decrypted. A version before 6.6.0 cannot read the `aes1:` format.
Encrypting and decrypting need a secret, `CryptoOptions.Secret` or a key passed to the call, and throw
`InvalidOperationException` without one; the built-in key is never used.

What `Decrypt` guarantees for a text a client sends:

- **One exception for every failure.** A text that was changed, cut short, encrypted with another secret, is not
  Base64, is too short, or is in the earlier format while that is refused, throws `CryptographicException` with one
  message and no inner exception, in both formats. The time it takes differs: a malformed text is refused at once, a
  text with a key salt the process has not seen after one PBKDF2 derivation.
- **With `AcceptLegacyFormat = false`** only an `aes1:` text decrypts, and only if its tag holds: a changed text is
  always refused. A text with a key salt the process has not seen costs one PBKDF2 derivation (about 0.2 s of CPU) before
  it is refused, and is not cached: rate-limit an endpoint that decrypts client text, or keep client text away from
  `Decrypt` (an opaque id that looks up the stored value).
- **With `AcceptLegacyFormat = true`, the default,** a text without the prefix is the earlier format, written before
  6.6.0, which has no tag. While the earlier format is accepted, a client that can send texts to `Decrypt` and see whether they decrypt learns something about earlier-format values with every attempt, and with enough attempts may read them or make new ones that decrypt. Each changed text costs a PBKDF2 derivation (about 0.2 s of CPU)
  and must decrypt to valid text, which makes that slow, but it is not authenticated. The valid-text check uses the configured `CryptoOptions.Encoding` and runs only for UTF-8 (the default) and ASCII, where a changed text rarely passes it; with any other encoding (UTF-16, Latin1, a code page) an earlier-format value decodes replacing what it cannot read, and nothing but the padding and the derivation's cost stands in the way. An earlier-format value whose bytes are not valid UTF-8 or ASCII, such as one written under another encoding, throws when read in that encoding. Set `AcceptLegacyFormat = false` on
  every path that decrypts text a client sends. An empty or blank text, a column that holds no value, reads as `""`
  while the earlier format is accepted and throws without it: an app that stores `""` for "no value" checks for it
  before decrypting.
- **7.0 makes `false` the default.** Move earlier-format values as below before an app takes 7.0. One that still holds some then sets
  `AcceptLegacyFormat = true` itself.

Move stored values to the current format by decrypting and encrypting them again. Values an app without a secret wrote
before 6.6.0 were encrypted with the built-in key (`DefaultSecuritySettings.SaltKey`), and values 6.5.0 wrote with an
empty or blank `Secret` with that blank key: pass the key to `Decrypt` (`enc.Decrypt(stored, "")`; a blank key passed
to the call reads the earlier format and nothing else). Keep the old values until the moved ones are checked: write to
a new column, or back up first. The earlier format has no tag, so decrypting it with the wrong key usually throws but
can, about once in a million values, return other text; compare the moved values where their shape is known (an IBAN,
a date), and look at the rows that decrypted only with the built-in key:

```csharp
var enc = new AesEncrypter(new CryptoOptions { Secret = Environment.GetEnvironmentVariable("APP_CRYPTO_SECRET")! }); // a random secret of 32+ characters, kept out of the source
// the value to write to the new column, and whether it decrypted only with the built-in key
(string Moved, bool Review) Migrate(string stored)
{
    if (AesEncrypter.IsCurrentFormat(stored)) return (stored, false);
    try
    {
        return (enc.Encrypt(enc.Decrypt(stored)), false);
    }
    catch (System.Security.Cryptography.CryptographicException)
    {
        return (enc.Encrypt(enc.Decrypt(stored, DefaultSecuritySettings.SaltKey)), true);
    }
}
```

```csharp
var enc = new AesEncrypter(new CryptoOptions { Secret = Environment.GetEnvironmentVariable("APP_CRYPTO_SECRET")! }); // a random secret of 32+ characters, kept out of the source
string cipher = enc.Encrypt("sensitive value");
```

A value converter still decrypts the column whenever the entity loads, even into a DTO that drops it, and a read DTO
that carries it sends the plain value to every client. For a value few screens show (a bank account), store the
ciphertext in a plain property encrypted by a prepper from a write-only input, keep it out of the read DTOs (a masked
copy can serve the lists), and decrypt it in an endpoint of its own that returns one value.

### CryptoOptions

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Secret` | `string?` | `null` | The key `AesEncrypter` derives from; it refuses to encrypt or decrypt without one. Without it, the obsolete `SymmetricEncrypter` and `SimpleHasher` use a built-in key, published with the source |
| `AcceptLegacyFormat` | `bool` | `true` | `AesEncrypter` only: decrypt a text without the `aes1:` prefix, the earlier untagged format, and read an empty text as `""`. Set `false` on every path where `Decrypt` reads client text: while it is `true`, a client that sees which texts decrypt can learn about earlier-format values |
| `AlgorithmType` | `string?` | `"SHA512"` | Hash algorithm — read only by `SymmetricEncrypter`, `SimpleHasher`, and the BCrypt hasher; `AesEncrypter` and the PBKDF2 `Hasher` hard-wire SHA-512 |
| `Iterations` | `int?` | `500000` | PBKDF2 iteration count used by the `Hasher` |
| `Encoding` | `Encoding?` | UTF-8 | Text encoding |

---

## Hashing

Two `IHasher` implementations:

```csharp
public interface IHasher
{
    string Hash(string plainText);
    bool   Verify(string plainText, string hashedValue);
}
```

### Hasher (PBKDF2)

Stores a per-hash random salt + PBKDF2 digest (500 000 iterations by default — configurable via `CryptoOptions.Iterations` — SHA-512, 64-byte output). Constant-time verification.

```csharp
var hasher = new Regira.Security.Hashing.Hasher();
string stored = hasher.Hash("myPassword123");
bool ok       = hasher.Verify("myPassword123", stored);   // true
```

### Security.Hashing.BCryptNet — BCrypt Hasher

Enhanced BCrypt (SHA-384 by default), using the BCrypt.Net default work factor. Recommended for passwords.

```csharp
var hasher = new Regira.Security.Hashing.BCryptNet.Hasher();
string stored = hasher.Hash("myPassword123");
bool ok       = hasher.Verify("myPassword123", stored);
```

### SimpleHasher

Obsolete, and removed in v7: a double SHA with a fixed salt, compared in constant time. Hash with `Hasher` (PBKDF2), or the BCrypt
`Hasher` for passwords.

---

## Overview

1. [Index](../README.md) — Overview, projects, and choosing a scheme
1. **[Encryption & Hashing](cryptography.md)** — Symmetric encryption, PBKDF2 and BCrypt password hashing
1. [JWT Authentication](jwt.md) — Self-issued bearer tokens, claims, and refresh tokens
1. [API Key Authentication](api-keys.md) — Key-based auth for machine callers
1. [External Identity Providers](external-auth.md) — Validating external bearer tokens; OpenID Connect sign-in
1. [Cookie Authentication](cookies.md) — Cookie-backed sessions
1. [Composing Multiple Schemes](schemes.md) — Running several schemes side by side
1. [Pre-built Auth Controllers](controllers.md) — Account, password and user endpoints
1. [Practical Examples](examples.md) — Complete implementation examples

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
