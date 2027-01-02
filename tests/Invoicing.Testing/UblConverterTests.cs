using System.Xml.Linq;
using Regira.Invoicing.Invoices.Models;
using Regira.Invoicing.UblSharp.Core;
using Regira.Invoicing.UblSharp.Services;

namespace Invoicing.Testing;

/// <summary>
/// The Peppol BIS 3.0 business rules the converter's own output has to meet.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public class UblConverterTests
{
    static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";

    static Invoice CreateInvoice(params InvoiceLine[] lines) => new()
    {
        Code = "INV-001",
        IssueDate = new DateTime(2026, 10, 15),
        Supplier = new InvoiceParty { Code = "BE0123456789", Title = "Fleet Services" },
        Customer = new InvoiceParty { Code = "BE0987654321", Title = "Transport Co" },
        InvoiceLines = lines
    };

    static XDocument Convert(Invoice invoice)
        => new UblConverter().Convert(new UblDocumentInput { Invoice = invoice, Supplier = invoice.Supplier });

    static decimal Amount(XElement parent, string name) => decimal.Parse(parent.Element(Cbc + name)!.Value, System.Globalization.CultureInfo.InvariantCulture);

    [Test]
    public void The_Item_Name_Is_The_Line_Title()
    {
        var doc = Convert(CreateInvoice(new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 }));

        var item = doc.Descendants(Cac + "InvoiceLine").Single().Element(Cac + "Item")!;
        Assert.That(item.Element(Cbc + "Name")!.Value, Is.EqualTo("Brake service"));
    }

    [Test]
    public void Each_Vat_Subtotal_Carries_Its_Tax_Amount()
    {
        var doc = Convert(CreateInvoice(
            new InvoiceLine { Title = "Labour", Quantity = 2, UnitPriceExcl = 50, VatPercentage = 21 },
            new InvoiceLine { Title = "Parts", Quantity = 1, UnitPriceExcl = 40, VatPercentage = 6 }));

        var taxTotal = doc.Root!.Element(Cac + "TaxTotal")!;
        var subtotals = taxTotal.Elements(Cac + "TaxSubtotal").ToList();
        Assert.That(subtotals.Select(s => Amount(s, "TaxAmount")), Is.EquivalentTo(new[] { 21m, 2.40m }));
        // BR-CO-14: the invoice VAT total is the sum of the subtotals
        Assert.That(Amount(taxTotal, "TaxAmount"), Is.EqualTo(23.40m));
    }

    [Test]
    public void Vat_Is_Rounded_Per_Rate_Not_Per_Line()
    {
        // per line 0.066 rounds to 0.07, three times 0.21; per rate 3.30 × 6 % = 0.198 rounds to 0.20 (BR-CO-17)
        var line = () => new InvoiceLine { Title = "Washer fluid", Quantity = 1, UnitPriceExcl = 1.10m, VatPercentage = 6 };
        var doc = Convert(CreateInvoice(line(), line(), line()));

        var taxTotal = doc.Root!.Element(Cac + "TaxTotal")!;
        Assert.That(Amount(taxTotal.Element(Cac + "TaxSubtotal")!, "TaxableAmount"), Is.EqualTo(3.30m));
        Assert.That(Amount(taxTotal.Element(Cac + "TaxSubtotal")!, "TaxAmount"), Is.EqualTo(0.20m));
        Assert.That(Amount(taxTotal, "TaxAmount"), Is.EqualTo(0.20m));
    }

    [Test]
    public void The_Monetary_Totals_Add_Up()
    {
        var line = () => new InvoiceLine { Title = "Washer fluid", Quantity = 1, UnitPriceExcl = 1.10m, VatPercentage = 6 };
        var doc = Convert(CreateInvoice(line(), line(), line(), new InvoiceLine { Title = "Labour", Quantity = 1.5m, UnitPriceExcl = 45.25m, VatPercentage = 21 }));

        var totals = doc.Root!.Element(Cac + "LegalMonetaryTotal")!;
        var vat = Amount(doc.Root!.Element(Cac + "TaxTotal")!, "TaxAmount");
        var lineSum = doc.Descendants(Cac + "InvoiceLine").Sum(l => Amount(l, "LineExtensionAmount"));
        // BR-CO-10, BR-CO-13, BR-CO-15, BR-CO-16
        Assert.That(Amount(totals, "LineExtensionAmount"), Is.EqualTo(lineSum));
        Assert.That(Amount(totals, "TaxExclusiveAmount"), Is.EqualTo(lineSum));
        Assert.That(Amount(totals, "TaxInclusiveAmount"), Is.EqualTo(lineSum + vat));
        Assert.That(Amount(totals, "PayableAmount"), Is.EqualTo(lineSum + vat));
    }

    [Test]
    public void A_Party_Address_Is_Written_As_PostalAddress()
    {
        var invoice = CreateInvoice(new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 });
        invoice.Supplier.Address = new PartyAddress { Street = "Stationsstraat 1", PostalCode = "9000", City = "Gent", CountryCode = "BE" };

        var doc = Convert(invoice);

        // BR-08, BR-09: the seller's postal address with its country code
        var address = doc.Root!.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!.Element(Cac + "PostalAddress")!;
        Assert.That(address.Element(Cbc + "StreetName")!.Value, Is.EqualTo("Stationsstraat 1"));
        Assert.That(address.Element(Cbc + "CityName")!.Value, Is.EqualTo("Gent"));
        Assert.That(address.Element(Cbc + "PostalZone")!.Value, Is.EqualTo("9000"));
        Assert.That(address.Element(Cac + "Country")!.Element(Cbc + "IdentificationCode")!.Value, Is.EqualTo("BE"));
        // the customer has none
        Assert.That(doc.Root!.Element(Cac + "AccountingCustomerParty")!.Descendants(Cac + "PostalAddress"), Is.Empty);
    }

    // the Peppol rules read an upper-case ISO 3166-1 alpha-2 code (BR-09), and refuse an address without one
    [Test]
    public void A_Country_Code_Is_Written_Upper_Case()
    {
        var invoice = CreateInvoice(new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 });
        invoice.Supplier.Address = new PartyAddress { City = "Gent", CountryCode = " be " };

        var doc = Convert(invoice);

        var address = doc.Root!.Element(Cac + "AccountingSupplierParty")!.Element(Cac + "Party")!.Element(Cac + "PostalAddress")!;
        Assert.That(address.Element(Cac + "Country")!.Element(Cbc + "IdentificationCode")!.Value, Is.EqualTo("BE"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void An_Address_Without_A_Country_Code_Throws(string? countryCode)
    {
        var invoice = CreateInvoice(new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 });
        invoice.Supplier.Address = new PartyAddress { City = "Gent", CountryCode = countryCode! };

        Assert.Throws<ArgumentException>(() => Convert(invoice));
    }

    [Test]
    public void No_Element_Is_Empty()
    {
        // PEPPOL-EN16931-R008: a document must not contain empty elements
        var invoice = CreateInvoice(new InvoiceLine { Title = "Brake service", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 });
        invoice.Customer.Address = new PartyAddress { Street = " ", CountryCode = "BE" };
        var doc = Convert(invoice);

        var empty = doc.Descendants().Where(e => !e.HasElements && string.IsNullOrWhiteSpace(e.Value)).Select(e => e.Name.LocalName);
        Assert.That(empty, Is.Empty);
    }

    [TestCase(3, 1.2345)]
    [TestCase(100, 1.2345)]
    [TestCase(7, 0.335)]
    [TestCase(2500, 0.0125)]
    public void A_Line_Amount_Is_Its_Quantity_Times_Its_Price(decimal quantity, decimal unitPrice)
    {
        var doc = Convert(CreateInvoice(new InvoiceLine { Title = "Bolts", Quantity = quantity, UnitPriceExcl = unitPrice, VatPercentage = 21 }));

        var line = doc.Descendants(Cac + "InvoiceLine").Single();
        var price = Amount(line.Element(Cac + "Price")!, "PriceAmount");
        var lineAmount = Amount(line, "LineExtensionAmount");
        // PEPPOL-EN16931-R120: the line amount is quantity × price, within 0.02; the price keeps its decimals
        // (UBL-DT-01 leaves PriceAmount out of its two-decimal limit)
        Assert.That(price, Is.EqualTo(unitPrice));
        Assert.That(Math.Abs(lineAmount - quantity * price), Is.LessThanOrEqualTo(0.02m));
        // BR-DEC-23: the line amount has at most two decimals
        Assert.That(lineAmount, Is.EqualTo(decimal.Round(lineAmount, 2)));
    }

    [Test]
    public void Amounts_Round_Half_Away_From_Zero()
    {
        // 7 × 0.335 = 2.345: half away from zero gives 2.35 (half to even would give 2.34), on the line and in every total
        var doc = Convert(CreateInvoice(new InvoiceLine { Title = "Washers", Quantity = 7, UnitPriceExcl = 0.335m, VatPercentage = 21 }));

        var line = doc.Descendants(Cac + "InvoiceLine").Single();
        var subtotal = doc.Root!.Element(Cac + "TaxTotal")!.Element(Cac + "TaxSubtotal")!;
        var totals = doc.Root!.Element(Cac + "LegalMonetaryTotal")!;
        Assert.That(Amount(line, "LineExtensionAmount"), Is.EqualTo(2.35m));
        Assert.That(Amount(subtotal, "TaxableAmount"), Is.EqualTo(2.35m));
        Assert.That(Amount(totals, "LineExtensionAmount"), Is.EqualTo(2.35m));
        Assert.That(Amount(totals, "TaxExclusiveAmount"), Is.EqualTo(2.35m));
        // 2.35 × 21 % = 0.4935
        Assert.That(Amount(subtotal, "TaxAmount"), Is.EqualTo(0.49m));
        Assert.That(Amount(totals, "PayableAmount"), Is.EqualTo(2.84m));
    }

    static Invoice CreateCreditNote(params InvoiceReference[] precedingInvoices)
    {
        var creditNote = CreateInvoice(
            new InvoiceLine { Title = "Brake service", Description = "Front axle", Quantity = 2, UnitPriceExcl = 50, VatPercentage = 21, StartDate = new DateTime(2026, 10, 1) },
            new InvoiceLine { Title = "Discount", Quantity = 1, UnitPriceExcl = -10, VatPercentage = 21 });
        creditNote.Code = "CN-001";
        creditNote.InvoiceType = Regira.Invoicing.Invoices.Models.Abstractions.InvoiceType.CreditNote;
        creditNote.Description = "Service not delivered";
        creditNote.DueDate = new DateTime(2026, 11, 14);
        creditNote.RemittanceInfo = "+++090/9337/55493+++";
        creditNote.Attachments = [new Regira.IO.Models.BinaryFileItem { Bytes = [1, 2, 3], FileName = "CN-001.pdf", ContentType = "application/pdf" }];
        creditNote.PrecedingInvoices = precedingInvoices;
        return creditNote;
    }

    static XDocument ConvertWithTerms(Invoice invoice) => new UblConverter().Convert(new UblDocumentInput
    {
        Invoice = invoice,
        Supplier = invoice.Supplier,
        PaymentConditions = "Settled with the next invoice"
    });

    [Test]
    public void A_Credit_Note_Is_A_CreditNote_Document()
    {
        var doc = ConvertWithTerms(CreateCreditNote(new InvoiceReference { Code = "INV-001" }));

        XNamespace ns = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
        Assert.That(doc.Root!.Name, Is.EqualTo(ns + "CreditNote"));
        Assert.That(doc.Root.Element(Cbc + "CreditNoteTypeCode")!.Value, Is.EqualTo("381"));
        // the elements and the order the Peppol syntax gives: no DueDate on the document itself
        Assert.That(doc.Root.Elements().Select(e => e.Name.LocalName), Is.EqualTo(new[]
        {
            "CustomizationID", "ProfileID", "ID", "IssueDate", "CreditNoteTypeCode", "Note", "DocumentCurrencyCode", "InvoicePeriod",
            "OrderReference", "BillingReference", "AdditionalDocumentReference", "AccountingSupplierParty", "AccountingCustomerParty",
            "PaymentMeans", "PaymentTerms", "TaxTotal", "LegalMonetaryTotal", "CreditNoteLine", "CreditNoteLine"
        }));
        Assert.That(doc.Root.Element(Cac + "PaymentMeans")!.Element(Cbc + "PaymentDueDate")!.Value, Is.EqualTo("2026-11-14"));
    }

    [Test]
    public void A_Credit_Note_Has_The_Content_Of_An_Invoice()
    {
        var creditNote = CreateCreditNote(new InvoiceReference { Code = "INV-001" });
        var credited = ConvertWithTerms(creditNote);
        creditNote.InvoiceType = Regira.Invoicing.Invoices.Models.Abstractions.InvoiceType.Invoice;
        var invoiced = ConvertWithTerms(creditNote);

        // everything but the type code, the due date and the lines is the same, signs included: the document type says that it credits
        static IEnumerable<string> Shared(XDocument doc)
        {
            doc.Descendants(Cbc + "PaymentDueDate").Remove();
            return doc.Root!.Elements()
                .Where(e => e.Name.LocalName is not ("InvoiceTypeCode" or "CreditNoteTypeCode" or "DueDate" or "InvoiceLine" or "CreditNoteLine"))
                .Select(e => e.ToString());
        }
        Assert.That(Shared(credited), Is.EqualTo(Shared(invoiced)));
        Assert.That(Amount(credited.Root!.Element(Cac + "LegalMonetaryTotal")!, "PayableAmount"), Is.EqualTo(108.90m));
        Assert.That(credited.Descendants(Cac + "CreditNoteLine").Select(line => string.Concat(line.Elements())),
            Is.EqualTo(invoiced.Descendants(Cac + "InvoiceLine").Select(line => string.Concat(line.Elements()).Replace("InvoicedQuantity", "CreditedQuantity"))));
    }

    [Test]
    public void A_Credit_Note_Refers_To_The_Invoices_It_Credits()
    {
        var doc = Convert(CreateCreditNote(
            new InvoiceReference { Code = "INV-001", IssueDate = new DateTime(2026, 10, 15) },
            new InvoiceReference { Code = " INV-002 " }));

        var references = doc.Root!.Elements(Cac + "BillingReference").Select(r => r.Elements().Single()).ToList();
        Assert.That(references.Select(r => r.Name), Is.All.EqualTo(Cac + "InvoiceDocumentReference"));
        Assert.That(references.Select(r => (r.Element(Cbc + "ID")!.Value, r.Element(Cbc + "IssueDate")?.Value)),
            Is.EqualTo(new[] { ("INV-001", "2026-10-15"), ("INV-002", (string?)null) }));
    }

    [Test]
    public void An_Invoice_Can_Refer_To_A_Preceding_Invoice()
    {
        var invoice = CreateInvoice(new InvoiceLine { Title = "Final bill", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 });
        Assert.That(Convert(invoice).Descendants(Cac + "BillingReference"), Is.Empty);

        invoice.PrecedingInvoices = [new InvoiceReference { Code = "INV-000" }];
        var doc = Convert(invoice);

        Assert.That(doc.Root!.Name.LocalName, Is.EqualTo("Invoice"));
        Assert.That(doc.Root.Element(Cac + "BillingReference")!.Value, Is.EqualTo("INV-000"));
    }

    // BR-55
    [TestCase(null)]
    [TestCase(" ")]
    public void A_Preceding_Invoice_Without_A_Code_Throws(string? code)
        => Assert.Throws<ArgumentException>(() => Convert(CreateCreditNote(new InvoiceReference { Code = code! })));

    static InvoiceLine ZeroLine(decimal price, string? category, string? reason = null)
        => new() { Title = "Line", Quantity = 1, UnitPriceExcl = price, VatCategoryCode = category, VatExemptionReason = reason };
    static string? Id(XElement category) => category.Element(Cbc + "ID")!.Value;

    // BR-E-10, BR-AE-10, BR-IC-10, BR-G-10: these need a reason; BR-Z-10 refuses one
    [TestCase("E", "Exempt under article 44 of the VAT Code")]
    [TestCase("AE", "Reverse charge")]
    [TestCase("K", "Intra-community supply")]
    [TestCase("G", "Export outside the EU")]
    [TestCase("Z", null)]
    [TestCase(" ae ", "Reverse charge")]
    public void A_Line_Has_Its_Own_Vat_Category(string code, string? reason)
    {
        var doc = Convert(CreateInvoice(ZeroLine(50, code, reason)));

        var onLine = doc.Descendants(Cac + "ClassifiedTaxCategory").Single();
        var onBreakdown = doc.Descendants(Cac + "TaxCategory").Single();
        Assert.That(new[] { Id(onLine), Id(onBreakdown) }, Is.All.EqualTo(code.Trim().ToUpperInvariant()));
        Assert.That(new[] { Amount(onLine, "Percent"), Amount(onBreakdown, "Percent") }, Is.All.EqualTo(0m));
        // the reason is on the breakdown only, after Percent as the schema orders it
        Assert.That(onLine.Element(Cbc + "TaxExemptionReason"), Is.Null);
        Assert.That(onBreakdown.Elements().Select(e => e.Name.LocalName), Is.EqualTo(reason == null
            ? new[] { "ID", "Percent", "TaxScheme" }
            : new[] { "ID", "Percent", "TaxExemptionReason", "TaxScheme" }));
        Assert.That(onBreakdown.Element(Cbc + "TaxExemptionReason")?.Value, Is.EqualTo(reason));
    }

    [Test]
    public void A_Line_Outside_The_Scope_Of_Vat_Has_No_Rate()
    {
        var doc = Convert(CreateInvoice(ZeroLine(50, "O", "Not subject to VAT")));

        // BR-O-05
        Assert.That(doc.Descendants(Cbc + "Percent"), Is.Empty);
        Assert.That(doc.Descendants(Cac + "TaxCategory").Concat(doc.Descendants(Cac + "ClassifiedTaxCategory")).Select(Id), Is.EqualTo(new[] { "O", "O" }));
        Assert.That(Amount(doc.Descendants(Cac + "TaxSubtotal").Single(), "TaxAmount"), Is.EqualTo(0m));
    }

    [Test]
    public void Each_Vat_Category_Has_One_Breakdown()
    {
        var doc = Convert(CreateInvoice(
            new InvoiceLine { Title = "Labour", Quantity = 1, UnitPriceExcl = 100, VatPercentage = 21 },
            new InvoiceLine { Title = "Parts", Quantity = 1, UnitPriceExcl = 40, VatPercentage = 6, VatCategoryCode = "S" },
            ZeroLine(50, "E", "Article 44"), ZeroLine(20, "E", "Article 39"), ZeroLine(10, "E", "Article 44"), ZeroLine(30, "AE", "Reverse charge")));

        var subtotals = doc.Descendants(Cac + "TaxSubtotal").ToList();
        Assert.That(subtotals.Select(s => (Id(s.Element(Cac + "TaxCategory")!), Amount(s, "TaxableAmount"), Amount(s, "TaxAmount"))),
            Is.EqualTo(new[] { ("S", 100m, 21m), ("S", 40m, 2.40m), ("E", 80m, 0m), ("AE", 30m, 0m) }));
        // BR-E-01: one breakdown for all exempt lines, so it carries every reason
        Assert.That(subtotals.Select(s => s.Descendants(Cbc + "TaxExemptionReason").SingleOrDefault()?.Value),
            Is.EqualTo(new[] { null, null, "Article 44; Article 39", "Reverse charge" }));
        Assert.That(Amount(doc.Root!.Element(Cac + "LegalMonetaryTotal")!, "PayableAmount"), Is.EqualTo(273.40m));
    }

    // a 0 % rate does not say which category applies, so the converter does not guess one: Peppol refuses this (BR-S-05)
    [Test]
    public void A_Line_Without_A_Category_Is_Standard_Rated()
    {
        var doc = Convert(CreateInvoice(ZeroLine(50, null)));

        Assert.That(Id(doc.Descendants(Cac + "ClassifiedTaxCategory").Single()), Is.EqualTo("S"));
        Assert.That(Id(doc.Descendants(Cac + "TaxCategory").Single()), Is.EqualTo("S"));
    }

    [TestCase("L", 7)]
    [TestCase("L", 0)]
    [TestCase("M", 4)]
    public void The_Spanish_Island_And_City_Taxes_Take_A_Rate_Or_Zero(string code, decimal rate)
    {
        var line = ZeroLine(50, code);
        line.VatPercentage = rate;
        var doc = Convert(CreateInvoice(line));

        Assert.That(doc.Descendants(Cac + "TaxCategory").Concat(doc.Descendants(Cac + "ClassifiedTaxCategory")).Select(c => (Id(c), Amount(c, "Percent"))),
            Is.EqualTo(new[] { (code, rate), (code, rate) }));
    }

    [Test]
    public void The_Reason_Is_Written_Trimmed()
    {
        var doc = Convert(CreateInvoice(ZeroLine(50, "E", " Article 44 "), ZeroLine(20, "E", "Article 44")));

        Assert.That(doc.Descendants(Cbc + "TaxExemptionReason").Single().Value, Is.EqualTo("Article 44"));
    }

    [Test]
    public void A_Line_Without_Its_Own_Reason_Throws_And_Is_Named()
    {
        // the first line's reason must not be stated for the second
        var ex = Assert.Throws<ArgumentException>(() => Convert(CreateInvoice(ZeroLine(50, "E", "Article 44"), ZeroLine(20, "E"))));

        Assert.That(ex!.Message, Does.StartWith("Invoice line 2: "));
    }

    // BR-O-11, BR-O-12
    [TestCase("E", 0, "Article 44")]
    [TestCase("S", 21, null)]
    [TestCase(null, 21, null)]
    [TestCase(null, 0, null)]
    public void Outside_The_Scope_Does_Not_Combine_With_Another_Category(string? code, decimal rate, string? reason)
    {
        var other = ZeroLine(20, code, reason);
        other.VatPercentage = rate;

        Assert.Throws<ArgumentException>(() => Convert(CreateInvoice(ZeroLine(50, "O", "Not subject to VAT"), other)));
        Assert.DoesNotThrow(() => Convert(CreateInvoice(other)));
    }

    [TestCase("X", 0, null, Description = "not a code")]
    [TestCase("AA", 6, null, Description = "a lower rate is S (BR-CL-17)")]
    [TestCase("H", 21, null, Description = "a higher rate is S (BR-CL-17)")]
    [TestCase("S", 0, null, Description = "standard rated without a rate")]
    [TestCase("S", -5, null, Description = "standard rated with a negative rate")]
    [TestCase("L", -5, null, Description = "IGIC with a negative rate (BR-IG-05)")]
    [TestCase("M", -5, null, Description = "IPSI with a negative rate (BR-IP-05)")]
    [TestCase("B", 22, null, Description = "Italian split payment, which the converter does not write")]
    [TestCase("Exempt", 0, "Article 44", Description = "a name, not a code")]
    [TestCase("E", 21, "Article 44", Description = "exempt with a rate")]
    [TestCase("AE", 21, "Reverse charge", Description = "reverse charge with a rate")]
    [TestCase("K", 21, "Intra-community supply", Description = "intra-community supply with a rate")]
    [TestCase("G", 21, "Export outside the EU", Description = "export with a rate")]
    [TestCase("Z", 6, null, Description = "zero rated with a rate")]
    [TestCase("O", 21, "Not subject to VAT", Description = "outside the scope with a rate")]
    [TestCase("E", 0, null, Description = "exempt without a reason")]
    [TestCase("AE", 0, " ", Description = "reverse charge with a blank reason")]
    [TestCase("K", 0, null, Description = "intra-community supply without a reason")]
    [TestCase("G", 0, null, Description = "export without a reason")]
    [TestCase("O", 0, null, Description = "outside the scope without a reason")]
    [TestCase("Z", 0, "Article 44", Description = "zero rated with a reason")]
    [TestCase("S", 21, "Article 44", Description = "standard rated with a reason")]
    [TestCase(null, 0, "Article 44", Description = "a reason without a category")]
    public void A_Vat_Category_The_Converter_Cannot_Write_Throws(string? code, decimal rate, string? reason)
    {
        var line = ZeroLine(50, code, reason);
        line.VatPercentage = rate;

        Assert.Throws<ArgumentException>(() => Convert(CreateInvoice(line)));
    }

    [Test]
    public void OutsideScope_Is_Category_O()
    {
        // the converter reads the code from the member ToString() names: either name of the alias must carry it
        var member = typeof(TaxCategoryCode).GetMember(TaxCategoryCode.OutsideScope.ToString()).Single();
        var code = member.GetCustomAttributes(false).Single(a => a.GetType().Name == "PeppolCodeAttribute");
        Assert.That(code.GetType().GetProperty("Value")!.GetValue(code), Is.EqualTo("O"));
#pragma warning disable CS0618 // the misspelt name stays as an alias
        Assert.That(TaxCategoryCode.OutsideScode, Is.EqualTo(TaxCategoryCode.OutsideScope));
#pragma warning restore CS0618
    }
}
