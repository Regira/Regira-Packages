# `aes2:` — check the tag before the key derivation

As of 2026-12-18. Sources: the `Regira-Packages` repository, branch `wip` (6.7.1, unreleased), `src/Common.Security/Encryption/AesEncrypter.cs`. Read from the tree; nothing on this page has been built.

**Status: a proposal, not scheduled.** Additive: `aes1:` stays readable, so it can ship in a 6.x minor.

## Why

In `aes1:` the tag's key comes from the PBKDF2 over the secret and the text's own key salt. A text with a key salt the
process has not seen therefore costs one derivation (about 0.2 s of CPU) before its tag can be checked and the text
refused, so an endpoint that decrypts client text has to be rate-limited. It also forces a cache of master keys per key
salt, one entry for every process lifetime and instance that wrote values.

## What

- `aes2:` derives the master key from the secret alone, once per secret (PBKDF2 with a fixed, versioned salt), and keeps
  only a random per-value salt in the text, from which HKDF derives the AES key, the IV and the HMAC key as in `aes1:`.
- `Decrypt` checks the tag of an `aes2:` text with no PBKDF2 beyond the one per secret, so a text the secret did not
  write is refused in microseconds, and the master-key cache holds one entry per secret.
- `Encrypt` writes `aes2:` once every reader can read it: a host that runs an earlier 6.x next to it (a rolling
  deployment, a second application) reads `aes1:` only. An option that picks the written format bridges that.

## Open

- The fixed salt per secret: a constant plus the format version, or a salt stored with the app's configuration.
- When `Encrypt` starts writing `aes2:` by default: a minor with the option defaulting to `aes1:`, then the next major.
