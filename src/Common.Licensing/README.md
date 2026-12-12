# Regira.Licensing

Offline license keys for Regira Entities and the hosted Regira services. A key is an RSA-signed token verified against a public key embedded in the package, with no network call. `services.UseRegira(configuration)` (reads `Regira:LicenseKeys`) or `services.UseRegira(licenseKey)` registers each key as a `License`, writes its settings to the console (and through `ILogger` when the host starts) and reminds you when it nears expiry. A key it cannot read is left out and reported as an error, never thrown. `LicenseValidator.GetReleaseStatus` tells what a key covers for one release, which Regira Entities logs at startup; `LicenseValidator.GetStatus` is the check the hosted services run on each call's key.

Keep the keys in configuration: user-secrets in development, the environment or a key vault in production. `Regira:LicenseKeys` is an array:

```json
{ "Regira": { "LicenseKeys": [ "<your-license-key>" ] } }
```

```bash
dotnet user-secrets set "Regira:LicenseKeys:0" "<key>"   # Regira__LicenseKeys__0 in the environment
```

## Installation

```xml
<PackageReference Include="Regira.Licensing" Version="6.*" />
```

Regira.Entities.DependencyInjection and Regira.Office.Clients depend on this package, so an application usually receives it transitively. `UseRegira` lives in the `Regira.Licensing.DependencyInjection` namespace; call it before the licensed module's setup.

## Documentation

- [Licensing](https://regira.github.io/Regira-Packages/licensing.html) — which packages are licensed, Community and Commercial, what a release does with its key, and which releases a key covers
- [Registering a key](https://regira.github.io/Regira-Packages/licensing.html#registering-a-key) — `UseRegira` from configuration or with explicit keys

## License

Apache License 2.0 — this package has no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
