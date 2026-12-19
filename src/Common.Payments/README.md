# Regira Payments

Regira Payments provides payment processing via Mollie and POM, built on the shared payment contracts from `Regira.Invoicing`.

## Projects

| Project | Package | Backend |
|---------|---------|---------|
| `Common.Payments` | `Regira.Payments` | Packaging only (build targets, AI docs — no code) |
| `Payments.Mollie` | `Regira.Payments.Mollie` | Mollie API |
| `Payments.Pom` | `Regira.Payments.Pom` | POM payment gateway |

## Installation

```xml
<PackageReference Include="Regira.Payments.Mollie" Version="6.*" />
<PackageReference Include="Regira.Payments.Pom"    Version="6.*" />
```

---

## Mollie

### MollieConfig

| Property | Type | Description |
|----------|------|-------------|
| `Api` | `string` | Not read: the underlying `PaymentClient` is constructed from `Key` only |
| `Key` | `string` | Mollie API key. A `test_…` key is test mode — there is no separate switch; a `live_…` key takes real payments |
| `MaxPageSize` | `int` | Default `250` |
| `RedirectFactory` | `Func<IPayment, string>?` | Builds redirect URL per payment. It runs before Mollie assigns the payment's `Id`, so build it from the app's own reference in `Metadata` |
| `WebhookFactory` | `Func<IPayment, string>?` | Builds webhook URL per payment, before its `Id` is set too. Mollie posts the payment id to it as the form field `id` |

### PaymentService

<!-- no-compile -->
```csharp
var svc = new Regira.Payments.Mollie.Services.PaymentService(new MollieConfig
{
    Key             = configuration["Mollie:Key"]!,
    RedirectFactory = p => $"https://myapp.com/payment/return/{p.Metadata!["orderId"]}",
    WebhookFactory  = _ => "https://myapp.com/payment/webhook"
});

// CRUD
IPayment?             payment  = await svc.Details(paymentId);
IEnumerable<IPayment> list     = await svc.List();
newPayment.Metadata = new Dictionary<string, object?> { ["orderId"] = orderId }; // the factories above read it
var response = await svc.Save(newPayment); // creates payment, sets newPayment.Id
var checkoutUrl = response.CheckoutUrl;    // redirect the customer here
// or Save(newPayment, orderId): a repeat with the same idempotency key returns the first payment
await svc.Delete(payment!);                // cancels the payment

// Handle webhook: paymentId is the form field "id" Mollie posts; WebHook reads the payment back from Mollie
await svc.WebHook(paymentId, async p =>
{
    // anyone can post an id here: trust only what Mollie answers for it, and only for the order that payment belongs to
    if (p?.Status != PaymentStatus.Paid) return;
    var order = await orderService.FindByPaymentId(p.Id!);           // the id Save set, stored with the order
    if (order == null || order.IsPaid) return;                       // unknown, or a repeated call: nothing to do
    if (p.Amount != order.Total || p.Currency != order.Currency) return; // not the amount asked for: leave it for review
    await orderService.MarkPaid(order.Number);                      // MarkPaid sets IsPaid only if still unpaid
});
```

Every instance sends through a connection pool the package shares, so it can be registered with any lifetime. Never repeat a `Save` without an idempotency key: the second creates a second payment.

---

## POM

### PomSettings

| Property | Type | Description |
|----------|------|-------------|
| `SenderId` | `string?` | POM sender ID |
| `SenderContractNumber` | `string?` | Contract number, sent with every payment |
| `Username` | `string?` | API username |
| `Password` | `string?` | API password |
| `AppName` | `string?` | Sent when authenticating |
| `Platform` | `string?` | Sent when authenticating |
| `EnvironmentId` | `string?` | Sent when authenticating |
| `ExpiresIn` | `int` | Sent with the authentication request. It does not set a link's expiry: `Payment.ExpiresAt` does |
| `Mode` | `string?` | `"live"` or `"test"` |
| `AuthApi` | `string?` | Authentication endpoint |
| `CreatePaylinkApi` | `string` | Create payment link endpoint |
| `PaylinkStatusApi` | `string` | Payment status endpoint, with a `{paymentId}` placeholder |
| `WebhookKey` | `string?` | Not read by `PaymentService`: there is no POM webhook handling, so poll `Details(id)` |

There is no `Add…` extension, configuration section or default endpoint: take the three endpoints from POM and bind a section yourself. The three endpoints are https URLs: the sign-in carries the password and every call the token, so an `http` one throws `InvalidOperationException` before anything is sent (plain `http` to `localhost`, `127.0.0.1` or `[::1]` is allowed, for a stand-in).

### PaymentService

```csharp
var pomSettings = new PomSettings { /* sender + API credentials, endpoints */ };
ISerializer jsonSerializer = new JsonSerializer(); // Regira.Serializing.Newtonsoft.Json
var svc = new Regira.Payments.Pom.PaymentService(pomSettings, jsonSerializer);

// Get payment status
IPayment? existing = await svc.Details("pom-payment-id");

// Create a payment link
var payment = new Payment // Regira.Invoicing.Payments.Models
{
    Amount    = 49.99m,
    Currency  = "EUR",
    ExpiresAt = DateTime.Now.AddDays(30)   // the link's expiry; one day after it is created when unset
};
var response = await svc.CreatePaylink(payment); // sets payment.Id
var paylink = response.Paylink;                  // send the payer here
```

`CreatePaylink` sends `Amount`, `Currency` and `ExpiresAt` (one day after creation when unset), the sender contract number coming from `PomSettings`, sets the payment's `Id` to POM's document id and returns POM's `PomPaymentResponse`. `Save`, the `IPaymentService` method, does the same without returning the link. Neither sends `Description` or `Metadata`, so a POM payment carries no reference of yours: keep POM's id on your own record.
Every instance sends through a connection pool the package shares. An instance keeps its POM token and, when POM refuses it (`401`), authenticates again and sends the request once more, so it can be registered as a singleton.
`PomException` is thrown on API errors; check `StatusCode` and `PomResponse` for details.

---

## Notes

- Both services can be registered as singletons.
- The shared contracts (`IPayment`, `IPaymentService`, the `Payment` model, `PaymentStatus`) ship in the `Regira.Invoicing` package, under `Regira.Invoicing.Payments.Abstractions`, `.Models` and `.Enums`.
- POM's `PaymentService` implements `IPaymentService`; Mollie's is a standalone class with a richer surface (`List`, `Delete`, `WebHook`, and `Save` returning `CreatePaymentResponse`).
- Mollie uses the official `Mollie.Api` NuGet client; POM calls its REST API via `HttpClient` with a token from the auth endpoint (`X-Authentication` header).

## License

Apache License 2.0 — this package contains no license validation and no runtime limits. See [LICENSE](https://github.com/Regira/Regira-Packages/blob/main/LICENSE). Regira Entities is commercially licensed, free under the Community terms; see the [licensing overview](https://regira.github.io/Regira-Packages/licensing.html).
