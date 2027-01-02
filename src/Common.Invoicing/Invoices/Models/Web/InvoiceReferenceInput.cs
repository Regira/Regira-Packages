namespace Regira.Invoicing.Invoices.Models.Web;

public class InvoiceReferenceInput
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
