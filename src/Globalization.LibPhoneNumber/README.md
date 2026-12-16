# Regira Globalization

Regira Globalization extends the phone number formatting and country utilities built into [Common](https://regira.github.io/Regira-Packages/src/Common).

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `Globalization.LibPhoneNumber` | `Regira.Globalization.LibPhoneNumber` | libphonenumber-csharp |

## Installation

```xml
<PackageReference Include="Regira.Globalization.LibPhoneNumber" Version="6.*" />
```

## PhoneNumberFormatter

Implements both `INormalizer` and `IFormatter`. Note that both interfaces declare only `Normalize` — `Format` is a method of the `PhoneNumberFormatter` class itself, so call it through a `PhoneNumberFormatter` reference.

```csharp
// Use the system culture to infer the default country code
var fmt = new PhoneNumberFormatter();

string? e164  = fmt.Normalize("+32 471 12 34 56");   // "+32471123456"
string? intl  = fmt.Format("+32 471 12 34 56");       // "+32 471 12 34 56"

// Supply a specific culture for regional number resolution
var be = new PhoneNumberFormatter(new CultureInfo("nl-BE"));
string? local = be.Normalize("0471 12 34 56");        // "+32471123456"
```

| Method | Output format |
|--------|---------------|
| `Normalize` | E.164 (e.g. `+32471123456`) — suitable for storage |
| `Format` | International display (e.g. `+32 471 12 34 56`) |

`null` or whitespace input is returned unchanged. Input that cannot be parsed as a phone number throws a `PhoneNumbers.NumberParseException` — wrap calls in a try/catch when the input is untrusted. Parsing is not validation: a number that parses need not be valid for its region, and is normalized as it is. Check it with `fmt.IsValid(input)` when that matters: it parses as `Normalize` does and checks the number's length and prefixes for its region, returning `false` for `null`, whitespace and input that is no phone number, without throwing.

The culture supplies the region of a number without a country prefix. A formatter on `CultureInfo.InvariantCulture` or a neutral culture (`nl`) has no region: only a number with a `+` country prefix parses, and a national number throws. `new PhoneNumberFormatter()` takes `CultureInfo.CurrentCulture`, which follows the host: the OS culture on Windows, and the invariant culture in a container without a locale or under invariant globalization mode — pass the app's culture where national numbers come in.

## Country Utilities (Common)

`CountryUtility` and the `Country` model are in `Regira.Common`:

```csharp
IEnumerable<Country> countries = CountryUtility.GetCountries();
Country? be   = CountryUtility.GetCountry("BE");    // by ISO 2-letter code
string name   = be!.GetName("fr");                  // "Belgique"

// Search by localized name
Country? found = CountryUtility.GetCountries()
    .FirstOrDefault(c => c.GetName("fr") == "Belgique");
```

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
