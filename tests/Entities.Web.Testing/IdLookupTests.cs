using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Regira.Utilities;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;

namespace Entities.Web.Testing;

public class LookupNote : IEntity<int>, IArchivable
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public bool IsArchived { get; set; }
}
public class LookupNoteDto
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public bool IsArchived { get; set; }
}
// no IsArchived: a write through it keeps the stored flag
public class LookupNoteInput
{
    public int Id { get; set; }
    public string? Title { get; set; }
}
public class LookupTag : IEntity<Guid>, IArchivable
{
    public Guid Id { get; set; }
    public string? Title { get; set; }
    public bool IsArchived { get; set; }
}
public class LookupTagDto
{
    public Guid Id { get; set; }
    public string? Title { get; set; }
    public bool IsArchived { get; set; }
}
public class LookupTagInput
{
    public Guid Id { get; set; }
    public string? Title { get; set; }
}
// a string key compared by a case-insensitive collation (NOCASE here)
public class LookupCode : IEntity<string>
{
    public string Id { get; set; } = null!;
    public string? Title { get; set; }
}
public class LookupCodeDto
{
    public string Id { get; set; } = null!;
    public string? Title { get; set; }
}
public class LookupContext(DbContextOptions<LookupContext> options) : DbContext(options)
{
    public DbSet<LookupNote> Notes => Set<LookupNote>();
    public DbSet<LookupTag> Tags => Set<LookupTag>();
    public DbSet<LookupCode> Codes => Set<LookupCode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<LookupCode>().Property(x => x.Id).UseCollation("NOCASE");
}

[Route("lookup-notes")]
public class LookupNotesController : EntityControllerBase<LookupNote, LookupNoteDto, LookupNoteInput>;
[Route("lookup-tags")]
public class LookupTagsController : EntityControllerBase<LookupTag, Guid, SearchObject<Guid>, LookupTagDto, LookupTagInput>;
[Route("lookup-codes")]
public class LookupCodesController : EntityControllerBase<LookupCode, string, SearchObject<string>, LookupCodeDto, LookupCodeDto>;

/// <summary>
/// A lookup by id answers the row asked for, or fails: on a host without the default global filters (no id filter) the
/// list by id answers any row in scope, which every route by id refuses with an <see cref="InvalidOperationException"/>
/// rather than reading, writing, checking or deleting that row. Both surfaces, an int and a Guid key, an archivable
/// entity whose input cannot express <c>IsArchived</c>.
/// </summary>
public class IdLookupTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    private const string Refusal = "the id filter is not applied";
    private static readonly Guid MissingGuid = new("00000000-0000-0000-0000-000000000099");
    private static Guid TagId(int n) => new($"00000000-0000-0000-0000-00000000000{n}");

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();

        public static async Task<Host> CreateAsync(bool controllers, bool defaults, int rows, string[]? codes = null)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            if (controllers)
            {
                builder.Services.AddControllers().AddApplicationPart(typeof(LookupNotesController).Assembly);
            }
            builder.Services.AddDbContext<LookupContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            builder.Services
                .UseEntities<LookupContext>(o =>
                {
                    if (defaults)
                    {
                        o.UseDefaults();
                    }
                })
                .For<LookupNote>(e =>
                {
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<LookupNoteDto, LookupNoteInput>());
                    }
                })
                .For<LookupTag, Guid>(e =>
                {
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<LookupTagDto, LookupTagInput>());
                    }
                })
                .For<LookupCode, string>(e =>
                {
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<LookupCodeDto, LookupCodeDto>());
                    }
                });
            var app = builder.Build();
            if (controllers)
            {
                app.MapControllers();
            }
            else
            {
                app.MapEntityEndpoints();
            }
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LookupContext>();
                await db.Database.EnsureCreatedAsync();
                for (var i = 1; i <= rows; i++)
                {
                    // the second row archived, so a write that cannot express the flag shows whose flag it keeps
                    db.Notes.Add(new LookupNote { Title = $"{i}", IsArchived = i == 2 });
                    db.Tags.Add(new LookupTag { Id = TagId(i), Title = $"{i}", IsArchived = i == 2 });
                }
                foreach (var code in codes ?? [])
                {
                    db.Codes.Add(new LookupCode { Id = code, Title = code });
                }
                await db.SaveChangesAsync();
            }
            await app.StartAsync();
            return new Host(app, connection);
        }

        // every row as stored, archived included: "id:title:archived"
        public string[] Rows(string path)
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LookupContext>();
            if (path == Codes)
            {
                return db.Codes.AsNoTracking().OrderBy(n => n.Id).AsEnumerable().Select(n => $"{n.Id}:{n.Title}").ToArray();
            }
            return path == Notes
                ? db.Notes.IgnoreQueryFilters().AsNoTracking().OrderBy(n => n.Id).AsEnumerable().Select(n => $"{n.Id}:{n.Title}:{n.IsArchived}").ToArray()
                : db.Tags.IgnoreQueryFilters().AsNoTracking().OrderBy(n => n.Title).AsEnumerable().Select(n => $"{n.Id}:{n.Title}:{n.IsArchived}").ToArray();
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            connection.Close();
        }
    }

    private const string Notes = "lookup-notes";
    private const string Tags = "lookup-tags";
    private const string Codes = "lookup-codes";

    private static string Id(string path, int n) => path == Notes ? $"{n}" : TagId(n).ToString();
    private static string Missing(string path) => path == Notes ? "99" : MissingGuid.ToString();
    private static object Body(string path, string id, string title)
        => path == Notes ? new { id = int.Parse(id), title } : path == Codes ? new { id, title } : new { id = Guid.Parse(id), title };

    public static TheoryData<bool, string> Surfaces => new()
    {
        { true, Notes }, { true, Tags }, { false, Notes }, { false, Tags }
    };

    private static IEnumerable<(string Name, Func<HttpClient, Task<HttpResponseMessage>> Send)> RoutesById(string path, string id)
    {
        yield return ("GET", c => c.GetAsync($"/{path}/{id}"));
        yield return ("PATCH", c => c.PatchAsync($"/{path}/{id}", JsonContent.Create(new { title = "patched" })));
        yield return ("PUT", c => c.PutAsJsonAsync($"/{path}/{id}", Body(path, id, "written")));
        yield return ("POST", c => c.PostAsJsonAsync($"/{path}", Body(path, id, "written")));
        yield return ("POST save", c => c.PostAsJsonAsync($"/{path}/save", Body(path, id, "written")));
        yield return ("DELETE", c => c.DeleteAsync($"/{path}/{id}"));
    }

    // --- with the default filters: the row asked for, or 404 -----------------------------------------------------------

    [Theory]
    [MemberData(nameof(Surfaces))]
    public async Task With_The_Defaults_A_Missing_Id_Answers_404_And_Changes_Nothing(bool controllers, string path)
    {
        await using var host = await Host.CreateAsync(controllers, defaults: true, rows: 1);
        var before = host.Rows(path);

        foreach (var (name, send) in RoutesById(path, Missing(path)))
        {
            Assert.True(HttpStatusCode.NotFound == (await send(host.Client)).StatusCode, name);
        }
        Assert.Equal(before, host.Rows(path));
    }

    [Theory]
    [MemberData(nameof(Surfaces))]
    public async Task With_The_Defaults_Each_Route_Acts_On_The_Row_Asked_For(bool controllers, string path)
    {
        await using var host = await Host.CreateAsync(controllers, defaults: true, rows: 3);
        var (first, second, third) = (Id(path, 1), Id(path, 2), Id(path, 3));

        var got = await host.Client.GetFromJsonAsync<JsonElement>($"/{path}/{third}");
        Assert.Equal("3", got.GetProperty("item").GetProperty("title").GetString());
        // a write through an input without IsArchived keeps the archived flag of the row asked for
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PutAsJsonAsync($"/{path}/{second}", Body(path, second, "put"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync($"/{path}/save", Body(path, third, "saved"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PatchAsync($"/{path}/{first}", JsonContent.Create(new { title = "patched" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.DeleteAsync($"/{path}/{third}")).StatusCode);

        Assert.Equal([$"{first}:patched:False", $"{second}:put:True", $"{third}:saved:True"], host.Rows(path));
    }

    // --- without them: a lookup that answers another row fails the request -----------------------------------------

    [Theory]
    [MemberData(nameof(Surfaces))]
    public async Task Without_The_Defaults_A_Missing_Id_Fails_And_Changes_The_Only_Row_In_Scope_Never(bool controllers, string path)
    {
        await using var host = await Host.CreateAsync(controllers, defaults: false, rows: 1);
        var before = host.Rows(path);

        foreach (var (name, send) in RoutesById(path, Missing(path)))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => send(host.Client));
            Assert.True(ex.Message.Contains(Refusal), $"{name}: {ex.Message}");
        }
        Assert.Equal(before, host.Rows(path));
    }

    [Theory]
    [MemberData(nameof(Surfaces))]
    public async Task Without_The_Defaults_Another_Id_Fails_And_Changes_No_Row(bool controllers, string path)
    {
        await using var host = await Host.CreateAsync(controllers, defaults: false, rows: 3);
        var before = host.Rows(path);

        foreach (var (name, send) in RoutesById(path, Id(path, 3)))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => send(host.Client));
            Assert.True(ex.Message.Contains(Refusal), $"{name}: {ex.Message}");
        }
        Assert.Equal(before, host.Rows(path));
    }

    // the default key names no row: it is never looked up, so no other row stands in for it, with the filter or without
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task The_Default_Key_Answers_404(bool controllers, bool defaults)
    {
        await using var host = await Host.CreateAsync(controllers, defaults, rows: 1);
        var (notes, tags) = (host.Rows(Notes), host.Rows(Tags));

        foreach (var (path, id) in new[] { (Notes, "0"), (Tags, Guid.Empty.ToString()) })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/{path}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.PatchAsync($"/{path}/{id}", JsonContent.Create(new { title = "x" }))).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.DeleteAsync($"/{path}/{id}")).StatusCode);
        }
        Assert.Equal(notes, host.Rows(Notes));
        Assert.Equal(tags, host.Rows(Tags));
    }

    // --- a string key under a case-insensitive collation -------------------------------------------------------------

    // the database matches ABC to the stored row abc: each route acts on that row, under its stored key, and adds none
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_The_Defaults_A_Case_Variant_Key_Acts_On_The_Stored_Row(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers, defaults: true, rows: 0, codes: ["abc", "def"]);

        var got = await host.Client.GetAsync($"/{Codes}/ABC");
        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        Assert.Equal("abc", (await got.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("item").GetProperty("id").GetString());
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PutAsJsonAsync($"/{Codes}/ABC", new { id = "ABC", title = "put" })).StatusCode);
        Assert.Equal(["abc:put", "def:def"], host.Rows(Codes));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync($"/{Codes}/save", new { id = "Abc", title = "saved" })).StatusCode);
        Assert.Equal(["abc:saved", "def:def"], host.Rows(Codes));
        var patched = await host.Client.PatchAsync($"/{Codes}/aBC", JsonContent.Create(new { title = "patched" }));
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal("abc", (await patched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("item").GetProperty("id").GetString());
        Assert.Equal(["abc:patched", "def:def"], host.Rows(Codes));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.DeleteAsync($"/{Codes}/ABC")).StatusCode);
        Assert.Equal(["def:def"], host.Rows(Codes));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/{Codes}/ABC")).StatusCode);
    }

    // without the id filter a key that differs in more than case and trailing spaces is still another row
    // one row in scope (the write's own lookup refuses it) and two (the count before a PUT or POST save refuses them)
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    public async Task Without_The_Defaults_A_String_Key_Still_Fails_On_Another_Row(bool controllers, int rows)
    {
        string[] codes = rows == 1 ? ["abc"] : ["abc", "xyz"];
        await using var host = await Host.CreateAsync(controllers, defaults: false, rows: 0, codes: codes);
        var before = host.Rows(Codes);

        foreach (var (name, send) in RoutesById(Codes, "abd"))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => send(host.Client));
            Assert.True(ex.Message.Contains(Refusal), $"{name}: {ex.Message}");
        }
        Assert.Equal(before, host.Rows(Codes));
    }

    // --- the startup diagnostic ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Startup_Validation_Names_The_Entities_No_Id_Filter_Applies_To()
    {
        var warning = Assert.Single(await IdFilterWarnings(defaults: false));
        Assert.Contains("LookupCode", warning); Assert.Contains("LookupNote", warning); Assert.Contains("LookupTag", warning);
        Assert.Contains("UseDefaults()", warning);
        Assert.Empty(await IdFilterWarnings(defaults: true));
    }

    private static async Task<string[]> IdFilterWarnings(bool defaults)
    {
        var capture = new LogCapture();
        var services = new ServiceCollection();
        services.AddLogging(l => l.AddProvider(capture));
        services.AddDbContext<LookupContext>(db => db.UseSqlite("Filename=:memory:"));
        services.UseEntities<LookupContext>(o =>
            {
                if (defaults)
                {
                    o.UseDefaults();
                }
                o.ConfigureValidation(v =>
                {
                    v.Enabled = true;
                    v.ThrowOnError = false;
                });
            })
            .For<LookupNote>()
            .For<LookupTag, Guid>()
            .For<LookupCode, string>();
        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }
        return capture.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains("No id filter applies")).Select(e => e.Message).ToArray();
    }

    private sealed class LogCapture : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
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
