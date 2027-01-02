using Regira.Invoicing.Billit.Models.Contacts;
using Regira.Invoicing.Billit.Models.Orders;
using Regira.Invoicing.Billit.Models.Orders.Input;
using Regira.Invoicing.Invoices.Models.Abstractions;
using Regira.IO.Extensions;

namespace Regira.Invoicing.Billit.Mapping
{
    public static class MappingExtensions
    {
        public static OrderInput ToOrderInput(this IInvoice item)
        {
            FileInput? pdf = null;
            if (item.Attachments?.Any() == true)
            {
                var file = item.Attachments.First();
                pdf = new FileInput
                {
                    FileContent = file.GetBytes()!,
                    FileName = file.FileName!,
                    MimeType = file.ContentType!
                };
            }

            return new OrderInput
            {
                OrderType = item.InvoiceType == InvoiceType.Invoice ? OrderTypes.Invoice : OrderTypes.CreditNote,
                OrderDirection = OrderDirections.Income,
                OrderNumber = item.Code,
                OrderDate = DateOnly.FromDateTime(item.IssueDate),
                ExpiryDate = DateOnly.FromDateTime(item.DueDate ?? item.IssueDate.AddDays(30)),
                PaymentReference = item.RemittanceInfo,
                AboutInvoiceNumber = GetAboutInvoiceNumber(item),
                OrderPDF = pdf,
                Customer = new CustomerInput
                {
                    Name = item.Customer.Title,
                    VATNumber = item.Customer.Code
                },
                OrderLines = item.InvoiceLines
                    .Select(line => new OrderInput.OrderLineInput
                    {
                        Reference = line.Code,
                        Description = line.Title,
                        DescriptionExtended = line.Description,
                        Quantity = line.Quantity,
                        UnitPriceExcl = line.UnitPriceExcl,
                        VATPercentage = line.VatPercentage,
                    })
                    .ToList(),
                Attachments = item.Attachments?
                    .Skip(1)
                    .Select(file => new FileInput
                    {
                        FileContent = file.GetBytes()!,
                        FileName = file.FileName!,
                        MimeType = file.ContentType!
                    })
                    .ToList()
            };
        }

        // Billit links a credit note to one invoice. Its documentation has no link for an invoice, so that throws rather than
        // leaving the reference out unnoticed
        static string? GetAboutInvoiceNumber(IInvoice item)
        {
            if (item.PrecedingInvoices is not { Count: > 0 } references)
            {
                return null;
            }
            if (item.InvoiceType != InvoiceType.CreditNote || references.Count > 1)
            {
                throw new ArgumentException("Only a credit note can name a preceding invoice for Billit, and only one.", nameof(item));
            }

            var code = references.First().Code;
            return !string.IsNullOrWhiteSpace(code)
                ? code.Trim()
                : throw new ArgumentException("A preceding invoice needs a Code.", nameof(item));
        }
    }
}
