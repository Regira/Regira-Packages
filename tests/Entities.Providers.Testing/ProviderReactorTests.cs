using System.Data.Common;
using Entities.Providers.Testing.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Regira.Entities.DependencyInjection.Reactors;
using Regira.Entities.Reactors;
using Regira.Entities.Reactors.Abstractions;

namespace Entities.Providers.Testing;

/// <summary>
/// Reactors against each provider's own transactions and queries. Npgsql hands the same <c>NpgsqlTransaction</c> to
/// every <c>BeginTransaction</c> on a pooled physical connection, so what waits on one transaction must not outlive
/// it: a transaction disposed without committing leaves nothing for the next one on that connection to run. The
/// stored rows of detached updates are read in one keyed query, which each provider translates in its own way. The
/// saves of one transaction reach a batch reactor together, at its commit. The stored complex collections are read in a
/// keyed query of their own, with an IN list for a single key and an OR of key equalities for a composite key.
/// </summary>
[TestFixtureSource(typeof(ProviderFixtureSource))]
[Category("Containers")]
public class ProviderReactorTests(DbProvider provider)
{
    private readonly List<IEntityChange<Widget>> _reacted = [];
    private readonly List<IReadOnlyList<IEntityChange<Widget>>> _batches = [];
    private readonly List<IEntityChange> _stocked = [];
    private ProviderHarness _harness = null!;
    private ServiceProvider _serviceProvider = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _harness = new ProviderHarness(provider);
        await _harness.InitializeAsync();

        _serviceProvider = _harness.BuildServiceProvider(services => services
            .AddReactor<Widget>(_ => new EntityReactor<Widget>((change, _) =>
            {
                lock (_reacted)
                {
                    _reacted.Add(change);
                }
                return Task.CompletedTask;
            }))
            .AddReactor<Widget>(_ => new EntityBatchReactor<Widget>((changes, _) =>
            {
                lock (_batches)
                {
                    _batches.Add(changes);
                }
                return Task.CompletedTask;
            }))
            .AddReactor<Shelf>(_ => new EntityReactor<Shelf>((change, _) => Stock(change)))
            .AddReactor<Bin>(_ => new EntityReactor<Bin>((change, _) => Stock(change))));
        using var scope = _serviceProvider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<WidgetContext>().Database.EnsureCreatedAsync();
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (_serviceProvider is not null)
        {
            await _serviceProvider.DisposeAsync();
        }
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    [SetUp]
    public void SetUp()
    {
        _reacted.Clear();
        _batches.Clear();
        _stocked.Clear();
    }

    private Task Stock(IEntityChange change)
    {
        lock (_stocked)
        {
            _stocked.Add(change);
        }
        return Task.CompletedTask;
    }

    private static string?[] Texts(IEnumerable<ShelfLabel>? labels) => labels?.Select(l => l.Text).ToArray() ?? [];

    [Test]
    public async Task The_Saves_Of_A_Transaction_Are_One_Batch_At_The_Commit()
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var first = new Widget { Title = "First save" };
        db.Widgets.Add(first);
        await db.SaveChangesAsync();
        first.Title = "Second save";
        await db.SaveChangesAsync();
        db.Widgets.Add(new Widget { Title = "Third save" });
        await db.SaveChangesAsync();
        Assert.That(_batches, Is.Empty, "nothing is committed yet");

        await transaction.CommitAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_batches, Has.Count.EqualTo(1));
            Assert.That(_batches[0].Select(c => c.Entity.Title), Is.EqualTo(new[] { "First save", "Second save", "Third save" }));
            Assert.That(_batches[0].Select(c => c.Kind), Is.EqualTo(new[] { EntityChangeKind.Added, EntityChangeKind.Modified, EntityChangeKind.Added }));
        });
    }

    [Test]
    public async Task A_Transaction_Disposed_Without_Commit_Does_Not_React_At_The_Next_Commit_On_Its_Connection()
    {
        DbTransaction abandoned, committed;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            abandoned = transaction.GetDbTransaction();
            db.Widgets.Add(new Widget { Title = "Rolled back" });
            await db.SaveChangesAsync();
        }   // disposed without Commit(): the exception path of a request

        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            committed = transaction.GetDbTransaction();
            db.Widgets.Add(new Widget { Title = "Committed" });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        TestContext.Out.WriteLine($"{provider} handed out the same DbTransaction again: {ReferenceEquals(abandoned, committed)}");
        Assert.That(_reacted.Select(c => c.Entity.Title), Is.EqualTo(new[] { "Committed" }));
    }

    [Test]
    public async Task Detached_Updates_Report_Their_Stored_Rows()
    {
        int[] ids;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            var widgets = new[] { new Widget { Title = "Stored one" }, new Widget { Title = "Stored two" } };
            db.Widgets.AddRange(widgets);
            await db.SaveChangesAsync();
            ids = widgets.Select(x => x.Id).ToArray();
        }
        _reacted.Clear();

        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            foreach (var id in ids)
            {
                db.Widgets.Update(new Widget { Id = id, Title = $"Renamed {id}", Created = DateTime.UtcNow });
            }
            await db.SaveChangesAsync();
        }

        Assert.Multiple(() =>
        {
            Assert.That(_reacted.OrderBy(c => c.Entity.Id).Select(c => c.Original!.Title), Is.EqualTo(new[] { "Stored one", "Stored two" }));
            Assert.That(_reacted.All(c => c.HasChanged(x => x.Title) && !c.HasChanged(x => x.IsArchived)), Is.True);
        });
    }

    [Test]
    public async Task Detached_Updates_Report_Their_Stored_Complex_Collections()
    {
        int[] ids;
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            var shelves = Enumerable.Range(1, 3).Select(i => new Shelf
            {
                Title = $"Shelf {i}",
                Labels = [new ShelfLabel { Text = $"Stored {i}" }],
                Details = new ShelfDetails { Zone = "A", Notes = [new ShelfLabel { Text = $"Note {i}" }] },
            }).ToArray();
            db.Shelves.AddRange(shelves);
            await db.SaveChangesAsync();
            ids = shelves.Select(x => x.Id).ToArray();
        }
        _stocked.Clear();

        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            foreach (var id in ids)
            {
                db.Shelves.Update(new Shelf { Id = id, Title = $"Shelf {id}", Labels = [new ShelfLabel { Text = $"New {id}" }], Details = new ShelfDetails { Zone = "A" } });
            }
            await db.SaveChangesAsync();
        }

        var changes = _stocked.OfType<IEntityChange<Shelf>>().OrderBy(c => c.Entity.Id).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(changes.Select(c => Texts(c.Original!.Labels).Single()), Is.EqualTo(new[] { "Stored 1", "Stored 2", "Stored 3" }));
            Assert.That(changes.Select(c => Texts(c.Entity.Labels).Single()), Is.EqualTo(ids.Select(id => $"New {id}")));
            Assert.That(changes.All(c => c.HasChanged(x => x.Labels)), Is.True);
            Assert.That(changes.Select(c => Texts(c.Original!.Details.Notes).Single()), Is.EqualTo(new[] { "Note 1", "Note 2", "Note 3" }), "a collection inside a JSON complex property");
            Assert.That(changes.All(c => c.Entity.Details.Notes.Count == 0 && c.HasChanged(x => x.Details.Notes) && !c.HasChanged(x => x.Details.Zone)), Is.True);
        });
    }

    [Test]
    public async Task A_Composite_Key_Reports_Its_Stored_Complex_Collections()
    {
        // the same number in two aisles: only the whole key tells the rows apart
        var north = $"N{Guid.NewGuid():N}"[..12];
        var south = $"S{Guid.NewGuid():N}"[..12];
        Bin NewBin(string aisle, int number, string label) => new() { Aisle = aisle, Number = number, Labels = [new ShelfLabel { Text = label }] };
        using (var scope = _serviceProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            db.Bins.AddRange(NewBin(north, 1, "Stored N1"), NewBin(south, 1, "Stored S1"), NewBin(north, 2, "Stored N2"), NewBin(south, 2, "Stored S2"));
            await db.SaveChangesAsync();
        }
        _stocked.Clear();

        using (var scope = _serviceProvider.CreateScope())
        {
            // three updates, padded to a batch of four, and a delete by key alone
            var db = scope.ServiceProvider.GetRequiredService<WidgetContext>();
            db.Bins.Update(NewBin(north, 1, "New N1"));
            db.Bins.Update(NewBin(south, 1, "New S1"));
            db.Bins.Update(NewBin(north, 2, "New N2"));
            db.Bins.Remove(new Bin { Aisle = south, Number = 2 });
            await db.SaveChangesAsync();
        }

        var changes = _stocked.OfType<IEntityChange<Bin>>().ToDictionary(c => $"{(c.Entity.Aisle == north ? "N" : "S")}{c.Entity.Number}");
        Assert.Multiple(() =>
        {
            Assert.That(changes.Keys, Is.EquivalentTo(new[] { "N1", "S1", "N2", "S2" }));
            foreach (var key in new[] { "N1", "S1", "N2" })
            {
                Assert.That(Texts(changes[key].Original!.Labels), Is.EqualTo(new[] { $"Stored {key}" }), key);
                Assert.That(Texts(changes[key].Entity.Labels), Is.EqualTo(new[] { $"New {key}" }), key);
            }
            Assert.That(changes["S2"].Kind, Is.EqualTo(EntityChangeKind.Deleted));
            Assert.That(Texts(changes["S2"].Entity.Labels), Is.EqualTo(new[] { "Stored S2" }), "a stub delete reports the stored collection");
        });
    }
}
