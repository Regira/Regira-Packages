using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Reactors;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Reactors.Abstractions;

namespace Entities.Testing;

/// <summary>
/// The members of a reactor's snapshot are written the way EF materializes an entity: an indexer property (a property
/// bag) through the indexer <c>PropertyValues.ToObject()</c> fills, and a property with a backing field through that
/// field, so a setter's logic, a guard or a member it stamps, does not run on a snapshot.
/// </summary>
[TestFixture]
public class SnapshotMemberReactorTests
{
    /// <summary>An entity with an indexer property: <c>Zone</c> lives in its property bag.</summary>
    public class Courier : IEntityWithSerial
    {
        private readonly Dictionary<string, object?> _values = [];
        public int Id { get; set; }
        [MaxLength(64)] public string? Title { get; set; }
        public object? this[string key]
        {
            get => _values.GetValueOrDefault(key);
            set => _values[key] = value;
        }
    }

    /// <summary>Setters with logic: one counts its assignments, one refuses <c>null</c> though the column allows it.</summary>
    public class Ledger : IEntityWithSerial
    {
        private string? _title;
        private string? _note;
        public int Id { get; set; }
        [MaxLength(64)]
        public string? Title
        {
            get => _title;
            set
            {
                _title = value;
                TitleAssignments++;
            }
        }
        [MaxLength(64)]
        public string? Note
        {
            get => _note;
            set => _note = value ?? throw new ArgumentNullException(nameof(value));
        }
        [NotMapped] public int TitleAssignments { get; private set; }
    }

    public class LedgerContext(DbContextOptions<LedgerContext> options) : DbContext(options)
    {
        public DbSet<Courier> Couriers => Set<Courier>();
        public DbSet<Ledger> Ledgers => Set<Ledger>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Courier>().IndexerProperty<string>("Zone").HasMaxLength(16);
        }
    }

    public sealed class ReactionLog
    {
        public List<IEntityChange> Changes { get; } = [];
        public IEntityChange<T> Single<T>() => Changes.OfType<IEntityChange<T>>().Single();
    }

    private SqliteConnection _connection = null!;
    private ServiceProvider _sp = null!;
    private ReactionLog _log = null!;

    [SetUp]
    public void Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _log = new ReactionLog();
    }

    [TearDown]
    public void TearDown()
    {
        _sp?.Dispose();
        _connection.Close();
    }

    private void Build(Action<EntityServiceCollection<LedgerContext>> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_log);
        services.AddDbContext<LedgerContext>(db => db.UseSqlite(_connection));
        configure(services.UseEntities<LedgerContext>(o => o.UseDefaults()));
        _sp = services.BuildServiceProvider();

        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<LedgerContext>().Database.EnsureCreated();
    }

    private static Task Record(IEntityChange change, IServiceProvider services, CancellationToken token)
    {
        services.GetRequiredService<ReactionLog>().Changes.Add(change);
        return Task.CompletedTask;
    }

    // ── an indexer property ─────────────────────────────────────────────────────

    [Test]
    public async Task An_Insert_With_An_Indexer_Property_Saves_And_Reacts_With_Its_Value()
    {
        Build(s => s.For<Courier>(e => e.React(Record)));

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerContext>();
        var courier = new Courier { Title = "Express" };
        courier["Zone"] = "North";
        db.Couriers.Add(courier);
        await db.SaveChangesAsync();

        var change = _log.Single<Courier>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Added));
            Assert.That(change.Entity["Zone"], Is.EqualTo("North"));
            Assert.That(change.Entity.Title, Is.EqualTo("Express"));
        });
    }

    [Test]
    public async Task A_Change_To_An_Indexer_Property_Reports_Both_Values()
    {
        Build(s => s.For<Courier>(e => e.React(Record)));

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerContext>();
        var courier = new Courier { Title = "Express" };
        courier["Zone"] = "North";
        db.Couriers.Add(courier);
        await db.SaveChangesAsync();
        _log.Changes.Clear();

        courier["Zone"] = "South";
        await db.SaveChangesAsync();

        var change = _log.Single<Courier>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Modified));
            Assert.That(change.Original!["Zone"], Is.EqualTo("North"));
            Assert.That(change.Entity["Zone"], Is.EqualTo("South"));
            Assert.That(change.ChangedProperties, Does.Contain("Zone"));
            Assert.That(change.HasChanged(x => x.Title), Is.False);
        });
    }

    // ── setters with logic ──────────────────────────────────────────────────────

    [Test]
    public async Task An_Insert_Reacts_Without_Running_Setters()
    {
        Build(s => s.For<Ledger>(e => e.React(Record)));

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerContext>();
        // Note stays null: its setter refuses null, its column holds it
        db.Ledgers.Add(new Ledger { Title = "Q1" });
        await db.SaveChangesAsync();

        var change = _log.Single<Ledger>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Added));
            Assert.That(change.Entity.Title, Is.EqualTo("Q1"));
            Assert.That(change.Entity.Note, Is.Null);
            Assert.That(change.Entity.TitleAssignments, Is.Zero, "the snapshot's Title is written to its backing field");
        });
    }

    [Test]
    public async Task A_Detached_Update_Reports_Unchanged_Snapshots_Without_Running_Setters()
    {
        Build(s => s.For<Ledger>(e => e.React(Record)));
        int id;
        using (var seed = _sp.CreateScope())
        {
            var seedDb = seed.ServiceProvider.GetRequiredService<LedgerContext>();
            var ledger = new Ledger { Title = "Q1" };
            seedDb.Ledgers.Add(ledger);
            await seedDb.SaveChangesAsync();
            id = ledger.Id;
            _log.Changes.Clear();
        }

        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LedgerContext>();
        db.Update(new Ledger { Id = id, Title = "Q2" });
        await db.SaveChangesAsync();

        var change = _log.Single<Ledger>();
        Assert.Multiple(() =>
        {
            Assert.That(change.Kind, Is.EqualTo(EntityChangeKind.Modified));
            Assert.That(change.Original!.Title, Is.EqualTo("Q1"));
            Assert.That(change.Entity.Title, Is.EqualTo("Q2"));
            Assert.That(change.Original.Note, Is.Null);
            Assert.That(change.Entity.Note, Is.Null);
            Assert.That(change.Original.TitleAssignments, Is.Zero);
            Assert.That(change.Entity.TitleAssignments, Is.Zero);
            Assert.That(change.ChangedProperties, Is.EquivalentTo(new[] { "Title" }));
        });
    }
}
