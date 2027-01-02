namespace Regira.Invoicing.Invoices.Models;

/// <summary>
/// An invoice sent earlier, which another document refers to: a credit note names the invoice it credits.
/// </summary>
public class InvoiceReference
{
    /// <summary>
    /// The <c>Code</c> of the earlier invoice, as it was sent
    /// </summary>
    public string Code { get; set; } = null!;
    /// <summary>
    /// The issue date of the earlier invoice: needed when its <c>Code</c> alone is not unique
    /// </summary>
    public DateTime? IssueDate { get; set; }
}
