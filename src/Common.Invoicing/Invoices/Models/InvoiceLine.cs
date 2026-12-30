using Regira.Invoicing.Invoices.Models.Abstractions;

namespace Regira.Invoicing.Invoices.Models;

public class InvoiceLine : IInvoiceLine
{
    public string? Code { get; set; }
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPriceExcl { get; set; }
    public decimal VatPercentage { get; set; }
    /// <summary>
    /// The UNCL5305 code that says why a line has its VAT rate: <c>S</c> standard rated, <c>Z</c> zero rated,
    /// <c>E</c> exempt, <c>AE</c> reverse charge, <c>K</c> intra-community supply, <c>G</c> export outside the EU,
    /// <c>O</c> not subject to VAT, <c>L</c> Canary Islands (IGIC), <c>M</c> Ceuta and Melilla (IPSI). A 0 % line needs
    /// one for Peppol; without one the UBL converter writes <c>S</c>. Billit does not receive it.
    /// </summary>
    public string? VatCategoryCode { get; set; }
    /// <summary>
    /// Why no VAT is charged, such as the article of law: required with <c>E</c>, <c>AE</c>, <c>K</c>, <c>G</c> and
    /// <c>O</c>, refused with any other category. Billit does not receive it.
    /// </summary>
    public string? VatExemptionReason { get; set; }

    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
}