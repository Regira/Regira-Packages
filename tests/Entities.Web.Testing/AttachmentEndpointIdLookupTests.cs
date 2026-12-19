using Entities.Web.Testing.Infrastructure;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.EFcore.QueryBuilders.GlobalFilterBuilders;
using Regira.Entities.Mapping.Models;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.Web.Models;
using System.Net;
using System.Net.Http.Json;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Web.Testing;

/// <summary>
/// The owner-scoped attachment writes of the mapped endpoints on a host whose filters do not apply the id: a lookup of
/// a link that answers another link fails the request instead of writing that link.
/// </summary>
public class AttachmentEndpointIdLookupTests : IClassFixture<ContosoEndpointsApiFactory>, IDisposable
{
    private readonly ContosoEndpointsApiFactory _factory;
    private readonly ContosoContext _db;
    private readonly Course _course;
    private readonly List<IDisposable> _hosts = [];

    public AttachmentEndpointIdLookupTests(ContosoEndpointsApiFactory factory)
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
    public async Task Without_The_Id_Filter_A_Link_Write_On_A_Missing_Id_Writes_No_Other_Link()
    {
        var link = await Upload(Client(withIdFilter: true), "only.txt", "only");
        var client = Client(withIdFilter: false);

        var file = await client.PutAsync($"/courses/{_course.Id}/files/987654", File("replaced.txt", "replaced"));
        var meta = await client.PutAsJsonAsync($"/courses/{_course.Id}/attachments/987654", new { newFileName = "renamed.txt" });

        Assert.Equal(HttpStatusCode.InternalServerError, file.StatusCode);
        Assert.Contains("id filter is not applied", await file.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.InternalServerError, meta.StatusCode);
        using var db = _factory.CreateDbContext();
        var stored = db.CourseAttachments.AsNoTracking().Include(l => l.Attachment).Single();
        Assert.Equal((link.Id, link.AttachmentId, "only.txt"), (stored.Id, stored.AttachmentId, stored.Attachment!.FileName));
    }

    [Fact]
    public async Task With_The_Id_Filter_A_Link_Write_On_A_Missing_Id_Answers_404()
    {
        var client = Client(withIdFilter: true);
        await Upload(client, "only.txt", "only");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"/courses/{_course.Id}/files/987654", File("x.txt", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/courses/{_course.Id}/attachments/987654", new { newFileName = "x.txt" })).StatusCode);
    }

    private HttpClient Client(bool withIdFilter)
    {
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            if (withIdFilter)
            {
                return;
            }
            foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGlobalFilteredQueryBuilder)
                && (d.ImplementationType == typeof(FilterIdsQueryBuilder)
                    || d.ImplementationType is { IsGenericType: true } t && t.GetGenericTypeDefinition() == typeof(FilterIdsQueryBuilder<>))).ToList())
            {
                services.Remove(descriptor);
            }
        }));
        _hosts.Add(host);
        return host.CreateClient();
    }

    private static MultipartFormDataContent File(string fileName, string content)
    {
        var body = new MultipartFormDataContent();
        var file = new StringContent(content);
        file.Headers.ContentDisposition = new("form-data") { Name = "\"file\"", FileName = $"\"{fileName}\"" };
        body.Add(file);
        return body;
    }

    private async Task<EntityAttachmentDto> Upload(HttpClient client, string fileName, string content)
    {
        var response = await client.PostAsync($"/courses/{_course.Id}/files", File(fileName, content));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaveResult<EntityAttachmentDto>>())!.Item;
    }
}
