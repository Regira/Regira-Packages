using Regira.Invoicing.Billit.Mapping;
using Regira.Invoicing.Invoices.Models;
using Regira.Invoicing.Invoices.Models.Abstractions;
using Regira.Serializing.Newtonsoft.Json;

namespace Invoicing.Testing;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class BillitMappingTests
{
    static Invoice CreateDocument(InvoiceType type, params string[] precedingInvoices) => new()
    {
        Code = "CN-001",
        InvoiceType = type,
        IssueDate = new DateTime(2026, 10, 20),
        Customer = new InvoiceParty { Code = "BE0987654394", Title = "Transport Co" },
        InvoiceLines = [new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 }],
        PrecedingInvoices = precedingInvoices.Select(code => new InvoiceReference { Code = code }).ToList()
    };

    [Test]
    public void A_Credit_Note_Names_The_Invoice_It_Credits()
    {
        var json = new JsonSerializer().Serialize(CreateDocument(InvoiceType.CreditNote, "INV-001").ToOrderInput());

        Assert.That(json, Does.Contain("\"orderType\":\"CreditNote\"").And.Contain("\"aboutInvoiceNumber\":\"INV-001\""));
    }

    [TestCase(InvoiceType.CreditNote)]
    [TestCase(InvoiceType.Invoice)]
    public void Without_A_Preceding_Invoice_The_Field_Is_Left_Out(InvoiceType type)
    {
        // Billit asks to leave the field out rather than send it empty
        var json = new JsonSerializer().Serialize(CreateDocument(type).ToOrderInput());

        Assert.That(json, Does.Not.Contain("aboutInvoiceNumber"));
    }

    [TestCase(InvoiceType.CreditNote, "INV-001", "INV-002", Description = "Billit links one invoice")]
    [TestCase(InvoiceType.Invoice, "INV-001", Description = "the package links a credit note only")]
    [TestCase(InvoiceType.CreditNote, " ", Description = "no number")]
    public void A_Reference_That_Cannot_Be_Sent_Throws(InvoiceType type, params string[] precedingInvoices)
        => Assert.Throws<ArgumentException>(() => CreateDocument(type, precedingInvoices).ToOrderInput());
}
