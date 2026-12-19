using Entities.Web.Testing.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Regira.Entities.Attachments.Models;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Web.Attachments.DependencyInjection;
using Regira.Entities.Web.Models;
using System.Net;
using System.Net.Http.Json;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Web.Testing;

/// <summary>
/// Where an attachment's <c>Uri</c> points: the current request's scheme and host by default, which come from its
/// <c>Host</c> header; a configured public base URL instead.
/// </summary>
public class AttachmentUriBaseTests : IClassFixture<ContosoEndpointsApiFactory>, IDisposable
{
    private readonly ContosoEndpointsApiFactory _factory;
    private readonly ContosoContext _db;
    private readonly Course _course;
    private readonly List<IDisposable> _hosts = [];

    public AttachmentUriBaseTests(ContosoEndpointsApiFactory factory)
    {
        _factory = factory;
        if (Directory.Exists(factory.AttachmentsDirectory))
        {
            Directory.Delete(factory.AttachmentsDirectory, true);
        }
        Directory.CreateDirectory(factory.AttachmentsDirectory);
        _db = factory.CreateDbContext();
        _db.Database.EnsureDeleted();
        _db.Database.EnsureCreated();
        _course = new Course { Title = "Course", Department = new Department { Title = "Department", StartDate = DateTime.Today } };
        _db.Courses.Add(_course);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _hosts.ForEach(host => host.Dispose());
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    [Fact]
    public async Task By_Default_The_Uri_Is_On_The_Host_The_Request_Names()
    {
        var uri = await UploadedUri(Client(), host: "elsewhere.example");

        Assert.Equal($"http://elsewhere.example/courses/{_course.Id}/files/a.txt?inline=true", uri);
    }

    [Theory]
    [InlineData("https://files.example.com", "https://files.example.com/courses/{0}/files/a.txt?inline=true")]
    [InlineData("https://files.example.com/api/", "https://files.example.com/api/courses/{0}/files/a.txt?inline=true")]
    [InlineData("http://files.example.com:8080/api", "http://files.example.com:8080/api/courses/{0}/files/a.txt?inline=true")]
    public async Task With_A_Public_Base_Url_The_Uri_Is_On_It_Whatever_The_Request_Names(string baseUrl, string expected)
    {
        var uri = await UploadedUri(Client(new Uri(baseUrl)), host: "elsewhere.example");

        Assert.Equal(string.Format(expected, _course.Id), uri);
    }

    [Theory]
    [InlineData("ftp://files.example.com")]
    [InlineData("https://files.example.com/?x=1")]
    [InlineData("https://files.example.com/#x")]
    [InlineData("https://user@files.example.com/")]
    public void A_Base_Url_No_Link_Can_Start_With_Is_Refused(string baseUrl)
    {
        Assert.Throws<ArgumentException>(() => new AspNetAttachmentUriResolverRegistrar { PublicBaseUrl = new Uri(baseUrl) });
    }

    private async Task<string?> UploadedUri(HttpClient client, string host)
    {
        var body = new MultipartFormDataContent { { new StringContent("a"), "file", "a.txt" } };
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/courses/{_course.Id}/files") { Content = body };
        message.Headers.Host = host;
        using var response = await client.SendAsync(message);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaveResult<EntityAttachmentDto>>())!.Item.Uri;
    }

    private HttpClient Client(Uri? publicBaseUrl = null)
    {
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            if (publicBaseUrl != null)
            {
                // what UseAttachmentUris(publicBaseUrl) registers, after the test API's own UseAttachmentUris()
                new AspNetAttachmentUriResolverRegistrar { PublicBaseUrl = publicBaseUrl }
                    .Register<CourseAttachment, int, int, int, Attachment>(services);
            }
        }));
        _hosts.Add(host);
        return host.CreateClient();
    }
}
