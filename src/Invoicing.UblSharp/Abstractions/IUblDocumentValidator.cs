using System.Xml.Linq;
using Regira.Invoicing.UblSharp.Services;

namespace Regira.Invoicing.UblSharp.Abstractions;

[Obsolete("No package implements it: validate a document with a Peppol validator of your choice. Will be removed in v7.")]
public interface IUblDocumentValidator
{
    Task<UblDocumentResponse> Validate(XDocument input);
}