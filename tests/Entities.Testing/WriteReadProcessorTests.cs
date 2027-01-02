using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Regira.Entities.Attributes;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.EFcore.Services;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Validators.Abstractions;

namespace Entities.Testing;

/// <summary>A processor is for answers: the rows a write reads for itself reach it as they are stored.</summary>
[TestFixture]
public class WriteReadProcessorTests
{
    private const string Mask = "***";

    public class Account : IEntity<int>, IArchivable
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        [ServerOwned]
        public string? Iban { get; set; }
        public bool IsArchived { get; set; }
    }

    public class AccountContext(DbContextOptions<AccountContext> options) : DbContext(options)
    {
        public DbSet<Account> Accounts => Set<Account>();
    }

    /// <summary>An app's own repository: a write's read still goes through its override.</summary>
    public class AccountRepository(IEntityReadService<Account, int, SearchObject<int>> readService, IEntityWriteService<Account, int> writeService)
        : EntityRepository<Account>(readService, writeService);

    private SqliteConnection _connection = null!;
    private ServiceProvider _services = null!;
    private int _processed;
    private readonly List<string?> _judged = [];

    [SetUp]
    public async Task Setup()
    {
        _processed = 0;
        _judged.Clear();
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        var services = new ServiceCollection();
        services.AddDbContext<AccountContext>(db => db.UseSqlite(_connection));
        services.UseEntities<AccountContext>(o => o.UseDefaults())
            .For<Account>(e =>
            {
                e.HasRepository<AccountRepository>();
                e.Process((items, _) =>
                {
                    _processed++;
                    foreach (var item in items)
                    {
                        item.Iban = Mask;
                    }
                    return Task.CompletedTask;
                });
                e.Validate(ctx =>
                {
                    _judged.Add(ctx.Operation == EntityWriteOperation.Remove ? ctx.Item.Iban : ctx.Original?.Iban);
                    return Task.CompletedTask;
                });
            });
        _services = services.BuildServiceProvider();

        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountContext>();
        await db.Database.EnsureCreatedAsync();
        db.Accounts.Add(new Account { Title = "first", Iban = "BE71" });
        await db.SaveChangesAsync();
    }

    [TearDown]
    public void TearDown()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private async Task<Account> Stored()
    {
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<AccountContext>().Accounts.IgnoreQueryFilters().AsNoTracking().SingleAsync();
    }

    [Test]
    public async Task An_Update_Keeps_The_Stored_Value_A_Processor_Masks()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<Account>>();

        var original = await service.Modify(new Account { Id = 1, Title = "second" });
        await service.SaveChanges();

        var stored = await Stored();
        Assert.Multiple(() =>
        {
            Assert.That(stored.Title, Is.EqualTo("second"));
            Assert.That(stored.Iban, Is.EqualTo("BE71"));
            Assert.That(original!.Iban, Is.EqualTo("BE71"));
            Assert.That(_judged, Is.EqualTo(new[] { "BE71" }));
            Assert.That(_processed, Is.Zero);
        });
    }

    [Test]
    public async Task A_Delete_Rule_Judges_The_Stored_Row()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<Account>>();

        await service.Remove(new Account { Id = 1 });
        await service.SaveChanges();

        var stored = await Stored();
        Assert.Multiple(() =>
        {
            Assert.That(_judged, Is.EqualTo(new[] { "BE71" }));
            Assert.That(stored.IsArchived, Is.True);
            Assert.That(stored.Iban, Is.EqualTo("BE71"));
        });
    }

    [Test]
    public async Task A_Read_After_A_Write_In_The_Same_Scope_Is_Processed()
    {
        using var scope = _services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<Account>>();

        await service.Modify(new Account { Id = 1, Title = "second" });
        await service.SaveChanges();
        var details = await service.Details(1);
        var list = await service.List(new SearchObject());

        Assert.Multiple(() =>
        {
            Assert.That(details!.Iban, Is.EqualTo(Mask));
            Assert.That(list.Single().Iban, Is.EqualTo(Mask));
            Assert.That(_processed, Is.EqualTo(2));
        });
    }
}
