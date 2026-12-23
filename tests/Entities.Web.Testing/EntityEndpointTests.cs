using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.EFcore.Extensions;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Handlers;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.DependencyInjection;
using Regira.Entities.Web.Endpoints;
using Regira.Entities.Web.Models;
using Regira.Utilities;

namespace Entities.Web.Testing;

public class Note : IEntity<int>, IArchivable
{
    public int Id { get; set; }
    [MaxLength(20)]
    public string? Title { get; set; }
    public bool IsArchived { get; set; }
}

/// <summary><see cref="Title"/> is a non-nullable string without <c>[Required]</c>, which MVC would require.</summary>
public class InterventionType : IEntity<int>
{
    public int Id { get; set; }
    public string Title { get; set; } = null!;
}

public class Ticket : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public int Priority { get; set; }
}
public record TicketSearchObject : SearchObject
{
    public int? MinPriority { get; set; }
}
public enum TicketSortBy { Title, Priority, PriorityDesc }
[Flags]
public enum TicketIncludes { None = 0, Default = 1 }

/// <summary>Registered without DTOs.</summary>
public class Orphan : IEntity<int>
{
    public int Id { get; set; }
}

public class EndpointContext(DbContextOptions<EndpointContext> options) : DbContext(options)
{
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<InterventionType> InterventionTypes => Set<InterventionType>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<Orphan> Orphans => Set<Orphan>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.SetArchivedQueryFilter();
    }
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[Route("notes")]
public class NotesController : EntityControllerBase<Note>;

/// <summary>
/// What the mapped endpoints do beyond the controllers' routes, which <see cref="CourseEndpointTests"/> and
/// <see cref="CourseAttachmentsEndpointTests"/> mirror: a host without MVC, the query binding, the options on a
/// registration, the DTO rule, the exception filter on an app's own endpoint, the metadata and the startup checks.
/// </summary>
public class EntityEndpointTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    public sealed record Marker;

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public HttpClient Client { get; } = app.GetTestClient();

        /// <param name="disableOrphan">Whether the entity without DTOs is kept off the surface; mapping refuses it otherwise.</param>
        public static async Task<Host> CreateAsync(Action<IServiceCollection>? services = null, Action<WebApplication>? map = null, bool disableOrphan = true)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.ConfigureDefaultJsonOptions();
            builder.Services.AddDbContext<EndpointContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            builder.Services
                .UseEntities<EndpointContext>(o => o.UseDefaults())
                .For<Note>(e => e
                    .Endpoints(o => o.UseDtos<Note, Note>().AllowAnonymous(EntityEndpoint.Details))
                    .Validate(ctx =>
                    {
                        if (ctx.Item.Title == "refused")
                        {
                            ctx.AddError(nameof(Note.Title), "Refused.");
                        }
                    }))
                .For<InterventionType>(e => e.Endpoints(o => o.UseDtos<InterventionType, InterventionType>().Exclude(EntityEndpoint.Delete)))
                .For<Ticket, TicketSearchObject, TicketSortBy, TicketIncludes>(e => e
                    .Endpoints(o => o.UseDtos<Ticket, Ticket>())
                    .Filter((query, so) => so?.MinPriority != null ? query.Where(x => x.Priority >= so.MinPriority) : query)
                    .SortBy((query, sortBy) => sortBy switch
                    {
                        TicketSortBy.Priority => query.OrderBy(x => x.Priority),
                        TicketSortBy.PriorityDesc => query.OrderByDescending(x => x.Priority),
                        _ => query.OrderBy(x => x.Title)
                    }))
                .For<Orphan>(e =>
                {
                    if (disableOrphan)
                    {
                        e.Endpoints(o => o.Disable());
                    }
                });
            services?.Invoke(builder.Services);

            var app = builder.Build();
            if (map != null)
            {
                map(app);
            }
            else
            {
                app.MapEntityEndpoints();
            }

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<EndpointContext>();
                await db.Database.EnsureCreatedAsync();
                db.Notes.AddRange(new Note { Title = "live" }, new Note { Title = "archived", IsArchived = true }, new Note { Title = "third" });
                db.InterventionTypes.Add(new InterventionType { Title = "Repair" });
                db.Tickets.AddRange(new Ticket { Title = "a", Priority = 1 }, new Ticket { Title = "b", Priority = 3 }, new Ticket { Title = "c", Priority = 2 });
                await db.SaveChangesAsync();
            }

            await app.StartAsync();
            return new Host(app, connection);
        }

        public IEnumerable<RouteEndpoint> Endpoints
            => App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

        public RouteEndpoint Endpoint(string method, string pattern)
            => Endpoints.Single(e => e.RoutePattern.RawText?.TrimStart('/') == pattern
                && e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            connection.Close();
        }
    }

    private static async Task<JsonElement> Problem(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Fact]
    public async Task A_Host_Without_Mvc_Serves_The_Routes_Of_The_Controllers()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Client;

        var created = await (await client.PostAsJsonAsync("/notes", new Note { Title = "new" })).Content.ReadFromJsonAsync<SaveResult<Note>>();
        var id = created!.Item.Id;
        var modified = await client.PutAsJsonAsync($"/notes/{id}", new Note { Title = "modified" });
        var patched = await client.PatchAsync($"/notes/{id}", JsonContent.Create(new { title = "patched" }));
        var details = await client.GetFromJsonAsync<DetailsResult<Note>>($"/notes/{id}");
        var search = await client.GetFromJsonAsync<SearchResult<Note>>("/notes/search?pageSize=1");
        var deleted = await client.DeleteAsync($"/notes/{id}");
        var afterDelete = await client.GetAsync($"/notes/{id}");

        Assert.True(created.IsNew);
        Assert.NotNull(created.Duration);
        Assert.Equal(HttpStatusCode.OK, modified.StatusCode);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal("patched", details!.Item.Title);
        Assert.Equal(3, search!.Count);
        Assert.Single(search.Items);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, afterDelete.StatusCode);
        Assert.Null(host.App.Services.GetService<Microsoft.AspNetCore.Mvc.Infrastructure.ProblemDetailsFactory>());
    }

    /// <summary>Deletes the row between the handler's lookup and its write, as a concurrent request would.</summary>
    private sealed class VanishingNotes(IEntityReadService<Note, int, SearchObject<int>> readService, IEntityWriteService<Note, int> writeService, EndpointContext db)
        : EntityRepository<Note>(readService, writeService)
    {
        public override async Task Save(Note item, CancellationToken token = default)
        {
            await db.Notes.IgnoreQueryFilters().Where(x => x.Id == item.Id).ExecuteDeleteAsync(token);
            await base.Save(item, token);
        }
    }
    /// <summary>Saves nothing, as a service that skips an unchanged row does.</summary>
    private sealed class IdleNotes(IEntityReadService<Note, int, SearchObject<int>> readService, IEntityWriteService<Note, int> writeService)
        : EntityRepository<Note>(readService, writeService)
    {
        public override Task Save(Note item, CancellationToken token = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task An_Update_Whose_Row_Is_Deleted_Meanwhile_Is_Not_Found()
    {
        await using var host = await Host.CreateAsync(services => services.AddTransient<IEntityService<Note, int>, VanishingNotes>());
        var ids = (await host.Client.GetFromJsonAsync<ListResult<Note>>("/notes?archived=included"))!.Items.Select(x => x.Id).ToArray();

        var put = await host.Client.PutAsJsonAsync($"/notes/{ids[0]}", new Note { Title = "lost" });
        var patch = await host.Client.PatchAsync($"/notes/{ids[1]}", JsonContent.Create(new { title = "lost" }));
        var save = await host.Client.PostAsJsonAsync("/notes/save", new Note { Id = ids[2], Title = "lost" });

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound], new[] { put.StatusCode, patch.StatusCode, save.StatusCode });
    }

    /// <summary>Saves on its own, so the handler's own save affects no row.</summary>
    private sealed class SelfSavingTickets(IEntityReadService<Ticket, int, TicketSearchObject, TicketSortBy, TicketIncludes> readService,
        IEntityWriteService<Ticket, int> writeService)
        : EntityRepository<Ticket, TicketSearchObject, TicketSortBy, TicketIncludes>(readService, writeService)
    {
        public override async Task Save(Ticket item, CancellationToken token = default)
        {
            await base.Save(item, token);
            await base.SaveChanges(token);
        }
    }
    private sealed class ShownTickets : GlobalFilteredQueryBuilderBase<Ticket>
    {
        public override IQueryable<Ticket> Build(IQueryable<Ticket> query, ISearchObject<int>? so) => query.Where(x => x.Priority >= 0);
    }

    [Fact]
    public async Task An_Update_That_Moves_The_Row_Out_Of_A_Filter_Is_Not_Reported_Lost()
    {
        await using var host = await Host.CreateAsync(services => services
            .AddTransient<IEntityService<Ticket, int>, SelfSavingTickets>()
            .AddTransient<IGlobalFilteredQueryBuilder, ShownTickets>());
        var id = (await host.Client.GetFromJsonAsync<ListResult<Ticket>>("/tickets"))!.Items[0].Id;

        var response = await host.Client.PutAsJsonAsync($"/tickets/{id}", new Ticket { Title = "moved", Priority = -1 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync($"/tickets/{id}")).StatusCode);
    }

    [Fact]
    public async Task An_Update_That_Saves_Nothing_Still_Answers_The_Stored_Row()
    {
        await using var host = await Host.CreateAsync(services => services.AddTransient<IEntityService<Note, int>, IdleNotes>());
        var id = (await host.Client.GetFromJsonAsync<ListResult<Note>>("/notes?archived=only"))!.Items.Single().Id;

        var response = await host.Client.PutAsJsonAsync($"/notes/{id}", new Note { Title = "ignored", IsArchived = true });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<SaveResult<Note>>();
        Assert.Equal(("archived", 0), (result!.Item.Title, result.Affected));
    }

    [Theory]
    [InlineData("", new[] { "live", "third" })]
    [InlineData("?archived=included", new[] { "live", "archived", "third" })]
    [InlineData("?archived=ONLY", new[] { "archived" })]
    public async Task The_Archived_Filter_Binds_On_The_Search_Object(string query, string[] expected)
    {
        await using var host = await Host.CreateAsync();

        var list = await host.Client.GetFromJsonAsync<ListResult<Note>>($"/notes{query}");

        Assert.Equal(expected.Order(), list!.Items.Select(x => x.Title).Order());
    }

    [Fact]
    public async Task Details_Reaches_An_Archived_Row_Only_When_Asked()
    {
        await using var host = await Host.CreateAsync();
        var archivedId = (await host.Client.GetFromJsonAsync<ListResult<Note>>("/notes?archived=only"))!.Items.Single().Id;

        var hidden = await host.Client.GetAsync($"/notes/{archivedId}");
        var shown = await host.Client.GetAsync($"/notes/{archivedId}?archived=Included");

        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
    }

    [Theory]
    [InlineData("?ids={0}&ids={1}")]
    [InlineData("?ids[0]={0}&ids[1]={1}")]
    public async Task A_Collection_Binds_From_Repeated_And_Indexed_Keys(string query)
    {
        await using var host = await Host.CreateAsync();
        var all = (await host.Client.GetFromJsonAsync<ListResult<Note>>("/notes"))!.Items;

        var list = await host.Client.GetFromJsonAsync<ListResult<Note>>("/notes" + string.Format(query, all[0].Id, all[1].Id));
        var excluded = await host.Client.GetFromJsonAsync<ListResult<Note>>($"/notes?exclude={all[0].Id}");

        Assert.Equal(new[] { all[0].Id, all[1].Id }, list!.Items.Select(x => x.Id).Order());
        Assert.DoesNotContain(all[0].Id, excluded!.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task A_Value_That_Does_Not_Convert_Is_A_400_Keyed_By_Its_Name()
    {
        await using var host = await Host.CreateAsync();

        var list = await Problem(await host.Client.GetAsync("/notes?ids=abc"));
        var details = await Problem(await host.Client.GetAsync("/notes/1?archived=sometimes"));
        var includes = await Problem(await host.Client.GetAsync("/tickets?includes=Everything"));

        Assert.True(list.GetProperty("errors").TryGetProperty("Ids", out _));
        Assert.Equal("Ids", list.GetProperty("errorDetails")[0].GetProperty("key").GetString());
        Assert.True(details.GetProperty("errors").TryGetProperty("archived", out _));
        Assert.True(includes.GetProperty("errors").TryGetProperty("includes", out _));
    }

    [Fact]
    public async Task A_Mapped_Write_Checks_Its_Input_Against_Its_DataAnnotations()
    {
        await using var host = await Host.CreateAsync();

        var problem = await Problem(await host.Client.PostAsJsonAsync("/notes", new Note { Title = new string('x', 21) }));

        Assert.True(problem.GetProperty("errors").TryGetProperty("Title", out _));
    }

    [Fact]
    public async Task A_Refused_Write_Answers_400_And_The_Apps_Problem_Customization_Applies_Without_Mvc()
    {
        await using var host = await Host.CreateAsync(services =>
            services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx => ctx.ProblemDetails.Extensions["app"] = "custom"));

        var refused = await Problem(await host.Client.PostAsJsonAsync("/notes", new Note { Title = "refused" }));
        var notFound = await host.Client.GetAsync("/notes/999");

        Assert.Equal("Refused.", refused.GetProperty("errorDetails")[0].GetProperty("message").GetString());
        Assert.Equal("custom", refused.GetProperty("app").GetString());
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Contains("custom", await notFound.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_Complex_Entity_Binds_Its_Search_Object_Sort_And_Includes()
    {
        await using var host = await Host.CreateAsync();

        var sorted = await host.Client.GetFromJsonAsync<ListResult<Ticket>>("/tickets?minPriority=2&sortBy=prioritydesc&includes=Default");
        var search = await host.Client.GetFromJsonAsync<SearchResult<Ticket>>("/tickets/search?sortBy=Priority");
        var bodies = await host.Client.PostAsJsonAsync("/tickets/list?sortBy=Priority", new object[] { new { minPriority = 3 }, new { ids = new[] { 1 } } });

        Assert.Equal(new[] { 3, 2 }, sorted!.Items.Select(x => x.Priority));
        Assert.Equal(new[] { 1, 2, 3 }, search!.Items.Select(x => x.Priority));
        Assert.Equal(3, search.Count);
        Assert.Equal(new[] { 1, 3 }, (await bodies.Content.ReadFromJsonAsync<ListResult<Ticket>>())!.Items.Select(x => x.Priority));
    }

    [Fact]
    public async Task The_Route_Is_The_Kebab_Case_Plural_And_The_Set_Can_Be_Trimmed()
    {
        await using var host = await Host.CreateAsync();

        var list = await host.Client.GetAsync("/intervention-types");
        var delete = await host.Client.DeleteAsync("/intervention-types/1");

        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, delete.StatusCode);
    }

    [Fact]
    public async Task A_Host_Without_Mvc_Requires_A_NonNullable_String_As_Mvc_Would()
    {
        await using var host = await Host.CreateAsync();

        var problem = await Problem(await host.Client.PostAsJsonAsync("/intervention-types", new { }));

        Assert.Equal("Title", problem.GetProperty("errorDetails")[0].GetProperty("key").GetString());
        Assert.Equal("The Title field is required.", problem.GetProperty("errorDetails")[0].GetProperty("message").GetString());
    }

    [Fact]
    public async Task An_Entity_Without_Dtos_Is_Refused_At_Mapping_Unless_Disabled()
    {
        await using (var host = await Host.CreateAsync())
        {
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/orphans")).StatusCode);
        }

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Host.CreateAsync(disableOrphan: false));

        Assert.Contains("Orphan", ex.Message);
        Assert.Contains("UseMapping<TDto, TInputDto>()", ex.Message);
    }

    [Fact]
    public async Task A_Second_Call_Maps_The_Set_Again_Under_Its_Own_Prefix()
    {
        await using var host = await Host.CreateAsync(map: app =>
        {
            app.MapEntityEndpoints();
            app.MapEntityEndpoints(o => o.Prefix = "v2");
        });

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/v2/notes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/v2/tickets")).StatusCode);
    }

    [Fact]
    public async Task An_Apps_Own_Endpoint_Takes_The_Exception_Filter()
    {
        await using var host = await Host.CreateAsync(map: app =>
        {
            app.MapEntityEndpoints();
            app.MapPost("/notes/import", async (IEntitySender sender, Note note)
                    => Results.Ok(await sender.Send(new SaveCommand<Note, int, Note, Note>(note))))
                .AddEndpointFilter<EntityExceptionEndpointFilter>();
        });

        var problem = await Problem(await host.Client.PostAsJsonAsync("/notes/import", new Note { Title = "refused" }));

        Assert.Equal("Title", problem.GetProperty("errorDetails")[0].GetProperty("key").GetString());
    }

    [Fact]
    public async Task Every_Endpoint_Carries_Its_Entity_And_Whether_It_Writes()
    {
        await using var host = await Host.CreateAsync(map: app => app.MapEntityEndpoints(o => o.ConfigureGroup<Note>(g => g.WithMetadata(new Marker()))));

        EntityEndpointMetadata? Metadata(string method, string pattern) => host.Endpoint(method, pattern).Metadata.GetMetadata<EntityEndpointMetadata>();

        Assert.Equal(new EntityEndpointMetadata(typeof(Ticket), EntityEndpoint.List), Metadata("POST", "tickets/list"));
        Assert.False(Metadata("POST", "tickets/list")!.IsWrite);
        Assert.True(Metadata("DELETE", "tickets/{id}")!.IsWrite);
        var noteDetails = host.Endpoint("GET", "notes/{id}");
        Assert.NotNull(noteDetails.Metadata.GetMetadata<IAllowAnonymous>());
        Assert.NotNull(noteDetails.Metadata.GetMetadata<Marker>());
        Assert.All(host.Endpoints.Where(e => e.RoutePattern.RawText!.TrimStart('/').StartsWith("tickets")), e => Assert.Null(e.Metadata.GetMetadata<Marker>()));
    }

    [Fact]
    public async Task The_Startup_Checks_See_The_Mapped_Dtos()
    {
        await using var host = await Host.CreateAsync(
            services => services.AddControllers().AddApplicationPart(typeof(NotesController).Assembly),
            app =>
            {
                app.MapControllers();
                app.MapEntityEndpoints();          // leaves Note to its controller
            });
        var services = host.App.Services;

        var shapes = services.GetServices<IEntityDtoShapeSource>().SelectMany(s => s.GetDtoShapes()).ToList();

        Assert.Contains(shapes, s => s.EntityType == typeof(Ticket) && s.InputDtoType == typeof(Ticket));
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/notes")).StatusCode);
    }

    private sealed class PinnedNotesHandler : IEntityRequestHandler<ListQuery<Note, int, SearchObject, Note>, ListResult<Note>>
    {
        public Task<ListResult<Note>?> Handle(ListQuery<Note, int, SearchObject, Note> request, CancellationToken token = default)
            => Task.FromResult<ListResult<Note>?>(new ListResult<Note> { Items = [new Note { Title = "pinned" }] });
    }

    // a plain For<>() entity's list is one request type on both surfaces, so one handler replaces it on either
    [Fact]
    public async Task One_List_Handler_Answers_For_The_Controller_And_The_Mapped_Endpoint()
    {
        static void Pinned(IServiceCollection services)
            => services.AddTransient<IEntityRequestHandler<ListQuery<Note, int, SearchObject, Note>, ListResult<Note>>, PinnedNotesHandler>();
        await using var controllerHost = await Host.CreateAsync(
            services =>
            {
                services.AddControllers().AddApplicationPart(typeof(NotesController).Assembly);
                Pinned(services);
            },
            app => app.MapControllers());
        await using var mappedHost = await Host.CreateAsync(Pinned);

        foreach (var client in new[] { controllerHost.Client, mappedHost.Client })
        {
            var list = await client.GetFromJsonAsync<ListResult<Note>>("/notes");
            Assert.Equal(["pinned"], list!.Items.Select(x => x.Title));
        }
    }

    private sealed class ExclaimedNoteSaveHandler(IServiceProvider services) : SaveHandler<Note, int, Note, Note>(services)
    {
        public override Task<SaveResult<Note>?> Handle(SaveCommand<Note, int, Note, Note> request, CancellationToken token = default)
        {
            request.Input.Title += "!";
            return base.Handle(request, token);
        }
    }

    // a rule about how a note saves, in its SaveCommand handler alone, holds for PATCH on either surface too
    [Fact]
    public async Task A_Patch_Ends_In_The_Save_Handler_On_Both_Surfaces()
    {
        static void Exclaimed(IServiceCollection services)
            => services.AddTransient<IEntityRequestHandler<SaveCommand<Note, int, Note, Note>, SaveResult<Note>>, ExclaimedNoteSaveHandler>();
        await using var controllerHost = await Host.CreateAsync(
            services =>
            {
                services.AddControllers().AddApplicationPart(typeof(NotesController).Assembly);
                Exclaimed(services);
            },
            app => app.MapControllers());
        await using var mappedHost = await Host.CreateAsync(Exclaimed);

        foreach (var client in new[] { controllerHost.Client, mappedHost.Client })
        {
            var id = (await client.GetFromJsonAsync<ListResult<Note>>("/notes"))!.Items.First().Id;
            var response = await client.PatchAsync($"/notes/{id}", JsonContent.Create(new { title = "patched" }));
            var patched = await response.Content.ReadFromJsonAsync<SaveResult<Note>>();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("patched!", patched!.Item.Title);
        }
    }

    private sealed class LegacyNotesHandler : IEntityRequestHandler<ListQuery<Note, int, SearchObject<int>, Note>, ListResult<Note>>
    {
        public Task<ListResult<Note>?> Handle(ListQuery<Note, int, SearchObject<int>, Note> request, CancellationToken token = default)
            => Task.FromResult<ListResult<Note>?>(new ListResult<Note> { Items = [] });
    }

    // a plain For<Note>() lists with the SearchObject record on both surfaces, so a handler for SearchObject<int> is
    // never reached by them; one for the type list they send is not reported
    [Fact]
    public async Task A_Handler_Override_No_Surface_Reaches_Is_Reported_At_Startup()
    {
        static void Handlers(IServiceCollection services) => services
            .AddTransient<IEntityRequestHandler<ListQuery<Note, int, SearchObject<int>, Note>, ListResult<Note>>, LegacyNotesHandler>()
            .AddTransient<IEntityRequestHandler<ListQuery<Note, int, SearchObject, Note>, ListResult<Note>>, PinnedNotesHandler>();
        await using var controllerHost = await Host.CreateAsync(
            services =>
            {
                services.AddControllers().AddApplicationPart(typeof(NotesController).Assembly);
                Handlers(services);
            },
            app => app.MapControllers());
        await using var mappedHost = await Host.CreateAsync(Handlers);

        foreach (var (host, surface) in new[] { (controllerHost, "NotesController sends"), (mappedHost, "the mapped endpoints send") })
        {
            var services = host.App.Services;
            var context = new EntityValidationContext(services, services.GetRequiredService<IServiceCollection>(), services.GetRequiredService<EntityRegistrationLog>());
            var warnings = services.GetServices<IEntityRegistrationValidator>()
                .SelectMany(v => v.Validate(context))
                .Where(i => i.Message.Contains(" answers "))
                .ToList();

            var warning = Assert.Single(warnings);
            Assert.Equal(EntityValidationSeverity.Warning, warning.Severity);
            Assert.StartsWith("LegacyNotesHandler answers ListQuery<Note, Int32, SearchObject<Int32>, Note>", warning.Message);
            Assert.Contains($"{surface} ListQuery<Note, Int32, SearchObject, Note>", warning.Message);
        }
    }
}

/// <summary>
/// The write-authorization recipe for the mapped endpoints (entities.patterns → Role-gated write authorization filter):
/// a policy on the mapped group whose handler reads <see cref="EntityEndpointMetadata"/>, and fails closed.
/// </summary>
public class EntityEndpointAuthorizationTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    /// <summary>Signs a caller in with the roles its X-Roles header names; no header, no identity.</summary>
    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Roles", out var roles))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var claims = roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(r => new Claim(ClaimTypes.Role, r))
                .Append(new Claim(ClaimTypes.Name, "user"));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    public sealed class EntityWriteRequirement : IAuthorizationRequirement;

    // the recipe's handler, with IsInRole where an app reads its roles through FindRoles()
    public sealed class EntityWriteAuthorizationHandler : AuthorizationHandler<EntityWriteRequirement>
    {
        private static readonly Dictionary<Type, string[]> WriteRoles = new()
        {
            [typeof(Note)] = ["Editor"],
        };

        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, EntityWriteRequirement requirement)
        {
            var http = context.Resource as HttpContext;
            var metadata = http?.GetEndpoint()?.Metadata.GetMetadata<EntityEndpointMetadata>();
            var isWrite = metadata?.IsWrite ?? !HttpMethods.IsGet(http?.Request.Method ?? string.Empty);
            if (!isWrite
                || metadata != null && WriteRoles.TryGetValue(metadata.EntityType, out var roles) && (roles.Length == 0 || roles.Any(context.User.IsInRole)))
            {
                context.Succeed(requirement);
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Writes_Need_The_Entitys_Role_Before_Any_Binding_And_An_Unlisted_Entity_Is_Refused()
    {
        using var connection = new SqliteConnection("Filename=:memory:");
        connection.Open();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<EndpointContext>(db => db.UseSqlite(connection));
        builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
        builder.Services.AddAuthentication("Header").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("Header", null);
        builder.Services.AddAuthorization(o => o.AddPolicy("EntityWrites", p => p.RequireAuthenticatedUser().AddRequirements(new EntityWriteRequirement())));
        builder.Services.AddSingleton<IAuthorizationHandler, EntityWriteAuthorizationHandler>();
        builder.Services.UseEntities<EndpointContext>(o => o.UseDefaults())
            .For<Note>(e => e.Endpoints(o => o.UseDtos<Note, Note>().AllowAnonymous(EntityEndpoint.Details)))
            .For<Ticket, TicketSearchObject, TicketSortBy, TicketIncludes>(e => e.Endpoints(o => o.UseDtos<Ticket, Ticket>()))
            .For<InterventionType>(e => e.Endpoints(o => o.Disable()))
            .For<Orphan>(e => e.Endpoints(o => o.Disable()));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        var group = app.MapEntityEndpoints().RequireAuthorization("EntityWrites");
        group.MapPost("notes/{id}/approve", () => Results.Ok());     // the app's own write on the group, without entity metadata
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EndpointContext>();
            await db.Database.EnsureCreatedAsync();
            db.Notes.Add(new Note { Title = "live" });
            await db.SaveChangesAsync();
        }
        await app.StartAsync();
        using var client = app.GetTestClient();

        Task<HttpResponseMessage> Send(HttpMethod method, string url, string? roles, HttpContent? content = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = content };
            if (roles != null)
            {
                request.Headers.Add("X-Roles", roles);
            }
            return client.SendAsync(request);
        }
        var malformed = new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json");

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Get, "/notes", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/notes/1", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/notes", "Reader")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/tickets/search", "Reader", JsonContent.Create(Array.Empty<object>()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/notes", "Reader", malformed)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/notes", "Editor", JsonContent.Create(new Note { Title = "new" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/tickets", "Editor", JsonContent.Create(new Ticket { Title = "t" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/notes/1/approve", "Editor")).StatusCode);
    }
}

/// <summary>On the test API in endpoint mode, what stays on its controllers and what stays off the surface.</summary>
public class EntityEndpointCoexistenceTests(Infrastructure.ContosoEndpointsApiFactory factory) : IClassFixture<Infrastructure.ContosoEndpointsApiFactory>
{
    [Fact]
    public async Task A_Controllers_Entity_Stays_On_The_Controller_And_A_Disabled_One_Is_Not_Mapped()
    {
        using var db = factory.CreateDbContext();
        await db.Database.EnsureCreatedAsync();
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/departments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/enrollments")).StatusCode);
    }
}
