using Regira.Invoicing.Invoices.Extensions;
using Regira.Invoicing.Invoices.Models;
using Regira.Invoicing.UblSharp.Abstractions;
using Regira.Invoicing.UblSharp.Core;
using Regira.Invoicing.UblSharp.Extensions;
using Regira.Invoicing.UblSharp.Utilities;
using System.Xml.Linq;
using UblSharp;
using UblSharp.CommonAggregateComponents;
using UblSharp.UnqualifiedDataTypes;
using InvoiceType = Regira.Invoicing.Invoices.Models.Abstractions.InvoiceType;
using UblInvoiceType = UblSharp.InvoiceType;

namespace Regira.Invoicing.UblSharp.Services;

public class UblConverter : IUblConverter
{
    public XDocument Convert(UblDocumentInput input)
    {
        using var ms = new MemoryStream();
        if (input.Invoice.InvoiceType == InvoiceType.CreditNote)
        {
            UblDocument.Save(CreateCreditNote(input), ms);
        }
        else
        {
            UblDocument.Save(CreateDocument(input), ms);
        }
        ms.Position = 0;
        var xdoc = XDocument.Load(ms);

        return xdoc;
    }

    protected internal UblInvoiceType CreateDocument(UblDocumentInput input)
    {
        var invoice = input.Invoice;

        var invoiceLines = invoice.InvoiceLines?.ToInvoiceLineTypeList();
        var taxTotalLines = invoice.InvoiceLines?.ToTaxTotalTypeList();
        var invoiceLineDates = invoice.InvoiceLines?
            .Where(line => line.StartDate.HasValue)
            .Select(line => line.StartDate!.Value)
            .ToList();

        var invoiceTypeCode = PeppolUtility.GetPeppolCodeValue(InvoiceTypeCode.Commercial);
        var invoicePeriod = (invoiceLineDates?.Any() ?? false)
            ? new List<PeriodType> {
                new()
                {
                    StartDate = invoiceLineDates.Min(),
                    EndDate = invoiceLineDates.Max()
                }
            }
            : null;
        var supplier = new SupplierPartyType
        {
            Party = input.Supplier?.ToPartyType()
        };
        var customer = new CustomerPartyType
        {
            Party = invoice.Customer?.ToPartyType()
        };
        var paymentMeans = new[] {
            new PaymentMeansType {
                PaymentMeansCode = PeppolUtility.GetPeppolCodeValue(PaymentMeansCode.NotDefined),
                PaymentID = !string.IsNullOrEmpty(invoice.RemittanceInfo)
                    ? new IdentifierType[] {invoice.RemittanceInfo}.ToList()
                    : null,
                //PayeeFinancialAccount = input.Supplier?.BankAccounts
                //    ?.FirstOrDefault(a=>a.AccountType== BankAccountType.IBAN.ToString())
                //    ?.ToFinancialAccountType()
            }
        }.ToList();
        var paymentTerms = !string.IsNullOrEmpty(input.PaymentConditions)
            ? new[] {
                new PaymentTermsType {
                    Note = new TextType[] {input.PaymentConditions}.ToList()
                }
            }.ToList()
            : null;
        var taxExclusiveAmount = GetAmount(invoice.InvoiceLines, x => x.GetTaxExclusiveAmount());
        // BR-CO-15: the VAT total as written in TaxTotal, rounded per rate
        var taxInclusiveAmount = taxExclusiveAmount + (taxTotalLines?.Sum(taxTotal => taxTotal.TaxAmount.Value) ?? 0);
        var monetaryTotal = new MonetaryTotalType
        {
            LineExtensionAmount = PeppolUtility.BuildAmountType(GetAmount(invoice.InvoiceLines, x => x.UnitPriceExcl * x.Quantity)),
            TaxExclusiveAmount = PeppolUtility.BuildAmountType(taxExclusiveAmount),
            TaxInclusiveAmount = PeppolUtility.BuildAmountType(taxInclusiveAmount),
            PayableAmount = PeppolUtility.BuildAmountType(taxInclusiveAmount)
        };

        var attachments = invoice.Attachments?
            .Select(file =>
                new DocumentReferenceType
                {
                    ID = invoice.Code,
                    Attachment = new AttachmentType
                    {
                        EmbeddedDocumentBinaryObject = new BinaryObjectType
                        {
                            Value = file.Bytes,
                            filename = file.FileName,
                            mimeCode = file.ContentType
                        }
                    }
                })
            .ToList();
        var doc = new UblInvoiceType
        {
            CustomizationID = UblConstants.CUSTOMIZATION_ID,
            ProfileID = UblConstants.PROFILE_ID,
            ID = invoice.Code,
            IssueDate = invoice.IssueDate,
            DueDate = invoice.DueDate,
            InvoiceTypeCode = invoiceTypeCode,
            InvoicePeriod = invoicePeriod,
            DocumentCurrencyCode = "EUR",
            OrderReference = new OrderReferenceType { ID = invoice.Code },
            BillingReference = invoice.PrecedingInvoices?.ToBillingReferenceList(),
            AccountingSupplierParty = supplier,
            AccountingCustomerParty = customer,
            PaymentMeans = paymentMeans,
            PaymentTerms = paymentTerms,
            Note = new TextType[] { invoice.Description }.ToList(),
            TaxTotal = taxTotalLines,
            LegalMonetaryTotal = monetaryTotal,
            InvoiceLine = invoiceLines,
            AdditionalDocumentReference = attachments
        };
        return doc;
    }
    /// <summary>
    /// A credit note has the content of an invoice, with the same signs: the document type alone says that it credits.
    /// </summary>
    protected internal CreditNoteType CreateCreditNote(UblDocumentInput input)
    {
        var invoice = CreateDocument(input);
        if (input.Invoice.DueDate.HasValue)
        {
            // a credit note has no DueDate of its own
            invoice.PaymentMeans[0].PaymentDueDate = input.Invoice.DueDate;
        }

        return new CreditNoteType
        {
            CustomizationID = invoice.CustomizationID,
            ProfileID = invoice.ProfileID,
            ID = invoice.ID,
            IssueDate = invoice.IssueDate,
            CreditNoteTypeCode = UblConstants.CREDIT_NOTE_TYPE_CODE,
            InvoicePeriod = invoice.InvoicePeriod,
            DocumentCurrencyCode = invoice.DocumentCurrencyCode,
            OrderReference = invoice.OrderReference,
            BillingReference = invoice.BillingReference,
            AccountingSupplierParty = invoice.AccountingSupplierParty,
            AccountingCustomerParty = invoice.AccountingCustomerParty,
            PaymentMeans = invoice.PaymentMeans,
            PaymentTerms = invoice.PaymentTerms,
            Note = invoice.Note,
            TaxTotal = invoice.TaxTotal,
            LegalMonetaryTotal = invoice.LegalMonetaryTotal,
            CreditNoteLine = invoice.InvoiceLine?.Select(line => line.ToCreditNoteLineType()).ToList(),
            AdditionalDocumentReference = invoice.AdditionalDocumentReference
        };
    }
    protected internal decimal GetAmount(ICollection<InvoiceLine>? lines, Func<InvoiceLine, decimal> selector)
    {
        return lines?.Sum(x => PeppolUtility.RoundAmount(selector(x))) ?? 0;
    }
}