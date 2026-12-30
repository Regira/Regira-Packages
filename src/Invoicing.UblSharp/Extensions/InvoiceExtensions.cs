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
        var taxCategoryCode = GetTaxCategoryCode(line);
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
    public static List<TaxTotalType> ToTaxTotalTypeList(this IEnumerable<InvoiceLine> lines)
    {
        var subtotals = lines
            .GroupBy(line => (Category: GetTaxCategoryCode(line), line.VatPercentage))
            .Select(linesPerRate => ToTaxSubtotalType(linesPerRate.ToArray(), linesPerRate.Key.Category))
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
            // BR-CO-17: VAT is rounded once per rate, not per line
            TaxAmount = PeppolUtility.BuildAmountType(taxableAmount * firstLine.VatPercentage / 100),
            TaxCategory = new TaxCategoryType
            {
                ID = taxCategoryId,
                Percent = ToPercent(firstLine, taxCategoryCode),
                TaxExemptionReason = GetExemptionReason(lines, taxCategoryCode) is { } reason ? [reason] : null,
                TaxScheme = new TaxSchemeType { ID = "VAT" }
            }
        };
    }

    /// <exception cref="ArgumentException">The line's <c>VatCategoryCode</c> is not a UNCL5305 code, or does not go with its rate</exception>
    public static TaxCategoryCode GetTaxCategoryCode(InvoiceLine line)
    {
        var code = NullIfBlank(line.VatCategoryCode)?.Trim().ToUpperInvariant();
        // not derived from a 0 % rate: that says nothing about why no VAT is charged
        if (code == null)
        {
            return TaxCategoryCode.Standard;
        }

        var category = Enum.GetValues(typeof(TaxCategoryCode)).Cast<TaxCategoryCode?>()
            .FirstOrDefault(value => PeppolUtility.GetPeppolCodeValue(value!.Value) == code)
            ?? throw new ArgumentException($"'{line.VatCategoryCode}' is not a VAT category code (UNCL5305).", nameof(line));
        // BR-E-05, BR-AE-05, BR-IC-05, BR-G-05, BR-Z-05
        if (line.VatPercentage != 0 && (category == TaxCategoryCode.Zero || NeedsExemptionReason(category)))
        {
            throw new ArgumentException($"VAT category {code} needs a VatPercentage of 0, not {line.VatPercentage}.", nameof(line));
        }
        return category;
    }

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
    static string? GetExemptionReason(InvoiceLine[] lines, TaxCategoryCode category)
    {
        var reasons = lines
            .Select(line => NullIfBlank(line.VatExemptionReason)?.Trim())
            .Where(reason => reason != null)
            .Distinct()
            .ToList();
        if (NeedsExemptionReason(category) != reasons.Count > 0)
        {
            var code = PeppolUtility.GetPeppolCodeValue(category);
            throw new ArgumentException(reasons.Count > 0
                ? $"VAT category {code} takes no VatExemptionReason: set the line's VatCategoryCode to the exemption that applies."
                : $"VAT category {code} needs a VatExemptionReason on its lines.", nameof(lines));
        }
        return reasons.Count > 0 ? string.Join("; ", reasons) : null;
    }
}
