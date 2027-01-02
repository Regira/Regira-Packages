# Regira.Invoicing.UblSharp — index card

> Converts the shared `IInvoice` model into a UBL 2.1 invoice or credit note (`XDocument`) for Peppol BIS Billing 3.0. It builds the
> XML only; sending it goes through an access point such as `Regira.Invoicing.ViaAdValvas`. The guide lives on the hub
> `Regira.Invoicing`: `get_package(id: "Regira.Invoicing", section: "invoicing.instructions", heading: "UblSharp — UBL Conversion")`.

- **`new UblConverter().Convert(new UblDocumentInput { Invoice = invoice, Supplier = invoice.Supplier })`**
  (`Regira.Invoicing.UblSharp.Services`, `Regira.Invoicing.UblSharp.Core`). The seller is read from `Supplier` only.
  It is stateless and has no `Add…` extension: to inject it, register `services.AddSingleton<IUblConverter, UblConverter>()`
  (`IUblConverter` in `Regira.Invoicing.UblSharp.Abstractions`).
- **Each party needs** a VAT number with its country prefix in `Code`, its Peppol participant ID as the first
  `Identifiers` entry (`new PartyIdentifier { Scheme = "0208", Value = "0123456749" }`) and an `Address`
  (`PartyAddress` with `CountryCode`). Without the address Peppol refuses the document (BR-08 to BR-11).
- **Lines:** `Title` is the item name, `Description` the line note. VAT is computed per VAT category and rate and
  rounded once, so print the same totals on a PDF invoice.
- **Credit note:** `InvoiceType = InvoiceType.CreditNote`, positive amounts, and the credited invoice in
  `PrecedingInvoices` (`new InvoiceReference { Code = "INV-001" }`). See *Credit notes* in the hub guide.
- **Fixed values:** type code `380` or `381`, currency `EUR`, payment means `1`.
- **A 0 % line needs `VatCategoryCode`** (`E`, `AE`, `Z`, …), and all but `Z` a `VatExemptionReason`. Without a code it
  is written as `S`, which Peppol refuses (BR-S-05). See *VAT category of a 0 % line* in the hub guide.
- The member-to-element table is *How the model maps to UBL* in the hub guide.
