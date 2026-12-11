#if NET10_0_OR_GREATER
using System.ComponentModel.DataAnnotations;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Reactors;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Reactors.Abstractions;

namespace Entities.Testing;

/// <summary>
/// Reactors on the complex shapes EF Core 10 and later map: an optional complex property, a complex property stored as
/// JSON and a complex collection stored as JSON, and, from EF Core 11, complex properties on a TPT hierarchy. The
/// change capture walks EF's metadata for complex members, so these shapes reach it without code of their own. These
/// tests pin that each one arrives with its stored originals, its committed values and its changed paths, for single
/// and batch reactors, tracked and detached updates and deletes.
/// </summary>
[TestFixture]
public class ComplexReactorTests
{
    public class Parcel : IEntityWithSerial
    {
        public int Id { get; set; }
        [MaxLength(64)] public string? Title { get; set; }
        public Dimensions Size { get; set; } = new();
        public Contact? Recipient { get; set; }
        public Customs Customs { get; set; } = new();
        public Stamp Stamp { get; set; }
        public List<Label> Labels { get; set; } = [];
        /// <summary>A primitive collection: a member a snapshot must copy, though it is no complex value.</summary>
        public List<string> Keywords { get; set; } = [];
    }

    /// <summary>A complex value type stored as JSON: built as a copy, so its members are written back as a whole.</summary>
    public struct Stamp
    {
        [MaxLength(8)] public string? Office { get; set; }
        public int Year { get; set; }
    }

    public class Dimensions
    {
        public int Weight { get; set; }
    }

    public class Contact
    {
        [Required, MaxLength(64)] public string Name { get; set; } = null!;
    }

    public class Customs
    {
        [MaxLength(16)] public string? Code { get; set; }
        public decimal Value { get; set; }
        /// <summary>A complex collection inside a complex property stored as JSON.</summary>
        public List<Label> Notes { get; set; } = [];
    }

    public class Label
    {
        [MaxLength(32)] public string? Text { get; set; }
        public List<string> Tags { get; set; } = [];
    }

    /// <summary>A composite key and a complex collection: the stored collections are read with an OR of key equalities.</summary>
    public class Route
    {
        [MaxLength(8)] public string Region { get; set; } = null!;
        public int Number { get; set; }
        [MaxLength(64)] public string? Title { get; set; }
        public List<Label> Labels { get; set; } = [];
    }

    public class RouteReactor(ReactionLog log) : EntityReactorBase<Route>
    {
        public override Task React(IEntityChange<Route> change, CancellationToken token = default)
        {
            log.Changes.Add(change);
            return Task.CompletedTask;
        }
    }

#if NET11_0_OR_GREATER
    public abstract class Shipment : IEntityWithSerial
    {
        public int Id { get; set; }
        [MaxLength(64)] public string? Title { get; set; }
    }

    /// <summary>A TPT type with a complex property alone, which the keyed batch read covers.</summary>
    public class Crate : Shipment
    {
        public Dimensions Size { get; set; } = new();
    }

    /// <summary>A TPT type with a complex collection, read row by row.</summary>
    public class Freight : Shipment
    {
        public Dimensions Pallet { get; set; } = new();
        public List<Label> Labels { get; set; } = [];
    }
#endif

    public class ParcelContext(DbContextOptions<ParcelContext> options) : DbContext(options)
    {
        public DbSet<Parcel> Parcels => Set<Parcel>();
        public DbSet<Route> Routes => Set<Route>();
#if NET11_0_OR_GREATER
        public DbSet<Shipment> Shipments => Set<Shipment>();
#endif

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var parcel = modelBuilder.Entity<Parcel>();
            parcel.ComplexProperty(x => x.Size);
            parcel.ComplexProperty(x => x.Recipient);
            parcel.ComplexProperty(x => x.Customs, b =>
            {
                b.ToJson();
                b.ComplexCollection(x => x.Notes);
            });
            parcel.ComplexProperty(x => x.Stamp, b => b.ToJson());
            parcel.ComplexCollection(x => x.Labels, b => b.ToJson());

            var route = modelBuilder.Entity<Route>();
            route.HasKey(x => new { x.Region, x.Number });
            route.ComplexCollection(x => x.Labels, b => b.ToJson());

#if NET11_0_OR_GREATER
            modelBuilder.Entity<Shipment>().UseTptMappingStrategy();
            modelBuilder.Entity<Crate>().ComplexProperty(x => x.Size);
            var freight = modelBuilder.Entity<Freight>();
            freight.ComplexProperty(x => x.Pallet);
            freight.ComplexCollection(x => x.Labels, b => b.ToJson());
#endif
        }
    }

    public sealed class ReactionLog
    {
        public List<IEntityChange> Changes { get; } = [];
        public List<IReadOnlyList<IEntityChange>> Batches { get; } = [];
        public IEntityChange<T> Single<T>() => Changes.OfType<IEntityChange<T>>().Single();
    }

    private sealed class CommandLog : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];
        public int Selects => Commands.Count(c => c.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase));

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    private SqliteConnection _connection = null!;
    private ServiceProvider _sp = null!;
    private ReactionLog _log = null!;
    private CommandLog _commands = null!;
    private readonly List<string> _compilations = [];
    // EF's own services, query cache included, for this test alone: the shared cache serves the fixtures running in
    // parallel and may evict a query between two saves, which a test counting compilations would take for a new query
    private ServiceProvider _efServices = null!;

    [SetUp]
    public void Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _log = new ReactionLog();
        _commands = new CommandLog();
        _compilations.Clear();
    }

    [TearDown]
    public void TearDown()
    {
        _sp?.Dispose();
        _efServices?.Dispose();
        _connection.Close();
    }

    private void Build(Action<EntityServiceCollection<ParcelContext>> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_log);
        _efServices = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        services.AddDbContext<ParcelContext>(db => db.UseSqlite(_connection).UseInternalServiceProvider(_efServices).AddInterceptors(_commands)
            .LogTo(message => { lock (_compilations) { _compilations.Add(message); } }, [CoreEventId.QueryCompilationStarting]));
        configure(services.UseEntities<ParcelContext>(o => o.UseDefaults()));
        _sp = services.BuildServiceProvider();

        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ParcelContext>().Database.EnsureCreated();
    }

    private static Task Record(IEntityChange change, IServiceProvider services, CancellationToken token)
    {
        services.GetRequiredService<ReactionLog>().Changes.Add(change);
        return Task.CompletedTask;
    }

    private static Task RecordBatch(IReadOnlyList<IEntityChange> changes, IServiceProvider services, CancellationToken token)
    {
        services.GetRequiredService<ReactionLog>().Batches.Add(changes);
        return Task.CompletedTask;
    }

    private static Parcel NewParcel(string title = "Books")
        => new()
        {
            Title = title,
            Size = new Dimensions { Weight = 2 },
            Customs = new Customs { Code = "4901", Value = 25m, Notes = [new Label { Text = "Declared" }] },
            Stamp = new Stamp { Office = "BRU", Year = 2026 },
            Labels = [new Label { Text = "Fragile", Tags = ["glass"] }],
            Keywords = ["books"],
        };

    private async Task<int> SeedParcel(string title = "Books")
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = NewParcel(title);
        db.Parcels.Add(parcel);
        await db.SaveChangesAsync();
        _log.Changes.Clear();
        _log.Batches.Clear();
        _commands.Commands.Clear();
        return parcel.Id;
    }

    private static string?[] Texts(IEnumerable<Label>? labels) => labels?.Select(l => l.Text).ToArray() ?? [];

    // ── a complex collection stored as JSON ─────────────────────────────────────

    [Test]
    public async Task An_Insert_Reacts_With_Its_Complex_Collection()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        await SeedParcel();

        // SeedParcel clears the log: insert again to see the reaction
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Parcels.Add(NewParcel("Toys"));
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Added));
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Fragile" }));
            Assert.That(change.Entity.Customs.Code, Is.EqualTo("4901"));
        });
    }

    [Test]
    public async Task A_Tracked_Change_To_A_Complex_Collection_Reports_The_Stored_Items()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Labels[0].Text = "Very fragile";
        parcel.Labels.Add(new Label { Text = "This side up" });
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Modified));
            Assert.That(Texts(change.Original!.Labels), Is.EqualTo(new[] { "Fragile" }));
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Very fragile", "This side up" }));
            Assert.That(change.HasChanged(x => x.Labels), Is.True);
            Assert.That(change.HasChanged(x => x.Title), Is.False);
            Assert.That(change.HasChanged(x => x.Customs), Is.False);
        });
    }

    [Test]
    public async Task A_Detached_Update_Reports_The_Stored_Complex_Collection()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var incoming = NewParcel();
        incoming.Id = id;
        incoming.Labels = [new Label { Text = "Keep dry" }];
        db.Update(incoming);
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(Texts(change.Original!.Labels), Is.EqualTo(new[] { "Fragile" }), "the stored row, not what the detached entity holds");
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Keep dry" }));
            Assert.That(change.HasChanged(x => x.Labels), Is.True);
            Assert.That(change.HasChanged(x => x.Title), Is.False);
        });
    }

    [Test]
    public async Task A_Stub_Delete_Reports_The_Stored_Complex_Collection()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Remove(new Parcel { Id = id });
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Deleted));
            Assert.That(change.Entity.Title, Is.EqualTo("Books"));
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Fragile" }));
            Assert.That(change.Entity.Customs.Code, Is.EqualTo("4901"));
        });
    }

    // ── a complex property stored as JSON, and an optional one ──────────────────

    [Test]
    public async Task A_Change_To_A_Json_Complex_Property_Is_Reported_As_A_Path()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Customs.Value = 40m;
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Original!.Customs.Value, Is.EqualTo(25m));
            Assert.That(change.Entity.Customs.Value, Is.EqualTo(40m));
            Assert.That(change.HasChanged(x => x.Customs.Value), Is.True);
            Assert.That(change.HasChanged(x => x.Customs.Code), Is.False);
            Assert.That(change.HasChanged(x => x.Customs), Is.True);
            Assert.That(change.HasChanged(x => x.Labels), Is.False);
        });
    }

    [Test]
    public async Task An_Optional_Complex_Property_Set_From_Null_Is_Reported()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Recipient = new Contact { Name = "Ann" };
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Original!.Recipient, Is.Null);
            Assert.That(change.Entity.Recipient?.Name, Is.EqualTo("Ann"));
            Assert.That(change.HasChanged(x => x.Recipient), Is.True);
            Assert.That(change.HasChanged(x => x.Size), Is.False);
        });
    }

    [Test]
    public async Task An_Optional_Complex_Property_Cleared_Is_Reported()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();
        using (var seed = _sp.CreateScope())
        {
            var db = seed.ServiceProvider.GetRequiredService<ParcelContext>();
            (await db.Parcels.SingleAsync(x => x.Id == id)).Recipient = new Contact { Name = "Ann" };
            await db.SaveChangesAsync();
            _log.Changes.Clear();
        }

        using var scope = _sp.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await context.Parcels.SingleAsync(x => x.Id == id);
        parcel.Recipient = null;
        await context.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Original!.Recipient?.Name, Is.EqualTo("Ann"));
            Assert.That(change.Entity.Recipient, Is.Null);
            Assert.That(change.HasChanged(x => x.Recipient), Is.True);
        });
    }

    // ── a collection inside a JSON complex property, a JSON struct, and copies ──

    [Test]
    public async Task An_Insert_Reacts_With_A_Nested_Collection_And_A_Struct()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Parcels.Add(NewParcel("Toys"));
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(Texts(change.Entity.Customs.Notes), Is.EqualTo(new[] { "Declared" }));
            Assert.That(change.Entity.Stamp.Office, Is.EqualTo("BRU"));
            Assert.That(change.Entity.Stamp.Year, Is.EqualTo(2026));
        });
    }

    [Test]
    public async Task A_Tracked_Change_To_A_Nested_Collection_Reports_The_Stored_Items()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Customs.Notes.Add(new Label { Text = "Inspected" });
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(Texts(change.Original!.Customs.Notes), Is.EqualTo(new[] { "Declared" }));
            Assert.That(Texts(change.Entity.Customs.Notes), Is.EqualTo(new[] { "Declared", "Inspected" }));
            Assert.That(change.HasChanged(x => x.Customs.Notes), Is.True);
            Assert.That(change.HasChanged(x => x.Customs.Code), Is.False);
            Assert.That(change.HasChanged(x => x.Labels), Is.False);
        });
    }

    [Test]
    public async Task A_Detached_Update_Reports_The_Stored_Nested_Collection_And_Struct()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var incoming = NewParcel();
        incoming.Id = id;
        incoming.Customs.Notes = [new Label { Text = "Cleared" }];
        incoming.Stamp = new Stamp { Office = "ANR", Year = 2027 };
        db.Update(incoming);
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(Texts(change.Original!.Customs.Notes), Is.EqualTo(new[] { "Declared" }), "the stored row, not what the detached entity holds");
            Assert.That(Texts(change.Entity.Customs.Notes), Is.EqualTo(new[] { "Cleared" }));
            Assert.That(change.Original.Stamp.Office, Is.EqualTo("BRU"));
            Assert.That(change.Original.Stamp.Year, Is.EqualTo(2026));
            Assert.That(change.Entity.Stamp.Office, Is.EqualTo("ANR"));
            Assert.That(change.Entity.Stamp.Year, Is.EqualTo(2027));
            Assert.That(change.HasChanged(x => x.Customs.Notes), Is.True);
            Assert.That(change.HasChanged(x => x.Stamp.Year), Is.True);
            Assert.That(change.HasChanged(x => x.Title), Is.False);
        });
    }

    [Test]
    public async Task A_Tracked_Change_To_A_Struct_Member_Reports_Both_Values()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Stamp = parcel.Stamp with { Year = 2030 };
        await db.SaveChangesAsync();

        var change = _log.Single<Parcel>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Original!.Stamp.Year, Is.EqualTo(2026));
            Assert.That(change.Entity.Stamp.Year, Is.EqualTo(2030));
            Assert.That(change.Entity.Stamp.Office, Is.EqualTo("BRU"));
            Assert.That(change.HasChanged(x => x.Stamp.Year), Is.True);
            Assert.That(change.HasChanged(x => x.Stamp.Office), Is.False);
        });
    }

    [Test]
    public async Task Snapshots_Share_No_Collection_With_Each_Other_Or_The_Tracked_Entity()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var id = await SeedParcel();

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var parcel = await db.Parcels.SingleAsync(x => x.Id == id);
        parcel.Title = "Renamed";
        await db.SaveChangesAsync();
        var unchanged = _log.Single<Parcel>();
        _log.Changes.Clear();

        parcel.Labels.Add(new Label { Text = "Second" });
        await db.SaveChangesAsync();
        var written = _log.Single<Parcel>();

        Assert.Multiple(() =>
        {
            Assert.That(unchanged.Entity.Labels, Is.Not.SameAs(unchanged.Original!.Labels), "a collection the save left alone");
            Assert.That(unchanged.Entity.Customs.Notes, Is.Not.SameAs(unchanged.Original.Customs.Notes));
            Assert.That(written.Entity.Labels, Is.Not.SameAs(parcel.Labels), "a written collection is a copy of the tracked one");
            Assert.That(written.Entity.Labels[0], Is.Not.SameAs(parcel.Labels[0]));
            Assert.That(Texts(written.Entity.Labels), Is.EqualTo(new[] { "Fragile", "Second" }));
            // a member that is no complex value, on the entity and inside an item
            Assert.That(unchanged.Entity.Keywords, Is.EqualTo(new[] { "books" }).And.Not.SameAs(unchanged.Original.Keywords));
            Assert.That(unchanged.Entity.Keywords, Is.Not.SameAs(parcel.Keywords));
            Assert.That(unchanged.Entity.Labels[0].Tags, Is.EqualTo(new[] { "glass" }).And.Not.SameAs(unchanged.Original.Labels[0].Tags));
            Assert.That(written.Entity.Labels[0].Tags, Is.EqualTo(new[] { "glass" }).And.Not.SameAs(parcel.Labels[0].Tags));
        });
    }

    // ── batch reactors ──────────────────────────────────────────────────────────

    [Test]
    public async Task A_Batch_Reactor_Gets_Each_Stored_Row_Of_A_Type_With_A_Complex_Collection()
    {
        Build(s => s.For<Parcel>(e => e.ReactMany(RecordBatch)));
        var ids = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add(await SeedParcel($"Parcel {i}"));
        }

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        foreach (var id in ids)
        {
            var incoming = NewParcel("Renamed");
            incoming.Id = id;
            incoming.Labels = [new Label { Text = $"Label {id}" }];
            db.Update(incoming);
        }
        await db.SaveChangesAsync();

        var changes = _log.Batches.Single().OfType<IEntityChange<Parcel>>().OrderBy(c => c.Entity.Id).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(changes, Has.Length.EqualTo(5));
            Assert.That(changes.Select(c => c.Original!.Title), Is.EqualTo(ids.Select((_, i) => $"Parcel {i}")));
            Assert.That(changes.All(c => Texts(c.Original!.Labels).SequenceEqual(["Fragile"])), Is.True);
            Assert.That(changes.Select(c => Texts(c.Entity.Labels).Single()), Is.EqualTo(ids.Select(id => $"Label {id}")));
            Assert.That(changes.All(c => c.HasChanged(x => x.Title) && c.HasChanged(x => x.Labels) && !c.HasChanged(x => x.Customs)), Is.True);
        });
    }

    // ── the stored collections are read with parameters, not a new query per save ──

    private async Task UpdateParcel(int id, string label)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var incoming = NewParcel();
        incoming.Id = id;
        incoming.Labels = [new Label { Text = label }];
        db.Update(incoming);
        await db.SaveChangesAsync();
    }

    [Test]
    public async Task Saves_With_Other_Keys_Compile_No_New_Query()
    {
        Build(s => s.For<Parcel>(e => e.React(Record)));
        var ids = new[] { await SeedParcel("A"), await SeedParcel("B"), await SeedParcel("C") };

        await UpdateParcel(ids[0], "First");
        _compilations.Clear();
        await UpdateParcel(ids[1], "Second");
        await UpdateParcel(ids[2], "Third");

        Assert.Multiple(() =>
        {
            Assert.That(_compilations, Is.Empty, "the keys are parameters: the first save's query serves the others");
            Assert.That(_log.Changes.OfType<IEntityChange<Parcel>>().Select(c => Texts(c.Original!.Labels).Single()),
                Is.EqualTo(new[] { "Fragile", "Fragile", "Fragile" }));
        });
    }

    private void BuildRoutes() => Build(s => s.AddReactor<RouteReactor>());

    private async Task SeedRoutes(params Route[] routes)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Routes.AddRange(routes);
        await db.SaveChangesAsync();
        _log.Changes.Clear();
        _commands.Commands.Clear();
    }

    private static Route NewRoute(string region, int number) => new() { Region = region, Number = number, Title = $"{region}{number}", Labels = [new Label { Text = $"Stored {region}{number}" }] };

    private async Task UpdateRoutes(params Route[] routes)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        foreach (var route in routes)
        {
            route.Labels = [new Label { Text = $"New {route.Region}{route.Number}" }];
            db.Update(route);
        }
        await db.SaveChangesAsync();
    }

    [Test]
    public async Task A_Composite_Key_Batch_Reports_Each_Stored_Complex_Collection()
    {
        BuildRoutes();
        // the same number in two regions: only the whole key tells the rows apart
        await SeedRoutes(NewRoute("N", 1), NewRoute("S", 1), NewRoute("N", 2), NewRoute("S", 2), NewRoute("E", 1));

        // three entries, padded to a batch of four
        await UpdateRoutes(NewRoute("N", 1), NewRoute("S", 1), NewRoute("S", 2));

        var changes = _log.Changes.OfType<IEntityChange<Route>>().OrderBy(c => c.Entity.Region).ThenBy(c => c.Entity.Number).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(changes.Select(c => Texts(c.Original!.Labels).Single()), Is.EqualTo(new[] { "Stored N1", "Stored S1", "Stored S2" }));
            Assert.That(changes.Select(c => Texts(c.Entity.Labels).Single()), Is.EqualTo(new[] { "New N1", "New S1", "New S2" }));
            Assert.That(changes.All(c => c.HasChanged(x => x.Labels)), Is.True);
        });
    }

    [Test]
    public async Task Composite_Key_Saves_With_Other_Keys_Compile_No_New_Query()
    {
        BuildRoutes();
        await SeedRoutes(NewRoute("N", 1), NewRoute("S", 1), NewRoute("N", 2), NewRoute("S", 2), NewRoute("E", 1), NewRoute("E", 2));

        await UpdateRoutes(NewRoute("N", 1));
        await UpdateRoutes(NewRoute("N", 2), NewRoute("S", 2), NewRoute("E", 2));
        _log.Changes.Clear();
        _compilations.Clear();
        await UpdateRoutes(NewRoute("S", 1));
        await UpdateRoutes(NewRoute("E", 1), NewRoute("N", 1), NewRoute("S", 1));

        Assert.Multiple(() =>
        {
            Assert.That(_compilations, Is.Empty, "a batch of one and a batch padded to four reuse their queries");
            Assert.That(_log.Changes.OfType<IEntityChange<Route>>().Select(c => Texts(c.Original!.Labels).Single()),
                Is.EquivalentTo(new[] { "Stored S1", "Stored E1", "New N1", "New S1" }));
        });
    }

#if NET11_0_OR_GREATER
    // ── complex properties on a TPT hierarchy (EF Core 11) ──────────────────────

    private async Task<int[]> SeedShipments(params Shipment[] shipments)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Shipments.AddRange(shipments);
        await db.SaveChangesAsync();
        _log.Changes.Clear();
        _log.Batches.Clear();
        _commands.Commands.Clear();
        return shipments.Select(s => s.Id).ToArray();
    }

    [Test]
    public async Task A_Tpt_Type_Reports_Its_Complex_Property_And_Collection()
    {
        Build(s => s.For<Freight>(e => e.React(Record)));
        var ids = await SeedShipments(new Freight { Title = "Steel", Pallet = new Dimensions { Weight = 800 }, Labels = [new Label { Text = "Heavy" }] });

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        var freight = await db.Set<Freight>().SingleAsync(x => x.Id == ids[0]);
        freight.Pallet.Weight = 750;
        freight.Labels.Add(new Label { Text = "Forklift only" });
        await db.SaveChangesAsync();

        var change = _log.Single<Freight>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Original!.Pallet.Weight, Is.EqualTo(800));
            Assert.That(change.Entity.Pallet.Weight, Is.EqualTo(750));
            Assert.That(Texts(change.Original.Labels), Is.EqualTo(new[] { "Heavy" }));
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Heavy", "Forklift only" }));
            Assert.That(change.HasChanged(x => x.Pallet.Weight), Is.True);
            Assert.That(change.HasChanged(x => x.Labels), Is.True);
            Assert.That(change.HasChanged(x => x.Title), Is.False);
        });
    }

    [Test]
    public async Task Detached_Updates_Of_A_Tpt_Type_With_A_Complex_Property_Read_Their_Rows_In_One_Query()
    {
        Build(s => s.For<Crate>(e => e.ReactMany(RecordBatch)));
        var ids = await SeedShipments(Enumerable.Range(0, 10)
            .Select(i => (Shipment)new Crate { Title = $"Crate {i}", Size = new Dimensions { Weight = i } }).ToArray());

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        foreach (var id in ids)
        {
            db.Update(new Crate { Id = id, Title = $"Crate {id}", Size = new Dimensions { Weight = 100 } });
        }
        _commands.Commands.Clear();
        await db.SaveChangesAsync();

        var changes = _log.Batches.Single().OfType<IEntityChange<Crate>>().OrderBy(c => c.Entity.Id).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(changes, Has.Length.EqualTo(10));
            Assert.That(changes.Select(c => c.Original!.Size.Weight), Is.EqualTo(Enumerable.Range(0, 10)));
            Assert.That(changes.All(c => c.Entity.Size.Weight == 100 && c.HasChanged(x => x.Size.Weight)), Is.True);
            Assert.That(_commands.Selects, Is.EqualTo(1), "one keyed query reads the stored rows across both TPT tables");
        });
    }

    [Test]
    public async Task A_Stub_Delete_Of_A_Tpt_Type_Reports_Its_Stored_Complex_Values()
    {
        Build(s => s.For<Freight>(e => e.React(Record)));
        var ids = await SeedShipments(new Freight { Title = "Steel", Pallet = new Dimensions { Weight = 800 }, Labels = [new Label { Text = "Heavy" }] });

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ParcelContext>();
        db.Remove(new Freight { Id = ids[0] });
        await db.SaveChangesAsync();

        var change = _log.Single<Freight>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Deleted));
            Assert.That(change.Entity.Title, Is.EqualTo("Steel"));
            Assert.That(change.Entity.Pallet.Weight, Is.EqualTo(800));
            Assert.That(Texts(change.Entity.Labels), Is.EqualTo(new[] { "Heavy" }));
        });
    }
#endif
}
#endif
