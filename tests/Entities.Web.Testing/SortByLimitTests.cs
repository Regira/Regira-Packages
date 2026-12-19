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
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Regira.Entities.Web.Models;
using Regira.Normalizing;
using Regira.Utilities;

namespace Entities.Web.Testing;

public class SortedNote : IEntity<int>, IHasTitle, IHasNormalizedContent
{
    public int Id { get; set; }
    public string? Title { get; set; }
    [Normalized(SourceProperty = nameof(Title))]
    public string? NormalizedContent { get; set; }
    public int Rank { get; set; }
}
public record SortedNoteSearchObject : SearchObject;
public enum SortedNoteSortBy { Title, TitleDesc, Rank, RankDesc, Id }
[Flags]
public enum SortedNoteIncludes { None = 0 }

public class SortedNoteContext(DbContextOptions<SortedNoteContext> options) : DbContext(options)
{
    public DbSet<SortedNote> SortedNotes => Set<SortedNote>();
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[Route("sorted-notes")]
public class SortedNotesController : EntityControllerBase<SortedNote, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote, SortedNote>;

/// <summary>
/// A complex list or search takes at most 16 <c>sortBy</c> values unless the app sets <c>MaxSortValues</c>: each adds an
/// ordering call to the query, and an unbounded list overflows the stack that translates it. Over the limit it answers
/// 400, on the mapped endpoints and the controllers alike, and the entity service and the mediator refuse it to a direct
/// caller.
/// </summary>
public class SortByLimitTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    private static readonly string[] Names = Enum.GetNames<SortedNoteSortBy>();
    private static string SortBy(int count) => string.Join("&", Enumerable.Range(0, count).Select(i => $"sortBy={Names[i % Names.Length]}"));
    // Title, then RankDesc: the two "Alpha" rows by descending rank; the 14 values after them change nothing
    private static readonly string AtLimit = $"sortBy=Title&sortBy=RankDesc&{SortBy(14)}";
    private static readonly string[] Expected = ["Alpha 3", "Alpha 2", "Bravo 1"];

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();
        public IServiceProvider Services => app.Services;

        public static async Task<Host> CreateAsync(bool controllers, int? maxSortValues = null, ListHandlerProbe? probe = null)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddDbContext<SortedNoteContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            if (probe != null)
            {
                builder.Services.AddSingleton<IEntityRequestHandler<ListQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote>, ListResult<SortedNote>>>(probe);
            }
            if (controllers)
            {
                builder.Services.AddControllers().AddApplicationPart(typeof(SortedNotesController).Assembly);
            }
            builder.Services
                .UseEntities<SortedNoteContext>(o =>
                {
                    o.UseDefaults();
                    if (maxSortValues != null)
                    {
                        o.MaxSortValues = maxSortValues.Value;
                    }
                })
                .For<SortedNote, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes>(e =>
                {
                    e.SortBy((query, sortBy) => sortBy switch
                    {
                        SortedNoteSortBy.Title => query.OrderOrThenBy(x => x.Title),
                        SortedNoteSortBy.TitleDesc => query.OrderOrThenByDescending(x => x.Title),
                        SortedNoteSortBy.Rank => query.OrderOrThenBy(x => x.Rank),
                        SortedNoteSortBy.RankDesc => query.OrderOrThenByDescending(x => x.Rank),
                        _ => query.OrderOrThenBy(x => x.Id)
                    });
                    if (!controllers)
                    {
                        e.Endpoints(o => o.UseDtos<SortedNote, SortedNote>());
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
                var db = scope.ServiceProvider.GetRequiredService<SortedNoteContext>();
                await db.Database.EnsureCreatedAsync();
                db.SortedNotes.AddRange(
                    new SortedNote { Title = "Bravo", Rank = 1 },
                    new SortedNote { Title = "Alpha", Rank = 2 },
                    new SortedNote { Title = "Alpha", Rank = 3 });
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

    /// <summary>A list handler that answers without a query, so only the web layer's check can refuse a request.</summary>
    public sealed class ListHandlerProbe
        : IEntityRequestHandler<ListQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote>, ListResult<SortedNote>>
    {
        public int Calls { get; private set; }

        public Task<ListResult<SortedNote>?> Handle(ListQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote> request, CancellationToken token = default)
        {
            Calls++;
            return Task.FromResult<ListResult<SortedNote>?>(new ListResult<SortedNote> { Items = [] });
        }
    }

    private static async Task AssertRefused(HttpResponseMessage response, int max)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var detail = problem.GetProperty("errorDetails")[0];
        Assert.Equal("sortBy", detail.GetProperty("key").GetString());
        Assert.Equal($"A request takes at most {max} sort values.", detail.GetProperty("message").GetString());
        Assert.Equal(max, detail.GetProperty("args").GetProperty("max").GetInt32());
    }

    private static IEnumerable<string> Rows(IEnumerable<SortedNote> items) => items.Select(x => $"{x.Title} {x.Rank}");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task At_The_Limit_Every_Surface_Answers_In_The_Requested_Order(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);

        var list = await host.Client.GetFromJsonAsync<ListResult<SortedNote>>($"/sorted-notes?{AtLimit}");
        var search = await host.Client.GetFromJsonAsync<SearchResult<SortedNote>>($"/sorted-notes/search?{AtLimit}");
        var postedList = await host.Client.PostAsJsonAsync($"/sorted-notes/list?{AtLimit}", new[] { new { } });
        var postedSearch = await host.Client.PostAsJsonAsync($"/sorted-notes/search?{AtLimit}", new[] { new { } });

        Assert.Equal(Expected, Rows(list!.Items));
        Assert.Equal(Expected, Rows(search!.Items));
        Assert.Equal(HttpStatusCode.OK, postedList.StatusCode);
        Assert.Equal(Expected, Rows((await postedList.Content.ReadFromJsonAsync<ListResult<SortedNote>>())!.Items));
        Assert.Equal(HttpStatusCode.OK, postedSearch.StatusCode);
        Assert.Equal(Expected, Rows((await postedSearch.Content.ReadFromJsonAsync<SearchResult<SortedNote>>())!.Items));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_17th_Sort_Value_Answers_400_On_Every_Surface(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);
        var overMax = SortBy(17);
        var indexed = string.Join("&", Enumerable.Range(0, 17).Select(i => $"sortBy[{i}]=Title"));

        var responses = new[]
        {
            await host.Client.GetAsync($"/sorted-notes?{overMax}"),
            await host.Client.GetAsync($"/sorted-notes?{indexed}"),
            await host.Client.GetAsync($"/sorted-notes/search?{overMax}"),
            await host.Client.PostAsJsonAsync($"/sorted-notes/list?{overMax}", new[] { new { } }),
            await host.Client.PostAsJsonAsync($"/sorted-notes/search?{overMax}", new[] { new { } })
        };

        foreach (var response in responses)
        {
            await AssertRefused(response, 16);
        }
    }

    // the worst valid request: every list limit at its default maximum in one query, on the test host's own thread
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Every_Limit_At_Its_Maximum_In_One_Request_Answers(bool controllers)
    {
        await using var host = await Host.CreateAsync(controllers);
        var q = string.Join(" ", Enumerable.Range(0, 32).Select(i => $"k{i:00}"));
        var searchObjects = Enumerable.Range(0, 32).Select(_ => new { q }).ToArray();

        var list = await host.Client.PostAsJsonAsync($"/sorted-notes/list?{SortBy(16)}", searchObjects);
        var get = await host.Client.GetAsync($"/sorted-notes?q={Uri.EscapeDataString(q)}&{SortBy(16)}");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Empty((await list.Content.ReadFromJsonAsync<ListResult<SortedNote>>())!.Items);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Theory]
    [InlineData(true, 20)]
    [InlineData(false, 20)]
    [InlineData(true, 2)]
    [InlineData(false, 2)]
    public async Task A_Configured_Limit_Holds_On_Every_Surface(bool controllers, int max)
    {
        await using var host = await Host.CreateAsync(controllers, max);

        foreach (var route in new[] { "/sorted-notes", "/sorted-notes/search" })
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync($"{route}?{SortBy(max)}")).StatusCode);
            await AssertRefused(await host.Client.GetAsync($"{route}?{SortBy(max + 1)}"), max);
        }
        foreach (var route in new[] { "/sorted-notes/list", "/sorted-notes/search" })
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Client.PostAsJsonAsync($"{route}?{SortBy(max)}", new[] { new { } })).StatusCode);
            await AssertRefused(await host.Client.PostAsJsonAsync($"{route}?{SortBy(max + 1)}", new[] { new { } }), max);
        }
    }

    [Theory]
    [InlineData(20)]
    [InlineData(2)]
    public async Task The_Entity_Service_And_The_Mediator_Read_The_Configured_Limit(int max)
    {
        await using var host = await Host.CreateAsync(controllers: false, max);
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<SortedNote, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes>>();
        var sender = scope.ServiceProvider.GetRequiredService<IEntitySender>();
        SortedNoteSortBy[] Values(int count) => Enumerable.Range(0, count).Select(i => (SortedNoteSortBy)(i % Names.Length)).ToArray();
        ListQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote> List(int count) => new([null], SortBy: Values(count));

        Assert.Equal(3, (await service.List([null], Values(max))).Count);
        Assert.Equal(3, (await sender.Send(List(max)))!.Items.Count);
        var fromService = await Assert.ThrowsAnyAsync<EntityInputException>(() => service.List([null], Values(max + 1)));
        var fromSender = await Assert.ThrowsAnyAsync<EntityInputException>(() => sender.Send(List(max + 1)));

        Assert.Equal(max, fromService.Errors[0].Args!["max"]);
        Assert.Equal(max, fromSender.Errors[0].Args!["max"]);
    }

    [Fact]
    public async Task A_Mediator_Search_That_Matches_Nothing_Is_Refused_Too()
    {
        await using var host = await Host.CreateAsync(controllers: false);
        using var scope = host.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<IEntitySender>();
        var overMax = Enumerable.Range(0, 17).Select(i => (SortedNoteSortBy)(i % Names.Length)).ToArray();
        var nothing = new SortedNoteSearchObject { Ids = [999] };

        var atLimit = await sender.Send(new SearchQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote>([nothing], SortBy: overMax[..16]));
        var ex = await Assert.ThrowsAnyAsync<EntityInputException>(() => sender.Send(
            new SearchQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote>([nothing], SortBy: overMax)));

        Assert.Equal(0, atLimit!.Count);
        Assert.Equal("sortBy", ex.Errors[0].Key);
    }

    // the probe answers without the default handler or the query builder, so only the web layer can refuse here
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_Web_Layer_Refuses_Before_The_Request_Is_Sent(bool controllers)
    {
        var probe = new ListHandlerProbe();
        await using var host = await Host.CreateAsync(controllers, probe: probe);

        var allowed = await host.Client.GetAsync($"/sorted-notes?{SortBy(16)}");
        var refused = await host.Client.GetAsync($"/sorted-notes?{SortBy(17)}");
        var refusedPost = await host.Client.PostAsJsonAsync($"/sorted-notes/list?{SortBy(17)}", new[] { new { } });

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        await AssertRefused(refused, 16);
        await AssertRefused(refusedPost, 16);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task The_Entity_Service_And_The_Mediator_Refuse_A_17th_Value_Without_The_Web_Layer()
    {
        await using var host = await Host.CreateAsync(controllers: false);
        using var scope = host.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<SortedNote, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes>>();
        var sender = scope.ServiceProvider.GetRequiredService<IEntitySender>();
        var overMax = Enumerable.Range(0, 17).Select(i => (SortedNoteSortBy)(i % Names.Length)).ToArray();

        var fromService = await Assert.ThrowsAnyAsync<EntityInputException>(() => service.List([null], overMax));
        var fromSender = await Assert.ThrowsAnyAsync<EntityInputException>(() => sender.Send(
            new ListQuery<SortedNote, int, SortedNoteSearchObject, SortedNoteSortBy, SortedNoteIncludes, SortedNote>([null], SortBy: overMax)));

        Assert.Equal("sortBy", fromService.Errors[0].Key);
        Assert.Equal("sortBy", fromSender.Errors[0].Key);
    }
}
