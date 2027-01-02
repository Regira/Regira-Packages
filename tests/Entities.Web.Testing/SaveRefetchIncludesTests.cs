using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Regira.DAL.Paging;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.ServiceBuilders;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Preppers.Abstractions;
using Regira.Entities.Processing.Abstractions;
using Regira.Entities.QueryBuilders.Abstractions;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.DependencyInjection;
using Regira.Entities.Web.Endpoints;
using Regira.Entities.Web.Models;
using Regira.Utilities;

namespace Entities.Web.Testing;

public class RefetchCustomer : IEntity<int>
{
    public int Id { get; set; }
    public string? Title { get; set; }
}
public class RefetchOrderLine : IEntity<int>
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int Quantity { get; set; }
}
public class RefetchOrderEvent : IEntity<int>
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public string? Title { get; set; }
}
/// <summary>Kept in one JSON column: the codes are the data, and a processor fills the names in for display.</summary>
public class RefetchOrigin
{
    public List<int> Codes { get; set; } = [];
    public List<string> Names { get; set; } = [];
}
public class RefetchOrder : IEntity<int>, IArchivable
{
    public int Id { get; set; }
    public string? Title { get; set; }
    /// <summary>Written by a database trigger only.</summary>
    public string? Stamp { get; set; }
    /// <summary>The row scope: a global filter hides a region other than <c>north</c>.</summary>
    public string? Region { get; set; } = "north";
    public RefetchOrigin? Origin { get; set; }
    public bool IsArchived { get; set; }
    public int? CustomerId { get; set; }
    public RefetchCustomer? Customer { get; set; }
    public ICollection<RefetchOrderLine>? Lines { get; set; }
    public ICollection<RefetchOrderEvent>? Events { get; set; }
    /// <summary>Filled by a processor and synced by a prepper, where a test registers them: <c>null</c> is "not sent".</summary>
    [NotMapped]
    public List<int>? EventIds { get; set; }
}
public record RefetchOrderSearchObject : SearchObject;
public enum RefetchOrderSortBy { Default }
[Flags]
public enum RefetchOrderIncludes { Default = 0, Customer = 1, Lines = 2, Events = 4, All = Customer | Lines | Events }

/// <summary>Without the events, a history a form never sends, and without the origin.</summary>
public class RefetchOrderInput
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public string? Region { get; set; } = "north";
    public bool IsArchived { get; set; }
    public int? CustomerId { get; set; }
    public ICollection<RefetchOrderLine>? Lines { get; set; }
    public List<int>? EventIds { get; set; }
}

public class RefetchContext(DbContextOptions<RefetchContext> options) : DbContext(options)
{
    public DbSet<RefetchOrder> Orders => Set<RefetchOrder>();
    public DbSet<RefetchCustomer> Customers => Set<RefetchCustomer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RefetchOrder>().ToTable("Orders", t => t.HasTrigger("StampOrder"));
        modelBuilder.Entity<RefetchOrder>().Property(x => x.Origin).HasConversion(
            origin => JsonSerializer.Serialize(origin, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<RefetchOrigin>(json, JsonSerializerOptions.Default));
        modelBuilder.Entity<RefetchOrder>().HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId);
        modelBuilder.Entity<RefetchOrder>().HasMany(x => x.Events).WithOne().HasForeignKey(x => x.OrderId);
    }
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[ApiController]
[Route("controller/orders")]
public class RefetchOrdersController
    : EntityControllerBase<RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes, RefetchOrder, RefetchOrderInput>;

/// <summary>
/// <c>SetReadBehavior(refetchAfterSave, includes)</c>: the related data the response of a save carries, named per entity.
/// </summary>
public class SaveRefetchIncludesTests
{
    private const string Controller = "controller/orders";
    private const string Mapped = "mapped/refetch-orders";

    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        private void Add(DbCommand command)
        {
            lock (Commands)
            {
                Commands.Add(command.CommandText);
            }
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Add(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Add(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Add(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    /// <summary>Records which reads reach a repository.</summary>
    public class ReadLog
    {
        public int Details { get; set; }
        public int ListsWithIncludes { get; set; }
    }

    private sealed class RecordingRepository(
        IEntityReadService<RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes> readService,
        IEntityWriteService<RefetchOrder, int> writeService, ReadLog log)
        : EntityRepository<RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>(readService, writeService)
    {
        public override Task<RefetchOrder?> Details(int id, ArchivedFilter? archived, CancellationToken token = default)
        {
            log.Details++;
            return base.Details(id, archived, token);
        }
        public override Task<IList<RefetchOrder>> List(IList<RefetchOrderSearchObject?> so, IList<RefetchOrderSortBy> sortBy,
            RefetchOrderIncludes? includes = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        {
            if (includes != null)
            {
                log.ListsWithIncludes++;
            }
            return base.List(so, sortBy, includes, pagingInfo, token);
        }
    }

    private sealed class Host(WebApplication app, SqliteConnection connection, CommandCounter counter, List<RefetchOrderIncludes?> processed, ReadLog log) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public HttpClient Client { get; } = app.GetTestClient();
        public CommandCounter Counter { get; } = counter;
        /// <summary>The flags each run of the processor received.</summary>
        public List<RefetchOrderIncludes?> Processed { get; } = processed;
        public ReadLog Log { get; } = log;

        public static async Task<Host> CreateAsync(
            Action<ComplexEntityIntServiceBuilder<RefetchContext, RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>>? configure = null,
            string surface = Mapped)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();
            var counter = new CommandCounter();
            var processed = new List<RefetchOrderIncludes?>();
            var log = new ReadLog();

            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.ConfigureDefaultJsonOptions();
            // one surface per host: an entity a controller serves is not mapped
            if (surface == Controller)
            {
                builder.Services.AddControllers().AddApplicationPart(typeof(RefetchOrdersController).Assembly);
            }
            builder.Services.AddDbContext<RefetchContext>(db => db
                .UseSqlite(connection, o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(counter));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            builder.Services.AddSingleton(log);
            builder.Services
                // the assembly holds the controllers of other tests, whose entities this host does not register
                .UseEntities<RefetchContext>(o => { o.UseDefaults(); o.ConfigureValidation(v => v.Enabled = false); })
                .For<RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>(e =>
                {
                    e.Endpoints(o => o.UseDtos<RefetchOrder, RefetchOrderInput>());
                    e.Filter((query, _) => query.Where(x => x.Region == "north"));
                    e.Includes((query, includes) =>
                    {
                        if (includes?.HasFlag(RefetchOrderIncludes.Customer) == true) query = query.Include(x => x.Customer);
                        if (includes?.HasFlag(RefetchOrderIncludes.Lines) == true) query = query.Include(x => x.Lines);
                        if (includes?.HasFlag(RefetchOrderIncludes.Events) == true) query = query.Include(x => x.Events);
                        return query;
                    });
                    e.Related(x => x.Lines);
                    e.Process((IList<RefetchOrder> _, RefetchOrderIncludes? includes) =>
                    {
                        processed.Add(includes);
                        return Task.CompletedTask;
                    });
                    configure?.Invoke(e);
                });

            var app = builder.Build();
            if (surface == Controller)
            {
                app.MapControllers();
            }
            else
            {
                app.MapEntityEndpoints(o => o.Prefix = "mapped");
            }

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<RefetchContext>();
                await db.Database.EnsureCreatedAsync();
                await db.Database.ExecuteSqlRawAsync(
                    "CREATE TRIGGER StampOrder AFTER UPDATE OF Title ON Orders BEGIN UPDATE Orders SET Stamp = 'by-trigger' WHERE Id = NEW.Id; END");
                db.Orders.AddRange(NewOrder("live"), NewOrder("archived", archived: true), NewOrder("elsewhere", "south"));
                await db.SaveChangesAsync();
            }

            await app.StartAsync();
            counter.Commands.Clear();
            return new Host(app, connection, counter, processed, log);
        }

        private static RefetchOrder NewOrder(string title, string region = "north", bool archived = false) => new()
        {
            Title = title,
            Region = region,
            Origin = new RefetchOrigin { Codes = [3] },
            IsArchived = archived,
            Customer = new RefetchCustomer { Title = $"customer of {title}" },
            Lines = [new RefetchOrderLine { Quantity = 1 }, new RefetchOrderLine { Quantity = 2 }],
            Events = [new RefetchOrderEvent { Title = "a" }, new RefetchOrderEvent { Title = "b" }]
        };

        public async Task<RefetchOrder> Stored(string title)
        {
            using var scope = App.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<RefetchContext>().Orders.AsNoTracking().IgnoreQueryFilters()
                .Include(x => x.Lines).SingleAsync(x => x.Title == title);
        }

        /// <summary>Sends the save and forgets what the test itself read before it.</summary>
        public async Task<HttpResponseMessage> Send(HttpMethod method, string url, object body)
        {
            Counter.Commands.Clear();
            Processed.Clear();
            return await Client.SendAsync(new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, body.GetType()) });
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.DisposeAsync();
            connection.Close();
        }
    }

    private static async Task<RefetchOrder> Item(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<SaveResult<RefetchOrder>>())!.Item;
    }

    private static RefetchOrderInput Input(RefetchOrder stored, string title) => new()
    {
        Id = stored.Id,
        Title = title,
        Region = stored.Region,
        IsArchived = stored.IsArchived,
        CustomerId = stored.CustomerId,
        Lines = stored.Lines
    };

    private static Task<HttpResponseMessage> Save(Host host, string surface, string verb, RefetchOrder stored) => verb switch
    {
        "POST" => host.Send(HttpMethod.Post, $"/{surface}", new RefetchOrderInput { Title = "saved", CustomerId = stored.CustomerId, Lines = [new RefetchOrderLine { Quantity = 3 }] }),
        "PUT" => host.Send(HttpMethod.Put, $"/{surface}/{stored.Id}", Input(stored, "saved")),
        "PATCH" => host.Send(HttpMethod.Patch, $"/{surface}/{stored.Id}", new { title = "saved" }),
        "SAVE" => host.Send(HttpMethod.Post, $"/{surface}/save", Input(stored, "saved")),
        _ => throw new ArgumentOutOfRangeException(nameof(verb))
    };

    public static IEnumerable<object[]> Saves()
        => from surface in new[] { Controller, Mapped }
           from verb in new[] { "POST", "PUT", "PATCH", "SAVE" }
           select new object[] { surface, verb };

    [Theory]
    [MemberData(nameof(Saves))]
    public async Task Only_The_Named_Includes_Are_In_The_Response(string surface, string verb)
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines), surface);
        var stored = await host.Stored("live");

        var item = await Item(await Save(host, surface, verb, stored));

        Assert.Equal("saved", item.Title);
        Assert.Equal(verb == "POST" ? 1 : 2, item.Lines!.Count);
        Assert.Null(item.Customer);
        Assert.Null(item.Events);
        // once, for the response: the rows the write reads for itself run no processor
        Assert.Equal([RefetchOrderIncludes.Lines], host.Processed);
    }

    /// <summary>Cannot express <c>IsArchived</c>, so a save reads the stored flag first.</summary>
    public class InputWithoutArchived
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public string? Region { get; set; } = "north";
    }

    /// <summary>Changes a stored column for display, which a save must not store.</summary>
    private static void MaskRegion(ComplexEntityIntServiceBuilder<RefetchContext, RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes> e)
        => e.Process((IList<RefetchOrder> items, RefetchOrderIncludes? _) =>
        {
            foreach (var item in items)
            {
                item.Region = "***";
            }
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Patch_Does_Not_Save_What_A_Processor_Changed(string surface)
    {
        await using var host = await Host.CreateAsync(MaskRegion, surface);

        var item = await Item(await Save(host, surface, "PATCH", await host.Stored("live")));

        Assert.Equal("***", item.Region);
        Assert.Equal("north", (await host.Stored("saved")).Region);
    }

    /// <summary>Removes the events whose id is not sent, and none when the ids are left out.</summary>
    private sealed class EventIdsPrepper(RefetchContext db) : EntityPrepperBase<RefetchOrder>
    {
        public override async Task Prepare(RefetchOrder modified, RefetchOrder? original, CancellationToken token = default)
        {
            if (modified.EventIds is { } ids)
            {
                db.RemoveRange(await db.Set<RefetchOrderEvent>().Where(x => x.OrderId == modified.Id && !ids.Contains(x.Id)).ToListAsync(token));
            }
        }
    }

    // the merge base has no value of a processor: nullable and uninitialized, such a member reads as "not sent"
    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Patch_Without_A_Member_A_Processor_Fills_Leaves_Its_Rows_Alone(string surface)
    {
        await using var host = await Host.CreateAsync(e =>
        {
            e.AddPrepper<EventIdsPrepper>();
            e.Process((IList<RefetchOrder> items, RefetchOrderIncludes? _) =>
            {
                foreach (var item in items)
                {
                    item.EventIds = item.Events?.Select(x => x.Id).ToList();
                }
                return Task.CompletedTask;
            });
        }, surface);
        var stored = await host.Stored("live");

        var untouched = await Item(await Save(host, surface, "PATCH", stored));
        var synced = await Item(await host.Send(HttpMethod.Patch, $"/{surface}/{stored.Id}", new { eventIds = untouched.EventIds!.Take(1) }));

        Assert.Equal(2, untouched.EventIds!.Count);
        Assert.Equal(untouched.EventIds.Take(1), synced.EventIds!);
    }

    // no processor runs on the answer, so it shows what is stored
    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Patch_That_Does_Not_Read_Again_Answers_With_The_Stored_Value(string surface)
    {
        await using var host = await Host.CreateAsync(e =>
        {
            MaskRegion(e);
            e.SetReadBehavior(RefetchAfterSave.Never);
        }, surface);

        var item = await Item(await Save(host, surface, "PATCH", await host.Stored("live")));

        Assert.Equal("north", item.Region);
    }

    /// <summary><c>[ServerOwned]</c> restores no JSON column, so an app copies the whole object back from the original.</summary>
    private sealed class OriginPrepper : EntityPrepperBase<RefetchOrder>
    {
        public override Task Prepare(RefetchOrder modified, RefetchOrder? original, CancellationToken token = default)
        {
            modified.Origin = original?.Origin;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(Controller, "PUT")]
    [InlineData(Controller, "PATCH")]
    [InlineData(Mapped, "PUT")]
    [InlineData(Mapped, "PATCH")]
    public async Task A_Save_Does_Not_Store_What_A_Processor_Filled_Inside_A_Json_Column(string surface, string verb)
    {
        await using var host = await Host.CreateAsync(e =>
        {
            e.AddPrepper<OriginPrepper>();
            e.Process((IList<RefetchOrder> items, RefetchOrderIncludes? _) =>
            {
                foreach (var item in items)
                {
                    item.Origin!.Names = item.Origin.Codes.Select(code => $"name of {code}").ToList();
                }
                return Task.CompletedTask;
            });
        }, surface);

        var item = await Item(await Save(host, surface, verb, await host.Stored("live")));

        Assert.Equal(["name of 3"], item.Origin!.Names);
        var stored = (await host.Stored("saved")).Origin!;
        Assert.Equal([3], stored.Codes);
        Assert.Empty(stored.Names);
    }

    [Fact]
    public async Task The_Read_Of_The_Archived_State_Runs_No_Processor()
    {
        await using var host = await Host.CreateAsync(e => e.Endpoints(o => o.UseDtos<RefetchOrder, InputWithoutArchived>()));
        var stored = await host.Stored("archived");

        var item = await Item(await host.Send(HttpMethod.Put, $"/{Mapped}/{stored.Id}", new InputWithoutArchived { Id = stored.Id, Title = "saved" }));

        Assert.True(item.IsArchived);
        Assert.Single(host.Processed);
    }

    // the row a delete answers with is a response like any other: what a processor hides stays hidden
    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Delete_Answers_With_The_Processed_Row_And_Stores_None_Of_It(string surface)
    {
        await using var host = await Host.CreateAsync(MaskRegion, surface);
        var stored = await host.Stored("live");

        var response = await host.Client.DeleteAsync($"/{surface}/{stored.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("***", (await response.Content.ReadFromJsonAsync<DeleteResult<RefetchOrder>>())!.Item.Region);
        var after = await host.Stored("live");
        Assert.True(after.IsArchived);
        Assert.Equal("north", after.Region);
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public async Task Without_Named_Includes_The_Response_Carries_Everything(string surface, string verb)
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always), surface);
        var stored = await host.Stored("live");

        var item = await Item(await Save(host, surface, verb, stored));

        Assert.NotNull(item.Customer);
        Assert.NotNull(item.Lines);
        Assert.NotNull(item.Events);
        Assert.Equal(RefetchOrderIncludes.All, host.Processed[^1]);
    }

    [Theory]
    [MemberData(nameof(Saves))]
    public async Task A_Collection_Left_Out_Saves_Its_Query(string surface, string verb)
    {
        async Task<int> Count(RefetchOrderIncludes? includes)
        {
            await using var host = await Host.CreateAsync(e =>
            {
                if (includes != null)
                {
                    e.SetReadBehavior(RefetchAfterSave.Always, includes.Value);
                }
            }, surface);
            await Item(await Save(host, surface, verb, await host.Stored("live")));
            return host.Counter.Commands.Count;
        }

        var all = await Count(null);

        // the customer joins the order's own row; each collection is a statement of its own
        Assert.Equal(all, await Count(RefetchOrderIncludes.All));
        Assert.Equal(all - 1, await Count(RefetchOrderIncludes.Lines));
        Assert.Equal(all - 2, await Count(0));
    }

    [Fact]
    public async Task No_Flags_Still_Rereads_The_Row()
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always, 0));

        var item = await Item(await Save(host, Mapped, "PUT", await host.Stored("live")));

        Assert.Null(item.Lines); // sent and saved, but not named
        Assert.Equal("by-trigger", item.Stamp);
        Assert.Equal((RefetchOrderIncludes)0, host.Processed[^1]);
    }

    [Fact]
    public async Task An_Archived_Row_Comes_Back_Reread()
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines));

        var item = await Item(await Save(host, Mapped, "PUT", await host.Stored("archived")));

        Assert.True(item.IsArchived);
        Assert.Equal("by-trigger", item.Stamp);
    }

    [Fact]
    public async Task Row_Scope_Holds()
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines));

        var outside = await Save(host, Mapped, "PUT", await host.Stored("elsewhere"));
        Assert.Equal(HttpStatusCode.NotFound, outside.StatusCode);

        // the save moves the row out of scope: the re-read finds nothing, and the response is the saved input
        var stored = await host.Stored("live");
        stored.Region = "south";
        var item = await Item(await Save(host, Mapped, "PUT", stored));
        Assert.Equal("saved", item.Title);
        Assert.Null(item.Stamp);
    }

    [Fact]
    public async Task The_List_Of_A_Repository_Runs_And_Its_Details_Does_Not()
    {
        await using var named = await Host.CreateAsync(e =>
        {
            e.UseEntityService<RecordingRepository>();
            e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines);
        });
        await Item(await Save(named, Mapped, "PUT", await named.Stored("live")));
        Assert.Equal((0, 1), (named.Log.Details, named.Log.ListsWithIncludes));

        await using var unnamed = await Host.CreateAsync(e =>
        {
            e.UseEntityService<RecordingRepository>();
        });
        await Item(await Save(unnamed, Mapped, "PUT", await unnamed.Stored("live")));
        Assert.Equal((1, 0), (unnamed.Log.Details, unnamed.Log.ListsWithIncludes));
    }

    private sealed class RecordingWrapper(IEntityRepository<RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes> repository, ReadLog log)
        : EntityWrappingServiceBase<RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>(repository),
            IEntityService<RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>
    {
        public override Task<IList<RefetchOrder>> List(IList<RefetchOrderSearchObject?> so, IList<RefetchOrderSortBy> sortBy,
            RefetchOrderIncludes? includes = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        {
            log.ListsWithIncludes++;
            return base.List(so, sortBy, includes, pagingInfo, token);
        }
    }

    [Fact]
    public async Task The_List_Of_A_Wrapping_Service_Runs()
    {
        await using var host = await Host.CreateAsync(e =>
        {
            e.UseEntityService<RecordingWrapper>();
            e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines);
        });

        var item = await Item(await Save(host, Mapped, "PUT", await host.Stored("live")));

        Assert.Equal(1, host.Log.ListsWithIncludes);
        Assert.Equal((2, null), (item.Lines!.Count, item.Events));
    }

    private sealed class RecordingReadService(RefetchContext db,
        IQueryBuilder<RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes> queryBuilder,
        IEnumerable<IEntityProcessor<RefetchOrder, RefetchOrderIncludes>> processors, ReadLog log)
        : EntityReadService<RefetchContext, RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>(db, queryBuilder, processors)
    {
        public override Task<IList<RefetchOrder>> List(IList<RefetchOrderSearchObject?> searchObjects, IList<RefetchOrderSortBy> sortBy,
            RefetchOrderIncludes? includes = null, PagingInfo? pagingInfo = null, CancellationToken token = default)
        {
            if (includes != null)
            {
                log.ListsWithIncludes++;
            }
            return base.List(searchObjects, sortBy, includes, pagingInfo, token);
        }
    }

    [Fact]
    public async Task The_List_Of_A_Custom_Read_Service_Runs()
    {
        await using var host = await Host.CreateAsync(e =>
        {
            e.UseReadService<RecordingReadService>();
            e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines);
        });

        var item = await Item(await Save(host, Mapped, "PUT", await host.Stored("live")));

        Assert.Equal(1, host.Log.ListsWithIncludes);
        Assert.Equal((2, null), (item.Lines!.Count, item.Events));
    }

    [Fact]
    public async Task The_Last_Call_Defines_The_Behavior()
    {
        await using var everything = await Host.CreateAsync(e =>
        {
            e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines);
            e.SetReadBehavior(RefetchAfterSave.Always);
        });
        Assert.NotNull((await Item(await Save(everything, Mapped, "PUT", await everything.Stored("live")))).Events);

        await using var named = await Host.CreateAsync(e =>
        {
            e.SetReadBehavior(RefetchAfterSave.Never);
            e.SetReadBehavior(RefetchAfterSave.WhenProcessorsRegistered, RefetchOrderIncludes.Customer);
        });
        var item = await Item(await Save(named, Mapped, "PUT", await named.Stored("live")));
        Assert.NotNull(item.Customer);
        Assert.Null(item.Lines);
    }

    [Fact]
    public async Task Never_Takes_No_Includes()
        => await Assert.ThrowsAsync<ArgumentException>(() => Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Never, RefetchOrderIncludes.Lines)));

    /// <summary>A service on the plain interface answers with <c>Details</c>: a full response rather than a wrong one.</summary>
    [Fact]
    public async Task A_Service_Without_The_Includes_Type_Falls_Back_To_Details()
    {
        await using var host = await Host.CreateAsync(e => e.SetReadBehavior(RefetchAfterSave.Always, RefetchOrderIncludes.Lines));
        var stored = await host.Stored("live");
        using var scope = host.App.Services.CreateScope();
        var inner = scope.ServiceProvider.GetRequiredService<IEntityService<RefetchOrder, int>>();

        var item = await EntitySaveHelper.ResolveSavedItem(scope.ServiceProvider, new PlainService(inner), stored);

        Assert.NotNull(item!.Customer);
        Assert.NotNull(item.Events);
    }

    /// <summary>A <c>WhenProcessorsRegistered</c> entity without a processor answers with the input, includes named or not.</summary>
    [Fact]
    public async Task Without_A_Processor_The_Includes_Do_Not_Count()
    {
        var services = new ServiceCollection();
        services.AddDbContext<RefetchContext>(db => db.UseSqlite("Filename=:memory:"));
        services.UseEntities<RefetchContext>(o => o.UseDefaults())
            .For<RefetchOrder, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>(e =>
                e.SetReadBehavior(RefetchAfterSave.WhenProcessorsRegistered, RefetchOrderIncludes.Lines));
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var input = new RefetchOrder { Id = 1 };

        // the database has no tables: a read would throw
        var item = await EntitySaveHelper.ResolveSavedItem(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<IEntityService<RefetchOrder, int>>(), input);

        Assert.Same(input, item);
    }

    /// <summary>The lookup refuses a row it did not ask for and takes the default key for none, as the one without includes.</summary>
    [Fact]
    public async Task The_Lookup_Answers_The_Row_Asked_For()
    {
        await using var host = await Host.CreateAsync();
        var live = await host.Stored("live");
        var archived = await host.Stored("archived");
        using var scope = host.App.Services.CreateScope();
        var service = scope.ServiceProvider
            .GetRequiredService<IEntityService<RefetchOrder, int, RefetchOrderSearchObject, RefetchOrderSortBy, RefetchOrderIncludes>>();

        Assert.Equal(2, (await service.FetchRow(live.Id, RefetchOrderIncludes.Lines))!.Lines!.Count);
        Assert.Null(await service.FetchRow(0, RefetchOrderIncludes.Lines));
        Assert.Null(await service.FetchRow(archived.Id, RefetchOrderIncludes.Lines));
        Assert.NotNull(await service.FetchRow(archived.Id, RefetchOrderIncludes.Lines, ArchivedFilter.Included));
        // the overload without includes keeps binding on this service
        Assert.Null((await service.FetchRow(archived.Id, ArchivedFilter.Included))!.Lines);
    }

    private sealed class PlainService(IEntityService<RefetchOrder, int> inner) : IEntityService<RefetchOrder, int>
    {
        public Task<RefetchOrder?> Details(int id, CancellationToken token = default) => inner.Details(id, token);
        public Task<RefetchOrder?> Details(int id, ArchivedFilter? archived, CancellationToken token = default) => inner.Details(id, archived, token);
        public Task<IList<RefetchOrder>> List(object? so = null, PagingInfo? pagingInfo = null, CancellationToken token = default) => inner.List(so, pagingInfo, token);
        public Task<long> Count(object? so, CancellationToken token = default) => inner.Count(so, token);
        public Task Add(RefetchOrder item, CancellationToken token = default) => inner.Add(item, token);
        public Task<RefetchOrder?> Modify(RefetchOrder item, CancellationToken token = default) => inner.Modify(item, token);
        public Task Save(RefetchOrder item, CancellationToken token = default) => inner.Save(item, token);
        public Task Remove(RefetchOrder item, CancellationToken token = default) => inner.Remove(item, token);
        public Task<int> SaveChanges(CancellationToken token = default) => inner.SaveChanges(token);
    }
}
