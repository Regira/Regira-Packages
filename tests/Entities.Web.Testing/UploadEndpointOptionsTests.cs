using Entities.Web.Testing.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Web.Endpoints;
using System.Net;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Web.Testing;

/// <summary>
/// The file uploads of the mapped endpoints: antiforgery, the size limit and the file check each host chooses on the
/// owner's <see cref="EntityEndpointOptions"/>.
/// </summary>
public class UploadEndpointOptionsTests : IClassFixture<ContosoEndpointsApiFactory>, IDisposable
{
    private readonly ContosoEndpointsApiFactory _factory;
    private readonly ContosoContext _db;
    private readonly Course _course;
    private readonly List<IDisposable> _hosts = [];

    public UploadEndpointOptionsTests(ContosoEndpointsApiFactory factory)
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

    // a page on another site posting a form to the host: what a cookie-authenticated host must refuse
    [Fact]
    public async Task By_Default_A_Cross_Site_Upload_Of_Any_Size_And_Type_Is_Stored()
    {
        var response = await Client().SendAsync(CrossSite(File("script.html", new string('x', 64 * 1024), "text/html")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, StoredLinks());
    }

    [Fact]
    public async Task With_Antiforgery_A_Cross_Site_Upload_Is_Refused_And_Stores_Nothing()
    {
        var client = Client(o => o.UploadAntiforgery = true);

        var upload = await client.SendAsync(CrossSite(File("a.txt", "a")));
        var replace = await client.SendAsync(CrossSite(File("a.txt", "a"), HttpMethod.Put, $"/courses/{_course.Id}/files/1"));

        Assert.Equal(HttpStatusCode.BadRequest, upload.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, replace.StatusCode);
        Assert.Equal(0, StoredLinks());
    }

    // ASP.NET Core 11 judges a request by what the browser says of its origin; a client that is no browser says nothing
    [Fact]
    public async Task With_Antiforgery_A_Same_Origin_Upload_And_An_Api_Client_Upload_Are_Stored()
    {
        var client = Client(o => o.UploadAntiforgery = true);
        using var sameOrigin = new HttpRequestMessage(HttpMethod.Post, $"/courses/{_course.Id}/files") { Content = File("a.txt", "a") };
        sameOrigin.Headers.Add("Sec-Fetch-Site", "same-origin");
        sameOrigin.Headers.Add("Origin", "http://localhost");

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(sameOrigin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/courses/{_course.Id}/files", File("b.txt", "b"))).StatusCode);
        Assert.Equal(2, StoredLinks());
    }

    [Fact]
    public async Task A_Body_Over_The_Maximum_Is_Refused_And_Stores_Nothing()
    {
        var client = Client(o => o.MaxUploadSize = 1024);

        var small = await client.PostAsync($"/courses/{_course.Id}/files", File("small.txt", "small"));
        var large = await client.PostAsync($"/courses/{_course.Id}/files", File("large.txt", new string('x', 4096)));

        Assert.Equal(HttpStatusCode.OK, small.StatusCode);
        Assert.True(large.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge, large.StatusCode.ToString());
        Assert.Equal(1, StoredLinks());
    }

    [Fact]
    public async Task A_File_AcceptFile_Refuses_Answers_400_On_File_And_Stores_Nothing()
    {
        var seen = new List<(string, string?)>();
        var client = Client(o => o.AcceptFile = (name, type) =>
        {
            seen.Add((name, type));
            return Path.GetExtension(name) == ".pdf" && type == "application/pdf";
        });

        var refused = await client.PostAsync($"/courses/{_course.Id}/files", File("page.html", "<script></script>", "text/html"));
        var accepted = await client.PostAsync($"/courses/{_course.Id}/files", File("doc.pdf", "%PDF", "application/pdf"));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("\"file\"", await refused.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Equal(1, StoredLinks());
        Assert.Equal([("page.html", "text/html"), ("doc.pdf", "application/pdf")], seen);
    }

    [Fact]
    public async Task AcceptFile_Applies_To_A_Replaced_File_Too()
    {
        var client = Client(o => o.AcceptFile = (name, _) => Path.GetExtension(name) == ".txt");
        var upload = await client.PostAsync($"/courses/{_course.Id}/files", File("a.txt", "a"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var linkId = _factory.CreateDbContext().CourseAttachments.Single().Id;

        var replace = await client.PutAsync($"/courses/{_course.Id}/files/{linkId}", File("b.html", "b", "text/html"));

        Assert.Equal(HttpStatusCode.BadRequest, replace.StatusCode);
    }

    private int StoredLinks()
    {
        using var db = _factory.CreateDbContext();
        return db.CourseAttachments.Count();
    }

    private HttpClient Client(Action<EntityEndpointOptions>? configure = null)
    {
        var host = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                // the host side of UploadAntiforgery: the middleware, which the web application adds once the service is there
                services.AddAntiforgery();
                if (configure == null)
                {
                    return;
                }
                var registration = services.Select(d => d.ImplementationInstance).OfType<EntityEndpointRegistration>()
                    .FirstOrDefault(r => r.EntityType == typeof(Course));
                if (registration == null)
                {
                    registration = new EntityEndpointRegistration(typeof(Course), new EntityEndpointOptions());
                    services.Insert(0, ServiceDescriptor.Singleton(registration));
                }
                configure(registration.Options);
            });
        });
        _hosts.Add(host);
        return host.CreateClient();
    }

    private HttpRequestMessage CrossSite(HttpContent content, HttpMethod? method = null, string? path = null)
    {
        var message = new HttpRequestMessage(method ?? HttpMethod.Post, path ?? $"/courses/{_course.Id}/files") { Content = content };
        message.Headers.Add("Sec-Fetch-Site", "cross-site");
        message.Headers.Add("Origin", "https://elsewhere.example");
        return message;
    }

    private static MultipartFormDataContent File(string fileName, string content, string contentType = "text/plain")
    {
        var body = new MultipartFormDataContent();
        var file = new StringContent(content);
        file.Headers.ContentType = new(contentType);
        file.Headers.ContentDisposition = new("form-data") { Name = "\"file\"", FileName = $"\"{fileName}\"" };
        body.Add(file);
        return body;
    }
}
