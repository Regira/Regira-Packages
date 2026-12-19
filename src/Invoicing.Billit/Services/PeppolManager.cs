using Regira.Invoicing.Billit.Config;
using Regira.Invoicing.Billit.Models.Peppol;
using Regira.Invoicing.Billit.Models.Files;
using Regira.Serializing.Abstractions;
using System.Text.Json;
using System.Xml;

namespace Regira.Invoicing.Billit.Services;

public interface IPeppolManager
{
    Task<IList<InboxItemDto>> List(string? company);
    IAsyncEnumerable<PeppolItem> EnrichList(IList<InboxItemDto> items);
}
public class PeppolManager(IHttpClientFactory clientFactory, IPartyManager partyManager, IFileManager fileManager, ISerializer serializer) : IPeppolManager
{
    private const string Path = "/v1/peppol";
    private readonly HttpClient _client = clientFactory.CreateClient(BillitConstants.HttpClientName);

    public async Task<IList<InboxItemDto>> List(string? company)
    {
        var url = $"{Path}/inbox";
        if (!string.IsNullOrWhiteSpace(company))
        {
            url = $"{url}?ReceiverCompanyID={Uri.EscapeDataString(company)}";
        }

        var response = await _client.GetAsync(url);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        var item = serializer.Deserialize<InboxResponse>(json);
        return item?.InboxItems ?? [];
    }

    public async IAsyncEnumerable<PeppolItem> EnrichList(IList<InboxItemDto> items)
    {
        var parties = new Dictionary<string, PeppolSender?>();
        foreach (var item in items)
        {
            if (!parties.TryGetValue(item.SenderPeppolID, out var sender))
            {
                sender = await GetParticipant(item.SenderPeppolID);
                parties.TryAdd(item.SenderPeppolID, sender);
            }

            // one document that cannot be read (its content, or an answer that names this file: 404, 410, 422) is reported
            // on its own item and the listing goes on; a failure of every document (no connection, 401, 403, 429, 5xx)
            // or a cancellation ends it
            FileDto? file = null;
            string? fileError = null;
            try
            {
                file = await fileManager.GetFileAsync(item.PeppolFileID);
            }
            catch (Exception ex) when (ex is XmlException or JsonException or FormatException or ArgumentException or NotSupportedException
                or HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone or System.Net.HttpStatusCode.UnprocessableEntity })
            {
                fileError = $"The file {item.PeppolFileID} could not be read: {ex.Message}";
            }

            yield return new PeppolItem
            {
                InboxItemId = item.InboxItemID,
                CreationDate = item.CreationDate,
                SenderPeppolId = item.SenderPeppolID,
                PeppolDocumentType = item.PeppolDocumentType,
                PeppolFileId = item.PeppolFileID,
                ReceiverCompanyId = item.ReceiverCompanyID,
                ReceiverPeppolId = item.ReceiverPeppolID,
                Sender = sender,
                File = file != null
                    ? new PeppolFile
                    {
                        FileID = file.FileID,
                        FileName = file.FileName,
                        ContentType = file.MimeType,
                        HasDocuments = file.HasDocuments
                    }
                    : null,
                FileError = fileError
            };
        }
    }

    async Task<PeppolSender?> GetParticipant(string senderPeppolId)
    {
        var identifier = senderPeppolId.Split(':').LastOrDefault();
        var parties = await partyManager.List(new PartySearchObject { Q = identifier });
        return parties
            .Select(p => new PeppolSender
            {
                PartyID = p.PartyID,
                Name = p.Name,
                VATNumber = p.VATNumber
            })
            .FirstOrDefault();
    }
}