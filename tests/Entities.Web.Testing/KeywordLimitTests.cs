using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Normalizers;
using Regira.Entities.Keywords;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Regira.Entities.Web.Models;
using Regira.Normalizing;
using Regira.Utilities;

namespace Entities.Web.Testing;

public class SearchNote : IEntity<int>, IHasTitle, IHasNormalizedContent
{
    public int Id { get; set; }
    public string? Title { get; set; }
    [Normalized(SourceProperty = nameof(Title))]
    public string? NormalizedContent { get; set; }
}
/// <summary>The same search on a simple registration: no sort or includes types.</summary>
public class PlainNote : IEntity<int>, IHasTitle, IHasNormalizedContent
{
    public int Id { get; set; }
    public string? Title { get; set; }
    [Normalized(SourceProperty = nameof(Title))]
    public string? NormalizedContent { get; set; }
}
public record SearchNoteSearchObject : SearchObject;
public enum SearchNoteSortBy { Title }
[Flags]
public enum SearchNoteIncludes { None = 0 }

public class SearchNoteContext(DbContextOptions<SearchNoteContext> options) : DbContext(options)
{
    public DbSet<SearchNote> SearchNotes => Set<SearchNote>();
    public DbSet<PlainNote> PlainNotes => Set<PlainNote>();
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[Route("search-notes")]
public class SearchNotesController : EntityControllerBase<SearchNote, SearchNoteSearchObject, SearchNoteSortBy, SearchNoteIncludes, SearchNote, SearchNote>;

[Route("plain-notes")]
public class PlainNotesController : EntityControllerBase<PlainNote>;

/// <summary>
/// The keyword search <c>q</c> takes at most 32 keywords and 1,000 characters unless the app raises
/// <see cref="QKeywordHelperOptions"/>: each keyword adds a predicate, and an unbounded count overflows the stack that
/// translates the query. Over a limit a list or search answers 400, on the mapped endpoints and the controllers alike.
/// </summary>
public class KeywordLimitTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    private static string Keywords(int count) => string.Join(" ", Enumerable.Range(0, count).Select(i => $"k{i:00}"));

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();
        public IServiceProvider Services => app.Services;

        public static async Task<Host> CreateAsync(bool controllers, QKeywordHelperOptions? qOptions = null)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddDbContext<SearchNoteContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            if (controllers)
            {
                builder.Services.AddControllers().AddApplicationPart(typeof(SearchNotesController).Assembly);
            }
            builder.Services
                .UseEntities<SearchNoteContext>(o =>
                {
                    o.UseDefaults();
                    if (qOptions != null)
                    {
                        o.AddDefaultQKeywordHelper(qOptions);
                    }
                })
                .For<SearchNote, SearchNoteSearchObject, SearchNoteSortBy, SearchNoteIncludes>(e =>
                {
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<SearchNote, SearchNote>());
                    }
                })
                .For<PlainNote>(e =>
                {
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<PlainNote, PlainNote>());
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
                var db = scope.ServiceProvider.GetRequiredService<SearchNoteContext>();
                await db.Database.EnsureCreatedAsync();
                db.SearchNotes.AddRange(
                    new SearchNote { Title = Keywords(40) },
                    new SearchNote { Title = Keywords(31) });
                db.PlainNotes.AddRange(
                    new PlainNote { Title = Keywords(32) },
                    new PlainNote { Title = Keywords(31) });
                await db.SaveChangesAsync();
            }

            await app.StartAsync();
            return new Host(app, connection);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            connection.Close();
        }
    }

    private static async Task<JsonElement> AssertRefused(HttpResponseMessage response, int max)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var detail = problem.GetProperty("errorDetails")[0];
        Assert.Equal(max, detail.GetProperty("args").GetProperty("max").GetInt32());
        return detail;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task At_The_Limit_The_Search_Answers_With_The_Rows_That_Match_Every_Keyword(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);
        var q = Uri.EscapeDataString(Keywords(32));

        var list = await host.Client.GetFromJsonAsync<ListResult<SearchNote>>($"/search-notes?q={q}");
        var search = await host.Client.GetFromJsonAsync<SearchResult<SearchNote>>($"/search-notes/search?q={q}");
        var posted = await host.Client.PostAsJsonAsync("/search-notes/search", new[] { new { q = Keywords(32) } });

        Assert.Equal(new[] { Keywords(40) }, list!.Items.Select(x => x.Title));
        Assert.Equal(new[] { Keywords(40) }, search!.Items.Select(x => x.Title));
        Assert.Equal(1, search.Count);
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal(new[] { Keywords(40) }, (await posted.Content.ReadFromJsonAsync<SearchResult<SearchNote>>())!.Items.Select(x => x.Title));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_33rd_Keyword_Answers_400(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);
        var q = Uri.EscapeDataString(Keywords(33));

        var list = await host.Client.GetAsync($"/search-notes?q={q}");
        var search = await host.Client.GetAsync($"/search-notes/search?q={q}");
        var postedList = await host.Client.PostAsJsonAsync("/search-notes/list", new[] { new { q = Keywords(33) } });
        var postedSearch = await host.Client.PostAsJsonAsync("/search-notes/search", new object[] { new { }, new { q = Keywords(33) } });

        foreach (var response in new[] { list, search, postedList, postedSearch })
        {
            var detail = await AssertRefused(response, 32);
            Assert.Equal("A search text takes at most 32 keywords.", detail.GetProperty("message").GetString());
        }
    }

    // the largest body both limits allow: 32 search objects, each with 32 keywords
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Thirty_Two_Search_Objects_Of_32_Keywords_Answer_200(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);
        var body = Enumerable.Range(0, 32).Select(_ => new { q = Keywords(32) }).ToArray();

        var list = await host.Client.PostAsJsonAsync("/search-notes/list", body);
        var search = await host.Client.PostAsJsonAsync("/search-notes/search", body);

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(new[] { Keywords(40) }, (await list.Content.ReadFromJsonAsync<ListResult<SearchNote>>())!.Items.Select(x => x.Title));
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        Assert.Equal(1, (await search.Content.ReadFromJsonAsync<SearchResult<SearchNote>>())!.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Simple_Registration_Applies_The_Limit(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);

        var allowed = await host.Client.GetFromJsonAsync<SearchResult<PlainNote>>($"/plain-notes/search?q={Uri.EscapeDataString(Keywords(32))}");
        var refused = await host.Client.GetAsync($"/plain-notes?q={Uri.EscapeDataString(Keywords(33))}");

        Assert.Equal(new[] { Keywords(32) }, allowed!.Items.Select(x => x.Title));
        await AssertRefused(refused, 32);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Search_Text_Over_1000_Characters_Answers_400(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);

        var response = await host.Client.GetAsync($"/search-notes?q={new string('a', 1001)}");

        await AssertRefused(response, 1000);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_Raised_Limit_Is_Honoured(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers, new QKeywordHelperOptions { MaxKeywords = 40 });

        var allowed = await host.Client.GetFromJsonAsync<ListResult<SearchNote>>($"/search-notes?q={Uri.EscapeDataString(Keywords(40))}");
        var refused = await host.Client.GetAsync($"/search-notes?q={Uri.EscapeDataString(Keywords(41))}");

        Assert.Equal(new[] { Keywords(40) }, allowed!.Items.Select(x => x.Title));
        await AssertRefused(refused, 40);
    }

    [Fact]
    public async Task The_Entity_Service_Refuses_The_Search_Without_The_Web_Layer()
    {
        await using var host = await Host.CreateAsync(controllers: false);
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<SearchNote, SearchNoteSearchObject, SearchNoteSortBy, SearchNoteIncludes>>();

        var ex = await Assert.ThrowsAnyAsync<EntityInputException>(() => service.List(new SearchNoteSearchObject { Q = Keywords(33) }));

        Assert.Equal("Q", ex.Errors[0].Key);
    }
}
