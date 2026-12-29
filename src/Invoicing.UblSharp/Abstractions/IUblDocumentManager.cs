namespace Regira.Invoicing.UblSharp.Abstractions;

[Obsolete("No package implements it, and IUblDocumentValidator is obsolete: send with Regira.Invoicing.ViaAdValvas' PeppolService. Will be removed in v7.")]
public interface IUblDocumentManager : IUblDocumentSender, IUblDocumentValidator
{
}