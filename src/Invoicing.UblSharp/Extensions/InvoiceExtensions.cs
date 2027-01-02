using System.Globalization;
using Regira.Invoicing.Invoices.Extensions;
using Regira.Invoicing.Invoices.Models;
using Regira.Invoicing.Invoices.Models.Abstractions;
using Regira.Invoicing.UblSharp.Core;
using Regira.Invoicing.UblSharp.Utilities;
using UblSharp.CommonAggregateComponents;
using UblSharp.UnqualifiedDataTypes;

namespace Regira.Invoicing.UblSharp.Extensions;

internal static class InvoiceExtensions
{
    public static PartyType ToPartyType(this IInvoiceParty item)
    {
        var identifier = item.Identifiers?.FirstOrDefault();
        if (identifier == null)
        {
            var identifierSegments = item.Code.Split(':');
            identifier = new PartyIdentifier
            {
                Scheme = identifierSegments.Length > 1 ? identifierSegments.First() : UblDefaults.EndpointSchemeId,
                Value = identifierSegments.Last()
            };
        }
        return new PartyType
        {
            EndpointID = new IdentifierType { schemeID = identifier.Scheme, Value = identifier.Value },
            PartyLegalEntity = new[] { new PartyLegalEntityType {
                RegistrationName = item.Title,
                CompanyID = item.Code
            } }.ToList(),
            PartyTaxScheme = new[] {
                new PartyTaxSchemeType {
                    CompanyID = item.Code,
                    TaxScheme = new TaxSchemeType { ID = UblDefaults.TaxSchemeId }
                }
            }.ToList(),
            PartyIdentification = new[] { new PartyIdentificationType {
                ID = item.Code
            } }.ToList(),
            PartyName = new[] { new PartyNameType { Name = item.Title } }.ToList(),
            PostalAddress = item.Address?.ToAddressType(),
            Contact = new ContactType
            {
                Name = item.Title,
                Telephone = item.ContactData?.FirstOrDefault(cd => cd.DataType == ContactDataTypes.Phone)?.Value,
                ElectronicMail = item.ContactData?.FirstOrDefault(cd => cd.DataType == ContactDataTypes.Email)?.Value
            }
        };
    }

    /// <exception cref="ArgumentException">The address has no <c>CountryCode</c>, which Peppol requires of both parties</exception>
    public static AddressType ToAddressType(this PartyAddress address) => new()
    {
        StreetName = NullIfBlank(address.Street),
        PostalZone = NullIfBlank(address.PostalCode),
        CityName = NullIfBlank(address.City),
        // ISO 3166-1 alpha-2, upper case, as the Peppol rules read it
        Country = new CountryType
        {
            IdentificationCode = NullIfBlank(address.CountryCode)?.Trim().ToUpperInvariant()
                ?? throw new ArgumentException("A postal address needs a CountryCode: Peppol refuses an address without one.", nameof(address))
        }
    };
    static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    //public static FinancialAccountType ToFinancialAccountType(this BankAccount account) => new() { ID = account.AccountNumber };
    public static List<InvoiceLineType> ToInvoiceLineTypeList(this IEnumerable<InvoiceLine> lines) => lines.Select(ToInvoiceLineType).ToList();
    public static InvoiceLineType ToInvoiceLineType(this InvoiceLine line, int index)
    {
        var taxCategoryCode = GetTaxCategoryCode(line, index);
        var amount = line.Quantity * (line.UnitPriceExcl >= 0 ? 1 : -1);
        return new InvoiceLineType
        {
            ID = (index + 1).ToString(),
            InvoicedQuantity = new QuantityType { unitCode = "NAR", Value = amount },
            InvoicePeriod = line.StartDate.HasValue
                ? [new PeriodType { StartDate = line.StartDate }]
                : null,
            LineExtensionAmount = PeppolUtility.BuildAmountType(amount * Math.Abs(line.UnitPriceExcl)),
            Note = [line.Description],
            //TaxTotal = new List<TaxTotalType> { taxTotalType },
            Item = new ItemType
            {
                Name = new NameType { Value = NullIfBlank(line.Title) ?? $"{index + 1}".PadLeft(4, '0') },
                ClassifiedTaxCategory =
                [
                    new TaxCategoryType
                    {
                        ID = PeppolUtility.BuildCodeTypeIdentifierType(taxCategoryCode),
                        Percent = ToPercent(line, taxCategoryCode),
                        TaxScheme = new TaxSchemeType { ID = "VAT" }
                    }
                ]
            },
            Price = new PriceType
            {
                BaseQuantity = 1,
                PriceAmount = PeppolUtility.BuildPriceAmountType(Math.Abs(line.UnitPriceExcl))
            }
        };
    }
    public static CreditNoteLineType ToCreditNoteLineType(this InvoiceLineType line) => new()
    {
        ID = line.ID,
        CreditedQuantity = line.InvoicedQuantity,
        InvoicePeriod = line.InvoicePeriod,
        LineExtensionAmount = line.LineExtensionAmount,
        Note = line.Note,
        Item = line.Item,
        Price = line.Price
    };

    /// <exception cref="ArgumentException">A reference has no <c>Code</c></exception>
    public static List<BillingReferenceType> ToBillingReferenceList(this IEnumerable<InvoiceReference> references) => references
        .Select(reference => new BillingReferenceType
        {
            InvoiceDocumentReference = new DocumentReferenceType
            {
                // BR-55
                ID = NullIfBlank(reference.Code)?.Trim()
                    ?? throw new ArgumentException("A preceding invoice needs a Code: Peppol refuses a reference without one.", nameof(references)),
                IssueDate = reference.IssueDate
            }
        })
        .ToList();
    public static List<TaxTotalType> ToTaxTotalTypeList(this IEnumerable<InvoiceLine> lines)
    {
        var groups = lines
            .Select((line, index) => (Line: line, Category: GetTaxCategoryCode(line, index)))
            .GroupBy(x => (x.Category, x.Line.VatPercentage), x => x.Line)
            .ToList();
        // BR-O-11, BR-O-12
        if (groups.Count > 1 && groups.Any(group => group.Key.Category == TaxCategoryCode.OutsideScope))
        {
            throw new ArgumentException("An invoice with a line in VAT category O takes no lines in another category.", nameof(lines));
        }

        var subtotals = groups
            .Select(group => ToTaxSubtotalType(group.ToArray(), group.Key.Category))
            .ToList();
        return
        [
            new TaxTotalType
            {
                // BR-CO-14: the sum of the subtotals
                TaxAmount = PeppolUtility.BuildAmountType(subtotals.Sum(subtotal => subtotal.TaxAmount.Value)),
                TaxSubtotal = subtotals
            }
        ];
    }
    public static TaxSubtotalType ToTaxSubtotalType(this InvoiceLine[] lines, TaxCategoryCode taxCategoryCode)
    {
        var firstLine = lines.First();
        // the same rounded line amounts as LineExtensionAmount
        var taxableAmount = lines.Sum(line => PeppolUtility.RoundAmount(line.GetTaxExclusiveAmount()));
        var taxCategoryId = PeppolUtility.BuildCodeTypeIdentifierType(taxCategoryCode);
        return new TaxSubtotalType
        {
            TaxableAmount = PeppolUtility.BuildAmountType(taxableAmount),
            // BR-CO-17: VAT is rounded once per category and rate, not per line
            TaxAmount = PeppolUtility.BuildAmountType(taxableAmount * firstLine.VatPercentage / 100),
            TaxCategory = new TaxCategoryType
            {
                ID = taxCategoryId,
                Percent = ToPercent(firstLine, taxCategoryCode),
                TaxExemptionReason = GetExemptionReason(lines) is { } reason ? [reason] : null,
                TaxScheme = new TaxSchemeType { ID = "VAT" }
            }
        };
    }

    /// <exception cref="ArgumentException">The line's <c>VatCategoryCode</c> is not one the converter writes, or does not go with its rate or its <c>VatExemptionReason</c></exception>
    public static TaxCategoryCode GetTaxCategoryCode(InvoiceLine line, int index)
    {
        var code = NullIfBlank(line.VatCategoryCode)?.Trim().ToUpperInvariant();
        // not derived from a 0 % rate: that says nothing about why no VAT is charged
        var category = code == null ? TaxCategoryCode.Standard : ParseTaxCategoryCode(code) ?? throw Refuse(
            $"'{line.VatCategoryCode}' is not a VatCategoryCode the converter writes: use S, Z, E, AE, K, G, O, L or M.");

        var rate = line.VatPercentage.ToString(CultureInfo.InvariantCulture);
        // BR-E-05, BR-AE-05, BR-IC-05, BR-G-05, BR-Z-05
        if (line.VatPercentage != 0 && (category == TaxCategoryCode.Zero || NeedsExemptionReason(category)))
        {
            throw Refuse($"VAT category {code} needs a VatPercentage of 0, not {rate}.");
        }
        // BR-S-05; a line without a code is let through, so an app can still set its category in the document
        if (line.VatPercentage <= 0 && code != null && category == TaxCategoryCode.Standard)
        {
            throw Refuse($"VAT category S needs a VatPercentage above 0, not {rate}: set the category that says why no VAT is charged.");
        }

        // BR-IG-05, BR-IP-05
        if (line.VatPercentage < 0 && category is (TaxCategoryCode.CanaryIslands or TaxCategoryCode.CeutaAndMelilla))
        {
            throw Refuse($"VAT category {code} needs a VatPercentage of 0 or more, not {rate}.");
        }

        var hasReason = NullIfBlank(line.VatExemptionReason) != null;
        if (NeedsExemptionReason(category) != hasReason)
        {
            throw Refuse(hasReason
                ? $"VAT category {code ?? "S"} takes no VatExemptionReason: set the VatCategoryCode of the exemption that applies."
                : $"VAT category {code} needs a VatExemptionReason.");
        }
        return category;

        ArgumentException Refuse(string message)
            => new($"Invoice line {index + 1}: {message}", nameof(line));
    }

    // H and AA are in the enum, but not in the list Peppol accepts (BR-CL-17, BR-CL-18): both are S there.
    // That list also has B, Italian split payment, which the converter does not write
    static TaxCategoryCode? ParseTaxCategoryCode(string code) => Enum.GetValues(typeof(TaxCategoryCode)).Cast<TaxCategoryCode?>()
        .Where(value => value is not (TaxCategoryCode.HigherRate or TaxCategoryCode.LowerRate))
        .FirstOrDefault(value => PeppolUtility.GetPeppolCodeValue(value!.Value) == code);

    // BR-O-05: a line that is not subject to VAT has no rate
    static PercentType? ToPercent(InvoiceLine line, TaxCategoryCode category)
        => category == TaxCategoryCode.OutsideScope ? null : line.VatPercentage;

    // BR-E-10, BR-AE-10, BR-IC-10, BR-G-10, BR-O-10; BR-S-10 and BR-Z-10 refuse one
    static bool NeedsExemptionReason(TaxCategoryCode category) => category
        is TaxCategoryCode.Exempt
        or TaxCategoryCode.Reverse
        or TaxCategoryCode.IntraCommunity
        or TaxCategoryCode.Export
        or TaxCategoryCode.OutsideScope;

    /// <summary>
    /// The reason for a whole VAT breakdown. A category has one breakdown (BR-E-01), so different reasons are joined.
    /// </summary>
    static string? GetExemptionReason(InvoiceLine[] lines)
    {
        var reasons = lines
            .Select(line => NullIfBlank(line.VatExemptionReason)?.Trim())
            .Where(reason => reason != null)
            .Distinct()
            .ToList();
        return reasons.Count > 0 ? string.Join("; ", reasons) : null;
    }
}
