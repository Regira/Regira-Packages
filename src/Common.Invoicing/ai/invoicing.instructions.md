# Regira Invoicing AI Agent Instructions

> Electronic invoice creation, UBL/Peppol conversion, and document transmission via an AP gateway.

## Projects

| Project | Package | Purpose |
|---|---|---|
| `Common.Invoicing` | `Regira.Invoicing` | Shared abstractions |
| `Invoicing.Billit` | `Regira.Invoicing.Billit` | Create and send invoices via Billit |
| `Invoicing.UblSharp` | `Regira.Invoicing.UblSharp` | Convert invoices to UBL XML (Peppol BIS) |
| `Invoicing.ViaAdValvas` | `Regira.Invoicing.ViaAdValvas` | Transmit UBL documents via AdValVas AP gateway |

---

## Installation

```bash
# Billit — create and send invoices via Billit
dotnet add package Regira.Invoicing.Billit

# UblSharp — convert invoices to UBL XML (Peppol BIS)
dotnet add package Regira.Invoicing.UblSharp

# ViaAdValvas — transmit UBL documents via AdValVas AP gateway
dotnet add package Regira.Invoicing.ViaAdValvas

# the ISerializer Billit's managers and PeppolService take
dotnet add package Regira.Serializing.Newtonsoft
```

---

## Billit

### `BillitConfig`

| Property | Type | Description |
|---|---|---|
| `PartyId` | `string?` | Your Billit party ID |
| `Api.BaseUrl` | `string?` | The Billit API root (production or sandbox, from Billit). Required: there is no default, and a missing one throws `NullReferenceException` when the first manager is created |
| `Api.Key` | `string?` | API key |

### DI Registration

```csharp
using Regira.Invoicing.Billit.Config;                // BillitConfig
using Regira.Invoicing.Billit.DependencyInjection;   // AddBillit

services.AddBillit(sp => new BillitConfig
{
    PartyId = configuration["Billit:PartyId"],
    Api     = new() { BaseUrl = configuration["Billit:Api:Url"], Key = configuration["Billit:Api:Key"] }
});
// Registers: IInvoiceManager, IFileManager, IPartyManager, IPeppolManager (transient).
// IInvoiceManager extends IInvoiceService, which AddBillit registers too (an IInvoiceService of your own wins).
// The managers also need an ISerializer, which AddBillit does not register:
services.AddSingleton<Regira.Serializing.Abstractions.ISerializer, Regira.Serializing.Newtonsoft.Json.JsonSerializer>();
```

### `IInvoiceManager`

<!-- no-compile -->
```csharp
Task<ICreateInvoiceResult> Create(IInvoice item);
Task<ISendInvoiceResult>   Send(params string[] ids);   // send by IDs
Task<ISendInvoiceResult>   Send(IInvoice input);         // creates the invoice, then sends it
```

### Peppol inbox

`IPeppolManager.List(company)` lists the inbox; `EnrichList(items)` adds each item's sender and file. An item whose
file cannot be read (a malformed document, or an answer `404`, `410` or `422` for that file) comes back with `File`
null and the reason in `FileError`, and the listing goes on with the next item. A failure of every document (no
connection, `401`, `403`, `429`, a `5xx`) or a cancellation throws and ends the listing. `IFileManager.GetDocuments(file)` returns the documents a
Peppol file embeds; each one's `FileName` is a file name only (its last segment, without characters a file name cannot
hold), whatever the sender wrote. Identifiers and search terms passed to the managers are sent as one escaped URL
segment or query value.

---

## UblSharp — UBL Conversion

### `IUblConverter`

<!-- no-compile -->
```csharp
XDocument Convert(UblDocumentInput input);
```

Produces a UBL 2.1 `Invoice` document, or a `CreditNote` for an invoice whose `InvoiceType` is `CreditNote`. `IUblDocumentValidator` and `IUblDocumentManager` are `[Obsolete]` and removed in v7: no
package implements them, so validate with a Peppol validator of your own choice.

```csharp
IInvoice invoice = new Invoice
{
    Code = "INV-001",
    IssueDate = DateTime.Today,
    Supplier = new InvoiceParty
    {
        Code = "BE0123456749",                                                         // VAT number
        Title = "Fleet Services",
        Identifiers = [new PartyIdentifier { Scheme = "0208", Value = "0123456749" }],   // Peppol participant ID
        Address = new PartyAddress { Street = "Stationsstraat 1", PostalCode = "9000", City = "Gent", CountryCode = "BE" }
    },
    Customer = new InvoiceParty
    {
        Code = "BE0987654394",
        Title = "Transport Co",
        Identifiers = [new PartyIdentifier { Scheme = "0208", Value = "0987654394" }],
        Address = new PartyAddress { Street = "Kaai 12", PostalCode = "2000", City = "Antwerpen", CountryCode = "BE" }
    },
    InvoiceLines = [new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 }]
};

var converter = new UblConverter();   // stateless; to inject it: services.AddSingleton<IUblConverter, UblConverter>()
XDocument ubl = converter.Convert(new UblDocumentInput
{
    Invoice  = invoice,            // required
    Supplier = invoice.Supplier    // the seller: read from here only, never from Invoice
});
```

`UblDocumentInput` has three properties:

| Property | Type | Description |
|---|---|---|
| `Invoice` | `IInvoice` | Required. Code, dates, customer, lines, remittance info and attachments |
| `Supplier` | `IInvoiceParty?` | The seller, written as `AccountingSupplierParty`. The converter does not read `Invoice.Supplier`, so a document converted without it has no seller, which Peppol validation refuses (EN 16931 rule BR-06) |
| `PaymentConditions` | `string?` | Written as the payment terms note |

### How the model maps to UBL

| Member | UBL element |
|---|---|
| `IInvoiceParty.Code` | `PartyTaxScheme/CompanyID`, `PartyLegalEntity/CompanyID` and `PartyIdentification/ID`: give the VAT number with its country prefix (`BE0123456749`, rule BR-CO-09) |
| `IInvoiceParty.Identifiers` | The first entry is the `EndpointID`, the Peppol participant ID, with `Scheme` as its `schemeID` (`0208` for a Belgian enterprise number). Without one, `Code` is split on `:`, and a code without `:` gets scheme `9956` (`UblDefaults.EndpointSchemeId`), the legacy Belgian enterprise-number scheme that `0208` replaces; a Belgian VAT number is an endpoint only under scheme `9925` (`9925:BE0123456749`). Always give the identifier |
| `IInvoiceParty.Title` | `PartyName/Name`, `PartyLegalEntity/RegistrationName` and `Contact/Name` |
| `IInvoiceParty.Address` | `PostalAddress`. Peppol requires one with a `CountryCode` for both parties (BR-08 to BR-11); `IInvoiceParty` implementations without the property write none. The code is written trimmed and upper-case, and an address without one throws `ArgumentException` |
| `IInvoiceParty.ContactData` | `Contact/Telephone` and `Contact/ElectronicMail`: the first phone and the first e-mail entry (`new ContactData { Value = "info@example.com", DataType = ContactDataTypes.Email }`; the enum is in `Regira.Invoicing.Invoices.Models.Abstractions`) |
| `IInvoice.Code` | `ID`, `OrderReference/ID` and each attachment's `ID`. `BuyerReference` (BT-10) is not written: when the buyer gave one, add it to the returned `XDocument`. `PeppolService` sends `OrderReference/ID` as the message reference and seals it: replace it only together with a unique reference of your own |
| `IInvoice.IssueDate`, `DueDate` | `IssueDate`, `DueDate`; a credit note has its due date in `PaymentMeans/PaymentDueDate` |
| `IInvoice.InvoiceType` | The document: `Invoice`, or `CreditNote` with `CreditNoteLine` and `CreditedQuantity` for the lines. See *Credit notes* |
| `IInvoice.PrecedingInvoices` | One `BillingReference/InvoiceDocumentReference` per invoice, with its `ID` and `IssueDate` |
| `IInvoice.Description` | The invoice `Note` |
| `IInvoice.Attachments` | `AdditionalDocumentReference`, each file embedded |
| `IInvoiceLine.Title` | `Item/Name` |
| `IInvoiceLine.Description` | The line `Note` |
| `IInvoiceLine.Quantity`, `UnitPriceExcl` | `InvoicedQuantity` (unit `NAR`); `Price/PriceAmount` with the price's own decimals; `LineExtensionAmount`, quantity × price rounded to two decimals, half away from zero like every amount in the document. A negative price is written as a negative quantity |
| `IInvoiceLine.VatPercentage` | `ClassifiedTaxCategory/Percent`, and one `TaxSubtotal` per VAT category and rate |
| `InvoiceLine.VatCategoryCode` | The `ID` of `ClassifiedTaxCategory` and of the subtotal's `TaxCategory`; `S` when not set. See *VAT category of a 0 % line* |
| `InvoiceLine.VatExemptionReason` | `TaxExemptionReason` in the subtotal's `TaxCategory`; different reasons within one category are joined with `; ` |
| `IInvoiceLine.StartDate` | The line's `InvoicePeriod/StartDate`. The earliest and latest start dates form the invoice's `InvoicePeriod` |

VAT is computed per VAT category and rate, not per line: the taxable amount is the sum of the rounded line amounts,
and its VAT is that amount times the rate, rounded once, half away from zero (BR-CO-17). The invoice's VAT total, `TaxInclusiveAmount`
and `PayableAmount` follow from those subtotals. Compute a printed invoice's totals the same way, or they can differ
from the UBL document by a cent.

### VAT category of a 0 % line

A 0 % rate does not say why no VAT is charged, so the converter does not guess: without a `VatCategoryCode` it writes
`S` (standard rated), which Peppol refuses at 0 % (BR-S-05). Set the code, and the reason where the category needs one:

```csharp
InvoiceLine[] lines =
[
    new() { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 },
    new() { Title = "Training", Quantity = 1, UnitPriceExcl = 50, VatCategoryCode = "E", VatExemptionReason = "Exempt under article 44 of the VAT Code" },
    new() { Title = "Subcontracted work", Quantity = 1, UnitPriceExcl = 30, VatCategoryCode = "AE", VatExemptionReason = "Reverse charge" }
];
```

| Code | Meaning | `VatExemptionReason` | Change in the returned `XDocument` |
|---|---|---|---|
| `Z` | Zero rated | Refused | |
| `E` | Exempt | Required | |
| `AE` | Reverse charge | Required | |
| `K` | Intra-community supply | Required | Add the delivery date and the deliver-to country (BR-IC-11, BR-IC-12) |
| `G` | Export outside the EU | Required | |
| `O` | Not subject to VAT | Required | Remove both parties' `PartyTaxScheme` (BR-O-02); all lines must be `O` (BR-O-12) |
| `L`, `M` | Canary Islands (IGIC), Ceuta and Melilla (IPSI), at a rate of 0 or more | Refused | |

A line with VAT is `S`, whatever its rate, and needs no code. `Convert` throws `ArgumentException`, naming the line,
for any code not listed here, a rate that does not go with the code (`S` needs one above 0, `L` and `M` 0 or
more, the others 0), a line without the reason its category requires, and a reason with any other category. It also throws when
an invoice combines `O` with another category.

`Regira.Invoicing.Billit` does not read the two properties, and Billit writes a 0 % line as `Z` (zero rated) when it
gets no VAT code of its own. An exempt or reverse-charge line created through Billit therefore has the wrong category.

### Credit notes

Set `InvoiceType` to `CreditNote`, and name the invoice it credits in `PrecedingInvoices`:

```csharp
IInvoice creditNote = new Invoice
{
    Code = "CN-001",
    InvoiceType = InvoiceType.CreditNote,
    IssueDate = DateTime.Today,
    PrecedingInvoices = [new InvoiceReference { Code = "INV-001", IssueDate = new DateTime(2026, 10, 15) }],
    Customer = new InvoiceParty
    {
        Code = "BE0987654394",
        Title = "Transport Co",
        Identifiers = [new PartyIdentifier { Scheme = "0208", Value = "0987654394" }],
        Address = new PartyAddress { Street = "Kaai 12", PostalCode = "2000", City = "Antwerpen", CountryCode = "BE" }
    },
    InvoiceLines = [new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 }]
};
```

- **Keep the amounts positive.** The document type says that it credits: a credit of 100 is a line of 100, not -100.
- **The reference is optional**, and there can be several. Its `IssueDate` is needed only when the invoice number alone is
  not unique. A reference without a `Code` throws `ArgumentException`.
- An invoice can refer to preceding invoices too, such as a final bill after a partial one.
- **Billit** links a credit note to one invoice, as `AboutInvoiceNumber`, without the date. It refuses a number it does not
  hold, and its documentation says a linked credit note counts as fully paid (payable amount 0). More than one
  reference, or one on an invoice, throws `ArgumentException`.

### What the converter writes

Some fields are fixed rather than taken from the invoice:

- Customization ID and Profile ID from `UblConstants`: Peppol BIS Billing 3.0
- Type code `380` (commercial invoice) for an invoice, `381` for a credit note
- Currency `EUR`
- Payment means `1` (not defined), with `RemittanceInfo` as the payment ID

Not written: `IInvoiceLine.Code`, `IInvoiceLine.EndDate` and a payee bank account.

---

## ViaAdValvas — Peppol Transmission

### `GatewaySettings`

| Property | Type | Description |
|---|---|---|
| `Uri` | `string` | AdValVas gateway endpoint |
| `SenderID` | `string` | Your Peppol participant ID |
| `SenderName` | `string` | Display name |
| `Token` | `string` | API token |
| `SecretKey` | `string` | Secret key included in the request seal |
| `IsProduction` | `bool` | Not read: `PeppolService` posts to `Uri`, so point `Uri` at the test or the production gateway |

### `PeppolService`

<!-- no-compile -->
```csharp
var service = new PeppolService(gatewaySettings, new Regira.Serializing.Newtonsoft.Json.JsonSerializer());   // reads the gateway's answer

try
{
    // returns only once the gateway accepted the document, so result.Success is always true here
    UblDocumentResponse result = await service.Send(ublDocument);
    Console.WriteLine($"Sent. Reference: {result.Reference}");
}
catch (PeppolRequestException ex)    // the gateway answered with a non-2xx status
{
    Console.WriteLine($"Rejected ({ex.ServiceStatusCode}): {ex.ResponseContent}");
}
catch (PeppolResponseException ex)   // it answered, but did not accept the document
{
    Console.WriteLine($"Not sent: {ex.SerializedResponse}");
}
```

The request always goes out with the declared (PascalCase) property names the gateway expects, nulls included, whatever `ISerializer` the service is given: that serializer only reads the gateway's answer, so the camelCase `Regira.Serializing.Newtonsoft.Json.JsonSerializer` works as well as any other.

Every instance sends through a connection pool the package shares, so it can be registered with any lifetime. Never repeat a `Send` that may have reached the gateway: the document would go out twice.

`PeppolRequestException` and `PeppolResponseException` are in `Regira.Invoicing.ViaAdValvas.Models`.

Requests are sealed with `SealUtility.Generate()`: an MD5 digest over the token, sender ID, reference ID, date and
the secret key, a plain hash with the secret appended, not an HMAC.

---

## Typical End-to-End Flow

<!-- no-compile -->
```csharp
// 1. Build the invoice domain model
IInvoice invoice = BuildInvoice(order);

// 2. Convert to UBL XML
XDocument ubl = new UblConverter().Convert(new UblDocumentInput { Invoice = invoice, Supplier = invoice.Supplier });

// 3. Transmit via Peppol
var result = await peppolService.Send(ubl);

// 4. (Optional) also record it in Billit for accounting: Create only. Both Billit sends deliver over Peppol,
//    Send(ids) for an invoice created before and Send(invoice), which creates it first, so either would
//    deliver the invoice a second time
var created = await invoiceManager.Create(invoice);
```

