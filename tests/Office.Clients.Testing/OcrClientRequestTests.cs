using System.Net;
using System.Text;
using Regira.IO.Models;
using Regira.Office.Clients.Services;

namespace Office.Clients.Testing;

// What OcrClient sends, against a stand-in on this machine's memory: the language is one query value
[TestFixture]
public class OcrClientRequestTests
{
    private sealed class Recorder : HttpMessageHandler
    {
        public Uri? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"text":"ok"}""", Encoding.UTF8, "application/json") });
        }
    }

    [Test]
    public async Task The_Language_Is_One_Query_Value()
    {
        var recorder = new Recorder();
        var client = new OcrClient(new HttpClient(recorder) { BaseAddress = new Uri("https://office.example/") });

        await client.Read(new BinaryFileItem { Bytes = [1, 2, 3] }, "nl&admin=1");

        Assert.That(recorder.Request!.Query, Is.EqualTo("?lang=nl%26admin%3D1"));
    }
}
