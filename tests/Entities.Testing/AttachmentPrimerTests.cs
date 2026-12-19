using System.Data.Common;
using System.Transactions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Regira.Entities.Attachments.Models;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.ServiceCollections.Models;
using Regira.Entities.EFcore.Attachments;
using Regira.Entities.EFcore.Primers;
using Regira.Entities.EFcore.Reactors;
using Regira.Entities.Reactors.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.IO.Storage;
using Regira.IO.Storage.Abstractions;
using Regira.IO.Storage.FileSystem;

namespace Entities.Testing;

/// <summary>
/// The attachment primer stores the content given to an attachment as the save is primed; a save that fails leaves the
/// file it wrote, which no row names, and a retry of the same instance saves that file. The bytes <c>Details</c> loaded
/// are not new content, so a metadata edit leaves the stored file where it is. A replaced or deleted attachment's file is
/// removed after the commit by <see cref="AttachmentFileReactor{TAttachment, TKey}"/>, once no stored row names it, and
/// by nothing else.
/// </summary>
[TestFixture]
public class AttachmentPrimerTests
{
    public class FileContext(DbContextOptions<FileContext> options) : DbContext(options)
    {
        public DbSet<Attachment> Attachments => Set<Attachment>();
    }

    /// <summary>Hides the attachments named <c>hidden.txt</c>, as a tenant or archive filter hides rows.</summary>
    public class FilteredFileContext(DbContextOptions<FilteredFileContext> options) : DbContext(options)
    {
        public DbSet<Attachment> Attachments => Set<Attachment>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Attachment>().HasQueryFilter(x => x.FileName != "hidden.txt");
    }

    /// <summary>A file system store that records what it saves, and fails the save it is told to.</summary>
    public sealed class RecordingFileService(string root) : IFileService
    {
        private readonly BinaryFileService _inner = new(new FileSystemOptions { RootFolder = root });

        public List<(string Identifier, string? ContentType)> Saves { get; } = [];
        /// <summary>The 1-based number of the save that throws; <c>null</c> = none.</summary>
        public int? FailSave { get; set; }
        /// <summary>A delete of an identifier containing this throws; <c>null</c> = none.</summary>
        public string? FailDelete { get; set; }
        public List<string> Deletes { get; } = [];

        public string Root => _inner.Root;
        public Task<bool> Exists(string identifier) => _inner.Exists(identifier);
        public Task<byte[]?> GetBytes(string identifier) => _inner.GetBytes(identifier);
        public Task<Stream?> GetStream(string identifier) => _inner.GetStream(identifier);
        public Task<IEnumerable<string>> List(FileSearchObject? so = null) => _inner.List(so);
#if NET10_0_OR_GREATER
        public IAsyncEnumerable<string> ListAsync(FileSearchObject? so = null) => _inner.ListAsync(so);
#endif
        public Task Move(string sourceIdentifier, string targetIdentifier) => _inner.Move(sourceIdentifier, targetIdentifier);
        public Task<string> Save(string identifier, byte[] bytes, string? contentType = null)
            => Record(identifier, contentType, () => _inner.Save(identifier, bytes, contentType));
        public Task<string> Save(string identifier, Stream stream, string? contentType = null)
            => Record(identifier, contentType, () => _inner.Save(identifier, stream, contentType));
        public Task Delete(string identifier)
        {
            Deletes.Add(identifier);
            return FailDelete != null && identifier.Contains(FailDelete) ? throw new IOException("The store refused the delete") : _inner.Delete(identifier);
        }
        public string GetAbsoluteUri(string identifier) => _inner.GetAbsoluteUri(identifier);
        public string GetIdentifier(string uri) => _inner.GetIdentifier(uri);
        public string? GetRelativeFolder(string identifier) => _inner.GetRelativeFolder(identifier);

        private Task<string> Record(string identifier, string? contentType, Func<Task<string>> save)
        {
            Saves.Add((identifier, contentType));
            if (Saves.Count == FailSave)
            {
                throw new IOException("The store refused the upload");
            }
            return save();
        }
    }

    private SqliteConnection _connection = null!;
    private ServiceProvider _sp = null!;
    private string _root = null!;
    private RecordingFileService _store = null!;

    [SetUp]
    public void Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _root = Path.Combine(Path.GetTempPath(), $"regira-primer-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _store = new RecordingFileService(_root);
    }

    [TearDown]
    public void TearDown()
    {
        _sp?.Dispose();
        _connection.Close();
        Directory.Delete(_root, true);
    }

    /// <summary>Counts the queries on the connection.</summary>
    private sealed class SelectCounter : DbCommandInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            {
                Count++;
            }
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Answers every save without writing a row, as an interceptor may.</summary>
    private sealed class SuppressingInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(0));
    }

    /// <summary>Once armed, cancels the save at its first statement, after the primers stored its content.</summary>
    private sealed class CancelingInterceptor : DbCommandInterceptor
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (Armed)
            {
                Cancellation.Cancel();
                throw new OperationCanceledException(Cancellation.Token);
            }
            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Once armed, ends the save in its own <c>SavingChanges</c>, before EF's save begins.</summary>
    private sealed class FailingInterceptor : SaveChangesInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
            => Armed ? throw new InvalidOperationException("refused by an interceptor") : ValueTask.FromResult(result);
    }

    private void Build(DbContextWiring? wiring = null, Action<IServiceCollection>? afterwards = null, IInterceptor? interceptor = null,
        Action<DbContextOptionsBuilder>? dbOptions = null)
        => Build<FileContext>(wiring, afterwards, interceptor, dbOptions);

    private void Build<TContext>(DbContextWiring? wiring = null, Action<IServiceCollection>? afterwards = null, IInterceptor? interceptor = null,
        Action<DbContextOptionsBuilder>? dbOptions = null)
        where TContext : DbContext
    {
        var services = new ServiceCollection();
        services.AddDbContext<TContext>(db =>
        {
            db.UseSqlite(_connection);
            if (interceptor != null)
            {
                db.AddInterceptors(interceptor);
            }
            dbOptions?.Invoke(db);
        });
        services.UseEntities<TContext>(o =>
            {
                if (wiring == null)
                {
                    o.UseDefaults();
                }
                else
                {
                    o.WireDbContext(wiring.Value);
                }
            })
            .WithAttachments(_ => _store);
        afterwards?.Invoke(services);
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreated();
    }

    private string[] StoredFiles() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories);

    private async Task<Attachment> AddAttachment(string fileName, string content)
    {
        using var scope = _sp.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
        var attachment = new Attachment { FileName = fileName, Bytes = System.Text.Encoding.UTF8.GetBytes(content) };
        await service.Add(attachment);
        await service.SaveChanges();
        return attachment;
    }

    private Attachment Stored(int id)
    {
        using var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<FileContext>().Attachments.AsNoTracking().Single(x => x.Id == id);
    }

    private Attachment[] StoredRows()
    {
        using var scope = _sp.CreateScope();
        return scope.ServiceProvider.GetRequiredService<FileContext>().Attachments.AsNoTracking().ToArray();
    }

    private string? ReadFile(string? path) => File.Exists(Path.Combine(_root, path!)) ? File.ReadAllText(Path.Combine(_root, path!)) : null;

    // a database that refuses the statement, as a constraint would
    private static Task Refuse(FileContext db, string statement, string? when = null)
    {
        var table = db.Model.FindEntityType(typeof(Attachment))!.GetTableName();
        return db.Database.ExecuteSqlRawAsync(
            $"CREATE TRIGGER refuse_{statement.ToLowerInvariant()} BEFORE {statement} ON \"{table}\" {(when == null ? "" : $"WHEN {when} ")}BEGIN SELECT RAISE(ABORT, 'refused'); END;");
    }

    // --- A failed save leaves the file it wrote ---

    // the second upload fails inside the primer pass, before EF's own save begins: the first one's file stays, unnamed
    [TestCase(true)]
    [TestCase(false)]
    public async Task A_Save_Failing_In_The_Primer_Pass_Leaves_The_File_It_Wrote(bool async)
    {
        Build();
        _store.FailSave = 2;
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        db.Attachments.Add(new Attachment { FileName = "first.txt", Bytes = [1] });
        db.Attachments.Add(new Attachment { FileName = "second.txt", Bytes = [2] });

        if (async)
        {
            await Assert.ThrowsAsync<IOException>(() => db.SaveChangesAsync());
        }
        else
        {
            Assert.Throws<IOException>(() => db.SaveChanges());
        }

        Assert.That(StoredRows(), Is.Empty);
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
    }

    // a save the database refuses leaves the file it wrote, which the attachment keeps naming: a retry saves that file,
    // and the replaced file goes once it commits
    [Test]
    public async Task A_Retried_Save_After_A_Refused_One_Saves_The_File_It_Wrote()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "UPDATE", "NEW.FileName = 'refused.txt'");
        var attachment = db.Attachments.Single(x => x.Id == stored.Id);
        attachment.FileName = "refused.txt";
        attachment.Bytes = "second version"u8.ToArray();

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.That(attachment.Path, Is.Not.EqualTo(stored.Path));
        Assert.That(StoredFiles(), Has.Length.EqualTo(2));
        var saves = _store.Saves.Count;

        attachment.FileName = "report.txt";
        await db.SaveChangesAsync();

        Assert.That(_store.Saves, Has.Count.EqualTo(saves), "the retry writes no file");
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
        Assert.That(ReadFile(Stored(stored.Id).Path), Is.EqualTo("second version"));
    }

    // an insert the database refuses keeps naming the file it wrote: the retry of the same entry saves that file
    [Test]
    public async Task A_Retried_Insert_After_A_Refused_One_Saves_The_File_It_Wrote()
    {
        Build();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "INSERT");
        var attachment = new Attachment { FileName = "report.txt", Bytes = "content"u8.ToArray() };
        db.Attachments.Add(attachment);

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_insert;");
        await db.SaveChangesAsync();

        Assert.That(_store.Saves, Has.Count.EqualTo(1));
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
        Assert.That(ReadFile(Stored(attachment.Id).Path), Is.EqualTo("content"));
    }

    // reloaded after a failed save, the attachment names its stored file again: the new content is stored again
    [Test]
    public async Task A_Reload_After_A_Refused_Save_Stores_The_New_Content_Again()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "UPDATE");
        var attachment = db.Attachments.Single(x => x.Id == stored.Id);
        attachment.FileName = "report-2.txt";
        attachment.Bytes = "second version"u8.ToArray();

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_update;");
        await db.Entry(attachment).ReloadAsync();
        Assert.That(attachment.Path, Is.EqualTo(stored.Path));
        attachment.FileName = "report-2.txt";
        await db.SaveChangesAsync();

        Assert.That(_store.Saves, Has.Count.EqualTo(3));
        Assert.That(ReadFile(Stored(stored.Id).Path), Is.EqualTo("second version"));
        Assert.That(ReadFile(stored.Path), Is.Null);
        Assert.That(StoredFiles(), Has.Length.EqualTo(2), "the refused save's file stays, unnamed");
    }

    [Test]
    public async Task A_Refused_Upload_Leaves_The_File_It_Wrote()
    {
        Build();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "INSERT");
        db.Attachments.Add(new Attachment { FileName = "report.txt", Bytes = [1] });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.That(_store.Saves, Has.Count.EqualTo(1));
        Assert.That(StoredRows(), Is.Empty);
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task A_Concurrency_Conflict_Leaves_Its_New_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        var attachment = db.Attachments.Single(x => x.Id == stored.Id);
        // another writer removes the row: the update affects none
        await db.Attachments.ExecuteDeleteAsync();
        attachment.FileName = "report-2.txt";
        attachment.Bytes = "second version"u8.ToArray();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync());

        Assert.That(_store.Saves, Has.Count.EqualTo(2));
        Assert.That(StoredFiles(), Has.Length.EqualTo(2));
        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
    }

    [Test]
    public async Task A_Canceled_Save_Leaves_The_File_It_Wrote()
    {
        var canceling = new CancelingInterceptor();
        Build(interceptor: canceling);
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        db.Attachments.Add(new Attachment { FileName = "report.txt", Bytes = [1] });
        canceling.Armed = true;

        await Assert.CatchAsync<OperationCanceledException>(() => db.SaveChangesAsync(canceling.Cancellation.Token));

        Assert.That(_store.Saves, Has.Count.EqualTo(1));
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
    }

    // --- A failed save inside a caller's transaction ---

    // EF rolls the failed save back to the savepoint it made: no row of it is committed, and its files stay, unnamed
    [Test]
    public async Task A_Save_Refused_Inside_A_Transaction_Leaves_The_Files_It_Wrote()
    {
        Build();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "INSERT", "NEW.FileName = 'second.txt'");
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Attachments.Add(new Attachment { FileName = "first.txt", Bytes = [1] });
        db.Attachments.Add(new Attachment { FileName = "second.txt", Bytes = [2] });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await transaction.CommitAsync();

        Assert.That(StoredRows(), Is.Empty);
        Assert.That(StoredFiles(), Has.Length.EqualTo(2));
    }

    // without a savepoint the statements before the refused one stand, and the caller may commit them: their files stay
    [Test]
    public async Task A_Save_Refused_Inside_A_Transaction_Without_Savepoints_Keeps_The_Files_Its_Rows_May_Name()
    {
        Build();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FileContext>();
        await Refuse(db, "INSERT", "NEW.FileName = 'second.txt'");
        db.Database.AutoSavepointsEnabled = false;
        await using var transaction = await db.Database.BeginTransactionAsync();
        db.Attachments.Add(new Attachment { FileName = "first.txt", Bytes = [1] });
        db.Attachments.Add(new Attachment { FileName = "second.txt", Bytes = [2] });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        await transaction.CommitAsync();

        var rows = StoredRows();
        Assert.That(rows.Select(x => x.FileName), Is.EqualTo(new[] { "first.txt" }));
        Assert.That(rows.Select(x => File.Exists(Path.Combine(_root, x.Path!))), Is.All.True);
    }

    // --- The bytes Details loaded are not new content ---

    // a copy added with the loaded bytes is a new row: it gets a file of its own
    [Test]
    public async Task A_Copy_Added_With_The_Loaded_Bytes_Gets_A_File_Of_Its_Own()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        int copyId;
        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var copy = (await service.Details(stored.Id))!;
            copy.Id = 0;
            await service.Add(copy);
            await service.SaveChanges();
            copyId = copy.Id;
        }

        Assert.That(Stored(copyId).Path, Is.Not.EqualTo(stored.Path));
        Assert.That(StoredFiles(), Has.Length.EqualTo(2));
    }

    [Test]
    public async Task A_Metadata_Edit_After_Details_Leaves_The_File_Where_It_Is()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");
        var savesBefore = _store.Saves.Count;

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var attachment = (await service.Details(stored.Id))!;
            Assert.That(attachment.Bytes, Is.Not.Null, "Details loads the bytes for this path");
            attachment.FileName = "renamed.txt";
            await service.Modify(attachment);
            await service.SaveChanges();
        }

        var after = Stored(stored.Id);
        Assert.That(_store.Saves, Has.Count.EqualTo(savesBefore));
        Assert.That(after.Path, Is.EqualTo(stored.Path));
        Assert.That(after.FileName, Is.EqualTo("renamed.txt"));
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
    }

    // bytes given in place of the loaded ones are new content, and replace the file
    [Test]
    public async Task New_Bytes_After_Details_Replace_The_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var attachment = (await service.Details(stored.Id))!;
            attachment.Bytes = "second version"u8.ToArray();
            await service.Modify(attachment);
            await service.SaveChanges();
        }

        Assert.That(Stored(stored.Id).Path, Is.Not.EqualTo(stored.Path));
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
        Assert.That(File.ReadAllText(StoredFiles()[0]), Is.EqualTo("second version"));
    }

    // --- New content: its length and its type ---

    [Test]
    public async Task New_Content_From_A_Stream_Sets_The_Length()
    {
        Build();
        var stored = await AddAttachment("report.txt", "short");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var attachment = (await service.Details(stored.Id))!;
            attachment.Stream = new MemoryStream(new byte[500]);
            await service.Modify(attachment);
            await service.SaveChanges();
        }

        Assert.That(Stored(stored.Id).Length, Is.EqualTo(500));
    }

    // new bytes under a new name go under that name's extension, and are stored with its type
    [Test]
    public async Task New_Bytes_Under_A_Name_Of_Another_Type_Take_Its_Extension()
    {
        Build();
        var stored = await AddAttachment("report.txt", "plain");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            attachment.FileName = "report.csv";
            attachment.Bytes = "a,b"u8.ToArray();
            await db.SaveChangesAsync();
        }

        var after = Stored(stored.Id);
        Assert.That(after.Path, Does.EndWith(".csv"));
        Assert.That(after.ContentType, Is.EqualTo("text/csv"));
        Assert.That(_store.Saves[^1].ContentType, Is.EqualTo("text/csv"));
    }

    // --- Who removes the replaced and the deleted file ---

    // the reactor alone removes files: without its wiring, the replaced file stays
    [Test]
    public async Task Without_The_Reactor_Wiring_New_Bytes_Leave_The_Replaced_File()
    {
        Build(DbContextWiring.PrimerInterceptors);
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var attachment = (await service.Details(stored.Id))!;
            attachment.Bytes = "second version"u8.ToArray();
            await service.Modify(attachment);
            await service.SaveChanges();
        }

        Assert.That(StoredFiles(), Has.Length.EqualTo(2));
        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
        Assert.That(ReadFile(Stored(stored.Id).Path), Is.EqualTo("second version"));
    }

    // the reactor wiring is there, but no AttachmentFileReactor runs for the attachment: its file stays
    [Test]
    public async Task A_Deleted_Attachment_Without_An_AttachmentFileReactor_Keeps_Its_File()
    {
        Build(afterwards: services =>
        {
            foreach (var reactor in services.Where(d => d.ServiceType == typeof(IEntityReactor<Attachment>)).ToArray())
            {
                services.Remove(reactor);
            }
        });
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            await service.Remove((await service.Details(stored.Id))!);
            await service.SaveChanges();
        }

        Assert.That(StoredRows(), Is.Empty);
        Assert.That(ReadFile(stored.Path), Is.EqualTo("content"));
    }

    // the startup warning about a context without the reactor wiring names the attachment files, also for the
    // non-generic AttachmentFileReactor the default attachment registers
    [Test]
    public async Task Startup_Validation_Names_The_Attachment_Files_Without_The_Reactor_Wiring()
    {
        var logs = new StartupValidationHarness();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(logs));
        services.AddDbContext<FileContext>(db => db.UseSqlite(_connection));
        services.UseEntities<FileContext>(o => o.WireDbContext(DbContextWiring.PrimerInterceptors).ConfigureValidation(v => v.Enabled = true))
            .WithAttachments(_ => _store);
        _sp = services.BuildServiceProvider();

        await StartupValidationHarness.RunHostedServices(_sp);

        Assert.That(logs.Warnings, Has.Some.Contains("no reactor interceptor").And.Contains("AttachmentFileReactor"));
    }

    [Test]
    public async Task A_Deleted_Attachment_Has_Its_File_Removed_After_The_Commit()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            await service.Remove((await service.Details(stored.Id))!);
            await service.SaveChanges();
        }

        Assert.That(StoredFiles(), Is.Empty);
    }

    // a delete by key alone: the file's path is the stored row's
    [Test]
    public async Task A_Stub_Delete_Removes_The_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            db.Attachments.Remove(new Attachment { Id = stored.Id });
            await db.SaveChangesAsync();
        }

        Assert.That(StoredRows(), Is.Empty);
        Assert.That(StoredFiles(), Is.Empty);
    }

    // the rows of a commit are read together, whatever the number of attachments it deleted
    [Test]
    public async Task Deleted_Attachments_Read_Their_Rows_In_One_Query()
    {
        var selects = new SelectCounter();
        Build(interceptor: selects);
        var kept = await AddAttachment("kept.txt", "kept");
        var ids = new List<int>();
        for (var i = 0; i < 20; i++)
        {
            ids.Add((await AddAttachment($"report-{i}.txt", "content")).Id);
        }

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            db.Attachments.RemoveRange(ids.Select(id => new Attachment { Id = id }));
            selects.Count = 0;
            await db.SaveChangesAsync();
        }

        Assert.Multiple(() =>
        {
            Assert.That(selects.Count, Is.EqualTo(2), "the stored rows of the deletes, then the rows that still name a file");
            Assert.That(StoredFiles(), Has.Length.EqualTo(1));
            Assert.That(ReadFile(Stored(kept.Id).Path), Is.EqualTo("kept"));
        });
    }

    // a path left twice inside one transaction is one file to remove
    [Test]
    public async Task A_File_Left_Behind_Twice_In_One_Transaction_Is_Removed_Once()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            foreach (var path in new[] { "moved/report.txt", stored.Path, "moved/report.txt" })
            {
                attachment.Path = path;
                await db.SaveChangesAsync();
            }
            await transaction.CommitAsync();
        }

        Assert.Multiple(() =>
        {
            Assert.That(Stored(stored.Id).Path, Is.EqualTo("moved/report.txt"));
            Assert.That(_store.Deletes, Has.Count.EqualTo(1));
            Assert.That(StoredFiles(), Is.Empty, "the file the row left twice");
        });
    }

    // a path the row names in another casing can be the same file: it is kept
    [Test]
    public async Task A_Path_Renamed_In_Casing_Alone_Keeps_Its_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            attachment.Path = attachment.Path!.ToUpperInvariant();
            await db.SaveChangesAsync();
        }

        Assert.Multiple(() =>
        {
            Assert.That(Stored(stored.Id).Path, Is.EqualTo(stored.Path!.ToUpperInvariant()).And.Not.EqualTo(stored.Path));
            Assert.That(StoredFiles(), Has.Length.EqualTo(1));
        });
    }

    [Test]
    public async Task A_File_That_Cannot_Be_Removed_Does_Not_Keep_The_Others()
    {
        Build();
        var ids = new[] { (await AddAttachment("first.txt", "1")).Id, (await AddAttachment("locked.txt", "2")).Id, (await AddAttachment("last.txt", "3")).Id };
        _store.FailDelete = "locked";

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            db.Attachments.RemoveRange(ids.Select(id => new Attachment { Id = id }));
            await db.SaveChangesAsync();
        }

        Assert.Multiple(() =>
        {
            Assert.That(StoredRows(), Is.Empty);
            Assert.That(StoredFiles(), Has.Length.EqualTo(1));
            Assert.That(StoredFiles().Select(Path.GetFileName), Has.One.Contains("locked"));
        });
    }

    [Test]
    public async Task A_Refused_Delete_Keeps_The_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "content");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            await Refuse(db, "DELETE");
            db.Attachments.Remove(db.Attachments.Single(x => x.Id == stored.Id));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        Assert.That(ReadFile(Stored(stored.Id).Path), Is.EqualTo("content"));
    }

    // a replace that saves a new attachment for a stored key, holding the uploaded file alone, without reading the row
    [Test]
    public async Task The_Shared_Replace_Leaves_Exactly_One_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var item = new Attachment { Id = stored.Id, FileName = "report.txt", Bytes = "second version"u8.ToArray() };
            await service.Save(item);
            await service.SaveChanges();
        }

        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
        Assert.That(ReadFile(Stored(stored.Id).Path), Is.EqualTo("second version"));
    }

    // --- The reactor removes a file once no stored row names it ---

    // a save an interceptor suppressed wrote no row, yet reaches SavedChanges: the row still names its stored file
    [Test]
    public async Task A_Suppressed_Save_With_The_Reactor_Keeps_The_Stored_File()
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");
        _sp.Dispose();
        Build(interceptor: new SuppressingInterceptor());

        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            var attachment = (await service.Details(stored.Id))!;
            attachment.Bytes = "second version"u8.ToArray();
            await service.Modify(attachment);
            await service.SaveChanges();
        }

        Assert.That(Stored(stored.Id).Path, Is.EqualTo(stored.Path));
        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
    }

    // the stored row is read past query filters: a row a filter hides still names its file
    [Test]
    public async Task A_Rollback_To_A_Savepoint_Keeps_The_File_Of_A_Row_A_Query_Filter_Hides()
    {
        Build<FilteredFileContext>();
        var stored = await AddAttachment("hidden.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FilteredFileContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await transaction.CreateSavepointAsync("before");
            var attachment = db.Attachments.IgnoreQueryFilters().Single(x => x.Id == stored.Id);
            attachment.FileName = "report.txt";
            attachment.Bytes = "second version"u8.ToArray();
            await db.SaveChangesAsync();
            await transaction.RollbackToSavepointAsync("before");
            await transaction.CommitAsync();
        }

        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
    }

    // --- A caller's transaction ---

    // the documented orphan: the row is gone, the file it named stays
    [Test]
    public async Task An_Upload_Inside_A_Transaction_That_Rolls_Back_Keeps_Its_File()
    {
        Build();
        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            db.Attachments.Add(new Attachment { FileName = "report.txt", Bytes = [1] });
            await db.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        Assert.That(StoredRows(), Is.Empty);
        Assert.That(StoredFiles(), Has.Length.EqualTo(1));
    }

    // which saves a rollback to a savepoint undid is unknown: the replaced and the deleted file stay with the row
    [TestCase(false)]
    [TestCase(true)]
    public async Task A_Rollback_To_A_Savepoint_Keeps_The_File_Of_The_Row(bool delete)
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            await using var transaction = await db.Database.BeginTransactionAsync();
            await transaction.CreateSavepointAsync("before");
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            if (delete)
            {
                db.Attachments.Remove(attachment);
            }
            else
            {
                attachment.FileName = "report-2.txt";
                attachment.Bytes = "second version"u8.ToArray();
            }
            await db.SaveChangesAsync();
            await transaction.RollbackToSavepointAsync("before");
            await transaction.CommitAsync();
        }

        Assert.That(Stored(stored.Id).Path, Is.EqualTo(stored.Path));
        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
    }

    // EF's own rollback to the savepoint it made for a failing save undoes that save alone: a caller that catches the
    // failure and commits has the files of its earlier saves removed as usual, and the failed save's file stays, unnamed
    [TestCase(false)]
    [TestCase(true)]
    public async Task A_Failed_Save_Caught_Inside_A_Transaction_Leaves_The_Earlier_Files_To_The_Reactor(bool delete)
    {
        Build();
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            await Refuse(db, "INSERT", "NEW.FileName = 'refused.txt'");
            await using var transaction = await db.Database.BeginTransactionAsync();
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            if (delete)
            {
                db.Attachments.Remove(attachment);
            }
            else
            {
                attachment.FileName = "report-2.txt";
                attachment.Bytes = "second version"u8.ToArray();
            }
            await db.SaveChangesAsync();
            var refused = db.Attachments.Add(new Attachment { FileName = "refused.txt", Bytes = [1] });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            refused.State = EntityState.Detached;
            await transaction.CommitAsync();
        }

        Assert.That(ReadFile(stored.Path), Is.Null);
        Assert.That(StoredFiles(), Has.Length.EqualTo(delete ? 1 : 2));
    }

    // A save that an interceptor after the entity interceptors ends never reaches EF's own save, and raises no hook that
    // says it ended: a rollback to a savepoint after it is still the caller's, and keeps the file of the replace it undid
    [Test]
    public async Task A_Rollback_To_A_Savepoint_After_A_Save_An_Interceptor_Ended_Keeps_The_File_Of_The_Row()
    {
        var failing = new FailingInterceptor();
        Build(afterwards: services => services.ConfigureDbContext<FileContext>(db => db.AddInterceptors(failing)));
        var stored = await AddAttachment("report.txt", "first version");

        using (var scope = _sp.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FileContext>();
            var interceptors = db.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()!.Interceptors!.ToList();
            Assert.That(interceptors.FindIndex(i => i is EntityReactorInterceptor), Is.LessThan(interceptors.IndexOf(failing)));
            await using var transaction = await db.Database.BeginTransactionAsync();
            await transaction.CreateSavepointAsync("before");
            var attachment = db.Attachments.Single(x => x.Id == stored.Id);
            attachment.FileName = "report-2.txt";
            attachment.Bytes = "second version"u8.ToArray();
            await db.SaveChangesAsync();
            attachment.FileName = "report-3.txt";
            failing.Armed = true;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            failing.Armed = false;
            await transaction.RollbackToSavepointAsync("before");
            await transaction.CommitAsync();
        }

        Assert.That(Stored(stored.Id).Path, Is.EqualTo(stored.Path));
        Assert.That(ReadFile(stored.Path), Is.EqualTo("first version"));
    }

    // SQLite cannot enlist, so the delete is written at once: what is pinned is that the reactor runs nothing
    [Test]
    public async Task An_Ambient_Transaction_Disposed_Without_Complete_Removes_No_File()
    {
        Build(dbOptions: db => db.ConfigureWarnings(w => w.Ignore(RelationalEventId.AmbientTransactionWarning)));
        var stored = await AddAttachment("report.txt", "content");

        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
        using (var scope = _sp.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IEntityService<Attachment, int>>();
            await service.Remove((await service.Details(stored.Id))!);
            await service.SaveChanges();
        }

        Assert.That(ReadFile(stored.Path), Is.EqualTo("content"));
    }
}
