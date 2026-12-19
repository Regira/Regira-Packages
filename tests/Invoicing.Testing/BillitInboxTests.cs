using System.Net;
using System.Text;
using Regira.Invoicing.Billit.Config;
using Regira.Invoicing.Billit.Models.Files;
using Regira.Invoicing.Billit.Models.Peppol;
using Regira.Invoicing.Billit.Services;
using Regira.Serializing.Newtonsoft.Json;

namespace Invoicing.Testing;

/// <summary>
/// What the Billit services send and read, against a stand-in API on this machine's memory: names taken from a document,
/// caller values in a URL, and an inbox listing with one unreadable document.
/// </summary>
[TestFixture]
public class BillitInboxTests
{
    private sealed class StandIn : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        public Func<Uri, HttpResponseMessage> Answer { get; init; } = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request.RequestUri!);
            }
            return Task.FromResult(Answer(request.RequestUri!));
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.That(name, Is.EqualTo(BillitConstants.HttpClientName));
            return new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://billit.example") };
        }
    }

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Ubl(string fileName)
        => $"""
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cac:AdditionalDocumentReference>
                <cac:Attachment>
                  <cbc:EmbeddedDocumentBinaryObject filename="{fileName}" mimeCode="application/pdf">{Convert.ToBase64String("%PDF"u8.ToArray())}</cbc:EmbeddedDocumentBinaryObject>
                </cac:Attachment>
              </cac:AdditionalDocumentReference>
            </Invoice>
            """;

    // 35: a name from the document is a file name, never a path
    [TestCase("..\\..\\startup\\evil.pdf", "evil.pdf")]
    [TestCase("../../etc/cron.d/job", "job")]
    [TestCase("C:invoice.pdf", "C_invoice.pdf")]
    [TestCase("..", "document")]
    public async Task A_Document_Name_Is_A_File_Name(string declared, string expected)
    {
        var manager = new FileManager(new Factory(new StandIn()));

        var documents = await manager.GetDocuments(new FileDto { FileName = "invoice.xml", FileContent = Encoding.UTF8.GetBytes(Ubl(declared)) });

        Assert.That(documents.Single().FileName, Is.EqualTo(expected));
    }

    // 39: a caller's value is one path segment or one query value
    [Test]
    public async Task Caller_Values_Are_Escaped_In_The_Url()
    {
        var handler = new StandIn { Answer = _ => Json("""{"Items":[]}""") };
        var factory = new Factory(handler);

        await new PartyManager(factory).List(new PartySearchObject { Q = "a&limit=1000#x" });
        try { await new PartyManager(factory).Get("../admin?x=1"); } catch (Exception) { /* the stand-in answers anything */ }
        try { await new FileManager(factory).GetFileAsync("../v2/secrets"); } catch (Exception) { /* idem */ }

        Assert.Multiple(() =>
        {
            Assert.That(handler.Requests[0].Query, Is.EqualTo("?fullTextSearch=a%26limit%3D1000%23x"));
            Assert.That(handler.Requests[1].AbsolutePath, Is.EqualTo("/v1/parties/..%2Fadmin%3Fx%3D1"));
            Assert.That(handler.Requests[2].AbsolutePath, Is.EqualTo("/v1/files/..%2Fv2%2Fsecrets"));
        });
    }

    [Test]
    public async Task The_Inbox_Company_Is_Escaped()
    {
        var handler = new StandIn { Answer = _ => Json("""{"InboxItems":[]}""") };
        var factory = new Factory(handler);

        await new PeppolManager(factory, new PartyManager(factory), new FileManager(factory), new JsonSerializer()).List("1&x=2");

        Assert.That(handler.Requests.Single().Query, Is.EqualTo("?ReceiverCompanyID=1%26x%3D2"));
    }

    // 42: one unreadable document is reported on its own item; the others are listed
    [Test]
    public async Task One_Unreadable_Document_Does_Not_Fail_The_Listing()
    {
        var handler = new StandIn
        {
            Answer = uri => uri.AbsolutePath switch
            {
                "/v1/parties" => Json("""{"Items":[]}"""),
                "/v1/files/good" => Json($$"""{"FileID":"good","FileName":"good.xml","MimeType":"application/xml","FileContent":"{{Convert.ToBase64String(Encoding.UTF8.GetBytes(Ubl("a.pdf")))}}"}"""),
                "/v1/files/bad" => Json($$"""{"FileID":"bad","FileName":"bad.xml","MimeType":"application/xml","FileContent":"{{Convert.ToBase64String("<not xml"u8.ToArray())}}"}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            }
        };
        var factory = new Factory(handler);
        var manager = new PeppolManager(factory, new PartyManager(factory), new FileManager(factory), new JsonSerializer());
        InboxItemDto Item(long id, string file) => new() { InboxItemID = id, SenderPeppolID = "0208:1", PeppolFileID = file };

        var items = new List<PeppolItem>();
        await foreach (var item in manager.EnrichList([Item(1, "good"), Item(2, "bad"), Item(3, "good")]))
        {
            items.Add(item);
        }

        Assert.That(items.Select(x => x.InboxItemId), Is.EqualTo(new long[] { 1, 2, 3 }));
        Assert.That(items[0].File!.HasDocuments, Is.True);
        Assert.That(items[1].File, Is.Null);
        Assert.That(items[1].FileError, Is.Not.Null.And.Not.Empty);
        Assert.That(items[2].FileError, Is.Null);
    }

    // 42: a failure that concerns every document (authentication, a rate limit, a dead connection) ends the listing;
    // one that names a document (404, 410, 422) is reported on its item
    [TestCase(HttpStatusCode.Unauthorized, true)]
    [TestCase(HttpStatusCode.Forbidden, true)]
    [TestCase(HttpStatusCode.TooManyRequests, true)]
    [TestCase(HttpStatusCode.ServiceUnavailable, true)]
    [TestCase(HttpStatusCode.NotFound, false)]
    [TestCase(HttpStatusCode.Gone, false)]
    [TestCase(HttpStatusCode.UnprocessableEntity, false)]
    public async Task A_Failure_Of_Every_Document_Ends_The_Listing(HttpStatusCode status, bool ends)
    {
        var handler = new StandIn
        {
            Answer = uri => uri.AbsolutePath == "/v1/parties" ? Json("""{"Items":[]}""") : new HttpResponseMessage(status)
        };
        var factory = new Factory(handler);
        var manager = new PeppolManager(factory, new PartyManager(factory), new FileManager(factory), new JsonSerializer());

        async Task<List<PeppolItem>> List()
        {
            var items = new List<PeppolItem>();
            await foreach (var item in manager.EnrichList([new InboxItemDto { InboxItemID = 1, SenderPeppolID = "0208:1", PeppolFileID = "f1" }]))
            {
                items.Add(item);
            }
            return items;
        }

        if (ends)
        {
            var ex = await Assert.ThrowsAsync<HttpRequestException>(List);
            Assert.That(ex!.StatusCode, Is.EqualTo(status));
        }
        else
        {
            Assert.That((await List()).Single().FileError, Is.Not.Null.And.Not.Empty);
        }
    }

    [Test]
    public async Task A_Dead_Connection_Ends_The_Listing()
    {
        var handler = new ThrowingStandIn();
        var factory = new Factory(handler);
        var manager = new PeppolManager(factory, new PartyManager(factory), new FileManager(factory), new JsonSerializer());

        await Assert.ThrowsAsync<HttpRequestException>(async () =>
        {
            await foreach (var _ in manager.EnrichList([new InboxItemDto { InboxItemID = 1, SenderPeppolID = "0208:1", PeppolFileID = "f1" }]))
            {
            }
        });
    }

    // parties answer; every file request fails to connect
    private sealed class ThrowingStandIn : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => request.RequestUri!.AbsolutePath == "/v1/parties"
                ? Task.FromResult(Json("""{"Items":[]}"""))
                : throw new HttpRequestException("No connection could be made.");
    }
}
