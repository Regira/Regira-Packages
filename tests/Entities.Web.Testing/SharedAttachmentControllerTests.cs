using Entities.Web.Testing.Infrastructure;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.DAL.Paging;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.QueryBuilders;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.EFcore.Attachments;
using Regira.Entities.EFcore.QueryBuilders.GlobalFilterBuilders;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Processing.Abstractions;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Attachments.Abstractions;
using Regira.Entities.Web.Models;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Web.Testing;

/// <summary>
/// <c>AttachmentControllerBase</c>, the shared <c>attachments/{id}</c> routes over the attachment rows themselves, next to
/// the owner-scoped routes of a course whose rows a scope hides (with the documented link scope rerunning it for the
/// course's attachments). Every request goes through <c>CanAccess</c>; a subclass that does not override it refuses
/// every request, and startup validation and its first refusal say so.
/// </summary>
public class SharedAttachmentControllerTests : IClassFixture<ContosoApiFactory>, IDisposable
{
    private readonly ContosoApiFactory _factory;
    private readonly HiddenCourses _hidden = new();
    private readonly AccessLog _accessLog = new();
    private readonly ContosoContext _db;
    private readonly Course _visible;
    private readonly Course _scoped;
    private readonly List<IDisposable> _hosts = [];

    public SharedAttachmentControllerTests(ContosoApiFactory factory)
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
        var department = new Department { Title = "Department", StartDate = DateTime.Today };
        _visible = new Course { Title = "Visible", Department = department };
        _scoped = new Course { Title = "Scoped", Department = department };
        _db.Courses.AddRange(_visible, _scoped);
        _db.SaveChanges();
    }

    public void Dispose()
    {
        _hosts.ForEach(host => host.Dispose());
        _db.Database.EnsureDeleted();
        _db.Dispose();
    }

    // --- a subclass that does not override CanAccess: it refuses everything, and says so once -----------------

    [Fact]
    public async Task Unchecked_A_Get_Is_Refused_As_For_A_Missing_Id()
    {
        using var client = Client<FilesController>();
        var link = await Upload(client, _visible, "visible.txt", "visible");

        var get = await client.GetAsync($"/attachments/{link.AttachmentId}");
        var missing = await client.GetAsync("/attachments/987654");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(missing.StatusCode, get.StatusCode);
        Assert.Equal(missing.Content.Headers.ContentType, get.Content.Headers.ContentType);
        // the owner-scoped routes are not affected
        Assert.Equal("visible", await client.GetStringAsync($"/courses/files/{link.Id}"));
    }

    [Fact]
    public async Task Unchecked_A_Put_And_A_Post_Are_Refused_And_Write_Nothing()
    {
        using var client = Client<FilesController>();
        var link = await Upload(client, _visible, "kept.txt", "kept");
        var before = Row(link.AttachmentId);

        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("replaced.txt", "replaced"));
        var post = await client.PostAsync("/attachments", File("orphan.txt", "orphan"));

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal(before.Path, Row(link.AttachmentId).Path);
        Assert.Equal("kept", await client.GetStringAsync($"/courses/files/{link.Id}"));
        using var db = _factory.CreateDbContext();
        Assert.Equal(1, db.Set<Attachment>().Count());
    }

    [Fact]
    public async Task Unchecked_The_First_Refusal_Logs_One_Warning_Naming_The_Method()
    {
        var logs = new LogCapture();
        using var client = Client<UnwarnedFilesController>(logs: logs);
        var link = await Upload(client, _visible, "visible.txt", "visible");

        await client.GetAsync($"/attachments/{link.AttachmentId}");
        await client.PutAsync($"/attachments/{link.AttachmentId}", File("x.txt", "x"));
        await client.GetAsync($"/attachments/{link.AttachmentId}");

        var warning = Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("refuses every request to its shared attachment routes"));
        Assert.Contains(nameof(UnwarnedFilesController), warning.Message);
        Assert.Contains("CanAccess", warning.Message);
        // and the host's startup validation named it before any request
        Assert.Single(logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("refuse every request") && e.Message.Contains(nameof(UnwarnedFilesController)));
    }

    // --- a row that is gone by the time it is written -----------------------------------------------------------------

    [Fact]
    public async Task A_Put_Whose_Row_Is_Gone_Before_The_Write_Is_Not_Found()
    {
        var vanishing = new Vanishing();
        using var client = Client<AllowingFilesController>(services =>
        {
            services.AddSingleton(vanishing);
            services.AddGlobalFilterQueryBuilder<VanishingAttachments>();
            services.AddGlobalFilterQueryBuilder<VanishingLinks>();
        });
        var link = await Upload(client, _visible, "kept.txt", "kept");
        var before = Row(link.AttachmentId);

        vanishing.AfterReads(1);
        var shared = await client.PutAsync($"/attachments/{link.AttachmentId}", File("lost.txt", "lost"));
        vanishing.AfterReads(1);
        var file = await client.PutAsync($"/courses/{_visible.Id}/files/{link.Id}", File("lost.txt", "lost"));
        vanishing.AfterReads(1);
        var meta = await client.PutAsJsonAsync($"/courses/{_visible.Id}/attachments/{link.Id}", new { newFileName = "lost.txt" });
        vanishing.AfterReads(null);

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound], new[] { shared.StatusCode, file.StatusCode, meta.StatusCode });
        Assert.Equal((before.Path, "kept.txt"), (Row(link.AttachmentId).Path, Row(link.AttachmentId).FileName));
    }

    // The answer is the row read again with the processors. Gone by then, there is none: the row just saved holds what a
    // processor hides.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Replace_Whose_Row_Is_Gone_Before_The_Answer_Is_Not_Found(bool shared)
    {
        var vanishing = new Vanishing();
        using var client = Client<AllowingFilesController>(services =>
        {
            services.AddSingleton(vanishing);
            services.AddGlobalFilterQueryBuilder<VanishingAttachments>();
            services.AddGlobalFilterQueryBuilder<VanishingLinks>();
        });
        var link = await Upload(client, _visible, "first.txt", "first");

        // the row to write back and the stored original are read, the answer is not
        vanishing.AfterReads(2);
        var put = await client.PutAsync(shared ? $"/attachments/{link.AttachmentId}" : $"/courses/{_visible.Id}/files/{link.Id}", File("second.txt", "second"));
        vanishing.AfterReads(null);

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        // written all the same
        Assert.Equal("second", await client.GetStringAsync($"/courses/files/{link.Id}"));
    }

    /// <summary>Changes a stored column for display.</summary>
    private sealed class FileNameMask : IEntityProcessor<Attachment, EntityIncludes>
    {
        public Task Process(IList<Attachment> items, EntityIncludes? includes, CancellationToken token = default)
        {
            foreach (var item in items)
            {
                item.FileName = "masked.txt";
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_Put_Answers_With_The_Processed_Row_And_Stores_None_Of_It()
    {
        using var client = Client<AllowingFilesController>(services => services.AddTransient<IEntityProcessor<Attachment, EntityIncludes>, FileNameMask>());
        var link = await Upload(client, _visible, "first.txt", "first");

        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("second.txt", "second"));

        Assert.Equal("masked.txt", (await put.Content.ReadFromJsonAsync<SaveResult<AttachmentDto>>())!.Item.FileName);
        Assert.Equal("second.txt", Row(link.AttachmentId).FileName);
    }

    // --- what PUT writes, whatever the check -------------------------------------------------------------------------

    [Fact]
    public async Task A_Put_Replaces_The_File_Beside_The_Old_One_And_Types_It_By_Name()
    {
        using var client = Client<AllowingFilesController>();
        var link = await Upload(client, _scoped, "secret.txt", "scoped content");
        var before = Row(link.AttachmentId);

        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("replaced.html", "<p>x</p>"));

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var after = Row(link.AttachmentId);
        Assert.Equal("replaced.html", after.FileName);
        Assert.Equal("text/html", after.ContentType);
        // the owner's folder, not the storage root, and the old file is gone
        Assert.Equal(Path.GetDirectoryName(before.Path), Path.GetDirectoryName(after.Path));
        Assert.NotEqual(before.Path, after.Path);
        Assert.False(System.IO.File.Exists(Path.Combine(_factory.AttachmentsDirectory, before.Path!)));
        Assert.Single(Directory.GetFiles(Path.Combine(_factory.AttachmentsDirectory, Path.GetDirectoryName(after.Path)!)));
        Assert.Equal("<p>x</p>", await client.GetStringAsync($"/courses/files/{link.Id}"));
    }

    [Theory]
    [InlineData("../../escape.txt")]
    [InlineData("..\\..\\escape.txt")]
    [InlineData("folder/sub/inner.txt")]
    [InlineData("/rooted.txt")]
    public async Task A_Path_In_The_File_Name_Stays_In_The_Attachments_Own_Folder(string fileName)
    {
        using var client = Client<AllowingFilesController>();
        var link = await Upload(client, _visible, "plain.txt", "plain");
        var before = Row(link.AttachmentId);

        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File(fileName, "moved"));

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var after = Row(link.AttachmentId);
        Assert.Equal(Path.GetDirectoryName(before.Path), Path.GetDirectoryName(after.Path));
        Assert.StartsWith(Path.GetFullPath(_factory.AttachmentsDirectory), Path.GetFullPath(Path.Combine(_factory.AttachmentsDirectory, after.Path!)));
        Assert.Empty(Directory.GetFiles(Path.GetFullPath(Path.Combine(_factory.AttachmentsDirectory, "..")), "*escape*"));
    }

    [Fact]
    public async Task A_Missing_Id_Answers_404_On_Get_And_Put_And_Stores_Nothing()
    {
        using var client = Client<AllowingFilesController>();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/attachments/987654")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync("/attachments/987654", File("new.txt", "new"))).StatusCode);
        Assert.Empty(Directory.GetFiles(_factory.AttachmentsDirectory, "*", SearchOption.AllDirectories));
    }

    // --- the check itself, overridden either way ------------------------------------------------------------------

    [Fact]
    public async Task A_Refusing_Check_Answers_As_For_A_Missing_Id_And_Writes_Nothing()
    {
        using var client = Client<RefusingFilesController>();
        var link = await Upload(client, _visible, "kept.txt", "kept");
        var before = Row(link.AttachmentId);

        var get = await client.GetAsync($"/attachments/{link.AttachmentId}");
        var missing = await client.GetAsync("/attachments/987654");
        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("replaced.txt", "replaced"));
        var post = await client.PostAsync("/attachments", File("orphan.txt", "orphan"));

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(missing.StatusCode, get.StatusCode);
        Assert.Equal(missing.Content.Headers.ContentType, get.Content.Headers.ContentType);
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
        Assert.Equal(before.Path, Row(link.AttachmentId).Path);
        Assert.Equal("kept", await client.GetStringAsync($"/courses/files/{link.Id}"));
        using var db = _factory.CreateDbContext();
        Assert.Equal(1, db.Set<Attachment>().Count());
    }

    [Fact]
    public async Task An_Allowing_Check_Serves_Replaces_And_Stores()
    {
        using var client = Client<AllowingFilesController>();
        var link = await Upload(client, _visible, "file.txt", "first");

        Assert.Equal("first", await client.GetStringAsync($"/attachments/{link.AttachmentId}"));
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/attachments/{link.AttachmentId}", File("file.txt", "second"))).StatusCode);
        Assert.Equal("second", await client.GetStringAsync($"/attachments/{link.AttachmentId}"));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/attachments", File("orphan.txt", "orphan"))).StatusCode);
    }

    /// <summary>The documented check: the owners that link the file, each read through its own scoped service.</summary>
    [Fact]
    public async Task A_Check_Through_The_Owners_Follows_Their_Scope()
    {
        using var client = Client<OwnerCheckedFilesController>();
        var visible = await Upload(client, _visible, "visible.txt", "visible");
        var scoped = await Upload(client, _scoped, "scoped.txt", "scoped");
        _hidden.Ids.Add(_scoped.Id);

        Assert.Equal("visible", await client.GetStringAsync($"/attachments/{visible.AttachmentId}"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/attachments/{scoped.AttachmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"/attachments/{scoped.AttachmentId}", File("x.txt", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/attachments/{visible.AttachmentId}", File("v2.txt", "v2"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/attachments", File("orphan.txt", "orphan"))).StatusCode);

        _hidden.Ids.Clear();
        Assert.Equal("scoped", await client.GetStringAsync($"/courses/files/{scoped.Id}"));
        Assert.Equal([AttachmentAccess.Read, AttachmentAccess.Read, AttachmentAccess.Replace, AttachmentAccess.Replace, AttachmentAccess.Create], _accessLog.Kinds);
        Assert.All(_accessLog.Links, links => Assert.Equal(nameof(Course), Assert.Single(links).ObjectType));
    }

    // --- the documented rule (docs/attachments.md → The shared attachment routes), as written there -------------

    [Fact]
    public async Task The_Documented_Rule_Reads_A_File_Shared_With_A_Visible_Owner_But_Never_Replaces_It()
    {
        using var client = Client<DocumentedRuleFilesController>();
        var link = await Upload(client, _scoped, "shared.txt", "course content");
        LinkToPerson(link.AttachmentId);
        _hidden.Ids.Add(_scoped.Id);

        // readable through the visible person
        Assert.Equal("course content", await client.GetStringAsync($"/attachments/{link.AttachmentId}"));
        // but a replace would change the hidden course's file too
        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("replaced.txt", "replaced"));
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);

        _hidden.Ids.Clear();
        Assert.Equal("course content", await client.GetStringAsync($"/courses/files/{link.Id}"));
    }

    [Fact]
    public async Task The_Documented_Rule_Refuses_A_File_Only_Hidden_Owners_Link()
    {
        using var client = Client<DocumentedRuleFilesController>();
        var link = await Upload(client, _scoped, "hidden.txt", "hidden");
        _hidden.Ids.Add(_scoped.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/attachments/{link.AttachmentId}")).StatusCode);
    }

    // FindLinks is empty for a file no link names and for a link type ConfigureTypedAttachmentService does not list:
    // the documented rule refuses both, where "every owner is visible" would allow them
    [Fact]
    public async Task The_Documented_Rule_Refuses_When_FindLinks_Is_Empty()
    {
        using var client = Client<DocumentedRuleFilesController>(services => services.AddTransient<ITypedAttachmentService>(p =>
            new TypedAttachmentService<ContosoContext>(p.GetRequiredService<ContosoContext>(), db => [db.CourseAttachments.ToDescriptor<Course>()])));
        var unlinked = await Upload(client, _visible, "unlinked.txt", "unlinked");
        using (var db = _factory.CreateDbContext())
        {
            db.CourseAttachments.Where(l => l.Id == unlinked.Id).ExecuteDelete();
        }
        var personOnly = await Upload(client, _visible, "person.txt", "person");
        LinkToPerson(personOnly.AttachmentId);
        using (var db = _factory.CreateDbContext())
        {
            db.CourseAttachments.Where(l => l.Id == personOnly.Id).ExecuteDelete();
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/attachments/{unlinked.AttachmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/attachments/{personOnly.AttachmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/attachments", File("new.txt", "new"))).StatusCode);
        Assert.Equal(new[] { "unlinked", "person" }, new[] { unlinked.AttachmentId, personOnly.AttachmentId }
            .Select(id => System.IO.File.ReadAllText(Path.Combine(_factory.AttachmentsDirectory, Row(id).Path!))));
    }

    // the typed-attachment service reads the link sets past every global filter: it applies the ids itself
    [Fact]
    public async Task The_Typed_Attachment_Service_Answers_The_Links_Asked_For()
    {
        using var client = Client<AllowingFilesController>();
        var first = await Upload(client, _visible, "first.txt", "first");
        var second = await Upload(client, _visible, "second.txt", "second");

        var byId = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/attachments/typed?id={second.Id}");
        var excluded = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/attachments/typed?exclude={second.Id}");

        Assert.Equal(second.Id, Assert.Single(byId.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(first.Id, Assert.Single(excluded.GetProperty("items").EnumerateArray()).GetProperty("id").GetInt32());
        using var scope = _factory.Services.CreateScope();
        var typed = scope.ServiceProvider.GetRequiredService<ITypedAttachmentService>();
        Assert.Equal(second.Id, (await typed.Details(second.Id))!.Id);
        Assert.Null(await typed.Details(987654));
    }

    // link ids are per link type: a course link and a person link can share one, and a lookup by that id alone names neither
    [Fact]
    public async Task The_Typed_Attachment_Service_Tells_Link_Types_That_Share_An_Id_Apart()
    {
        using var client = Client<AllowingFilesController>();
        var course = await Upload(client, _visible, "course.txt", "course");
        var only = await Upload(client, _visible, "only.txt", "only");
        var person = new Person { GivenName = "Ada", LastName = "Lovelace" };
        _db.Persons.Add(person);
        await _db.SaveChangesAsync();
        _db.PersonAttachments.Add(new PersonAttachment { Id = course.Id, ObjectId = person.Id, Attachment = new Attachment { FileName = "person.txt", Bytes = "person"u8.ToArray() } });
        await _db.SaveChangesAsync();

        using var scope = _factory.Services.CreateScope();
        var typed = scope.ServiceProvider.GetRequiredService<ITypedAttachmentService>();

        var both = await typed.List(new { Id = course.Id });
        Assert.Equal([nameof(Course), nameof(Person)], both.Select(x => x.ObjectType!).OrderBy(x => x).ToArray());
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => typed.Details(course.Id));
        Assert.Contains("link type", ex.Message);
        Assert.DoesNotContain("id filter", ex.Message);
        Assert.Equal(nameof(Course), (await typed.Details(course.Id, nameof(Course)))!.ObjectType);
        Assert.Equal(nameof(Person), (await typed.Details(course.Id, nameof(Person)))!.ObjectType);
        Assert.Null(await typed.Details(only.Id, nameof(Person)));
        Assert.Equal(only.Id, (await typed.Details(only.Id))!.Id);
    }

    // --- a refusal costs what a missing id costs -----------------------------------------------------------------

    [Fact]
    public async Task A_Refusal_Reads_Nothing_From_Storage_And_Answers_Like_A_Missing_Id()
    {
        var reads = new StorageReads();
        using var client = Client<RefusingFilesController>(services => CountReads(services, reads));
        var link = await Upload(client, _visible, "kept.txt", "kept");
        reads.Count = 0;

        var refused = await client.GetAsync($"/attachments/{link.AttachmentId}");
        var missing = await client.GetAsync("/attachments/987654");
        var put = await client.PutAsync($"/attachments/{link.AttachmentId}", File("x.txt", "x"));
        var putMissing = await client.PutAsync("/attachments/987654", File("x.txt", "x"));

        Assert.Equal(0, reads.Count);
        await AssertSameAnswer(missing, refused);
        await AssertSameAnswer(putMissing, put);
    }

    [Fact]
    public async Task An_Allowed_Read_Loads_The_Content_After_The_Check()
    {
        var reads = new StorageReads();
        using var client = Client<AllowingFilesController>(services => CountReads(services, reads));
        var link = await Upload(client, _visible, "file.txt", "content");
        reads.Count = 0;

        Assert.Equal("content", await client.GetStringAsync($"/attachments/{link.AttachmentId}"));
        Assert.Equal(1, reads.Count);
    }

    // --- an override that falls back to the base ------------------------------------------------------------------

    [Fact]
    public async Task An_Override_Falling_Back_To_The_Base_Refuses_Quietly()
    {
        var logs = new LogCapture();
        using var client = Client<BaseCallingFilesController>(logs: logs);
        var open = await Upload(client, _visible, "public.txt", "public");
        var closed = await Upload(client, _visible, "private.txt", "private");

        Assert.Equal("public", await client.GetStringAsync($"/attachments/{open.AttachmentId}"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/attachments/{closed.AttachmentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"/attachments/{open.AttachmentId}", File("x.txt", "x"))).StatusCode);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("CanAccess"));
    }

    // --- a misconfigured rule fails the request, it never serves a file -------------------------------------------

    [Fact]
    public async Task FindLinks_Without_A_Typed_Attachment_Service_Fails_The_Request()
    {
        using var client = Client<DocumentedRuleFilesController>(services => services.RemoveAll<ITypedAttachmentService>());
        var link = await Upload(client, _visible, "file.txt", "content");

        var get = await client.GetAsync($"/attachments/{link.AttachmentId}");
        Assert.Equal(HttpStatusCode.InternalServerError, get.StatusCode);
        Assert.Contains("ConfigureTypedAttachmentService", await get.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/attachments/987654")).StatusCode);
    }

    [Fact]
    public async Task FindLinks_Through_A_Service_Without_ListByAttachment_Fails_The_Request()
    {
        using var client = Client<DocumentedRuleFilesController>(services => services.AddTransient<ITypedAttachmentService>(p =>
            new LegacyTypedAttachmentService(new TypedAttachmentService<ContosoContext>(p.GetRequiredService<ContosoContext>()))));
        var link = await Upload(client, _visible, "file.txt", "content");

        var get = await client.GetAsync($"/attachments/{link.AttachmentId}");
        Assert.Equal(HttpStatusCode.InternalServerError, get.StatusCode);
        Assert.Contains(nameof(ITypedAttachmentService.ListByAttachment), await get.Content.ReadAsStringAsync());
    }

    // --- a host whose filters do not apply the id (the default global filters left out) ---------------------------
    // the list by id would answer another row: the routes fail instead of deciding on, serving or writing that row

    [Fact]
    public async Task Without_The_Id_Filter_The_Rule_Is_Never_Asked_About_Another_Row()
    {
        using var client = Client<OwnerCheckedFilesController>(WithoutIdFilter);
        var first = await UploadDirect(_visible, "first.txt", "first");
        var second = await UploadDirect(_visible, "second.txt", "second");
        _accessLog.Kinds.Clear();

        var get = await client.GetAsync($"/attachments/{second.AttachmentId}");
        var put = await client.PutAsync($"/attachments/{second.AttachmentId}", File("put.txt", "put"));

        Assert.Equal(HttpStatusCode.InternalServerError, get.StatusCode);
        Assert.Contains("id filter is not applied", await get.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.InternalServerError, put.StatusCode);
        Assert.Empty(_accessLog.Kinds);
        Assert.Equal(["first.txt", "second.txt"], new[] { Row(first.AttachmentId).FileName!, Row(second.AttachmentId).FileName! });
    }

    [Fact]
    public async Task Without_The_Id_Filter_A_Put_On_A_Missing_Id_Writes_No_Other_Row()
    {
        using var client = Client<AllowingFilesController>(WithoutIdFilter);
        var only = await UploadDirect(_visible, "only.txt", "only");

        var shared = await client.PutAsync("/attachments/987654", File("shared.txt", "shared"));
        var ownerFile = await client.PutAsync($"/courses/{_visible.Id}/files/987654", File("owner.txt", "owner"));
        var ownerLink = await client.PutAsJsonAsync($"/courses/{_visible.Id}/attachments/987654", new { newFileName = "renamed.txt" });

        Assert.Equal(HttpStatusCode.InternalServerError, shared.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, ownerFile.StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, ownerLink.StatusCode);
        Assert.Equal("only.txt", Row(only.AttachmentId).FileName);
        using var db = _factory.CreateDbContext();
        var link = db.CourseAttachments.AsNoTracking().Single();
        Assert.Equal((only.Id, only.AttachmentId), (link.Id, link.AttachmentId));
        Assert.Equal(1, db.Set<Attachment>().Count());
    }

    [Fact]
    public async Task With_The_Id_Filter_A_Missing_Id_Still_Answers_404()
    {
        using var client = Client<AllowingFilesController>();
        await Upload(client, _visible, "only.txt", "only");

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync("/attachments/987654", File("x.txt", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"/courses/{_visible.Id}/files/987654", File("x.txt", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/courses/{_visible.Id}/attachments/987654", new { newFileName = "x.txt" })).StatusCode);
    }

    // --- the startup warning --------------------------------------------------------------------------------------

    [Theory]
    [InlineData(typeof(FilesController))]
    [InlineData(typeof(DerivedFromUncheckedController))]
    public async Task A_Subclass_Without_A_Check_Is_Warned_About(Type controller)
    {
        var warning = Assert.Single(await Warnings(controller));
        Assert.Contains(controller.Name, warning);
        Assert.Contains("CanAccess", warning);
        Assert.Contains("refuse every request", warning);
    }

    [Theory]
    [InlineData(typeof(AllowingFilesController))]
    [InlineData(typeof(RefusingFilesController))]
    [InlineData(typeof(OwnerCheckedFilesController))]
    [InlineData(typeof(DerivedFromCheckedController))]
    [InlineData(typeof(BaseCallingFilesController))]
    [InlineData(typeof(DocumentedRuleFilesController))]
    public async Task A_Subclass_With_A_Check_Is_Not(Type controller)
    {
        Assert.Empty(await Warnings(controller));
    }

    public class FilesController(IEntityService<Attachment, int> service, IEntityMapper mapper) : AttachmentControllerBase(service, mapper);

    // a type of its own: the one-time warning is kept per controller type, for the life of the process
    public class UnwarnedFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper) : AttachmentControllerBase(service, mapper);

    public class AllowingFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper) : AttachmentControllerBase(service, mapper)
    {
        protected override Task<bool> CanAccess(Attachment attachment, AttachmentAccess access) => Task.FromResult(true);
    }

    public class RefusingFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper) : AttachmentControllerBase(service, mapper)
    {
        protected override Task<bool> CanAccess(Attachment attachment, AttachmentAccess access) => Task.FromResult(false);
    }

    public class DerivedFromCheckedController(IEntityService<Attachment, int> service, IEntityMapper mapper) : RefusingFilesController(service, mapper);

    public class DerivedFromUncheckedController(IEntityService<Attachment, int> service, IEntityMapper mapper) : FilesController(service, mapper);

    // public files for anyone, the rest refused by the base
    public class BaseCallingFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper) : AttachmentControllerBase(service, mapper)
    {
        protected override async Task<bool> CanAccess(Attachment attachment, AttachmentAccess access)
            => access == AttachmentAccess.Read && attachment.FileName == "public.txt" || await base.CanAccess(attachment, access);
    }

    // the rule of docs/attachments.md, with the course and the person as owners
    public class DocumentedRuleFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper, IEntityService<Course, int> courses, IEntityService<Person, int> persons)
        : AttachmentControllerBase(service, mapper)
    {
        protected override async Task<bool> CanAccess(Attachment attachment, AttachmentAccess access)
        {
            if (access != AttachmentAccess.Read)
            {
                return false;
            }
            var links = await FindLinks(attachment.Id);
            if (links.Count == 0)
            {
                return false;
            }
            foreach (var link in links)
            {
                if (link.ObjectType == nameof(Course) && await courses.Count(new { id = link.ObjectId }) > 0
                    || link.ObjectType == nameof(Person) && await persons.Count(new { id = link.ObjectId }) > 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    public class OwnerCheckedFilesController(IEntityService<Attachment, int> service, IEntityMapper mapper, IEntityService<Course, int> courses, AccessLog log)
        : AttachmentControllerBase(service, mapper)
    {
        protected override async Task<bool> CanAccess(Attachment attachment, AttachmentAccess access)
        {
            log.Kinds.Add(access);
            if (access == AttachmentAccess.Create)
            {
                return false;
            }
            var links = await FindLinks(attachment.Id);
            log.Links.Add(links.ToList());
            foreach (var link in links)
            {
                if (link.ObjectType == nameof(Course) && await courses.Details(link.ObjectId, HttpContext.RequestAborted) != null)
                {
                    return true;
                }
            }
            return false;
        }
    }

    // --- helpers -----------------------------------------------------------------------------------------------------

    private HttpClient Client<TController>(Action<IServiceCollection>? configure = null, LogCapture? logs = null)
    {
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            configure?.Invoke(services);
            if (logs != null)
            {
                // the test API logs through Serilog, which reads no added provider: this host logs to the capture alone
                services.AddSingleton<ILoggerFactory>(new LoggerFactory([logs]));
            }
            services.AddMvcCore().ConfigureApplicationPartManager(parts => parts.FeatureProviders.Add(new IncludedControllers(typeof(TController))));
            services.AddSingleton(_hidden);
            services.AddSingleton(_accessLog);
            // the owner's row scope, and the documented link scope that reruns it for the owner's attachments
            services.AddGlobalFilterQueryBuilder<CourseScope>();
            services.AddGlobalFilterQueryBuilder<CourseAttachmentScope>();
        }));
        _hosts.Add(host);
        return host.CreateClient();
    }

    private Attachment Row(int id)
    {
        using var db = _factory.CreateDbContext();
        return db.Set<Attachment>().AsNoTracking().Single(a => a.Id == id);
    }

    private static MultipartFormDataContent File(string fileName, string content)
    {
        var body = new MultipartFormDataContent();
        var file = new StringContent(content);
        file.Headers.ContentDisposition = new("form-data") { Name = "\"file\"", FileName = $"\"{fileName}\"" };
        body.Add(file);
        return body;
    }

    private static async Task<EntityAttachmentDto> Upload(HttpClient client, Course course, string fileName, string content)
    {
        var response = await client.PostAsync($"/courses/{course.Id}/files", File(fileName, content));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SaveResult<EntityAttachmentDto>>())!.Item;
    }

    // the startup checks as UseEntities() registers them, over the one controller
    private static async Task<string[]> Warnings(Type controller)
    {
        var capture = new LogCapture();
        var services = new ServiceCollection().AddDbContext<ContosoContext>();
        services.AddLogging(l => l.AddProvider(capture));
        var partManager = new ApplicationPartManager();
        partManager.FeatureProviders.Add(new IncludedControllers(controller));
        services.AddSingleton(partManager);
        services.UseEntities<ContosoContext>(o => o.ConfigureValidation(v =>
        {
            v.Enabled = true;
            v.ThrowOnError = false;
        }));

        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }
        return capture.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains("AttachmentControllerBase")).Select(e => e.Message).ToArray();
    }

    private static void WithoutIdFilter(IServiceCollection services)
    {
        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGlobalFilteredQueryBuilder)
            && (d.ImplementationType == typeof(FilterIdsQueryBuilder)
                || d.ImplementationType is { IsGenericType: true } t && t.GetGenericTypeDefinition() == typeof(FilterIdsQueryBuilder<>))).ToList())
        {
            services.Remove(descriptor);
        }
    }

    // a course file stored through a host with the defaults, for a host whose writes do not work without them
    private async Task<EntityAttachmentDto> UploadDirect(Course course, string fileName, string content)
    {
        using var client = Client<AllowingFilesController>();
        return await Upload(client, course, fileName, content);
    }

    private void LinkToPerson(int attachmentId)
    {
        using var db = _factory.CreateDbContext();
        var person = new Person { GivenName = "Given", LastName = "Last" };
        db.Add(person);
        db.SaveChanges();
        db.Add(new PersonAttachment { ObjectId = person.Id, AttachmentId = attachmentId });
        db.SaveChanges();
    }

    // counts what the attachment pipeline reads from storage
    private static void CountReads(IServiceCollection services, StorageReads reads)
    {
        var registered = services.Last(d => d.ServiceType == typeof(IAttachmentFileService<Attachment, int>));
        services.AddTransient<IAttachmentFileService<Attachment, int>>(p => new CountingFileService(
            (IAttachmentFileService<Attachment, int>)(registered.ImplementationFactory?.Invoke(p)
                ?? ActivatorUtilities.CreateInstance(p, registered.ImplementationType!)), reads));
    }

    private static async Task AssertSameAnswer(HttpResponseMessage expected, HttpResponseMessage actual)
    {
        Assert.Equal(expected.StatusCode, actual.StatusCode);
        Assert.Equal(expected.Content.Headers.ContentType, actual.Content.Headers.ContentType);
        Assert.Equal(expected.Headers.Select(h => h.Key).Order(), actual.Headers.Select(h => h.Key).Order());
        Assert.Equal(Comparable(await expected.Content.ReadAsStringAsync()), Comparable(await actual.Content.ReadAsStringAsync()));
    }

    // a problem body without its per-request trace id
    private static string Comparable(string body)
        => System.Text.RegularExpressions.Regex.Replace(body, "\"traceId\":\"[^\"]*\"", "");

    public sealed class StorageReads
    {
        public int Count;
    }

    private sealed class CountingFileService(IAttachmentFileService<Attachment, int> inner, StorageReads reads) : IAttachmentFileService<Attachment, int>
    {
        public Task<byte[]?> GetBytes(Attachment item, CancellationToken token = default)
        {
            Interlocked.Increment(ref reads.Count);
            return inner.GetBytes(item, token);
        }
        public Task SaveFile(Attachment item, CancellationToken token = default) => inner.SaveFile(item, token);
        public Task RemoveFile(Attachment item, CancellationToken token = default) => inner.RemoveFile(item, token);
        public string GetIdentifier(string fileName) => inner.GetIdentifier(fileName);
        public string GetRelativeFolder(Attachment item) => inner.GetRelativeFolder(item);
    }

    // a custom typed-attachment service written before ListByAttachment
    private sealed class LegacyTypedAttachmentService(ITypedAttachmentService inner) : ITypedAttachmentService
    {
        public Task<IEntityAttachment<int, int, int, Attachment>?> Details(int id, CancellationToken token = default) => inner.Details(id, token);
        public Task<IList<IEntityAttachment<int, int, int, Attachment>>> List(object? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default) => inner.List(so, pagingInfo, token);
        public Task<long> Count(object? so, CancellationToken token = default) => inner.Count(so, token);
    }

    public sealed class HiddenCourses
    {
        public HashSet<int> Ids { get; } = [];
    }

    public sealed class AccessLog
    {
        public List<AttachmentAccess> Kinds { get; } = [];
        public List<List<IEntityAttachment<int, int, int, Attachment>>> Links { get; } = [];
    }

    /// <summary>Hides every row once a number of queries saw it, as a row deleted between two reads of one request is.</summary>
    public sealed class Vanishing
    {
        private int? _reads;
        public void AfterReads(int? reads) => _reads = reads;
        public bool Hides() => _reads != null && _reads-- <= 0;
    }
    private sealed class VanishingAttachments(Vanishing vanishing) : GlobalFilteredQueryBuilderBase<Attachment>
    {
        public override IQueryable<Attachment> Build(IQueryable<Attachment> query, ISearchObject<int>? so) => vanishing.Hides() ? query.Where(x => false) : query;
    }
    private sealed class VanishingLinks(Vanishing vanishing) : GlobalFilteredQueryBuilderBase<CourseAttachment>
    {
        public override IQueryable<CourseAttachment> Build(IQueryable<CourseAttachment> query, ISearchObject<int>? so) => vanishing.Hides() ? query.Where(x => false) : query;
    }

    private sealed class CourseScope(HiddenCourses hidden) : GlobalFilteredQueryBuilderBase<Course>
    {
        public override IQueryable<Course> Build(IQueryable<Course> query, ISearchObject<int>? so)
        {
            var ids = hidden.Ids.ToArray();
            return query.Where(c => !ids.Contains(c.Id));
        }
    }

    private sealed class CourseAttachmentScope(HiddenCourses hidden, ContosoContext db) : GlobalFilteredQueryBuilderBase<CourseAttachment>
    {
        public override IQueryable<CourseAttachment> Build(IQueryable<CourseAttachment> query, ISearchObject<int>? so)
        {
            var ids = hidden.Ids.ToArray();
            return query.Where(link => db.Courses.Any(c => c.Id == link.ObjectId && !ids.Contains(c.Id)));
        }
    }

    private sealed class IncludedControllers(params Type[] controllers) : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in controllers.Select(c => c.GetTypeInfo()).Where(c => !feature.Controllers.Contains(c)))
            {
                feature.Controllers.Add(controller);
            }
        }
    }

    private sealed class LogCapture : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(LogCapture capture) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => capture.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }
}
