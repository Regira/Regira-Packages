# Regira Entities — Feature Patterns

Per-feature recipes, loaded on demand. The always-loaded spine ([`entities.instructions.md`](./entities.instructions.md)) keeps only a one-line trigger per pattern; the detail lives here. Core modeling patterns (Master-Detail, Many-to-Many) and the relationship decision table stay in the spine.

## Bulk insert / update (batching through `IEntityService`)

The write service exposes single-item `Add`, `Modify`, `Save`, and `Remove` plus a single `SaveChanges()` (`IEntityWriteService<TEntity, TKey>`). Those per-item calls only **track** the change — no INSERT or UPDATE is issued until `SaveChanges()`. To insert or update many rows, loop the per-item calls and flush **once**:

<!-- no-compile -->
```csharp
// Resolve the always-registered IEntityService<TEntity, TKey> outside a controller (see §Step 13).
var service = scope.ServiceProvider.GetRequiredService<IEntityService<Product, int>>();

foreach (var product in products)
    await service.Add(product);   // tracks only — no DB round-trip yet

await service.SaveChanges();      // one round-trip flushes the whole batch
```

> ⚠️ **Writes batch; preppers and validators do not.** `Add()` issues no round-trip while nothing is registered against the entity — a prepper or validator that queries the `DbContext` (an existence check, a price lookup, a per-row `FindAsync`) runs **inside the loop**, once per item. A 500-row seed wave against an entity with a two-query prepper issues ~1,000 round-trips before the single flush, and nothing in the code shape shows it. Read the lookup once, before the loop: §Read a validator's lookups once per batch.

Two timing facts drive how you order a bulk run:

- **Auto-increment `Id` is populated at `SaveChanges()`, not at `Add()`.** For `IEntityWithSerial` entities `product.Id` is `0` until the batch is saved. When a later step needs a parent's generated `Id` — whether as a foreign key (`child.ParentId = parent.Id`) **or as a dictionary/lookup key** (`map[parent.Id] = …`) — save the parents first, then read their `Id`s. Keying a lookup on `parent.Id` *inside* the insert loop collapses every not-yet-saved row onto `0`.
- **The change tracker is cleared after every `SaveChanges()`.** Entities saved in an earlier flush are detached; mutating one and calling `SaveChanges()` again persists nothing. Split very large runs into waves, and re-attach anything you touch in a later wave with `await service.Modify(entity)` before saving again.
- **Pre-set `Created`/`LastModified` survive — no SQL back-dating needed.** `HasCreatedDbPrimer` stamps `Created` only when it is `DateTime.MinValue`, and `HasLastModifiedDbPrimer` stamps only on update. Assign historical dates before the first `SaveChanges()` to seed realistic timelines.

### Read a validator's lookups once per batch

The caller cannot move a validator's query out of the loop: it runs inside `Add` / `Modify`. Put the lookup in a **scoped**
service that both use. The caller loads it before the loop, the validator asks it, and the rule stays in the validator.
The same works for a prepper.

<!-- no-compile -->
```csharp
public class CustomerLookup(AppDbContext db)
{
    private readonly HashSet<int> _known = [];

    // the batch calls this before its loop: one query per 500 ids
    public async Task Load(IEnumerable<int> ids, CancellationToken token = default)
    {
        foreach (var chunk in ids.Distinct().Chunk(500))
        {
            var keys = chunk.ToList();
            _known.UnionWith(await db.Customers.Where(c => keys.Contains(c.Id)).Select(c => c.Id).ToListAsync(token));
        }
    }

    // a single save loads nothing and queries as before; so does an id the load did not find
    public async Task<bool> Exists(int id, CancellationToken token = default)
        => _known.Contains(id) || await db.Customers.AnyAsync(c => c.Id == id, token);
}

public class OrderCustomerValidator(CustomerLookup customers) : EntityValidatorBase<Order>
{
    public override async Task Validate(IEntityValidatorContext<Order> ctx, CancellationToken token = default)
    {
        if (ctx.Operation != EntityWriteOperation.Remove && !await customers.Exists(ctx.Item.CustomerId, token))
            ctx.AddError(nameof(Order.CustomerId), $"Customer {ctx.Item.CustomerId} does not exist.");
    }
}

// registration
services.AddScoped<CustomerLookup>();
e.AddValidator<OrderCustomerValidator>();   // in For<Order>()

// the import: both services from the same scope
var customers = scope.ServiceProvider.GetRequiredService<CustomerLookup>();
var service = scope.ServiceProvider.GetRequiredService<IEntityService<Order, int>>();

await customers.Load(orders.Select(x => x.CustomerId));
foreach (var order in orders)
    await service.Add(order);
await service.SaveChanges();
```

- **Scoped, never singleton**: what one import loaded must not answer another request.
- **The answers are as old as the load.** Load right before the loop, and keep the foreign key or unique index that
  refuses what changed in between.
- **A "not taken yet" rule** (a unique code) passes when the value is *absent* from the loaded set, so load every value the
  batch could collide with, and add each value the batch queues, or two rows of one batch both pass. A value queued by
  `Add` counts as taken whatever its id: every new row still has id 0, so "another id has this value" compares 0 with 0
  and lets the second row through.

### Multi-wave seeding

Applies the first fact directly: save parents, then assign their generated `Id`s to children.

<!-- no-compile -->
```csharp
// Wave 1 — parents
foreach (var c in rootCategories) await categories.Add(c);
await categories.SaveChanges();                 // Ids now populated; tracker cleared

// Wave 2 — children referencing wave-1 Ids
foreach (var (parent, child) in childPairs) child.ParentId = parent.Id;
foreach (var child in childCategories) await categories.Add(child);
await categories.SaveChanges();
```

### Seeding owned / join rows (m2m, hierarchy joins)

A collection managed by `e.Related()` is *owned* and has **no** `IEntityService<T>` of its own (see the relationship decision table), so it can't go through the service loop above. Two ways in:

- **Through the parent's navigation** — set the owned collection before adding the parent; the parent's `Related()` prepper persists the join rows on `SaveChanges()`:
  <!-- no-compile -->
  ```csharp
  product.Categories = [new() { CategoryId = cat1.Id }, new() { CategoryId = cat2.Id }];   // ProductCategory join rows
  await products.Add(product);
  await products.SaveChanges();
  ```
- **Straight on the DbContext** — for a join no entity registers through `Related()`, add the rows on the context (a `RelatedCategory` whose Category registers `Related(x => x.ParentEntities)` goes through the parent instead):
  <!-- no-compile -->
  ```csharp
  // a RelatedCategory here only when Category registers no Related() for it
  db.RelatedCategories.Add(new RelatedCategory { ParentId = a.Id, ChildId = b.Id });
  await db.SaveChangesAsync();
  ```

Prefer the parent-navigation form when the join hangs off an entity you're already saving; reach for the DbContext only for joins with no owning write path.

> **You own de-duplication on the DbContext path.** Nothing dedupes rows you `Add` directly — if the join has a unique index (e.g. `(ParentId, ChildId)`), a repeated edge throws `UNIQUE constraint failed` on `SaveChanges()`. `Distinct()` your edge list (or skip pairs already present) before adding.

### Creating attachments in code

Resolve the per-owner **link** service registered by `HasAttachments` — `IEntityService<TEntityAttachment, int>` — and add a link that carries a **nested `Attachment`** with the bytes. The attachment write pipeline (bytes→file conversion + storage-key `Identifier` generation) runs on `SaveChanges()`, writing the file, filling `Path`/`Length`, and assigning `AttachmentId`:

<!-- no-compile -->
```csharp
// IEntityService<ProductAttachment, int> — registered by HasAttachments.
// Not IAttachmentService<…>: that interface is for the shared Attachment base only, and a link
// entity is an IEntityAttachment (not an IAttachment), so the typed overload can't bind to it.
var links = scope.ServiceProvider.GetRequiredService<IEntityService<ProductAttachment, int>>();

foreach (var product in products)
    await links.Add(new ProductAttachment
    {
        ObjectId = product.Id,
        Attachment = new Attachment { FileName = "spec.pdf", Bytes = bytes }
        // (set Attachment.Identifier to pick the storage key; otherwise it is derived from FileName)
    });

await links.SaveChanges();   // one flush; pipeline writes files, fills Path/Length, assigns AttachmentId
```

- A new link takes its file either as a nested `Attachment` (`FileName` + `Bytes`) or as `NewFileName` + `NewBytes`, through the link service or inside the owner's `Attachments` — on an owner created with it, or updated with it added. An owner update syncs that collection whole, so a link it leaves out is deleted: for an owner that already has files, add through the link service.
- On a kept link, `NewFileName` renames and `NewBytes` replaces its file. The content type follows the file name: `NewContentType` is obsolete, ignored and removed in v7.

## In-code recipes (how_to)

Task-oriented answers for the in-code jobs that don't map onto a single type — the source of the MCP
`how_to` tool (a few recipes live in other guides, under their own heading). Each recipe below carries a `<!-- how_to: key=… aliases=… -->` marker; the knowledge-base
builder parses these markers and the body under them (up to the next heading) into the `how_to` tool's
recipe set, so the tool and this guide never drift. To add or edit a recipe, edit the body here.

### Create an attachment in code (seeding / import)
<!-- how_to: key=create-attachment aliases=attachment,attachments,attach,file,files,upload,bytes,create,add -->
Resolve the **per-owner link** service registered by `HasAttachments` —
`IEntityService<TEntityAttachment, int>` — and add a link carrying a **nested `Attachment`**
with the bytes. The attachment write pipeline runs on `SaveChanges()`: it writes the file,
fills `Path`/`Length`, and assigns `AttachmentId`.

<!-- no-compile -->
```csharp
// Registered by HasAttachments. NOT IAttachmentService<…>: that interface is for the shared
// Attachment base only, and a link entity is an IEntityAttachment (not an IAttachment).
var links = sp.GetRequiredService<IEntityService<ProductAttachment, int>>();

await links.Add(new ProductAttachment
{
    ObjectId = product.Id,
    Attachment = new Attachment { FileName = "spec.pdf", Bytes = bytes }
});
await links.SaveChanges(); // pipeline writes the file, fills Path/Length, assigns AttachmentId
```

- `NewFileName` + `NewBytes` in place of the nested `Attachment` work too, and so does saving the
  link inside the owner's `Attachments` — but an owner update syncs that collection whole, so a
  link it leaves out is deleted.
- On a kept link, `NewFileName` renames and `NewBytes` replaces its file. The content type follows
  the file name (`NewContentType` is ignored).

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "Bulk insert / update")`
and `get_package(id: "Regira.Entities", section: "examples", heading: "Attachments")`.

### Transform uploaded files before they are stored (resize photos)
<!-- how_to: key=transform-uploads aliases=resize,orient,exif,compress,photo,image,upload,thumbnail,profile,avatar,picture -->
A prepper changes a file before it is stored: every prepper runs in `Add`/`Modify`/`Save`, and `AttachmentPrimer`
stores the file after them, inside `SaveChanges()`. Which preppers run, and where they find the content, depends on
the route; the attachment routes sit under the owner's:

| Route | Preppers | The content |
|---|---|---|
| the owner's `POST` / `PUT`, with `Attachments` | the owner's | `NewBytes` and `NewFileName` on each link |
| `POST {objectId}/files`, `PUT {objectId}/files/{id}` (stores a new `Attachment` and repoints the link) | the link's | a `Stream` on the link's `Attachment`, `Bytes` null |
| `PUT {objectId}/attachments/{id}` | the link's | `NewBytes` on the link |

Register both preppers on the `UseEntities` options: a prepper registered there runs before the link preppers
`HasAttachments` adds, which hand `NewBytes` to the link's `Attachment`. Registered after them, a prepper replaces
`NewBytes` too late.

```csharp
using Regira.Entities.Attachments.Abstractions;   // IHasAttachments, IEntityAttachment
using Regira.Entities.Preppers.Abstractions;      // EntityPrepperBase
using Regira.IO.Extensions;                       // HasStream(), GetBytes()

public interface IPhotoShrinker { byte[] Shrink(byte[] file); }   // yours: turn upright, resize, re-encode; other files as they are

// the owner's POST / PUT
public class OwnerPhotoPrepper(IPhotoShrinker photos) : EntityPrepperBase<IHasAttachments>
{
    public override Task Prepare(IHasAttachments modified, IHasAttachments? original, CancellationToken token = default)
    {
        foreach (var link in modified.Attachments ?? [])
        {
            if (link.NewBytes?.Length > 0) link.NewBytes = photos.Shrink(link.NewBytes);
        }
        return Task.CompletedTask;
    }
}

// the link's own routes
public class LinkPhotoPrepper(IPhotoShrinker photos) : EntityPrepperBase<IEntityAttachment>
{
    public override Task Prepare(IEntityAttachment modified, IEntityAttachment? original, CancellationToken token = default)
    {
        if (modified.NewBytes?.Length > 0) modified.NewBytes = photos.Shrink(modified.NewBytes);
        if (modified.Attachment is { } file && file.HasStream())
        {
            file.Bytes = photos.Shrink(file.GetBytes()!);
            file.Stream = null;   // the primer stores the Stream when there is one
        }
        return Task.CompletedTask;
    }
}
// services.UseEntities<AppDbContext>(o => o.UseDefaults().AddPrepper<OwnerPhotoPrepper>().AddPrepper<LinkPhotoPrepper>())   // before .For<>()
// AddPrepper on the options: Regira.Entities.DependencyInjection.Preppers
```

- The owner's prepper reaches every owner through the non-generic `IHasAttachments`, which an owner implements
  next to `IHasAttachments<TAttachment>`.
- Clear `Stream` once read: `AttachmentPrimer` stores the `Stream` when there is one, and records its length.
- Both preppers run for every owner and every file: when only some owners hold photos, return early for the others
  (`modified is not Product` in the owner's, `modified.ObjectType != nameof(Product)` in the link's). When the
  shrinker changes the format, rename to match — `link.NewFileName = Path.ChangeExtension(link.NewFileName, ".jpg")`,
  or the upload's `file.FileName` — since the stored `ContentType` follows the file name.
- A value derived from the file and stored on the link (a thumbnail): mark it `[ServerOwned]` and set it from the
  new file *after* the restore. Both routes restore every `[ServerOwned]` value of a kept link, a link with a new file
  included. On the link's own routes, set it in the link's prepper: on the options after `UseDefaults()` (as
  `LinkPhotoPrepper` above), or for that link only through `HasAttachments`' `configure`
  (`a => a.AddPrepper<ProductAttachmentThumbnailPrepper>()`). On the owner's
  route, set it in a prepper registered on that owner after `HasAttachments`
  (`e.HasAttachments(x => x.Photos); e.AddPrepper<ProductThumbnailPrepper>();`), from each link's `NewBytes`, or the
  `Bytes` of a new `Attachment` the link carries: the sync leaves `NewBytes` on the link, as the owner's prepper shrank
  them. On a new link, set the value or clear it: a link sent as new is a create, whose values the guard leaves alone.

In a `regira` SPA the browser can shrink a picture before it is uploaded:
`regira_modules.io` → `io.examples` → *Resize an image before upload*, applied to each staged `row.attachment._file` in
the owner service's `insert` and `update`, before the files are sent. A client can skip that, so a limit every upload
must keep stays in the preppers.

**See:** `get_package(id: "Regira.Entities", section: "instructions", heading: "Write-pipeline order")`.

### Download an owner's attachments as one ZIP
<!-- how_to: key=zip-owner-attachments aliases=zip,archive,download,bundle,attachments,files -->
Read the owner first, so row security decides (out of scope is a 404), then its links through the link service
`HasAttachments` registered, and zip their bytes under de-duplicated names:

<!-- no-compile -->
```csharp
// using Regira.Entities.Attachments.Models;   ← EntityAttachmentSearchObject
// using Regira.IO.Models;                      ← BinaryFileItem
// using Regira.IO.Storage.Compression;         ← Zip() — package Regira.IO.Storage
[HttpGet("{id}/files.zip")]
public async Task<IActionResult> DownloadAll(int id, CancellationToken token)
{
    if (await vehicles.Details(id, token) == null) return NotFound();                 // IEntityService<Vehicle, int>
    var links = await vehicleAttachments.List(new EntityAttachmentSearchObject { ObjectId = [id] }, token: token);   // IEntityService<VehicleAttachment, int>
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var entries = new List<BinaryFileItem>();
    foreach (var link in links.Where(x => x.Attachment != null))
    {
        var bytes = await files.GetBytes(link.Attachment!, token);                      // IAttachmentFileService<Attachment, int>
        if (bytes == null) continue;
        var fileName = link.Attachment!.FileName ?? $"file-{link.Id}";                  // may hold virtual folders (a/b.pdf)
        var name = fileName;
        var extension = Path.GetExtension(fileName);
        for (var i = 2; !names.Add(name); i++)                                          // a repeated name overwrites the earlier entry
            name = $"{fileName[..^extension.Length]} ({i}){extension}";
        entries.Add(new BinaryFileItem { FileName = name, Bytes = bytes });             // no Identifier: it would name the entry
    }
    var zip = entries.Zip();                                                            // stream-backed, positioned at 0
    return File(zip.Stream!, "application/zip", $"vehicle-{id}.zip");
}
```

Every file is read into memory: cap the count or the summed `Length` for owners with many large files.

**See:** `get_package(id: "Regira.IO.Storage", section: "io.storage.instructions", heading: "ZIP / Compression")`.

### Mark one child as the primary / featured one
<!-- how_to: key=primary-child aliases=featured,cover,primary,default,main,thumbnail,flag,attachment -->
Put the marker on the **child** — a flag, or a rank column it already has (an attachment link entity's
`SortOrder`, assigned from the incoming array position on an owner save; an upload through `POST {objectId}/files`
gets 0). A foreign key from the owner to one of its own child rows makes the two tables reference each other: SQL
Server refuses the migration (Msg 1785) and every owner `DELETE` answers 500 with EF's *circular dependency*, which
no primer can fix — EF orders deletes from the **original** foreign-key values. If the reference has to stay, map it
`DeleteBehavior.ClientSetNull` and drop it in a save of its own.

**One file per owner** (a profile photo): a link validator,
`e.HasAttachments<AppDbContext, Product, ProductAttachment>(x => x.Attachments, a => a.AddValidator<OnePhotoValidator>())`,
refuses a second link for the same owner, so the client replaces the file of the existing link
(`PUT {objectId}/files/{id}`) instead of uploading another. The owner's save runs only the owner's validators: repeat
the rule there (at most one entry in `Attachments`), or keep `Attachments` off its input DTO.

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "An entity that references one of its own children")`.

### Bulk insert / seed many rows
<!-- how_to: key=bulk-insert aliases=bulk,seed,seed-data,seeding,import,addrange,batch,many,insert,loop -->
There is no `AddRange`. The per-item `Add`/`Modify`/`Save`/`Remove` calls only **track**
changes; nothing hits the database until a single `SaveChanges()`. Loop the per-item calls
and flush **once**:

<!-- no-compile -->
```csharp
var service = sp.GetRequiredService<IEntityService<Product, int>>();
foreach (var product in products)
    await service.Add(product);   // tracks only — no DB round-trip yet
await service.SaveChanges();       // one round-trip flushes the whole batch
```

- Auto-increment `Id` is populated at `SaveChanges()`, not `Add()`. Save parents first, then
  assign child FKs.
- The change tracker is cleared after every `SaveChanges()`; re-attach with `Modify` before
  touching an already-saved entity in a later wave.
- ⚠️ Preppers and validators run per item, so one that queries costs a query per row. Give it a scoped lookup
  service, loaded once before the loop: §Read a validator's lookups once per batch.

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "Bulk insert / update")`.

### Back-date Created / LastModified when seeding
<!-- how_to: key=back-date-timestamps aliases=timestamp,timestamps,created,lastmodified,date,dates,historical,backdate,seed -->
Pre-set timestamps survive — no raw SQL needed. `HasCreatedDbPrimer` stamps `Created` only
when it is `DateTime.MinValue`, and `HasLastModifiedDbPrimer` stamps only on update. Assign
historical dates before the first `SaveChanges()`:

<!-- no-compile -->
```csharp
await service.Add(new Ticket { /* … */ Created = new DateTime(2024, 3, 1) });
await service.SaveChanges(); // the pre-set Created is kept; the primer does not overwrite it
```

⚠️ **Your own preppers and primers must follow the same convention** — stamp only when the value is absent
(`default`/`DateTime.MinValue`/`null`). The built-ins protect `Created`/`LastModified` only; an
unconditional `SubmittedAt = DateTime.UtcNow` on create silently flattens the seeded timeline to seed time.

<!-- no-compile -->
```csharp
// SubmittedAt is set once, when the record is created — so stamp on create, restore on update.
if (original == null && modified.SubmittedAt == default) modified.SubmittedAt = DateTime.UtcNow;
if (original != null) modified.SubmittedAt = original.SubmittedAt;
```

A field set by a later *event* (`ClosedAt`, `ApprovedAt`) is not this shape — it stays `null` until the
transition writes it, so guard it on the transition instead of on create (§Role-gated transitions).

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "Bulk insert / update")`.

### Workflow / state transitions
<!-- how_to: key=state-transitions aliases=workflow,state-machine,transition,transitions,approve,approval,reject,submit,append-only,immutable,history,trusted-writer,race,simultaneous -->
A state change (submit → approve → close) is a **domain action**: a second controller on the entity's route
(`POST {id}/approve`) that loads with `Details(id)`, decides, writes through `IEntityService` and answers
with a re-read in the generated endpoints' shape:

<!-- no-compile -->
```csharp
item.Status = RequestStatus.Approved;
await service.Modify(item);
await service.SaveChanges();
return await this.Details<CreditRequest, CreditRequestDto>(id) ?? NotFound();   // fresh navigations, the DTO, { "item": … }
```

- **Who may set the state?** Anyone with PATCH rights → the fields stay on `TInputDto`. Only the action →
  take them off and restore them in a prepper guarded by a scoped trusted-writer flag the action flips
  (`[ServerOwned]` has no bypass, so it would revert the action too).
- **Through `IEntitySender`?** A `PatchCommand` carries only `TInputDto`'s fields, so a transition whose fields are
  off the DTO is a request of the app's own (`IEntityRequest<DetailsResult<TDto>>`, declaring its `EntityType` and
  `Operation`) whose handler is the trusted writer — *Role-gated transitions* → *Sent through the mediator*.
- **Gate the transition set, not only the fields.** A generic transition endpoint that reaches a state a
  role-gated action also reaches voids that action's role check; decide who may reach which state in the one
  service every path calls.
- **An append-only history** is its own entity with the workflow service as only writer: a validator refusing
  any create or update without the trusted-writer flag, no collection on the parent's input DTO, no `DELETE`.
- **A race on the state.** The token is compared at `SaveChanges`, after the action's own state check, so the loser
  of a race gets that check's 400. Compare the client's token with the loaded row first
  (`throw new EntityConcurrencyException(EntityConcurrencyException.ClientMessage)`, 409), then copy it onto `item`
  for the save.

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "Domain actions on an entity resource")`
— *Role-gated transitions* is its sub-section. Vue SPA side: `regira_modules.vue.entities` → `entities.patterns` →
*State toggle* (the service method) and *Refresh the form after a custom endpoint* (the pool update); a 409 there is
*Form validation & error handling* → Reload.

### React to a committed change (status pipelines, mail, jobs)
<!-- how_to: key=after-commit aliases=reactor,reactors,react,after-save,aftersave,committed,commit,side-effect,side-effects,event,events,trigger,pipeline,notify,notification,mail,email,send,sends,hangfire,background-job,status-changed,schedule,scheduled,reminder,reminders,hosted,hostedservice,backgroundservice,periodic,periodictimer,timer,cron,recurring,scheduling,addscheduling,job,jobs,quartz,daily,nightly -->
What must *follow* a change — mail the customer, start a follow-up workflow, enqueue a background job — is a
**reactor**. It runs once the save is committed (never for a failed save or a rolled-back transaction), on
every write path that reaches the row — CRUD PATCH, a domain action, an import, a raw `DbContext` writer:

<!-- no-compile -->
```csharp
e.React(x => x.Status, OrderStatus.Shipped, (change, services, token) =>
    // hand the work to a job (ShippedMailJob : IJobHandler<int>); the reactor itself runs inside the call that
    // commits — SaveChanges(), or Commit() when the save ran inside a transaction
    services.GetRequiredService<IJobScheduler>().Enqueue<ShippedMailJob, int>(change.Entity.Id, token));
```

`change.Original` holds the stored row beside the committed `change.Entity`; a reactor runs in a DI scope of its
own, and one that throws is logged while the save stands. Don't put this after `SaveChanges()` in a controller
action: the other paths to the same state would skip it. `IJobScheduler` is the scheduling contract of
`Regira.System` (`AddScheduling`, below), whichever backend runs it: the built-in one, Quartz.NET or Hangfire.

**Not for a time-based trigger** (a reminder N minutes before a start): a reactor fires on a commit, never at a
moment. Make it a recurring job: `builder.Services.AddScheduling(s => s.AddRecurring<DueNoticeJob>("due-notices",
"* * * * *"))` from `Regira.System.Hosting`, a class implementing `IJobHandler` that runs in a scope of its own, so
it may inject the `DbContext` (`get_package(id: "Regira.System", section: "system.instructions")` → *Scheduling*).
Each run queries what is due and, per row, stamps a sent column and then sends. Declare that column
`[ServerOwned]`, so a client's edit cannot clear it and send again, and stamp it through the `DbContext`: on the
`IEntityService` path the guard restores it.

<!-- no-compile -->
```csharp
public class DueNoticeJob(AppDbContext db, IOrderMailer mailer) : IJobHandler
{
    public async Task Execute(JobContext context, CancellationToken token)
    {
        var now = DateTime.UtcNow;
        var due = await db.Orders.Where(x => x.NoticeSentAt == null && x.NoticeDueAt <= now)
            .Select(x => x.Id).ToListAsync(token);
        foreach (var id in due)
        {
            var claimed = await db.Orders.Where(x => x.Id == id && x.NoticeSentAt == null) // the DbContext: IEntityService would restore a [ServerOwned] column
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NoticeSentAt, DateTime.UtcNow), token);
            if (claimed == 1)                                                            // another run stamped it first
                await mailer.SendNotice(id, token);
        }
    }
}
// builder.Services.AddScheduling(s => s.AddRecurring<DueNoticeJob>("due-notices", "* * * * *"));
```

Stamp first: a run may happen twice (a retry, a recovery after a crash), and the built-in backend runs a
recurring job on every node, so only the run whose update reports 1 row sends. A crash between the stamp and the
send loses that notice; stamp after the send instead when a rare duplicate is better than a lost one. A run that
throws is the backend's to log or retry, and the next occurrence picks up what is still due.

**At a time of day** (a nightly backup, a 07:00 mail), give the cron expression the hour and the time zone it is
read in:

<!-- no-compile -->
```csharp
builder.Services.AddScheduling(s => s.AddRecurring<DailyReportJob>("daily-report", "0 7 * * *",
    o => o.TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels")));
```

A 07:00 missed while the application was down runs once when it is back, unless `o.Misfire = MisfirePolicy.Skip`.

**See:** `get_package(id: "Regira.Entities", section: "instructions", heading: "Reactors — after the commit")`.

### Which service is registered for an entity (incl. attachments)
<!-- how_to: key=registered-service aliases=registered,service,resolve,getrequiredservice,inject,injection,which,what -->
Every entity registered with `For<>()` resolves as `IEntityService<TEntity, TKey>` (and the
search-object / read / write / repository variants). Attachments specifically:

- **Shared `Attachment` base** (via `WithAttachments`) → `IEntityService<Attachment, int>`.
- **Per-owner link** (via `HasAttachments`) → `IEntityService<TEntityAttachment, int>`
  (e.g. `IEntityService<ProductAttachment, int>`).

`IAttachmentService` / `IAttachmentService<…>` are **not** registered for link entities — a
link is an `IEntityAttachment`, not an `IAttachment`, so that typed overload can't bind to it.
Use `IEntityService<…>`.

**See:** `get_package(id: "Regira.Entities", section: "examples", heading: "Attachments")`.

### Sync nested owned collections (children of children)
<!-- how_to: key=nested-related aliases=nested,grandchild,grandchildren,sub-collection,subcollection,related,two-level,deep,graph -->
An owned child collection whose rows own a collection of their **own** (order → lines → line
discounts; party → relationships → relationship contact data) syncs in one registration — the
`configure` callback of `Related()` nests another `Related()`:

<!-- no-compile -->
```csharp
e.Related(
    item => item.ChildRelationships, item => item.ChildRelationships?.Prepare(),   // level 1: Prepare() = the app's sort-order helper (blueprints, Stakeholders § Registration)
    rel => rel.Related(r => r.ContactData, r => r.ContactData?.Prepare())          // level 2: per-row nested sync
);
```

The nested sync runs **per level-1 row**, matched to its original by `Id`, and diffs that row's
sub-collection the same way the outer sync diffs level 1 (rows of a *new* level-1 item are all
tracked as added). Deeper levels nest the same way. Neither level needs its own `.For<>()`,
controller or a hand-written prepper — write a prepper only for logic beyond
collection syncing.

**See:** `get_package(id: "Regira.Entities", section: "blueprints", heading: "Stakeholders")` for the
full worked model, and §Step 8 in the instructions for the `Related()` signature.

### Archived lookup drops referencing rows from lists
<!-- how_to: key=archived-lookup-drops-rows aliases=archived,archivable,soft-delete,softdelete,missing,rows,dropped,disappear,vanish,short,page,paging,count,mismatch,required,lookup,restrict,include -->
Symptom: `GET /products` returns fewer `items` than `pageSize` while `/products/search` still **counts** them —
200, no error. Sorted by a column that interleaves parents it loses about one row per page and reads as a
paging off-by-one; it is not. Cause: `Product.CategoryId` is **required** and `Category` is `IArchivable`.
On `net10.0` the archived filter propagates into the `Include` as an inner join, so a product whose
category is archived drops out of `items`; the count query has no join. Pick by what the principal is:

<!-- no-compile -->
```csharp
// 1. Reference data is never archivable: drop IArchivable from Category and refuse the delete while in use
modelBuilder.Entity<Product>().HasOne(x => x.Category).WithMany().OnDelete(DeleteBehavior.Restrict);

// 2. Or make the relation optional, so an archived category leaves the product visible
public int? CategoryId { get; set; }
public Category? Category { get; set; }

// 3. An aggregate parent (Order → OrderLine) whose dependent you also query directly: mirror the filter
modelBuilder.Entity<OrderLine>().HasQueryFilter(x => !x.Order!.IsArchived);
```

Startup validation (Development) warns naming both entities, and EF's
`PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` lists every affected pair — treat
that list as the checklist, not as noise.

**See:** `get_package(id: "Regira.Entities", section: "patterns", heading: "Soft Delete")` — *Before you
make reference data `IArchivable`*.

### `?q=` search returns nothing (or everything)
<!-- how_to: key=q-search-empty aliases=search,keyword,keywords,empty,nothing,results,unfiltered,ignored,normalized,normalizedcontent,ihasnormalizedcontent,text -->
Two silent shapes, one fix. **Every `?q=` request returns an empty list** — 200, no error, no warning: the
entity implements `IHasNormalizedContent` but nothing fills `NormalizedContent` (`[Normalized]` on the
class instead of the property, or no attribute at all), so the global `Q` filter ANDs a match against
`null`. **`?q=` returns everything, unfiltered**: the entity does not implement the interface and has no
custom filter — startup logs *"?q= text search is silently ignored for: X"*. On such an entity, a custom `Filter(...)` that
never reads `so.Q` returns everything too — startup logs *"?q= text search is ignored by the custom filters of: X"*
(§Startup validation): read `so.Q` there, or name the columns with `FilterQ` (`entities.instructions` → *Searching a
few explicit columns*). Otherwise the attribute goes on the **property**, naming its sources:

<!-- no-compile -->
```csharp
public class Article : IEntity<int>, IHasNormalizedContent
{
    // short sources only, no body text
    [MaxLength(1024), Normalized(SourceProperties = [nameof(Title), nameof(Description)])]
    public string? NormalizedContent { get; set; }
}
```

Rows saved before the attribute existed stay empty until re-saved (or seeded through `IEntityService`).
Don't add a per-entity `Q` filter on top — it ANDs with the global one and narrows or empties results.

**See:** `get_package(id: "Regira.Entities", section: "instructions", heading: "Normalizing")` and
§Step 1 (*`IHasNormalizedContent` is all-or-nothing*).

### Owned collection wiped by a partial save
<!-- how_to: key=owned-collection-wiped aliases=owned,collection,children,child,wiped,deleted,cleared,lost,gone,patch,partial,status,null,empty,array,related -->
Symptom: a PATCH or save that only touched `Status` left the parent with zero owned rows. Cause: the
collection reached the `Related()` sync as `[]`. The contract is `null` = leave the rows alone, `[]` =
delete them all — and an input DTO that initializes the collection turns every omitted collection into
`[]`:

<!-- no-compile -->
```csharp
public class OrderInputDto
{
    public string? Status { get; set; }
    public ICollection<OrderItemInputDto>? Items { get; set; }   // nullable, no "= []": null when not sent
}
```

A client that is not editing the rows omits the property (or sends `null`); a hand-written call must never
default it to an empty array. A computed total in a prepper needs the same branch — `null` means re-read
the persisted children, not "sum nothing" — and so does a rule spanning a scalar and the rows: a PATCH of the
scalar alone arrives with the collection `null`, so a check that runs only when rows are sent is bypassable.

**See:** `get_package(id: "Regira.Entities", section: "instructions", heading: "Relationship Patterns — Decision Table")`
— *One writer per save path* — and §Step 5.

## Soft Delete

**Opt-in, and often the wrong default.** Soft delete takes a large share of this guide's warning budget, which can read as "every deletable entity should be `IArchivable`". It should not. No `IArchivable` entity means no archived query filter, no `?archived=` machinery, and none of the hazards below apply — a plain `DELETE` is the simpler contract. Reach for it when the row's history must survive its removal (an `Asset`, an `Order`), not for reference data (see the decision table below) and not for "an employee left" — a plain `IsActive` flag keeps them out of pickers without pulling their rows out of the audit trail.

**One thing to write: implement `IArchivable` on the entity.** `UseEntities<TContext>(e => e.UseDefaults())` supplies the rest — `ArchivablePrimer`, `FilterArchivablesQueryBuilder`, and the `e => !e.IsArchived` EF query filter itself, wired into the context's options (`DbContextWiring.ArchivedQueryFilter`) and applied at model finalization. The `DbContext` needs no Regira call.

The filter lands on every `IArchivable` entity type — root types only, since EF takes a query filter on the root of a hierarchy (covering the derived types) and an owned type is configured through its owner. Being a real EF filter it also propagates into `Include(...)`. It is the *only* thing that excludes archived rows: the query builder translates the `?archived=` opt-ins alone, `Excluded` composes nothing. Archived filtering is therefore EF-only — on a non-EF `IQueryable`, `Excluded` filters nothing.

> ⚠️ **A `DbContext` you construct yourself never sees that wiring.** `new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()…Options)` — integration tests, an `IDesignTimeDbContextFactory`, a seeding tool — builds its model without consulting the service collection, so archived rows stay visible *there* while the host hides them. Add the filter to those options explicitly:
>
> <!-- no-compile -->
> ```csharp
> new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
>     .UseSqlite(connection)
>     .AddArchivedQueryFilter()          // Regira.Entities.EFcore.Extensions
>     .Options);
> ```

**Wiring it in the `DbContext` instead** is still supported — for a setup that opted out of `DbContextWiring.ArchivedQueryFilter`, or one that prefers the model to state it. It must come *after* your own `HasQueryFilter(...)` calls and only once; calling it while the automatic wiring is on is harmless (the convention skips an entity type that already carries the filter):

<!-- no-compile -->
```csharp
protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    base.OnModelCreating(modelBuilder);
    // entity configuration — including any HasQueryFilter of your own — goes above
    modelBuilder.SetArchivedQueryFilter();   // Regira.Entities.EFcore.Extensions — last, exactly once
}
```

> ⚠️ **A model that ends up with no archived filter leaves archived rows visible everywhere** — lists, `GET /{id}`, included collections — while `DELETE` keeps flagging rows nobody hides. Startup catches it: `ArchivedQueryFilterValidator` raises a validation **error** naming the entity, which stops the host in Development. It inspects the built model, so it reports the outcome regardless of which route was supposed to install the filter.

### ⚠️ Before you make reference data `IArchivable` — read this

EF logs one `PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning` per relationship whose required principal is `IArchivable` — *"Entity 'Employee' has a global query filter defined and is the required end of a relationship with 'CreditAllocation'"*. **Whether that warning is noise or a data bug depends on one question: is the principal an aggregate parent, or reference data?**

| The principal is… | Archiving one means | Do |
|---|---|---|
| an **aggregate parent** — `Order` → `OrderLine`, an `e.Related()` child with no `For<>()` of its own | its children go with it, which is the intent | suppress the warning, and read on for the dependent-you-query-directly case |
| an **aggregate parent whose children are separately registered** — `Asset` → `MaintenanceRecord` with its own `.For<>()` and list endpoint | the children stay stored, but every read of theirs that joins the parent loses them — and the mirrored filter below hides them outright, even from `?archived=included` | usually a **domain state** instead (`Retired`, `Cancelled`) with a real `DELETE` and `Restrict`, so the history stays readable. Archive it only when hiding the children *is* the intent (mirror, below), or keep the parent out of their reads (below) |
| **reference data** — a category, a status, a type, a lookup any separately-registered entity points at | every row referencing it silently vanishes from list results | **do not make it `IArchivable`.** Delete it for real and let `OnDelete(Restrict)` return **409** while it is in use. Or make the FK **optional**, so the dependent survives with a null navigation |

**What "silently vanishes" means, precisely.** The archived filter is a real EF filter on the principal, so it propagates into `Include(...)`; where the navigation is **required** EF composes it as an inner join and the dependent rows drop out of the **items** projection. The **count** query carries no includes, hence no join, hence no elimination. So `/search` reports a total its own page does not contain:

```
baseline                                 count 495 | items 100   (pageSize=100)
after archiving one of 12 categories     count 495 | items  94   ← short page, no error
scoped to that category                  count  43 | items   0   ← 43 rows nobody can reach
```

Startup validation reports this shape (`ArchivableReferenceDataValidator`, a **warning** naming both entities) — it fires only for a dependent that is separately registered, since an `e.Related()` child is never queried on its own.

**If it really is an aggregate parent**, suppress the warning per context with `.ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))` on the `AddDbContext` options. The ignore covers every such pair in the context, reference data included; Regira's startup validation still reports each separately registered dependent behind a required foreign key without a query filter of its own. And for any dependent you **also query directly**, mirror the filter — `modelBuilder.Entity<OrderLine>().HasQueryFilter(x => !x.Order!.IsArchived)` — which is what keeps its count and items in agreement. Each such dependent needs its own, and one without a navigation back to the parent needs that navigation first (*Attachments on an archivable owner*, below). A filter you add to a dependent that is **not itself `IArchivable`** never collides with the named archived filter: the archived filter only touches `IArchivable` types, so your filter on such a dependent is unopposed.

**What mirroring costs.** `?archived=` opts in on the queried entity only, and a mirrored filter is your own filter on a dependent that is not `IArchivable` — no opt-in ever lifts it. An archived parent's children are then unreachable through the API for everyone, the administrator who archived it included. When they must stay readable, don't mirror: keep the parent out of the children's reads — no `Include` of it, no filter through its navigation, and the one field their list shows denormalised onto them (`AssetCode` on the record) — so no join exists for the archived filter to drop rows through. Startup validation still warns, since it inspects the model's shape rather than your queries; with no read joining the parent, that warning stands by design.

### Attachments on an archivable owner

The mirrored filter above needs a **navigation** on the dependent to bind to (`x.Order`), and a per-owner
attachment link has none: `EntityAttachment` carries `ObjectId` / `ObjectType` only, and the model
configuration in [`entities.examples.md`](./entities.examples.md) → Attachments maps it with a bare
`WithOne()`. So on an `IArchivable` owner the mirrored filter does not compile until you add the
navigation yourself. This is a common intersection, not an edge case: soft delete belongs on aggregate
parents, which are exactly the entities that own files, and the per-owner link is always separately
registered (as a simple registration of its own).

Three edits, in this order:

<!-- no-compile -->
```csharp
public class TicketAttachment : EntityAttachment
{
    public TicketAttachment() => ObjectType = nameof(Ticket);
    public Ticket? Ticket { get; set; }          // exists so the archived filter has something to bind to
}
```
<!-- no-compile -->
```csharp
modelBuilder.Entity<Ticket>(e =>
    e.HasMany(x => x.Attachments).WithOne(a => a.Ticket!)      // WithOne names the navigation the filter binds to
        .HasForeignKey(x => x.ObjectId).HasPrincipalKey(x => x.Id));

modelBuilder.Entity<TicketAttachment>(e =>
{
    e.HasOne(x => x.Attachment).WithMany().HasForeignKey(x => x.AttachmentId);
    e.HasQueryFilter(x => !x.Ticket!.IsArchived);             // your own filter — nothing to order it against
});
```

The link is not itself `IArchivable`, so this filter never collides with the named archived filter, and
`/tickets/{id}/attachments` then agrees with the parent: archiving the ticket hides its files from both
`count` and `items`.

> **Your own `HasQueryFilter(...)` on an `IArchivable` entity keeps applying.** The archived filter is a **named** filter (`"Regira:Archived"`), and EF Core 10 refuses to build a model that mixes anonymous and named filters — so an anonymous filter of yours on the same entity is re-registered under `"Regira:Model"`. It runs exactly as before and, being named, survives the `?archived=` opt-ins, which drop `"Regira:Archived"` and nothing else. The wired convention does this at model finalization, after everything `OnModelCreating` configured, so ordering is not yours to get right. It *is* yours to get right when you call `SetArchivedQueryFilter()` in the `DbContext`: call it before your own anonymous filter and the later one sits unnamed beside the named one, and the model fails to build.

| Route | Behaviour |
|---|---|
| `DELETE /{id}` | soft-delete — sets `IsArchived = true` and writes nothing else of the row beyond what the primers stamp (`LastModified`, a new token), so the delete-by-key stub `Remove(new Order { Id = id })` archives without touching the stored values; the rows that depend on it stay as they are, loaded or not (EF's cascade to loaded ones is undone, so no child is deleted, archived or orphaned); the row survives, real affected count, idempotent |
| `GET /`, `GET /search` | archived excluded by default; `?archived=only` → the recycle bin; `?archived=included` → both |
| `GET /{id}` | **404** for an archived row |
| `GET /{id}?archived=included` | resolves the archived row |
| write path (`PUT` / `PATCH` / `POST /save` / the `DELETE` lookup) | always archived-inclusive, so restore works with no client change |
| `IsArchived` on `TInputDto` | **keep it** — generated forms hide it and nothing excludes it. Absent from the DTO preserves the persisted value; an explicit `false` un-archives |
| included collections | archived children are excluded too — the filter is an EF query filter, so it propagates into every `Include()` (`net10.0`; see the `net8.0` note below) |
| custom read service (`UseReadService<>`/`HasRepository<>`) | ⚠️ override **both** `Details(id, ct)` **and** `Details(id, archived, ct)` — the second is a default interface member, so inheriting it leaves the write path unable to see archived rows and restore 404s |

One knob drives the read side: `ISearchObject.Archived` (`ArchivedFilter?`), bound from `?archived=`.

| `Archived` | Rows returned |
|---|---|
| `Excluded` | non-archived only |
| `Included` | both |
| `Only` | archived only — the recycle bin |
| `null` | falls back to `EntityQueryOptions.DefaultArchivedFilter` (`Excluded`), settable on `UseEntities()` |

On `net10.0` the two opt-ins suspend the archived filter **by name** and nothing else: a `HasQueryFilter(...)` of your own keeps applying, as does every `IGlobalFilteredQueryBuilder`. Row security is never widened by `?archived=`.

**Who may ask for archived rows.** Without more, any caller who may list an entity may add `?archived=only` and read
its recycle bin. Register an `IArchivedReadPolicy` to reserve that: it is asked whenever a list, search (count
included) or details request names `Included` or `Only`, and a refusal answers **403** before anything is read. A
request that names no filter gets the configured default without asking, and the application's own service calls are
never asked.

```csharp
using Microsoft.AspNetCore.Http;               // IHttpContextAccessor
using Regira.Entities.Services.Abstractions;   // IArchivedReadPolicy, ArchivedReadPolicy
using Regira.Security.Authentication.Jwt.Extensions;   // FindRoles() — package Regira.Security.Authentication

services.AddHttpContextAccessor();
services.AddSingleton<IArchivedReadPolicy>(sp =>
{
    var http = sp.GetRequiredService<IHttpContextAccessor>();
    return new ArchivedReadPolicy((entityType, archived)
        => http.HttpContext?.User.FindRoles().Contains("Administrator", StringComparer.OrdinalIgnoreCase) == true);
});
```

`?archived=` binds **case-insensitively** (standard ASP.NET Core enum binding), so `?archived=included`, `included`, `Included` and `INCLUDED` all resolve — the lowercase spelling used throughout these guides matches the front-end enum member, and the C# member is PascalCase.

> ⚠️ **On `net8.0` (EF Core 9) no archived query filter is installed at all** — neither route does anything there. EF Core 9 has no named query filters, and honouring the opt-ins would take the untargeted `IgnoreQueryFilters()`, which suspends *your* query filters too (and the write path resolves its row archived-inclusive on every update, so that would be a cross-tenant write). Archived rows are excluded by `FilterArchivablesQueryBuilder` at the root of the query instead: soft delete works, nothing is ever suspended — but archived rows are **not** filtered out of an `Include(...)`d collection.

`IsArchived` stays the **entity** property: what `DELETE` sets and what a restore clears. `Archived` is the **search** knob; the two never mix.

> ⚠️ **`DELETE` stops deleting the moment an entity implements `IArchivable`.** Same route, same 200, same affected count — the row is only flagged, and nothing in the response distinguishes the two. Decide per entity whether callers expect erasure; there is no hard-delete endpoint on an archivable entity.

⚠️ Restore is the reason `IsArchived` must stay on `TInputDto`. Excluding it as "server-owned" (it reads like an auto-generated flag) still leaves the row writable — the write path is archived-inclusive — but **no payload can clear the flag**, while lists hide the row and `GET /{id}` 404s.

⚠️ Preserving the persisted flag is DTO-only: on an entity-typed write surface (`EntityControllerBase<TEntity>`, or mapped endpoints with `UseDtos<TEntity, TEntity>()`) a `PUT` that omits `isArchived` deserializes it to `false` and un-archives the row — the entity always declares the property, so omitted and explicit `false` are indistinguishable.

## Single-field PATCH / state toggle

Flip one field (e.g. `IsActive`) without a full update: expose it on `TInputDto` and let the base `PATCH /{id}` map only the supplied fields — no custom action needed.

```bash
curl -X PATCH {base}/xs/{id} -H "Content-Type: application/merge-patch+json" -d '{ "isActive": false }'
```

The body is a JSON merge patch (RFC 7386): the fields given change, `null` clears one, and an owned collection left
out stays as it is while `Includes()` loads it only behind a flag (`entities.instructions` → Step 13, *PATCH vs PUT*). The action reads the body itself, so `application/json` is accepted too. A `@regira/modules`
client sends it with `service.patch(id, { isActive: false })` (front-end `entities.patterns` → *State toggle*).
<!-- no-compile -->
```csharp
// Server-side (seeding/jobs): IEntityService has no Patch — load, flip, Modify, persist;
// or send a PatchCommand through IEntitySender (§Entity operations outside a controller):
var item = await service.Details(id);
item!.IsActive = false;
await service.Modify(item);
await service.SaveChanges();      // base controllers SaveChanges for you; direct callers must
```

> **Toggling a join/link row?** A row managed via `e.Related()` is *owned* by the parent, but it can still get its own PATCH route. Two supported ways:
>
> **1. Give the child its own `.For<>()` + controller** (one more registration, with the full endpoint set):
> ```csharp
> e.For<ProductTag, int, ProductTagSearchObject>(/* … */);
> // class ProductTagController : EntityControllerBase<ProductTag, int, ProductTagSearchObject, ProductTagDto, ProductTagInputDto>;
> // then: PATCH {base}/product-tags/42 -d '{ "isActive": false }'   (IsActive must be on ProductTagInputDto)
> ```
> ✅ Safe **as long as the parent's `TInputDto` does not carry the collection.** With it `null`, the parent's sync short-circuits and never touches these rows, so the toggle is authoritative. Startup validation still warns (it can't inspect DTO shapes) — expected here.
> ⚠️ If the parent *does* send the collection, its next save re-diffs and reverts the toggle. Remove the collection from the parent's input DTO, or drop one of the two registrations.
>
> **2. Hand-write a minimal PATCH controller, no `.For<>()`** — when you only need the toggle, not a whole endpoint set. No second registration means **no validator warning**; inject the `DbContext` directly:
> <!-- no-compile -->
> ```csharp
> [HttpPatch("product-tags/{id:int}/active")]
> public async Task<IActionResult> SetActive(int id, [FromBody] bool isActive)
> {
>     var row = await db.ProductTags.FindAsync(id);
>     if (row == null) return NotFound();
>     row.IsActive = isActive;
>     await db.SaveChangesAsync();   // no base controller here — save explicitly
>     return NoContent();
> }
> ```
> The same condition applies: the parent must not send the collection back, or it re-diffs over your write.
>
> ⚠️ **`[FromBody] bool` needs a content type the browser client does not send.** axios JSON-serializes objects
> and arrays, but passes a bare `true`/`false` through **without** `Content-Type: application/json`, so
> ASP.NET answers **415** — while `curl -H "Content-Type: application/json"` succeeds, which makes the API look
> fine and the SPA look broken. Either set the header at the call site
> (`axios.patch(url, isActive, { headers: { "Content-Type": "application/json" } })`) or take a one-property
> body (`{ "isActive": true }`), which serializes correctly with no special-casing.

## Cross-entity aggregates & report endpoints

A dashboard total (spend by month, counts per status, top suppliers) belongs to **no single entity**, so there
is no `SearchObject` that can express it and no entity service that should own it. Write a plain
`ControllerBase` alongside the entity controllers and query the `DbContext` directly:

<!-- no-compile -->
```csharp
[ApiController, Route("dashboard")]                 // UseCentralRoutePrefix still prefixes it
public class DashboardController(AppDbContext db) : ControllerBase
{
    [HttpGet("spend-by-month")]
    public async Task<IActionResult> SpendByMonth(int year) =>
        Ok(await db.Interventions.AsNoTracking()
            .Where(x => x.Date.Year == year)
            .GroupBy(x => x.Date.Month)
            .Select(g => new { Month = g.Key, Total = g.Sum(x => x.Cost) })
            .ToListAsync());
}
```

An app without controllers writes the same query as `app.MapGroup("api/dashboard").RequireAuthorization().MapGet("spend-by-month", …)`,
its prefix spelled out: no route-prefix convention reaches a minimal API (dropping `AddControllers()`:
[`entities.setup.md`](./entities.setup.md) → *P3: Program.cs*).

This is the sanctioned shape, not a deviation — but keep it **read-only**, and know what you are outside of:

- ✅ `AsNoTracking()`, `GroupBy`/`Sum` server-side. Never fetch rows to aggregate in the client, and never
  aggregate in the SPA across several pooled services.
- ⚠️ It **bypasses the entity pipeline** — no processors, no normalizers, no `?includes=`, and none of the
  query builders. **`IGlobalFilteredQueryBuilder` row security (tenant/owner) does not apply unless you repeat
  the predicate in this query**, which on a multi-tenant or row-scoped app makes the omission a data leak
  rather than a missing feature. Archived rows are the one thing you get for free — but only on `net10.0` and later,
  where the archived filter is a real EF query filter; on `net8.0` no such filter exists and archived rows
  reach the aggregate, so add `.Where(x => !x.IsArchived)` there.
- ⚠️ No write path here. An aggregate endpoint that also mutates re-creates the dual-write problem the
  one-writer rule exists to prevent.
- ⚠️ **Project flat scalars into an anonymous type, then shape the DTO after `ToListAsync()`.** About the
  **projection**, not the aggregation — a `Select` with no `GroupBy` breaks the same way. Neither a positional
  **record constructor** (`new Bucket(g.Key, g.Count())`) nor a **member-init nested in a constructor call**
  (`new Row(…, new OwnerDto { … })`) translates, and the 500 has an empty body on a green build.
- ⚠️ **Prefer a `join` over a correlated `SelectMany`.** `db.A.SelectMany(a => db.B.Where(b => b.AId == a.Id)…)`
  compiles to `CROSS APPLY`, and the SQLite provider these guides default to rejects it outright
  (*"Translating this query requires the SQL APPLY operation"*). The same shape in a **processor** that
  aggregates children into `[NotMapped]` fields (§Step 7) hits it for the same reason. A **query filter on
  the target entity** reaches the same end from a distance: EF inlines it into every correlated `Any(...)`
  over that entity, so the `HasQueryFilter` §Step 11 asks for on a directly-queried dependent travels into
  queries that never mention it. **One hop (`!x.Event!.IsArchived`) inlines as a join — safe even when that
  dependent is itself the target of an `Any(...)` from its parent. Two hops (`!x.Session!.Event!.IsArchived`)
  is the `APPLY`.** Keep such a filter one level deep; the cost of adding one is re-running the
  `Any(...)`-based endpoints once.
- ⚠️ **A method of your own called on the row does not translate** — `.Where(t => IsBreached(t, now))`. Inline
  it, or hoist it to an `Expression<Func<T, bool>>` / `IQueryable<T>` extension so it stays in the tree.
- ⚠️ **Date arithmetic between two columns does not translate on SQLite** (it stores dates as text):
  `(x.End - x.Start)` inside a `Where` or an aggregate throws, and `EF.Functions.DateDiff*`/`DateAdd*` are SQL
  Server only (`Like` is the portable `EF.Functions` member). Compare against a bound instead —
  `x.End > x.Start.AddHours(4)`, or `var cutoff = now.AddHours(-4);` computed in C#. An average duration: project
  the two columns and average after `ToListAsync()`, under the same filters so the set stays bounded.
- ✅ **These translate on SQLite, so keep the metric:** `.Year`/`.Month`/`.Date`/`.DayOfWeek` (grouping by
  month included), `AddDays`/`AddHours`, `g.Count(pred)`, a conditional `g.Sum(x => cond ? 1 : 0)`,
  `g.Select(x => x.OtherId).Distinct().Count()`, and `DateOnly` comparisons and `.Month`.
- ⚠️ **A decimal on SQLite depends on the target.** Decimal `Sum` and `Average`, grouped too, translate on every
  target. Decimal `Min`, `Max` and `OrderBy` (ordering by a grouped sum included) translate on `net10.0` and later; EF Core 9
  throws `NotSupportedException`, so order the grouped rows after `ToListAsync()`.
- On the client this is a plain `useAxios()` call with its own `useFeedback()` — not a slice, not a pooled
  store. See the front-end `entities.patterns` → *Custom endpoints on a service* and *Feedback for custom
  saves*.

### Export what the overview shows

An export of the rows a list shows is not an aggregate: it reads through the entity service, so the keyword `Q`
filter, the search object's filters and row security (`IGlobalFilteredQueryBuilder`) all apply. Bind the overview's
search object from the query and call `List(IList<TSearchObject?>, IList<TSortBy>, TIncludes?, pagingInfo: null)` on
`IEntityService<TEntity, TSearchObject, TSortBy, TIncludes>`. A direct service call is never capped, so one call
returns every matching row; no paging loop. A mediator `ListQuery` is clamped to `MaxPageSize`, so send no
`ListQuery` for an export. Uncapped also means unbounded: keep such an endpoint behind authorization, or, where a
caller can reach it anonymously, require a filter or pass `new PagingInfo { PageSize = max }`. Write the file with the
CSV package (`office.csv.instructions`): `ICsvService<T>` quotes each field as CSV needs, and
`CsvManager` writes text a spreadsheet would run as a formula with a leading `'` (`EscapeFormulas`, on by default).

```csharp
using Microsoft.AspNetCore.Mvc;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services.Abstractions;
using Regira.Office.Csv.Abstractions;

public class Product : IEntityWithSerial
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public decimal Price { get; set; }
}
public record ProductSearchObject : SearchObject
{
    public decimal? MaxPrice { get; set; }
}
public enum ProductSortBy { Default, Title, Price }
[Flags] public enum ProductIncludes { Default = 0 }
public record ProductCsvRow(int Id, string? Title, decimal Price);

// ICsvService<> is registered as the CSV guide shows: services.AddSingleton(typeof(ICsvService<>), typeof(CsvManager<>))
[ApiController, Route("products/export")]
public class ProductExportController(
    IEntityService<Product, ProductSearchObject, ProductSortBy, ProductIncludes> products, ICsvService<ProductCsvRow> csv)
    : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Export([FromQuery] ProductSearchObject so, [FromQuery] ProductSortBy[]? sortBy, CancellationToken token)
    {
        var rows = await products.List([so], sortBy ?? [], pagingInfo: null, token: token);
        var text = await csv.Write(rows.Select(x => new ProductCsvRow(x.Id, x.Title, x.Price)), cancellationToken: token);
        return File(System.Text.Encoding.UTF8.GetBytes(text), "text/csv", "products.csv");
    }
}
```

## Domain actions on an entity resource

A state machine (submit / approve / reject / reopen) is neither a CRUD write nor a report. It belongs beside
the entity controller on the **same** resource route, as a second controller with distinct templates — this
is supported, and keeps the guard off the hot path where every ordinary PATCH would pay for it:

```csharp
using Regira.Entities.Web.Controllers;                                       // this.Details<TEntity, TDto>(id)
using Regira.Entities.Web.Models;                                            // DetailsResult<T>

public enum RequestStatus { Draft, Submitted, Approved }

public class CreditRequest : IEntity<int>
{
    public int Id { get; set; }
    public RequestStatus Status { get; set; }
    public DateTime? DecidedOn { get; set; }
}

public class CreditRequestDto { public int Id { get; set; } public RequestStatus Status { get; set; } public DateTime? DecidedOn { get; set; } }
public class DecisionInput { public string? Reason { get; set; } }

[ApiController, Route("credit-requests")]                                    // same prefix as the entity controller
public class CreditRequestWorkflowController(IEntityService<CreditRequest, int> service) : ControllerBase
{
    [HttpPost("{id:int}/approve")]
    public async Task<ActionResult<DetailsResult<CreditRequestDto>>> Approve(int id, [FromBody] DecisionInput input)
    {
        var item = await service.Details(id);
        if (item == null) return NotFound();
        if (item.Status != RequestStatus.Submitted)
        {
            ModelState.AddModelError(nameof(item.Status), "Only a submitted request can be approved.");
            return ValidationProblem(ModelState);
        }

        item.Status = RequestStatus.Approved;                                // …decide, stamp
        item.DecidedOn = DateTime.UtcNow;
        await service.Modify(item);
        await service.SaveChanges();                                         // no base controller here — save explicitly
        return await this.Details<CreditRequest, CreditRequestDto>(id) ?? NotFound();   // re-read → fresh navigations, the DTO, { "item": … }
    }
}
```

- **Keep the action typed `ActionResult<DetailsResult<TDto>>`.** `NotFound()`, `Forbid()` and
  `ValidationProblem(…)` convert to it, as above. `this.Details<…>(id)` answers `null` for a missing row, otherwise an
  `ActionResult` whose `Result` is the `OkObjectResult` (its `Value` stays `null`); from an `IActionResult` action
  return `(await this.Details<TEntity, TDto>(id))?.Result ?? NotFound()`.
- **Either form returns a 400 `ValidationProblemDetails` here.** `ModelState` + `ValidationProblem` as above, or
  `throw new EntityInputException<CreditRequest>(…) { InputErrors = { [nameof(item.Status)] = "…" } }` — the
  filter `ConfigureDefaultJsonOptions()` registers maps the exception on **any** action, so this controller
  and the generated one answer alike. Either message can be a translation key; only the exception adds `errorDetails`,
  with the args a translation fills in: `Errors = { new EntityInputError(nameof(item.Status), "…", new Dictionary<string, object?> { … }) }`.
  `InputErrors` is a view over `Errors`: fill one of them, and never write it while enumerating `Errors`.
  (`BadRequest(ModelState)` is a different body — a bare map, no `errors` wrapper.) That covers the write pipeline too: validators and preppers run inside
  the `service.Modify(item)` above, so a validator's errors — and a prepper that throws — land on the same
  filter rather than escaping as a 500. Catch it explicitly only to add context — and then
  catch the non-generic base `EntityInputException`, since a prepper guarding a *related* entity throws
  `EntityInputException<Product>`.
- **Write through `IEntityService`** — keeps preppers, primers and row security in play, so the action and the
  CRUD route cannot diverge.
- **The `Details(id)` result goes straight into `Modify`** — no need to clear its navigations. The read resolves
  a principal that appears twice in the graph to one instance. When a foreign key — on the entity or on a
  `Related()` child — was set to another key, the write drops the reference navigation still on the stored
  principal and takes the row out of that principal's loaded collections (the old assignee may still be in the
  graph as a child's author), so `item.AssigneeId = next` saves `next` (the saved `item` then carries
  `Assignee = null` — one reason the response is a re-read). A collection being saved is never
  changed, so a `Related()` child stays with the parent that lists it whatever its own parent key says — move it
  through the collections. **Clearing** a relation takes the navigation too
  (`item.AssigneeId = null; item.Assignee = null;`): an empty key beside a loaded navigation is what a body
  sending only the nested object looks like, so the navigation keeps deciding it.
- **Across graphs too.** Two entities read by separate `Details` calls each carry their own instance of a principal
  they share — two allocations of the same employee. The write reduces a reference it does not declare as written
  with the entity to its key, so modifying both in one save works. A navigation marked `[WriteNested]` is tracked as
  an object: there, the second instance throws *"…cannot be tracked because another instance with the same key
  value…"*, a 500, so clear it on each and keep its key (`source.Address = null; next.Address = null;`).
- **Answer with a re-read, exactly as `GET /{id}` would.** `this.Details<TEntity, TDto>(id)`
  (`Regira.Entities.Web.Controllers`) reads the row back through the service, maps it to the read DTO and
  wraps it as `{ "item": … }`, so a client reads `data.item` on every route and the SPA service needs no
  per-action unwrapping. The saved `item` is the wrong thing to return: its reference to a changed FK is
  gone (above) and it is the entity, not the DTO. `this.DetailsResult(dto)` wraps a DTO you already hold.
- ⚠️ **Where the transitioned fields live depends on who may write them.** *May anyone with PATCH rights set
  the state?* Keep `Status`/`DecidedOn` on `TInputDto` and let this controller be their real writer —
  excluding them without a restore makes every ordinary PATCH reset them to `null`/default (§Server-owned /
  immutable fields on update). *Only the gated action?* Take them off the DTO and follow §Role-gated
  transitions below. Fields nothing outside the entity pipeline writes (`Code`, computed totals) come off in
  both modes.
- Distinct route templates mean no collision — ASP.NET resolves `POST /credit-requests/{id}/approve` and the
  base controller's `PATCH /credit-requests/{id}` independently.
- **What follows the approval goes in a reactor, not after `SaveChanges()` here** —
  `e.React(x => x.Status, RequestStatus.Approved, …)` runs once the approval is committed, and also when the
  state is reached another way (entities.instructions §Step 9 → Reactors).

### Role-gated transitions (server-owned state)

When transitions are privileged — approve/reject for managers while any employee may edit their own request —
keeping `Status` on `TInputDto` hands every PATCH caller a state pen. Invert the pattern:

1. **Take the workflow fields off `TInputDto`** (`Status`, `DecidedOn`, decider ids). The role-gated action is
   now the only writer.
2. **Restore them in a prepper** so ordinary PUT/PATCH round-trips them untouched instead of resetting them, and
   start a create in the initial state, so no `Add` — an import, a job — creates a request already decided. It is
   guarded by a scoped flag the trusted writer flips, or the restore would also undo the action's own write.
   (A seeder that needs a later state seeds it in a second wave, as a trusted writer: flip the flag, re-read the
   rows `AsNoTracking()` and `Modify` them, not `Details(id)`: `entities.instructions` → *Seeding via
   IEntityService*.)
   That flag is why these fields are not `[ServerOwned]`: its restore has no bypass, so the action's
   `Modify` would be reverted too. A field only a trusted writer may set **on create** (a series id) takes the same
   guard: clear it on a create unless the flag is set, and restore it from `original` on every update.
   `[ServerOwned]` is no substitute here either: on create it keeps whatever the client sent. When the trusted
   write must still run the guard's derivations, scope the flag to that one field, or stamp the field after the
   sends with an `ExecuteUpdate` in the same transaction.

<!-- no-compile -->
```csharp
public sealed class WorkflowContext { public bool IsTrustedWriter { get; set; } }    // services.AddScoped

// registered via e.AddPrepper<CreditRequestGuard>(); original is the framework's archived-inclusive re-read
public class CreditRequestGuard(WorkflowContext workflow) : EntityPrepperBase<CreditRequest>
{
    public override Task Prepare(CreditRequest modified, CreditRequest? original, CancellationToken token = default)
    {
        if (workflow.IsTrustedWriter)
        {
            return Task.CompletedTask;
        }
        modified.Status = original?.Status ?? RequestStatus.Draft;          // an update keeps the stored state,
        modified.DecidedOn = original?.DecidedOn;                           // a create starts undecided
        return Task.CompletedTask;
    }
}
```

3. **Gate the action controller** (`[Authorize(Roles = "Manager")]` or a policy — spellings and policies in
   `Regira.Security` → security.instructions → *Roles end-to-end*) and flip the flag before writing:

<!-- no-compile -->
```csharp
workflowContext.IsTrustedWriter = true;
try
{
    item.Status = RequestStatus.Approved;
    item.DecidedOn = DateTime.UtcNow;
    await service.Modify(item);
    await service.SaveChanges();
}
finally
{
    workflowContext.IsTrustedWriter = false;
}
```

The flag lives as long as the scope, so left set it lets every later write in that scope past the guard — a second
request the same handler sends, every write a job makes from one scope. Hold it for the one write, as the `finally`
does. A seeder that stamps historical states is a trusted writer too — flip the same flag around its writes. A seeder or
job also has no signed-in user for the transition's role check: give its scope an explicit system flag
(`entities.blueprints` → *Model + current user*), never infer one from a missing `HttpContext`. The guard
stays in the prepper (not the controller) so *every* write path — CRUD PUT/PATCH, other services, future
endpoints — passes through it.

**Sent through the mediator** (§Entity operations outside a controller). `PatchCommand` and `SaveCommand` carry
only what `TInputDto` declares, so with the workflow fields off it (step 1) a transition cannot be a patch. Make the
transition a request of the app's own, whose handler is the trusted writer: it writes the fields through
`IEntityService` exactly as above, and the app's behaviours wrap it like every entity operation, since it declares its
entity and operation:

```csharp
using Microsoft.AspNetCore.Authorization;
using Regira.Entities.Mediator;                     // EntityOperation
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Web.Models;                   // DetailsResult<T>

public enum RequestStatus { Draft, Submitted, Approved }
public class CreditRequest : IEntity<int>
{
    public int Id { get; set; }
    public RequestStatus Status { get; set; }
    public DateTime? DecidedOn { get; set; }
}
public class CreditRequestDto { public int Id { get; set; } public RequestStatus Status { get; set; } public DateTime? DecidedOn { get; set; } }
public sealed class WorkflowContext { public bool IsTrustedWriter { get; set; } }

// a behaviour sees the approval as a Save of CreditRequest
public sealed record ApproveCreditRequest(int Id) : IEntityRequest<DetailsResult<CreditRequestDto>>
{
    Type IEntityRequest.EntityType => typeof(CreditRequest);
    EntityOperation IEntityRequest.Operation => EntityOperation.Save;
}

public class ApproveCreditRequestHandler(IEntityService<CreditRequest, int> service, WorkflowContext workflow, IEntitySender sender)
    : IEntityRequestHandler<ApproveCreditRequest, DetailsResult<CreditRequestDto>>
{
    public async Task<DetailsResult<CreditRequestDto>?> Handle(ApproveCreditRequest request, CancellationToken token = default)
    {
        var item = await service.Details(request.Id, token);
        if (item == null)
        {
            return null;                                                     // → 404
        }
        if (item.Status != RequestStatus.Submitted)
        {
            throw new EntityInputException<CreditRequest>("Only a submitted request can be approved.")
            {
                InputErrors = { [nameof(item.Status)] = "Only a submitted request can be approved." }
            };
        }

        workflow.IsTrustedWriter = true;                                     // the guard prepper lets this write through
        try
        {
            item.Status = RequestStatus.Approved;
            item.DecidedOn = DateTime.UtcNow;
            await service.Modify(item, token);
            await service.SaveChanges(token);
        }
        finally
        {
            workflow.IsTrustedWriter = false;                                // for this write only (above)
        }
        return await sender.Send(new DetailsQuery<CreditRequest, int, CreditRequestDto>(request.Id), token);   // what GET {id} answers
    }
}

public static class CreditWorkflowConfiguration
{
    public static IServiceCollection AddCreditWorkflow(this IServiceCollection services)
        => services
            .AddScoped<WorkflowContext>()
            .AddTransient<IEntityRequestHandler<ApproveCreditRequest, DetailsResult<CreditRequestDto>>, ApproveCreditRequestHandler>();
}

[ApiController, Route("credit-requests"), Authorize(Roles = "Manager")]
public class CreditRequestWorkflowController(IEntitySender sender) : ControllerBase
{
    [HttpPost("{id:int}/approve")]
    public async Task<ActionResult<DetailsResult<CreditRequestDto>>> Approve(int id)
    {
        var result = await sender.Send(new ApproveCreditRequest(id));
        if (result == null)
        {
            return NotFound();
        }
        return result;
    }
}
```

- **`EntityType` and `Operation` are the request's to declare** — `IEntityRequest` requires both, and a behaviour
  reads them to tell which entity and which operation it wraps. Implementing them explicitly keeps them off the
  record's own members, as the built-in requests do.
- The answer's `DetailsQuery` passes the behaviours too, as a read: an audit behaviour records the approval as a
  `Save` followed by a `Details`.
- The other route — the fields kept on `TInputDto` behind the guard prepper, the action flipping the flag and sending
  a `PatchCommand` or, for a create-time field, a `SaveCommand` — works too, but puts the fields back on the input DTO
  every caller binds, where the guard alone keeps a caller from setting them. Prefer the request.
- **A transition that also creates rows** — an approval that adds a decision row — does both in its handler, on the
  same scope's `DbContext`: a `SaveCommand` for the new row, `IEntityService.Modify` followed by `SaveChanges()` for
  the transition, and a transaction around them when they must succeed together (*Several sends in one transaction*).
  Hold the trusted-writer flag around the `Modify` only: a create sent while it is set keeps whatever its input carries.
- **Two deciders at once** — both load the pending row, both pass the state check, and the later save overwrites the
  first decision. Give the entity a concurrency token and compare the client's before the state check
  (*Workflow / state transitions* → *A race on the state*), so the loser gets a 409.

⚠️ **Gate the transition set, not only the fields.** The guard decides *who writes the fields*; which role may
reach which **state** is a second rule. When a generic action (`POST {id}/transitions` taking the target state)
reaches a state that a role-gated one (`POST {id}/cancel`) also reaches, the attribute on the gated action
protects nothing — the caller takes the other route. Put the role-per-target-state check in the one service
every transition goes through, and let the endpoint attributes only narrow it.

**An append-only history** (a status log, an audit trail of transitions) is the same guard on its own entity:
the workflow service is its only writer, so its validator refuses any create or update made without the
trusted-writer flag, the parent's input DTO leaves the collection out (one writer per save
path), and its controller exposes no `DELETE` (override it to return `405`).

## Entity operations outside a controller

<!-- how_to: key=entity-operations aliases=sender,ientitysender,mediator,mediatr,request,requests,handler,behavior,behaviour,minimal-api,operation,operations,transaction,transactions -->

*Opt-in — reach for it when code outside a controller needs what an endpoint answers, or the app already runs
MediatR.* Every generated endpoint sends a request through `IEntitySender` (package `Regira.Entities.Mediator`,
which `Regira.Entities.Web` brings): `DetailsQuery`, `ListQuery`, `SearchQuery`, `SaveCommand`, `PatchCommand`,
`DeleteCommand` in `Regira.Entities.Mediator.Requests`. A job, an import or the app's own minimal-API endpoint sends
the same requests and gets the endpoint's semantics — the paging defaults, the archived-inclusive update lookup, the
re-read after a save, the DTO mapping and the result envelope — where `IEntityService` gives entities and leaves those
to the caller. `UseEntities()` registers the sender; inject it like any scoped service:

```csharp
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;

public class Product : IEntityWithSerial
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public decimal Price { get; set; }
}
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } public decimal Price { get; set; } }
public class ProductInputDto { public int Id { get; set; } [Required, MaxLength(100)] public string? Title { get; set; } public decimal Price { get; set; } }

public class PriceImporter(IEntitySender sender)
{
    // checks the input's DataAnnotations, saves, re-reads and maps — what POST /products answers
    public async Task<ProductDto?> Import(ProductInputDto input, CancellationToken token)
        => (await sender.Send(new SaveCommand<Product, int, ProductDto, ProductInputDto>(input), token))?.Item;
}
```

- **The type list is the controller's.** `EntityControllerBase<Product, ProductDto, ProductInputDto>` sends
  `DetailsQuery<Product, int, ProductDto>`; a complex entity's `ListQuery` and `SearchQuery` take its search object,
  sort and includes types too; `SaveCommand`, `PatchCommand` and `DeleteCommand` never do, so a simple and a complex
  controller send the same write list. A list that matches no `For<>()` registration fails at its first send, naming what
  was registered.
- **The re-read is the endpoint's too:** `SetReadBehavior(...)` decides what `Item` carries here as well
  ([`entities.instructions.md`](./entities.instructions.md) → What a save answers with).
- **`null` means not found.** A refused write throws, as the write pipeline does: `EntityInputException`,
  `EntityForbiddenException`, `EntityNotFoundException`, `EntityConstraintException`, `EntityConcurrencyException`.
- **`SaveCommand` checks the input DTO first**, by the rules MVC judges a request body by — DataAnnotations and
  `IValidatableObject`, nested objects and collection items too, and the implicit `[Required]` on a non-nullable
  reference — and refuses with an `EntityInputException`. `[ValidateNever]` leaves a property out; MVC validator
  providers an app registers, and `SuppressImplicitRequiredAttributeForNonNullableReferenceTypes`, do not apply here.
  The controllers turn that off (`ValidateInput: false`), since MVC has answered an invalid body by then: the bases
  carry `[ApiController]`, which a subclass inherits, so it needs only its `[Route]` (repeating the attribute is
  harmless). The mapped endpoints keep it on, as no MVC ran. A patch's merged input is always checked.
- **`PatchCommand` without `SerializerOptions`** merges with `JsonSerializerDefaults.Web`, cycles ignored, enums by
  name or number. The endpoints pass the app's JSON options; a job whose patch relies on a converter of the app's own
  passes them too — `IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>.Value.JsonSerializerOptions`, or
  `Microsoft.AspNetCore.Http.Json.JsonOptions` for minimal APIs. The patch's keys are the input DTO's JSON names
  (camelCase under `ConfigureDefaultJsonOptions()`).
- **One entity per request.** A bulk write or a seed of many rows stays on `IEntityService` with one `SaveChanges()`
  (§Bulk insert / update).
- In a domain action, `this.Details<TEntity, TDto>(id)` (§Domain actions on an entity resource) already sends a
  `DetailsQuery`.

Below: *Replacing one operation for one entity*, *Several sends in one transaction*, *Behaviours around every
operation* and *Dispatching through a mediator library*.

### Replacing one operation for one entity

Register a closed handler for the request type; it answers in place of the default, for the endpoint and every other
sender alike, with no controller override. Deriving from the default handler keeps its behaviour:

```csharp
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Handlers;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Web.Models;

public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } public int Stock { get; set; } }

public interface IWarehouse { Task<int> Stock(int productId, CancellationToken token); }

// GET products/{id} — and a job's DetailsQuery — answers with the stock the warehouse holds now
public class ProductDetailsHandler(IServiceProvider services, IWarehouse warehouse)
    : DetailsHandler<Product, int, ProductDto>(services)
{
    public override async Task<DetailsResult<ProductDto>?> Handle(DetailsQuery<Product, int, ProductDto> request, CancellationToken token = default)
    {
        var result = await base.Handle(request, token);
        if (result != null)
        {
            result.Item.Stock = await warehouse.Stock(result.Item.Id, token);
        }
        return result;
    }
}

public static class ProductOperations
{
    public static IServiceCollection AddProductOperations(this IServiceCollection services)
        => services.AddTransient<IEntityRequestHandler<DetailsQuery<Product, int, ProductDto>, DetailsResult<ProductDto>>, ProductDetailsHandler>();
}
```

- **Which layer.** A rule about the data — who may write a row, what a field may hold — belongs in the write pipeline
  (preppers, validators, global filters), which every path runs, a direct `IEntityService` call included. A handler is
  for work that wraps the whole operation or changes what it answers; an endpoint (*Replacing one endpoint*, below) for
  HTTP.
- **A `PATCH` ends in the `SaveCommand` handler.** It merges and checks its input, then calls the handler a
  `SaveCommand<…>` of the same type list resolves to — the override, when one is registered — with
  `ValidateInput: false`. It is called, not sent, so the behaviours run once, around the patch. A change to how an
  entity saves overrides `SaveCommand<…>` alone; a `PatchCommand<…>` override is for what only a patch does.
- **A save does not run the `DetailsQuery` handler.** Its re-read calls the entity service, so what the handler adds is
  missing from the response of a save (`Stock` above is 0 there). When a save must answer it too, override
  `SaveCommand<…>` as well; that covers `PATCH`. How an SPA form keeps the value otherwise:
  `regira_modules.vue.entities` → `entities.signatures` → *A save whose answer leaves relations out*.
- **One type list each.** The sender resolves the exact type list a surface sends, so a handler for another one is
  never reached by the endpoints. Startup validation warns for such a handler of `DetailsQuery`, `ListQuery`,
  `SearchQuery`, `SaveCommand`, `PatchCommand` or `DeleteCommand`; an attachment request (*Changing an attachment
  operation*, below) and a request of the app's own go unchecked. A plain `For<Product>()` lists with the
  `SearchObject` record on its mapped endpoints and on `EntityControllerBase<Product, ProductDto, ProductInputDto>`, so
  a handler for `ListQuery<Product, int, SearchObject<int>, ProductDto>` is reported there; a controller on
  `EntityControllerBase<Product, int, SearchObject<int>, …>` sends that one, and reaches it.
- A request of the app's own — a record implementing `IEntityRequest<TResponse>` — works the same way: it has no
  default handler, so it needs a registered one, and its first send says so when it is missing. It declares the
  `EntityType` and `Operation` a behaviour reads; a worked one is §Role-gated transitions → *Sent through the
  mediator*.

### Changing an attachment operation

The routes `HasAttachments()` adds under an owner send requests too, from an attachment controller and from the
mapped routes alike, so one handler changes a route on both. `TLink` is the link entity:

| Route | Request | Default handler |
|---|---|---|
| `POST {objectId}/files` | `UploadAttachmentCommand<TLink, TDto, TInputDto>` | `UploadAttachmentHandler<,,>` |
| `PUT {objectId}/attachments/{id}` | `UpdateAttachmentCommand<TLink, TDto, TInputDto>` | `UpdateAttachmentHandler<,,>` |
| `PUT {objectId}/files/{id}` | `ReplaceAttachmentFileCommand<TLink, TDto>` | `ReplaceAttachmentFileHandler<,>` |
| `GET files/{id}`, `GET {objectId}/files/{*fileName}` | `AttachmentFileQuery<TLink>` | `AttachmentFileHandler<>` |
| `GET attachments/{id}`, both lists, `DELETE attachments/{id}` | `DetailsQuery`, `ListQuery`, `DeleteCommand` of `TLink` | the entity handlers |

```csharp
using Regira.Entities.Attachments.Models;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Handlers;
using Regira.Entities.Mediator.Requests;

// the owner implements IHasAttachments<ProductAttachment> and registers HasAttachments() (entities.instructions §Attachments)
public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductAttachment : EntityAttachment
{
    public ProductAttachment() => ObjectType = nameof(Product);
}
public class FileDownload
{
    public int Id { get; set; }
    public int LinkId { get; set; }
    public DateTime DownloadedOn { get; set; }
}
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<FileDownload> FileDownloads => Set<FileDownload>();
}

// both downloads of a product's file, on an attachment controller or mapped, and a job's AttachmentFileQuery: the
// file as the default handler serves it, and a row for each download served
public class ProductFileHandler(IServiceProvider services, AppDbContext db) : AttachmentFileHandler<ProductAttachment>(services)
{
    public override async Task<Attachment?> Handle(AttachmentFileQuery<ProductAttachment> request, CancellationToken token = default)
    {
        var file = await base.Handle(request, token);
        if (file != null)
        {
            db.FileDownloads.Add(new FileDownload { LinkId = request.Id, DownloadedOn = DateTime.UtcNow });
            await db.SaveChangesAsync(token);
        }
        return file;
    }
}

public static class ProductFileOperations
{
    public static IServiceCollection AddProductFileOperations(this IServiceCollection services)
        => services.AddTransient<IEntityRequestHandler<AttachmentFileQuery<ProductAttachment>, Attachment>, ProductFileHandler>();
}
```

- **Both downloads send `AttachmentFileQuery`** — the one by name finds the link first — so one override covers
  them. `null` answers 404.
- **The type list is the surface's.** `AttachmentFileQuery` names only the link, so a download override always
  matches. The other requests name the read DTO too, and the upload and the update the input DTO as well: an
  attachment controller's pair (`EntityAttachmentControllerBase<ProductAttachment>` sends `EntityAttachmentDto` and
  `EntityAttachmentInputDto`), and on mapped routes the link's `UseMapping` pair, else those two. No startup check
  covers a handler for the link, so one for another pair is skipped without a word.
- **A rule about the file stays on the link entity.** The allowed types, a size cap, who may attach: a validator on
  the link runs for every attachment write — upload, update, file replace and delete — and the owner's validator for
  the owner's own saves (`entities.instructions`
  → *Attachments*, the link-rule callout). A handler is for what wraps the operation, such as a log of downloads,
  which no write pipeline sees.

### Replacing one endpoint

A handler (above) changes what an operation answers — for the controller, the mapped endpoint and every other sender
at once — so a rule about the data belongs there. A plain `For<Product>()` lists and searches with the `SearchObject`
record on both surfaces: its list handler replaces `ListQuery<Product, int, SearchObject, ProductDto>`. A mapped
endpoint does the same for `For<Product, int>()`, whose controller base (`EntityControllerBase<Product, int,
SearchObject<int>, …>`) sends `SearchObject<int>`: a handler for that one does not reach the endpoint. Replace the
endpoint itself only for what belongs to HTTP: an attribute, a header, a status code, a parameter the request does not
carry.

**On a controller**, override the action. The generated actions are `virtual`, and the override inherits the verb and
route attributes and the parameters' binding attributes, so it declares only what it adds and delegates to `base`:

```csharp
using Microsoft.AspNetCore.Authorization;
using Regira.DAL.Paging;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Models;

public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } }
public class ProductInputDto { public int Id { get; set; } [Required] public string? Title { get; set; } }

[ApiController, Route("products")]
public class ProductController : EntityControllerBase<Product, ProductDto, ProductInputDto>
{
    // still GET products?q=…&page=…: the route and the query binding come from the base action
    [Authorize(Policy = "Catalog")]
    public override Task<ActionResult<ListResult<ProductDto>>> List(SearchObject so, PagingInfo pagingInfo)
    {
        Response.Headers.CacheControl = "private, max-age=60";
        return base.List(so, pagingInfo);
    }
}
```

- **Keep the signature exactly.** A method with another parameter list is no override but a new action, which
  inherits none of the base action's attributes: under `[ApiController]` its complex parameters bind from the body,
  so a search object beside `PagingInfo` makes `MapControllers()` throw at startup.
- The complex base has a second `List` and `Search` — `POST list` and `POST search`, with the search objects in the
  body — and each is overridden on its own.

**On mapped endpoints** there is no action to override: exclude the generated endpoint and map the app's own on the
entity's route group. Sending the same request keeps a handler override and the behaviours in play:

```csharp
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Regira.DAL.Paging;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Mapping.Mapster;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Web.Endpoints;

public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } }
public class ProductInputDto { public int Id { get; set; } [Required] public string? Title { get; set; } }

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}

public static class ShopConfiguration
{
    public static EntityServiceCollection<AppDbContext> AddShop(this IServiceCollection services)
        => services
            .UseEntities<AppDbContext>(o =>
            {
                o.UseDefaults();
                o.UseMapsterMapping();                                  // the mapper UseMapping configures
            })
            .For<Product>(e =>
            {
                e.UseMapping<ProductDto, ProductInputDto>();
                e.Endpoints(o => o.Exclude(EntityEndpoint.List));          // GET products is the app's own below
            });

    public static IEndpointRouteBuilder MapShop(this IEndpointRouteBuilder app)
    {
        app.MapEntityEndpoints(o => o.ConfigureGroup<Product>(products => products
            .MapGet("", async (IEntitySender sender, HttpContext http, string? q, int? page, int? pageSize) =>
            {
                http.Response.Headers.CacheControl = "private, max-age=60";
                var paging = new PagingInfo { Page = page ?? 1, PageSize = pageSize };
                return Results.Ok(await sender.Send(new ListQuery<Product, int, SearchObject, ProductDto>(new SearchObject { Q = q }, paging)));
            })
            .WithMetadata(new EntityEndpointMetadata(typeof(Product), EntityEndpoint.List))));
        return app;
    }
}
```

- **Exclude first.** Without `o.Exclude(…)` two endpoints share the route, and every request to it fails as ambiguous.
  `EntityEndpoint.List` covers `GET` and, on a complex entity, `POST list`; `EntityEndpoint.Search` covers both
  searches.
- **The group's exception filter applies**, so the endpoint answers a refused write with the 400, 403, 404 and 409 bodies
  the mapped ones use, without an `AddEndpointFilter` of its own.
- **Add the metadata.** A write-authorization policy keys on `EntityEndpointMetadata` (§Role-gated write
  authorization filter → *On mapped endpoints*); without it the policy cannot tell the endpoint's entity, and refuses
  it unless it is a `GET`.
- **The endpoint binds its own parameters.** The mapped endpoints' query binder is not public, so take what the
  endpoint needs as parameters (`q`, `page`, `pageSize` above) or `[AsParameters]` of a type of the app's own.

### Several sends in one transaction

Each send saves on its own, in EF's own transaction. A unit of work spanning several sends — an assignment that
updates the asset and adds an assignment row — is the application's: open the transaction on the request's
`DbContext`, inside the execution strategy, and send inside it. A row no client may send, such as a history row
written with every save of its parent, is written by the parent's prepper instead (*Writing to a related entity from a
prepper*).

```csharp
using Microsoft.EntityFrameworkCore;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;

public class Shelf : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } public int Stock { get; set; } }
public class ShelfDto { public int Id { get; set; } public string? Title { get; set; } public int Stock { get; set; } }
public class ShelfInputDto { public int Id { get; set; } public string? Title { get; set; } public int Stock { get; set; } }
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options);

// the context type AddDbContext registered — DI resolves AppDbContext, never the base DbContext — and the one the entity
// services of this scope write through
public class StockMove(AppDbContext db, IEntitySender sender)
{
    public async Task Move(ShelfInputDto from, ShelfInputDto to, CancellationToken token)
    {
        // a retrying strategy (EnableRetryOnFailure) replays the whole unit, so the transaction starts inside it
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();   // a replay must not reuse what the failed attempt tracked
            await using var tx = await db.Database.BeginTransactionAsync(token);
            await sender.Send(new SaveCommand<Shelf, int, ShelfDto, ShelfInputDto>(from), token);
            await sender.Send(new SaveCommand<Shelf, int, ShelfDto, ShelfInputDto>(to), token);
            await tx.CommitAsync(token);
        });
    }
}
```

A retrying strategy runs the lambda again on the same `DbContext`, whose change tracker still holds the failed
attempt's rows: clear it first, as above.

The handlers resolve their services from the scope the sender came from, so every send writes through that same
`DbContext` and joins its transaction — and a later send's preppers and validators see the rows an earlier one saved.
A value every send must carry but no client may set (a series id) comes from a scoped context the caller sets and a
prepper reads, or from an `ExecuteUpdate` after the sends in the same transaction (*Role-gated transitions*).
A `PatchCommand` in such a unit takes the app's JSON options, which merge the patch into the stored row. Those options
leave nulls out, so serialize the patch itself with options that write them, or a `null` meant to clear a field sends
nothing:

```csharp
// options: IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>.Value.JsonSerializerOptions (minimal APIs: Http.Json.JsonOptions)
// var patchOptions = new JsonSerializerOptions(options) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };   // System.Text.Json.Serialization
// var patch = JsonSerializer.SerializeToElement(new { endDate = DateTime.UtcNow, note = (string?)null }, patchOptions);
// await sender.Send(new PatchCommand<Assignment, int, AssignmentDto, AssignmentInputDto>(id, patch, options), token);
```
 A send that throws leaves the transaction uncommitted, and disposing `tx`
rolls back the sends before it. Reactors wait for `CommitAsync`, and a rolled-back unit fires none (*Reactors* in
`entities.instructions`).

An empty patch (`JsonDocument.Parse("{}").RootElement`) is a full update: every property is marked modified, primers
stamp `LastModified` and the token, normalizers, preppers and validators run, and Modified reactors fire. It is how to
recompute a derived value through the mediator:

```csharp
using System.Text.Json;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;

public class Shelf : IEntityWithSerial { public int Id { get; set; } public int Stock { get; set; } }
public class ShelfDto { public int Id { get; set; } public int Stock { get; set; } }
public class ShelfInputDto { public int Id { get; set; } public int Stock { get; set; } }

public class ShelfRecompute(IEntitySender sender)
{
    public async Task Recompute(int id, CancellationToken token)
    {
        using var empty = JsonDocument.Parse("{}");
        await sender.Send(new PatchCommand<Shelf, int, ShelfDto, ShelfInputDto>(id, empty.RootElement), token);
    }
}
```

A handler override opens no transaction. One that must span two saves joins any open transaction
(`Database.CurrentTransaction` or `Transaction.Current`) and begins its own only when none is open.

### Overlap rule under concurrency

An overlap validator (no two bookings of one room overlap) checks, then the save inserts, so two simultaneous
requests can both pass it. Take the booked rooms' locks first, in a transaction the save joins: the second request
waits at its `ExecuteUpdate`, and its validator then sees the first booking.

```csharp
using System.Text.Json;
using System.Transactions;
using Microsoft.EntityFrameworkCore;
using Regira.Entities.Attributes;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Handlers;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Models;

public class MeetingRoom : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } [ServerOwned] public int BookingVersion { get; set; } }
public class Reservation : IEntityWithSerial
{
    public int Id { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public ICollection<ReservationRoom>? Rooms { get; set; }
}
public class ReservationRoom : IEntityWithSerial { public int Id { get; set; } public int ReservationId { get; set; } public int MeetingRoomId { get; set; } }
public class ReservationDto { public int Id { get; set; } public DateTime Start { get; set; } public DateTime End { get; set; } }
public class ReservationRoomInputDto { public int Id { get; set; } public int MeetingRoomId { get; set; } }
public class ReservationInputDto
{
    public int Id { get; set; }
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public ICollection<ReservationRoomInputDto>? Rooms { get; set; }
}
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<MeetingRoom> MeetingRooms => Set<MeetingRoom>();
}

public class RoomLock(AppDbContext db)
{
    public async Task<T> Run<T>(int reservationId, IEnumerable<int> requested, Func<Task<T>> save, CancellationToken token)
    {
        var roomIds = requested.Distinct().ToList();
        if (db.Database.CurrentTransaction != null || Transaction.Current != null)
        {
            // a unit of several sends: lock inside it, and the lock holds until that unit commits
            await Lock(reservationId, roomIds, token);
            return await save();
        }
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();    // a retry starts from a clean context
            await using var tx = await db.Database.BeginTransactionAsync(token);
            await Lock(reservationId, roomIds, token);
            var result = await save();   // preppers, the overlap validator and SaveChanges, inside the transaction
            await tx.CommitAsync(token); // a refused write throws past this line, and disposing tx rolls back
            return result;
        });
    }

    // a write on each room the booking asks for or already holds (a save without rooms keeps the stored ones), in one
    // statement: its lock holds until the commit (SQLite locks the whole database)
    private Task Lock(int reservationId, List<int> roomIds, CancellationToken token)
    {
        var stored = db.Set<ReservationRoom>().Where(x => x.ReservationId == reservationId).Select(x => x.MeetingRoomId);
        return db.MeetingRooms.Where(r => roomIds.Contains(r.Id) || stored.Contains(r.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.BookingVersion, r => r.BookingVersion + 1), token);
    }
}

// POST, POST save and PUT
public class ReservationSaveHandler(IServiceProvider services, RoomLock rooms)
    : SaveHandler<Reservation, int, ReservationDto, ReservationInputDto>(services)
{
    public override Task<SaveResult<ReservationDto>?> Handle(SaveCommand<Reservation, int, ReservationDto, ReservationInputDto> request, CancellationToken token = default)
        => rooms.Run(request.Id != 0 ? request.Id : request.Input.Id, request.Input.Rooms?.Select(r => r.MeetingRoomId) ?? [],
            () => base.Handle(request, token), token);
}

// PATCH: the locks come before the merge reads the stored booking, so two patches at once of a booking that holds a
// room merge in turn, the second from what the first committed (without a stored room nothing makes them wait: a
// concurrency token covers that). The rooms it moves the booking to are in the patch, an array a merge patch replaces
// whole. The save the patch ends in runs ReservationSaveHandler too, which locks again inside this transaction.
public class ReservationPatchHandler(IServiceProvider services, RoomLock rooms)
    : PatchHandler<Reservation, int, ReservationDto, ReservationInputDto>(services)
{
    public override Task<SaveResult<ReservationDto>?> Handle(PatchCommand<Reservation, int, ReservationDto, ReservationInputDto> request, CancellationToken token = default)
        => rooms.Run(request.Id, RoomIds(request.Patch), () => base.Handle(request, token), token);

    // the input DTO's JSON names; a malformed patch locks no extra room, and the base handler refuses it
    private static List<int> RoomIds(JsonElement patch)
    {
        var ids = new List<int>();
        if (patch.ValueKind == JsonValueKind.Object && patch.TryGetProperty("rooms", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var room in list.EnumerateArray())
            {
                if (room.ValueKind == JsonValueKind.Object && room.TryGetProperty("meetingRoomId", out var id)
                    && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var roomId))
                {
                    ids.Add(roomId);
                }
            }
        }
        return ids;
    }
}

public static class ReservationOperations
{
    public static IServiceCollection AddReservationOperations(this IServiceCollection services)
        => services
            .AddScoped<RoomLock>()
            .AddTransient<IEntityRequestHandler<SaveCommand<Reservation, int, ReservationDto, ReservationInputDto>, SaveResult<ReservationDto>>, ReservationSaveHandler>()
            .AddTransient<IEntityRequestHandler<PatchCommand<Reservation, int, ReservationDto, ReservationInputDto>, SaveResult<ReservationDto>>, ReservationPatchHandler>();
}
```

`BookingVersion` is an `int` column on the booked resource, there only to be written: leave it off the
room's `TInputDto` and mark it `[ServerOwned]`, so a room edit keeps it. The handlers answer for every
sender (*Replacing one operation for one entity* above): the endpoints, a mapped endpoint and a job alike, so no
controller override is needed. `RoomLock` takes the `AppDbContext` the entity services write through, so the save
joins its transaction, and a send inside an open transaction (*Several sends in one transaction* above) locks inside
it. On PostgreSQL an exclusion constraint refuses the overlap without code (`entities.instructions` → *Step 8*).

### Behaviours around every operation

An `IEntityPipelineBehavior<,>` registered as an open generic runs around every request sent through `IEntitySender` —
caching, or a log of the operation itself, reads and refused attempts included. What the endpoint refuses before it
sends the request is not seen: a 401 or 403 from an authorization policy, a controller's automatic 400 for an
invalid body, a request that does not bind, a download by file name (`{objectId}/files/{fileName}`) up to the link it names (it looks the link up first, so a name without one answers 404 unseen), and an upload refused by `AcceptFile` or `MaxUploadSize`; to log a refused file type, check it in a validator on the attachment link instead of `AcceptFile`. A
write through `IEntityService` (a seeder, a job) passes it by too; a repository override sees those
(`entities.instructions` → *Seeing every read and write once*):

```csharp
using Microsoft.Extensions.Logging;
using Regira.Entities.Mediator.Abstractions;

public class OperationLog<TRequest, TResponse>(ILogger<OperationLog<TRequest, TResponse>> logger)
    : IEntityPipelineBehavior<TRequest, TResponse>
    where TRequest : IEntityRequest<TResponse>
{
    public async Task<TResponse?> Handle(TRequest request, EntityRequestDelegate<TResponse> next, CancellationToken token = default)
    {
        try
        {
            return await next();
        }
        finally
        {
            logger.LogInformation("{Operation} {Entity}", request.Operation, request.EntityType.Name);
        }
    }
}

public static class OperationLogging
{
    public static IServiceCollection AddOperationLog(this IServiceCollection services)
        => services.AddTransient(typeof(IEntityPipelineBehavior<,>), typeof(OperationLog<,>));
}
```

**Around one request type**, register the behaviour closed. It runs for that type list alone, in the same
registration order as the open ones:

```csharp
using Microsoft.Extensions.Logging;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Web.Models;

public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } }

// every attempt to delete a product — failed and not-found ones included — whatever sent it
public class ProductDeleteLog(ILogger<ProductDeleteLog> logger)
    : IEntityPipelineBehavior<DeleteCommand<Product, int, ProductDto>, DeleteResult<ProductDto>>
{
    public async Task<DeleteResult<ProductDto>?> Handle(DeleteCommand<Product, int, ProductDto> request,
        EntityRequestDelegate<DeleteResult<ProductDto>> next, CancellationToken token = default)
    {
        var outcome = "failed";
        try
        {
            var result = await next();
            outcome = result == null ? "not found" : "deleted";
            return result;
        }
        finally
        {
            logger.LogInformation("Delete of product {Id}: {Outcome}", request.Id, outcome);
        }
    }
}

public static class ProductDeleteLogging
{
    public static IServiceCollection AddProductDeleteLog(this IServiceCollection services)
        => services.AddTransient<IEntityPipelineBehavior<DeleteCommand<Product, int, ProductDto>, DeleteResult<ProductDto>>, ProductDeleteLog>();
}
```

- **A closed behaviour's type list is the surface's**, matched exactly as a handler's is (*One type list each*,
  above), and no startup check covers it. A `PATCH` sends a `PatchCommand` and calls its save, so a behaviour on
  `SaveCommand<…>` alone misses it: register one on `PatchCommand<…>` too.
- **A behaviour wraps the request it is given.** `next()` takes no request, so changing what is saved or asked is a
  handler's job (*Replacing one operation for one entity*).
- Behaviours run in registration order, open and closed ones alike, the first registered outermost. `Duration` spans them all and is written on
  the result returned when it is an `IEntityResult`, as the built-in envelopes are; a request of the app's own that
  answers with another type gets none. A cache hands out a copy (`cached with { }`), not the instance it keeps, or
  every hit — parallel ones too — rewrites the shared instance.
- **What follows a committed write is a reactor's job**, not a behaviour's: a reactor runs once the save commits,
  whatever path wrote; a behaviour sees only the requests sent, and an attempt the pipeline then refused
  (entities.instructions §Step 9 → Reactors).
- **A behaviour that writes to the database** — an audit row per operation — writes through a scope of its own
  (`IServiceScopeFactory.CreateAsyncScope()`, so its own `DbContext`), not the request's. A save refused at
  `SaveChanges()`, a 409, leaves the request's `DbContext` tracking the refused change, so a `SaveChanges()` there
  sends it again: the audit row fails with it, and a raw `DbContext.SaveChangesAsync()` turns the 409 into a 500. (A
  400 from a validator or a prepper takes back what the write tracked: `entities.instructions` → *What a refusal leaves
  behind*.) Its own scope also keeps the audit row of an
  operation that failed, which is usually what an audit is for.

### Dispatching through a mediator library

To run every entity request inside an app's own mediator pipeline — logging, tracing, authorization, a unit of work
around the generated endpoints as around the app's other requests — replace the `IEntitySender` registration with a
sender that sends through the library. Three small types do it; with MediatR:

```csharp
using MediatR;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Regira.Entities.Mediator;
using Regira.Entities.Mediator.Abstractions;

// one message for every entity request; Run sends it on to the in-house sender, typed
public sealed record EntityMessage(IEntityRequest Request, Func<IEntitySender, CancellationToken, Task<object?>> Run) : IRequest<object?>;

public class EntityMessageHandler(IServiceProvider services) : IRequestHandler<EntityMessage, object?>
{
    public Task<object?> Handle(EntityMessage message, CancellationToken token)
        => message.Run(ActivatorUtilities.CreateInstance<EntitySender>(services), token);
}

public class MediatREntitySender(ISender mediator) : IEntitySender
{
    public async Task<TResponse?> Send<TResponse>(IEntityRequest<TResponse> request, CancellationToken token = default)
        => (TResponse?)await mediator.Send(new EntityMessage(request, async (inner, t) => await inner.Send(request, t)), token);
}

// one of the app's behaviours: it reads the entity request on the message to tell a read from a write
public class WriteLog<TRequest, TResponse>(ILogger<WriteLog<TRequest, TResponse>> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        if (request is EntityMessage { Request.Operation: EntityOperation.Save or EntityOperation.Patch or EntityOperation.Delete } message)
        {
            logger.LogInformation("{Operation} {Entity}", message.Request.Operation, message.Request.EntityType.Name);
        }
        return await next();
    }
}

// in the app's registration, before or after UseEntities()
public static class EntityMediatR
{
    public static IServiceCollection AddEntityMediatR(this IServiceCollection services)
    {
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<EntityMessage>());
        services.AddTransient(typeof(IPipelineBehavior<,>), typeof(WriteLog<,>));
        services.Replace(ServiceDescriptor.Scoped<IEntitySender, MediatREntitySender>());
        return services;
    }
}
```

- **What stays the same:** the closed-handler override, the `IEntityPipelineBehavior`s and `Duration` — the
  message's handler ends in the same `EntitySender` that `UseEntities()` registers.
- **Keep the message one closed type.** A generic one needs an open-generic handler registration, and the container
  resolves a closed service from the last open-generic registration of its type, so it would shadow the app's own
  open-generic handlers or be shadowed by them. Another library follows the same shape: one message, one handler
  that calls `Run`, and a sender that sends the message.
- **MediatR's version is the app's choice, by licence.** MediatR 13 and later are commercially licensed and need the
  app's licence key; an app without one pins **MediatR 12.5.0**, the last Apache-2.0 release — the one package where
  "install the latest stable" does not apply.
- ⚠️ **Let the entity exceptions through.** A behaviour that rethrows `EntityInputException`,
  `EntityConstraintException`, `EntityConcurrencyException`, `EntityForbiddenException` or `EntityNotFoundException`
  wrapped in an exception of its own turns the endpoint's 400, 403, 404 and 409s into 500s.
- A behaviour that opens a transaction around a write defers the reactors to its commit — the reactor rule
  (entities.instructions §Step 9 → Reactors).

## Mapped entity endpoints (no controllers)

*Opt-in — for an app that wants no controller classes.* `app.MapEntityEndpoints()` (`Regira.Entities.Web.Endpoints`)
maps every entity registered through `For<>()` as minimal-API endpoints: the controllers' route table, request bodies
and response envelopes (entities.instructions §Step 13), and the attachment routes under an owner that
`HasAttachments()` registered. Each endpoint sends the request the matching controller action sends (§Entity operations
outside a controller), so handler overrides, behaviours and a replaced sender apply alike. The options on a registration
say how its entity maps:

```csharp
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Mapping.Mapster;
using Regira.Entities.Web.Endpoints;

public class Product : IEntityWithSerial { public int Id { get; set; } public string? Title { get; set; } }
public class ProductDto { public int Id { get; set; } public string? Title { get; set; } }
public class ProductInputDto { public int Id { get; set; } [Required] public string? Title { get; set; } }
public class AuditLog : IEntityWithSerial { public int Id { get; set; } public string? Message { get; set; } }

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
}

public static class ShopServiceConfiguration
{
    public static EntityServiceCollection<AppDbContext> AddShop(this IServiceCollection services)
        => services
            .UseEntities<AppDbContext>(o =>
            {
                o.UseDefaults();
                o.UseMapsterMapping();                                  // the mapper UseMapping configures
            })
            .For<Product>(e =>
            {
                e.UseMapping<ProductDto, ProductInputDto>();          // the DTO pair the endpoints answer with and bind
                e.Endpoints(o => o.Exclude(EntityEndpoint.Delete));   // trim the set
            })
            .For<AuditLog>(e => e.Endpoints(o => o.Disable()));      // keep it off the surface
}
```

```csharp
using Microsoft.AspNetCore.Builder;                 // RequireAuthorization() — implicit in a Web SDK project
using Regira.Entities.Web.Endpoints;

app.MapEntityEndpoints().RequireAuthorization();   // GET/POST products, PUT/PATCH products/{id}, … — one policy for all
```

- **Every mapped entity declares its DTO pair** — `e.UseMapping<TDto, TInputDto>()`, or `e.Endpoints(o => o.UseDtos<TDto,
  TInputDto>())` when the maps are configured elsewhere; `o.UseDtos<Product, Product>()` serves the entity as itself.
  Without one, mapping throws at startup: there is no fallback to the entity, which would put every column on the wire.
- **The route** is the kebab-case plural of the entity's name, the same spelling `scaffold.mjs` derives on the client:
  `InterventionType` → `intervention-types`. A `y` after a consonant becomes `ies` (`Priority` → `priorities`); `s`,
  `x`, `z`, `ch` and `sh` take `es` (`TicketStatus` → `ticket-statuses`, `Box` → `boxes`); anything else takes `s`, so
  an irregular noun comes out regular (`Person` → `persons`) — set `o.Route = "people"` for it.
  `app.MapEntityEndpoints(o => o.Prefix = "api")` puts every route under a base path.
- **Per entity:** `o.Exclude(…)` trims the set, `o.AllowAnonymous(…)` opens chosen endpoints (public reads, §Role-gated
  write authorization filter; the downloads an `<img>` loads, §Public (anonymous) attachment downloads), `o.Disable()` leaves the entity out, and
  `app.MapEntityEndpoints(o => o.ConfigureGroup<Product>(g => g.RequireAuthorization("Editors")))` adds a policy for one
  entity. It adds to the policy on the returned group rather than replacing it: a caller must pass both.
  `o.RequireAuthorization(EntityEndpoint.Modify, "Editors")` adds one for a single endpoint. `POST` is an upsert by
  default — a body with a stored `Id` updates that row — so a role that may create may update; `o.CreateOnly = true`
  answers any body that carries an id, stored or not, with a 400 on `Id`, and `POST /save` stays an upsert to secure like `PUT`.
- **Controllers and mapped endpoints mix.** An entity whose `EntityControllerBase` subclass MVC discovers is left to its
  controller (logged), and so is an attachment link with an attachment controller, so an app moves one entity at a time.
  A second `app.MapEntityEndpoints(o => o.Prefix = "v2")` maps the same set again under its own prefix, as a second API
  version would.
- **What differs from a controller.** The input DTO's DataAnnotations are checked by the request, with the 400 of a
  validator's refusal (`errorDetails` included) rather than MVC's automatic one. A missing row answers a `ProblemDetails`
  404. JSON is `System.Text.Json` only — a host on `AddNewtonsoftJson` keeps its controllers. The upload routes skip
  antiforgery validation unless `o.UploadAntiforgery = true`, since an API client sends no token. A multipart form post
  needs no CORS preflight, so a **cookie-authenticated** app sets it and calls `builder.Services.AddAntiforgery()`; a
  bearer-token app leaves it off. `o.MaxUploadSize` (bytes) refuses a larger request, and
  `o.AcceptFile = (fileName, contentType) => …` refuses a file with a 400 on `file`: both values are the client's word,
  so the host still checks the content where it matters and serves files a browser must not run as downloads.
- **The query string** binds the search object's scalar and collection properties — `ids=1&ids=2` or `ids[0]=1`,
  invariant culture, enums by name in any case — and `includes` / `sortBy` on a complex entity. A property of a complex
  type does not bind, and MVC's binding attributes are not read: a property marked `[BindNever]` binds here, and one
  renamed with `[FromQuery(Name = …)]` binds by its own name. A value that does not convert answers 400, keyed by the
  property.
- **Attachments** map under the owner's route with the attachment controller's sub-routes, so the app writes no
  attachment controller. Only the `int`-keyed link shape (`IHasAttachments<TLink>`) maps; an owner with another key
  type is logged and keeps an attachment controller. `UseAttachmentUris()` links the DTO `Uri` to the mapped download —
  for an owner mapped twice, to its first mapping, since endpoint names are global.
- **An endpoint of the app's own** sends its request through `IEntitySender`. Mapped outside the entity groups — on
  `app` itself — it takes `.AddEndpointFilter<EntityExceptionEndpointFilter>()` for the 400, 403, 404 and 409 bodies
  the mapped endpoints answer with. Mapped inside one, through `ConfigureGroup<TEntity>()`, it already has the filter, which the
  group `MapEntityEndpoints()` returns carries.
- **Write authorization** is a policy on the group, not a controller filter: §Role-gated write authorization filter →
  *On mapped endpoints*.

## Validators with FluentValidation

`Regira.Entities.Validation.FluentValidation` runs `AbstractValidator<T>` rules as the write pipeline's validator
stage (entities.instructions §Step 8 → Validators): after every prepper, on `DELETE` too, with every error in one 400.
Add the package and call `UseFluentValidation` inside `UseEntities()`:

```csharp
using FluentValidation;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Validation.FluentValidation;

public enum OrderStatus { Pending, Shipped, Delivered }

public class Customer : IEntityWithSerial
{
    public int Id { get; set; }
    [MaxLength(64)] public string? Name { get; set; }
}

public class Order : IEntityWithSerial
{
    public int Id { get; set; }
    [MaxLength(20)] public string? Code { get; set; }
    public int CustomerId { get; set; }
    public OrderStatus Status { get; set; }
    public ICollection<OrderLine>? Lines { get; set; }
}

public class OrderLine : IEntityWithSerial
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int Quantity { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();
}

public static class OrderStatusRules
{
    public static bool CanMove(OrderStatus from, OrderStatus to) => to >= from;
}

public class OrderValidator : AbstractValidator<Order>
{
    public OrderValidator(AppDbContext db)
    {
        // other rows: Code's shape (required, length) is the input DTO's DataAnnotations, checked before the preppers
        RuleFor(x => x.Code)
            .MustAsync(async (order, code, ct) => !await db.Orders.AnyAsync(o => o.Code == code && o.Id != order.Id, ct))
            .WithMessage("Code is taken");

        // db skips row security; on net10.0 the archived filter still applies. With scoped reads, check through the filtered read service (entities.instructions §Step 8 → Validators)
        RuleFor(x => x.CustomerId)
            .MustAsync((id, ct) => db.Customers.AnyAsync(c => c.Id == id, ct))
            .WithMessage(x => $"Customer {x.CustomerId} does not exist");

        // a Related() collection is validated through its parent — keys like Lines[1].Quantity
        RuleForEach(x => x.Lines).ChildRules(line => line.RuleFor(l => l.Quantity).GreaterThan(0));

        RuleFor(x => x.Status)
            .Must((_, status, ctx) => ctx.GetOriginal() is not { } stored || OrderStatusRules.CanMove(stored.Status, status))
            .WithMessage("Status change not allowed");

        RuleSet(EntityRuleSets.Remove, () =>
            RuleFor(x => x.Status).NotEqual(OrderStatus.Shipped).WithMessage("A shipped order cannot be deleted"));
    }
}

public static class OrderServiceConfiguration
{
    public static EntityServiceCollection<AppDbContext> AddOrders(this IServiceCollection services)
        => services
            .UseEntities<AppDbContext>(o =>
            {
                o.UseDefaults();
                // registers the assembly's validators (scoped, so they can take the DbContext)
                o.UseFluentValidation(typeof(OrderValidator).Assembly);
            })
            .For<Order>(e => e.Related(x => x.Lines))
            .For<Customer>();
}
```

- **Scope** — an `AbstractValidator<T>` checks every entity that is, derives from or implements `T`, like an
  `IEntityValidator<T>`: `AbstractValidator<IHasTenantId>` checks every tenant-owned entity, and
  `AbstractValidator<Party>` a `Person` saved through any service. Several validators of one type all run — so a
  `PersonValidator` that calls `Include(new PartyValidator())` in an assembly that also holds `PartyValidator` runs
  the `Party` rules twice for a `Person`, and each message appears twice: rely on the scope rule instead of `Include`.
- **A rule set per write** — `Add` and `Modify` run the rules outside any rule set plus `EntityRuleSets.Add` or
  `EntityRuleSets.Modify`; `Remove` runs `EntityRuleSets.Remove` alone, against the row as stored, so the shape
  rules and their lookups stay off a delete and a delete by key is judged by the row's state. A rule for inserts
  only goes in `RuleSet(EntityRuleSets.Add, …)`.
- **The write, from any rule** — `ctx.GetOriginal()` is the stored row on `Modify` (`null` otherwise) and
  `ctx.GetOperation()` the write, read from the `ValidationContext<T>` a three-argument `Must` receives. A child
  validator shares that context data; its `GetOriginal()` answers `null` unless its `T` is the entity's type.
- **Async** — rules always run through `ValidateAsync`, so `MustAsync` against the `DbContext` works; it runs
  once per item, like a prepper (§Bulk insert / update).
- **Only errors refuse** — `Severity.Warning` and `Severity.Info` failures neither block the save nor reach the
  response. Keys are FluentValidation's property names; a rule on the whole object (`RuleFor(x => x)`) uses `""`.
- **The message is the error's message** — a text, or a translation key a client pairs with its own messages
  (entities.instructions §Step 8 → Validators): `.LessThanOrEqualTo(10_000).WithMessage("ValueTooLarge")`. The
  values the message was formatted with go out as the args (`{ComparisonValue}`, `{MaxLength}`) — all but the
  attempted `{PropertyValue}`, which can be a password.
- **Entities, not input DTOs** — this stage checks the entity the pipeline writes. DataAnnotations on `TInputDto`
  keep producing ASP.NET's own 400 before the pipeline runs.

## Role-gated write authorization filter

<!-- how_to: key=write-authorization-filter aliases=write-authorization,role-gated-writes,action-filter,authorization-filter,readonly-role,delete,admin,admins,administrator,role,roles,authorize,permission -->

*Everyone signed in may read; only some roles may write.* `[Authorize(Roles = …)]` cannot express it — it
gates a controller's reads too — so the tier goes in one global filter. It **fails closed**: a write to a
controller it has no entry for is refused and logged, so a controller added later, or one named differently
than the list expects, shows up as a 403 the first time anyone writes through it, never as an open door.

It is an **authorization filter**, so it runs before model binding: an unauthorized write gets its 401 or 403
whatever its body holds, where an action filter runs after `[ApiController]`'s model validation and answers a
malformed body with a 400 listing the model's fields:

<!-- no-compile -->
```csharp
using Microsoft.AspNetCore.Authorization;              // IAllowAnonymous
using Microsoft.AspNetCore.Http;                       // HttpMethods
using Microsoft.AspNetCore.Mvc;                        // ChallengeResult, ForbidResult
using Microsoft.AspNetCore.Mvc.Controllers;            // ControllerActionDescriptor
using Microsoft.AspNetCore.Mvc.Filters;                // IAsyncAuthorizationFilter, AuthorizationFilterContext
using Microsoft.Extensions.Logging;
using Regira.Security.Authentication.Jwt.Extensions;   // FindRoles() — package Regira.Security.Authentication

// builder.Services.AddControllers(o => o.Filters.Add<WriteAuthorizationFilter>());
public class WriteAuthorizationFilter(ILogger<WriteAuthorizationFilter> logger) : IAsyncAuthorizationFilter
{
    // Keyed on the controller TYPE: a renamed or mistyped controller fails to compile instead of going ungated.
    // Every controller that takes writes has an entry — an attachment controller is a controller of its own.
    // An empty array lets any signed-in user write: the account controllers' auth/validate and auth/refresh are
    // guarded POSTs every user must reach, whatever the role.
    private static readonly Dictionary<Type, string[]> WriteRoles = new()
    {
        [typeof(ProductController)] = ["Administrator", "Editor"],
        [typeof(ProductAttachmentController)] = ["Administrator", "Editor"],
        [typeof(AccountController)] = [],
        [typeof(PasswordController)] = [],
        [typeof(UsersController)] = ["Administrator"],     // POST users creates an account
    };

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var action = context.ActionDescriptor as ControllerActionDescriptor;
        var method = context.HttpContext.Request.Method;

        // Reads: every GET, plus the two POST query overloads (POST list, POST search). Everything else writes —
        // including the attachment controller's upload/replace and any custom action, which is the safe default.
        var isRead = HttpMethods.IsGet(method)
            || (HttpMethods.IsPost(method) && action?.ActionName is "List" or "Search");

        // A write is public only when its ACTION says so: sign-in, password recovery, confirm-email, a
        // self-registration override. [AllowAnonymous] on a controller opens its reads, never its writes.
        var isPublicWrite = action?.MethodInfo.GetCustomAttributes(inherit: true).OfType<IAllowAnonymous>().Any() == true;

        if (isRead || isPublicWrite)
        {
            return Task.CompletedTask;
        }

        if (action is null || !WriteRoles.TryGetValue(action.ControllerTypeInfo.AsType(), out var roles))
        {
            // fail closed — and say which controller is missing, or the 403 reads like a role problem
            logger.LogWarning("WriteAuthorizationFilter has no entry for {Controller}; its writes are refused. Add it to WriteRoles.",
                action?.ControllerTypeInfo.Name ?? context.ActionDescriptor.DisplayName);
            context.Result = new ForbidResult();
        }
        else if (context.HttpContext.User.Identity?.IsAuthenticated != true)
        {
            context.Result = new ChallengeResult();      // 401: a controller open for anonymous reads gets here
        }
        // FindRoles() reads all three role-claim spellings. User.IsInRole reads only the principal's
        // RoleClaimType, the quiet 403 when an inbound claim map rewrites `role` (security.instructions →
        // Claim normalization).
        else if (roles.Length > 0 && !roles.Intersect(context.HttpContext.User.FindRoles(), StringComparer.OrdinalIgnoreCase).Any())
        {
            context.Result = new ForbidResult();
        }
        return Task.CompletedTask;
    }
}
```

⚠️ **`POST` is not a reliable "write" signal here** — `POST /{entity}/search` and `POST /{entity}/list` are
the array-of-search-objects **read** overloads, so a bare method test 403s the reader's own list screen.
Hence the exclusion above, by method and action name rather than by route: a custom action whose route ends in
`/search` stays a write. Don't name a writing action `List` or `Search`.

⚠️ **Every writing controller needs an entry — the account controllers included.** `auth/validate` and
`auth/refresh` are guarded `POST`s every identity must reach: give `AccountController` an empty entry, or the
filter refuses ordinary users their own session. Actions that carry `[AllowAnonymous]` themselves (sign-in,
password recovery and reset, `users/confirm-email`) pass without one.

⚠️ **A catalogue open for anonymous browsing keeps its writes gated.** The obvious way to open its reads is
`[AllowAnonymous]` on the controller, which marks every action, its writes included. The filter therefore
honours `[AllowAnonymous]` only on the action itself: a write to that controller still needs its entry, an
anonymous caller gets a 401 and a signed-in one without the role a 403. Never widen the exemption to
`EndpointMetadata`, which carries the controller's attribute too.

⚠️ **An API key is signed in too.** `RequireAuthorization()` admits every authenticated scheme, so an API-key caller
reads whatever this filter lets readers read. Scope it as the app needs, for example by a role of the key's own
(`ApiKeyOwner.Roles`).

⚠️ **Attachment controllers do not share the entity controller's entry.** `ProductAttachmentController` is
its own controller, so it needs its own entry for file upload (`POST {objectId}/files`), file replace
(`PUT {objectId}/files/{id}`), the link's update (`PUT {objectId}/attachments/{id}`) and its delete
(`DELETE attachments/{id}`). Without one those writes are refused and logged, not left open.

⚠️ **Create and update are one action.** `POST /{entity}` and `POST /{entity}/save` both call `Save`: a body with
the `Id` of a stored row updates that row. A tier that lets some roles create but not update (customers place
orders, only the shop changes them) cannot be read from the action, and this filter runs before binding, so it
never sees the `Id`. Give the controller the create tier here and refuse the update in a validator, which runs
whatever the route: `if (ctx.Operation == EntityWriteOperation.Modify && !user.FindRoles().Contains("Administrator"))
ctx.AddError(string.Empty, "Only the shop changes a placed order.");`, with `user` read from `IHttpContextAccessor`.

**Check it** with a signed-in user outside the roles: a write to a gated controller answers 403, also with a
malformed body, a `POST …/search` answers 200, and no warning names a controller you meant to list. On a
controller open for anonymous reads, the same write without a token answers 401. A `POST /{entity}` carrying a
stored `Id` from a create-only role answers 400 and changes nothing.

### On mapped endpoints

The mapped endpoints (§Mapped entity endpoints) have no controller to key on and run no MVC filter. Each carries an
`EntityEndpointMetadata` — its entity (the owner, for an attachment route) and `IsWrite` — so the tier is an
authorization policy on the mapped group. The authorization middleware runs it before binding, as the controller
filter runs before model binding, and it fails closed the same way:

<!-- no-compile -->
```csharp
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;                       // HttpContext, GetEndpoint()
using Regira.Entities.Web.Endpoints;                   // EntityEndpointMetadata
using Regira.Security.Authentication.Jwt.Extensions;   // FindRoles() — package Regira.Security.Authentication

public sealed class EntityWriteRequirement : IAuthorizationRequirement;

// builder.Services.AddAuthorization(o => o.AddPolicy("EntityWrites", p => p.RequireAuthenticatedUser().AddRequirements(new EntityWriteRequirement())));
// builder.Services.AddSingleton<IAuthorizationHandler, EntityWriteAuthorizationHandler>();
// app.MapEntityEndpoints().RequireAuthorization("EntityWrites");
public class EntityWriteAuthorizationHandler(ILogger<EntityWriteAuthorizationHandler> logger) : AuthorizationHandler<EntityWriteRequirement>
{
    // Keyed on the entity TYPE — the owner's entry covers its attachment routes. An empty array lets any signed-in user write.
    private static readonly Dictionary<Type, string[]> WriteRoles = new()
    {
        [typeof(Product)] = ["Administrator", "Editor"],
    };

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, EntityWriteRequirement requirement)
    {
        var http = context.Resource as HttpContext;
        var metadata = http?.GetEndpoint()?.Metadata.GetMetadata<EntityEndpointMetadata>();
        // an endpoint without the metadata — one of the app's own on the group — writes unless it is a GET: the safe default
        var isWrite = metadata?.IsWrite ?? !HttpMethods.IsGet(http?.Request.Method ?? string.Empty);
        if (!isWrite)
        {
            context.Succeed(requirement);                // a read — POST list and POST search included
        }
        else if (metadata == null || !WriteRoles.TryGetValue(metadata.EntityType, out var roles))
        {
            // fail closed — and say what is missing, or the 403 reads like a role problem
            logger.LogWarning("EntityWriteAuthorizationHandler has no entry for {Endpoint}; its writes are refused. Add it to WriteRoles.",
                metadata?.EntityType.Name ?? http?.GetEndpoint()?.DisplayName);
        }
        else if (roles.Length == 0 || roles.Intersect(context.User.FindRoles(), StringComparer.OrdinalIgnoreCase).Any())
        {
            context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}
```

`o.AllowAnonymous(EntityEndpoint.Download)` on a registration exempts its downloads from the policy, as
`[AllowAnonymous]` on a download action does. A public catalogue opens its reads per entity the same way:
`e.Endpoints(o => o.AllowAnonymous(EntityEndpoint.List, EntityEndpoint.Search, EntityEndpoint.Details))`, plus `Download`
for its images; its writes stay under the policy. ⚠️ Keep `RequireAuthenticatedUser()` in the policy: the handler
succeeds every read, so without it every mapped entity's reads are anonymous. A write endpoint of the app's own on the group carries no entity metadata
and is refused, a policy of its own or not, since the group's policy applies too: give it
`.WithMetadata(new EntityEndpointMetadata(typeof(CreditRequest), EntityEndpoint.Modify))` to share the entity's entry, and
`.RequireAuthorization("…")` as well to narrow it further. Mapped on `app`, outside the group, a policy of its own is enough.

## Owned children that are both sortable and individually togglable

**Let write cardinality decide who owns each field.** A field only meaningful relative to its siblings is a *collection-level* write and rides the parent's `TInputDto`; a field that changes one row in isolation is a *per-row* write and gets its own endpoint.

| Field | Cardinality | Owner |
|---|---|---|
| `SortOrder` | affects many rows at once — positions are relative | parent's `TInputDto` (via `SetSortOrder()`) |
| `IsDone` / `IsActive` | affects exactly one row | custom PATCH route |

> ⚠️ **The sync rewrites whole rows, not just the fields you own at collection level.** Once the parent sends the collection, `UpdateRelatedCollection` marks every matched row `Modified` and writes **all** its values from the payload — so the per-row field resets to `default` on every list save unless a parent-level `e.Prepare(entity, dbContext)` hook (registered **before** `Related()`) re-stamps it from the store first.

> **→ See:** [`entities.examples.md`](./entities.examples.md) — *Additional Patterns > Sortable owned child with a per-row toggle* for the full slice: entity, both DTOs, the guard, the PATCH controller, and the registration-order and covariance caveats.

## Reordering separately registered rows

A row with a `For<>()` of its own (`ISortable`, not a `Related()` child) has no parent DTO to carry the order, so the
reorder is a collection-level action of its own: `POST /{resource}/sort` with the ids in their new order.

<!-- no-compile -->
```csharp
// on CategoryController — a POST, so the write-authorization filter gates it with the controller's writes;
// on mapped endpoints give it .WithMetadata(new EntityEndpointMetadata(typeof(Category), EntityEndpoint.Modify))
[HttpPost("sort")]
public async Task<IActionResult> Sort([FromBody] int[] ids, [FromServices] IEntityService<Category, int> service, CancellationToken token)
{
    if (ids.Length > 500) return BadRequest();                                      // one Modify, one re-read, per row
    var rows = await service.List(new SearchObject<int> { Ids = ids }, token: token);   // row security applies
    if (rows.Count != ids.Distinct().Count()) return NotFound();                    // an id the caller cannot see
    var sorted = rows.OrderBy(x => Array.IndexOf(ids, x.Id)).ToList();               // List keeps its own order, not the ids'
    sorted.SetSortOrder();                                                           // Regira.Entities.Extensions
    foreach (var row in sorted) await service.Modify(row, token);                    // one List: shared principals are one instance
    await service.SaveChanges(token);
    return NoContent();
}
```

Each `Modify` is a full write of its row: preppers, validators and the re-read run per row, and in the save every
primer and reactor sees every row. An `IHasConcurrencyToken` row gets a new token, so a client still holding the row
answers 409 on its next write of it; `LastModified` moves on every row; and a reactor (an audit trail, a push to other
clients) runs for a change of position only: a per-row reactor (`e.React`) once per row, a batch reactor
(`e.ReactMany`) once with every row. That is right when those rules must see a reorder. When
they must not — a long list, an order changed on every drag — write only the positions, with `ExecuteUpdate`:

<!-- no-compile -->
```csharp
[HttpPost("sort")]
public async Task<IActionResult> Sort([FromBody] int[] ids, [FromServices] IEntityService<Category, int> service,
    [FromServices] AppDbContext db, CancellationToken token)
{
    if (ids.Length > 500 || ids.Distinct().Count() != ids.Length) return BadRequest();
    var visible = await service.Count(new SearchObject<int> { Ids = ids }, token);   // row security, through the service
    if (visible != ids.Length) return NotFound();
    await using var transaction = await db.Database.BeginTransactionAsync(token);
    for (var i = 0; i < ids.Length; i++)
    {
        var (id, position) = (ids[i], i);                                            // from 0, as SetSortOrder numbers
        await db.Categories.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.SortOrder, position), token);
    }
    await transaction.CommitAsync(token);
    return NoContent();
}
```

What it gives up: the statements bypass the change tracker, so no prepper, validator, primer or reactor sees them,
the concurrency token and `LastModified` stay as they were, and a client that shows the order learns of it only by
reading again. Row security is the caller's: the `DbContext` applies none of the global filters, which is why the ids
are counted through the service first.

## Renamed DTO property

Mapster maps by name only — a DTO property renamed from its entity counterpart (e.g. `OrderDto.Lines` for `Order.OrderLines`) is silently left `null` in both directions. Wire both directions inline on the **typed** mapping builder:

<!-- no-compile -->
```csharp
e.UseMapping<OrderDto, OrderInputDto>()
    .After((order, dto) => dto.Lines = order.OrderLines?
        .Select(l => new OrderLineDto { Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity, UnitPrice = l.UnitPrice })
        .ToList())
    .AfterInput((input, order) => order.OrderLines = input.Lines?
        .Select(l => new OrderLine { Id = l.Id, ProductId = l.ProductId, Quantity = l.Quantity })
        .ToList());
```

Keep both on the typed chain — the class-based `.After<TImplementation>()` returns the untyped builder, after which `.AfterInput(...)` no longer compiles (CS1061). Prefer keeping DTO property names aligned with the entity so convention mapping just works.

## Writing to a related entity from a prepper

The typed `e.Prepare(async (entity, dbContext) => …)` overload (Step 8) hands you the strongly-typed `DbContext`, so a prepper can mutate **related** rows, not just the entity's own fields — decrement stock, bump a denormalized counter. Rows you load are tracked, so the parent's `SaveChanges()` persists them in the same transaction:

<!-- no-compile -->
```csharp
e.Prepare(async (order, dbContext) =>
{
    var passed = new List<(Product Product, int Quantity)>();
    foreach (var line in order.Lines ?? [])
    {
        var product = await dbContext.Set<Product>().FindAsync(line.ProductId)
            ?? throw new EntityInputException<Order>($"Product {line.ProductId} not found");
        if (product.StockQuantity < line.Quantity)
            throw new EntityInputException<Order>($"Insufficient stock for {product.Title}");
        passed.Add((product, line.Quantity));
    }
    foreach (var (product, quantity) in passed)
        product.StockQuantity -= quantity;   // every line passed → tracked, saved with the order
});
```

- Throw `EntityInputException<Order>` on a rule breach — parameterized by the **serviced** entity (`Order`, the one with the `.For<>()`/controller), **not** the related `Product`, so its `Item` can carry the entity being written. Either answers 400 on every surface, since the mapping matches the non-generic base, and a `catch` you write should be on that base too: a closed `EntityInputException<Order>` misses the `EntityInputException<Product>` another prepper throws.
- ⚠️ A throw from a prepper takes back the rows the write started tracking, a product it loaded here among them, but not an edit to a row the scope already tracked — an earlier order of the same batch may have loaded that product ([§Validators — refusing a write](./entities.instructions.md#validators--refusing-a-write), *What a refusal leaves behind*). A decrement made before the throw would then be saved by the scope's next `SaveChanges()`, so apply stock changes only after every line has passed, as above.
- On **update** the decrement would compound — diff against the original quantities (prepper-with-original, or a primer branching on `EntityState.Modified`) and apply only the delta.
- ⚠️ Two concurrent orders can read the same stock and lose a decrement; where that matters, give `Product` `IHasConcurrencyToken` so the losing save answers 409 (§Optimistic concurrency (stale-write detection)).
- To insert a related row (a history row) on update, `dbContext.Add(row)` with its FK set. On a create the parent has no key yet: set the row's navigation to the entity and track the row alone, with `dbContext.Entry(row).State = EntityState.Added`; `Add(row)` would also track everything the entity reaches as new. Either way it is saved with the parent and taken back if a validator refuses the write or a prepper throws.

## Server-owned / immutable fields on update

<!-- how_to: key=server-owned-fields aliases=server-owned,serverowned,readonly-fields,mint,code -->

⚠️ `TInputDto` deliberately omits server-owned fields (`OwnerId`-style FKs, generated codes, computed
totals) — so on PUT/PATCH they map onto the entity as `null`/default and are **written back that way**. This
is about **scalars and FKs**: a null/default value maps straight onto the column and is written. (Owned
*collections* are governed separately — the `Related()` sync leaves a `null` collection untouched and treats
`[]` as delete-all; keep them off the parent's input DTO or declare the property nullable and uninitialized,
per Step 5.) It compiles, returns 200, and corrupts data: a computed `Total` becomes `0` after a status-only PATCH, a
`[Required]`/NOT NULL column 500s on the first edit, and "generate if empty" logic re-mints values on every
save. This applies to PATCH too — the merge patch is applied through `TInputDto`, so a field the DTO does
not declare cannot survive it.

After Step 5, list every field you excluded from `TInputDto`; each needs restoring on update. Declare it and
the framework does the restoring — `[ServerOwned]` (namespace `Regira.Entities.Attributes`) to protect,
`e.ServerOwned(x => x.Code, mint)` to protect *and* mint on create:

<!-- no-compile -->
```csharp
public class Order : IEntity<int>
{
    public int Id { get; set; }
    [ServerOwned] public string? Code { get; set; }
    [ServerOwned] public decimal Total { get; set; }
    public string? Status { get; set; }
}

// registration — the attribute alone needs none; this adds the create-time mint
services.UseEntities<AppDbContext>(o => o.UseDefaults())
    .For<Order>(e => e
        .ServerOwned(x => x.Code, _ => $"ORD-{Guid.NewGuid():N}"[..16])
        .Related(x => x.Lines, r => r.ServerOwned(x => x.UnitPrice)));   // owned children too
```

- **Create** mints only when the property is unset, so seeded and imported values survive. The attribute on
  its own never mints — an attribute cannot carry a lambda.
- **Update** copies the stored value over whatever arrived, so the field is immutable through the entity
  service — your own domain action's `Modify` included. A field a gated action changes belongs to
  §Role-gated transitions instead. Preppers run in registration order, and `UseDefaults()` registers the
  restore before any `.For<>()` chain, so a `Prepare()` on the entity still wins. (Registering a prepper
  *before* calling `UseDefaults()` inverts that — the restore then runs last and overwrites it.)
- Enforced by a **prepper** (`AutoServerOwnedPrepper`, registered by `UseDefaults()`), so a domain/workflow
  service saving through the raw `DbContext` keeps its write — see *Primer vs prepper when a second writer
  exists* below.
- **Scalars and FKs only** (a `byte[]` column counts as a scalar). A navigation, a collection, a property
  without both accessors, and `IArchivable.IsArchived` cannot be server-owned: the fluent form throws at
  registration, the attribute is skipped and reported as a startup validation error. Owned child *collections* are
  governed by `Related()`.

Cases the declaration does not cover, and what to use instead:

| What you need | Use |
|---|---|
| Mint from an injected service (a code generator, `IHttpContextAccessor`), or re-derive on every save | a **prepper** — `EntityPrepperBase<T>.Prepare(modified, original, …)`, registered with `e.AddPrepper<T>()` |
| Stamp the field even when a raw-`DbContext` writer creates the row (what `HasCreatedDbPrimer` does for `Created`) | a **primer** — accepting that it reverts such a writer's updates too |
| Mint a sequential code that a refused create must not use up (it can still skip on a rollback; gapless numbers need a counter table) | a **primer** — the mint and preppers run before the validators, so a create they refuse has already used its number (§Server-generated sequential codes) |

The primer form, for that second case — stamp on create, restore on update:

<!-- no-compile -->
```csharp
public class ShoppingListOwnerPrimer(IHttpContextAccessor httpContextAccessor) : EntityPrimerBase<ShoppingList>
{
    public override Task PrepareAsync(ShoppingList entity, EntityEntry entry, CancellationToken token = default)
    {
        if (entry.State == EntityState.Modified)                                  // update — restore the stored owner
            entity.OwnerId = (string?)entry.OriginalValues[nameof(entity.OwnerId)];
        else if (entry.State == EntityState.Added && httpContextAccessor.HttpContext is { } http)
            entity.OwnerId = http.User.FindUserId();                               // create — stamp from the claim, never the body; a seeder (no request) keeps its owner
        return Task.CompletedTask;
    }
}
// Registration: e.AddPrimer<ShoppingListOwnerPrimer>();  (+ AddHttpContextAccessor() once)
```

`entry.OriginalValues` carries only scalars/FKs (never navigations) and already holds the stored values, so
the restore is authoritative and needs no query. The same shape guards any immutable value (created-by,
invoice number, source-system id).

**Computed from the stored graph?** A `Total` diffed against the original lines needs the whole prior row —
use a prepper instead: `EntityPrepperBase<T>.Prepare(modified, original, …)` hands you the full `original`
entity (`null` on create); register with `e.AddPrepper<T>()`. An order line keeps the price it was ordered at the
same way: price only the lines new to the order, or whose product changed, and take the rest from `original`
(`entities.examples` → *Order + OrderLine entities*).

**Another service writes the field through the raw `DbContext`?** `[ServerOwned]`/`e.ServerOwned(…)` already
handles it — it is a prepper, so it never runs on that writer's save. Only the primer form above needs the
warning; see *Primer vs prepper when a second writer exists* below. A writer going through `IEntityService` is
restored like any client — §Role-gated transitions covers that case.

### Owned rows frozen after create

An order's lines never change once placed: register `e.Prepare(o => { if (o.Id > 0) o.Lines = null; })` **before**
`e.Related(x => x.Lines)`. A `null` collection leaves the stored rows untouched, whatever a `PUT` or `PATCH` sends
(`entities.instructions` → *Write-pipeline order*). On create, price the rows in a prepper, so the amounts a client
sends never count (`[ServerOwned]` keeps them on create). When lines may still be added, price only the new ones
instead (`entities.examples` → *Order + OrderLine entities*).

## Optimistic concurrency (stale-write detection)

Two users open the same row and both save. Without a concurrency token the second save silently overwrites the
first — last write wins, 200 OK. With one, the write built on the stale read answers **409 Conflict** and the
first user's change survives.

**It is off by default, and an app stays without it** unless the user asks for it or the app is an advanced one:
several users editing the same rows, or authorization and approval rules where a stale write must not win. Every
entity that implements it needs its token on both DTOs and a client that sends it back, and a 409 the UI handles —
cost a simple app does not need. `UseDefaults()` wires the token convention and its primer either way; they act only
on an entity that implements `IHasConcurrencyToken` or declares a token of its own.

The write path compares every **version stamp** — a concurrency token the server moves on each write — with the
value the **client sent** — the one it read — never with the row the update reloads. The token is an ordinary DTO field: `GET` returns it,
`PUT`/`PATCH` send it back, the `SaveResult` returns the new one. A stale value matches no row, and the write
service rethrows EF's concurrency failure as `EntityConcurrencyException` → 409.

**1. Declare a token that moves on every write.** On any provider, SQLite included, the marker is the whole job:

```csharp
public class Order : IEntity<int>, IHasConcurrencyToken
{
    public int Id { get; set; }
    public string? Status { get; set; }
    public Guid ConcurrencyToken { get; set; }   // no initializer — see step 2
}
```

`UseEntities<TContext>(o => o.UseDefaults())` declares `ConcurrencyToken` a concurrency token from the context's
options (`DbContextWiring.ConcurrencyTokens` — no `DbContext` change) and registers `HasConcurrencyTokenDbPrimer`,
which mints a new value on every insert and update, a soft delete and a raw-`DbContext` write included — so a
client that read the row before such a write is refused afterwards (what the raw write itself is checked against is
in the table below). A
`DbContext` you construct yourself takes `.AddConcurrencyTokenConvention()` on its options builder; an explicit
`.IsConcurrencyToken(false)` opts one entity type out. Adding the interface to an existing entity adds a column, so
create a migration. Startup validation reports a marker whose context never got the wiring (error) and one that
nothing mints (warning).

A token you declare yourself goes through the same check:

| Token | Declaration | What moves it |
|---|---|---|
| SQL Server `rowversion` | `[Timestamp] public byte[]? RowVersion { get; set; }` | the database, on every `UPDATE` |
| PostgreSQL `xmin` | `[Timestamp] public uint Version { get; set; }` (Npgsql maps it to `xmin`) | the database |
| Application-owned | `[ConcurrencyCheck, VersionStamp] public Guid Version { get; set; }` | **a primer you register** — `HasConcurrencyTokenDbPrimer` is the one to copy |
| Data column | `[ConcurrencyCheck] public string? LastName { get; set; }` | nothing — the client edits it |

A token is a **version stamp** only when it is declared one: the database generates it on update, it is the
marker's `ConcurrencyToken`, or it carries `[VersionStamp]` (`Regira.Entities.Attributes`). A stamp's client value
is compared on every write, and startup validation checks its DTOs as below. **Any other token is a data column,
whatever moves it:** the value on the entity is written — the client's edit, or what a primer made of it — and it
is compared with the stored row, never with what the client read, so only a write racing the save is caught. So an
application-owned token needs `[VersionStamp]` as well as its primer: without the attribute a stale client is not
refused, and startup validation warns about an undeclared token of a type a stamp takes (a `Guid`, an integer, `byte[]`, `DateTime` or `DateTimeOffset`). A primer that
rewrites a data column in place (trimming, rounding) is just another edit.

**2. Carry it on both DTOs, uninitialized** — `public Guid ConcurrencyToken { get; set; }` on `OrderDto` and
`OrderInputDto`. An initializer (`= Guid.NewGuid()`) on the entity's token, with no input-DTO property to overwrite
it, gives every mapped entity a token the row never held, so every `PUT`/`PATCH` answers 409; on the input DTO it
does the same to a client that leaves the token out. Startup validation reports the shapes that silently break the
check:

- A DTO **without** the property: the client never receives the token or can never send it back, so every write
  is last-write-wins again (warning). For a token declared `[VersionStamp(Required = true)]` an input DTO without
  it means every update answers 400 instead (error).
- `[VersionStamp]` on a property the model does not treat as a concurrency token: nothing is compared (warning).

These apply to declared version stamps; a data column needs none of them.

**Deleting by key still works, at one read per row.** A delete is commonly issued from a stub —
`Remove(new Order { Id = id })` — which carries no token, and comparing the stored row against `Guid.Empty` would
match nothing and fail as a conflict forever. An absent token is read as the absence of a claim, so the primer reads
the stored token and deletes against that: the delete goes through, while a caller that *does* supply a token keeps
its check and an already-deleted row still reports a conflict. The soft delete of an `IArchivable` stub is checked
the same way — it writes the archive flag and the primers' stamps, never the stub's empty values — and so is an
update of an attached stub (`Attach(new Order { Id = id })`, then a change), as a `PUT` without the token is. The cost
is one extra `SELECT` per such row that carries the marker, so removing N stubs in a loop is N extra round trips — load
the entities you are deleting (a single query) when that matters. On a synchronous `SaveChanges()` each of those
reads blocks the calling thread. One stub still needs the entity loaded: one whose row references its own children,
whose reference is dropped by a direct `UPDATE` before any primer runs.

**3. Handle the 409 on the client.** The body is a `ProblemDetails` titled **"Concurrency conflict"** — the
constraint 409 is titled "Conflict" — so the client can tell "reload and try again" from "fix the input". Reload
the row, which brings its current token, and let the user re-apply the edit. In a Vue SPA on `@regira/modules`: its
`entities.patterns` → *Form validation & error handling* has the Reload recipe.

What each write is checked against:

| Write | Checked against |
|---|---|
| `PUT` carrying the token, a `SaveCommand` your own code sends with the token it read, or `IEntityService.Modify(item)` in a domain action that first compares the client's token with the loaded row (a stale one throws `EntityConcurrencyException`, before the action's own checks), then copies it onto `item` | the client's token — a stale one answers 409, whose detail is always `EntityConcurrencyException.ClientMessage` (the message you throw it with is not sent; a refusal of your own is an `EntityInputException`, 400) |
| `PUT` without it (`null`, empty, `Guid.Empty`, `0`) | nothing the client read: it writes, only a write racing it is caught, and the empty value never overwrites the token (the marker's primer still mints a new one). `[VersionStamp(Required = true)]` on the token refuses it instead — 400 naming the token (below), before anything is attached — for a client that must always prove what it read; on the marker, put the attribute on the implementing `ConcurrencyToken` property. An insert is never refused |
| `PATCH`, or a `PatchCommand` | the token in the body when it carries one; otherwise the merge base supplies the value read at `PATCH` time |
| `DELETE`, and child rows a save drops | no client token reaches them — only a write racing them is caught |
| Your own code on the raw `DbContext` (load, copy the DTO, `SaveChanges()`) | the token the entity was **loaded** with — copying the client's token onto a tracked entity changes only its current value, so a stale client wins. Set the original yourself: `db.Entry(order).Property(x => x.ConcurrencyToken).OriginalValue = dto.ConcurrencyToken` |
| Owned children (`Related()`) | each child's own token, when it declares one; one stale child fails the whole save. A CLR type EF maps more than once — a shared-type entity, an owned type with several owners — has no single model to read its token from, so only a write racing it is caught |
| A data-column token — any token not declared a version stamp | the stored row — only a write racing the save is caught |

- A required stamp left out answers the field-level 400, keyed by the token's C# property name:
  `"errors": { "ConcurrencyToken": ["Required on an update: send the value read with the record."] }`. The camelCase naming
  policy does not reach dictionary keys, so a client that sends `concurrencyToken` reads the error under
  `ConcurrencyToken`, as it does every input error key (`entities.instructions` → Response Types).
- A token whose default is a legitimate value — an `int` version starting at `0` — cannot be told apart from an
  absent one. Start it at `1`, or use a `Guid`. A primer that increments an application-owned token counts from
  `entry.Property(...).OriginalValue`, the stored value, so a client that omits the token cannot reset it.
- EF raises the same failure for any `UPDATE`/`DELETE` that matched no row, token or not: a row another writer
  removed also answers 409.
- Direct `IEntityService` callers (jobs, imports) catch `EntityConcurrencyException`; EF's
  `DbUpdateConcurrencyException` is its `InnerException`, with the conflicting rows in `Entries`. Code calling
  `SaveChanges()` on the `DbContext` itself gets EF's `DbUpdateConcurrencyException` unwrapped. A failed save
  keeps the change tracker, so reload and retry in a fresh scope.
- The token must not be restored from the stored row. `[ServerOwned]` on it is harmless — the client's value is
  read before any prepper runs — but a parent prepper copying stored values onto incoming *children* before the
  collection sync overwrites their tokens as well.

## Aggregates over a non-owned child collection

The case above assumes the children ride the parent's DTO. When they don't — the **optional parent FK** row
of the Relationship Patterns decision table, `Invoice.Total` summed from the `Intervention`s that point at it
via `InvoiceId?` — there is no incoming collection to diff, and there must not be: the child owns that write.
Read the aggregate from the store instead:

<!-- no-compile -->
```csharp
e.Prepare(async (invoice, dbContext) =>
{
    invoice.SubTotal = invoice.Id > 0                          // nothing points at an unsaved parent yet
        ? await dbContext.Interventions.AsNoTracking()
            .Where(i => i.InvoiceId == invoice.Id).SumAsync(i => i.TotalCost)
        : 0m;
    invoice.VatAmount = Math.Round(invoice.SubTotal * invoice.VatRate / 100m, 2);
    invoice.TotalAmount = invoice.SubTotal + invoice.VatAmount;
});
```

Three consequences follow from the child owning the write:

- The amounts stay **off `TInputDto`** — same rule as any server-owned field; a client must not be able to
  state a total.
- Without the reactor below, the value is **eventually consistent**: it settles when the parent is next saved,
  not when a child moves. Attaching an intervention to an invoice then has to save the invoice too, or the total lags.
- Without the reactor below, **seeding needs a second pass over the parents.** At create time the total is
  necessarily `0`, so add a final wave that re-`Modify()`s every parent purely to re-run this hook — see §Bulk
  insert / update.

**Settle it from the child with a reactor.** On the child's registration, re-save the parents a committed change
touched — the old one too when the FK moved — so the prepper above re-sums them:

<!-- no-compile -->
```csharp
e.ReactMany(
    change => change.Kind != EntityChangeKind.Modified || change.HasChanged(x => x.InvoiceId) || change.HasChanged(x => x.TotalCost),
    async (changes, services, token) =>
    {
        var db = services.GetRequiredService<AppDbContext>();
        var invoices = services.GetRequiredService<IEntityService<Invoice, int>>();
        // every invoice the commit touched, once: the changes arrive together, after the whole commit
        var ids = changes.SelectMany(change => new[] { change.Entity.InvoiceId, change.Original?.InvoiceId }).OfType<int>().Distinct().ToArray();
        // the bare rows, detached and without navigations: List and Details apply the registered includes, and an
        // included to-one would ride into Modify as a graph to attach
        foreach (var invoice in await db.Invoices.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(token))
        {
            await invoices.Modify(invoice, token);
        }
        await invoices.SaveChanges(token);
    });
```

The reactor runs after the child's commit, in a scope of its own, so the parent's save is a second commit: a
failure there is logged and the child's save stands. When both must commit together, send an empty `PatchCommand` for
each parent the change touches, the old one too when the FK moved, after the child's save and in one transaction
(*Several sends in one transaction*), instead of the reactor. With the reactor registered, seeding needs no second pass over the
parents: seed the parents first, and each child wave settles them. The batch form matters here: a wave of a
hundred lines is one call, which re-saves each of their invoices once, where a reactor per row (`e.React`) would
re-save an invoice for every line. A flag the seeder sets in its own scope never reaches the reactor, which runs in
another.

> ⚠️ **A query filter on the child also hides its rows from this recompute.** A dependent you query directly
> carries `HasQueryFilter(x => !x.Parent!.IsArchived)` (§Step 11) — and that filter applies here too, while
> the parent is *still archived at the moment the prepper runs*. A restore (`PATCH {"isArchived": false}`)
> therefore sums zero rows and writes the total to `0`, returns 200, and logs nothing. Add
> `IgnoreQueryFilters()` to the aggregate query, scoped by the parent FK so it can only ever see this
> aggregate's own children.

## Server-generated sequential codes

`Code = $"ORD-{Guid.NewGuid():N}"[..16]` is unique and unordered. A *sequential* code (`REQ-2026-00001`)
that also survives bulk seeding cannot count rows per item: queued rows are invisible to a query until
`SaveChanges()`, so a `COUNT(*)`-per-row generator is both N+1 and duplicate-prone — it hands the same
number to every row in the wave. Prime the counter once and increment in memory:

<!-- no-compile -->
```csharp
public class RequestCodeGenerator(IServiceScopeFactory scopeFactory)
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Dictionary<int, int> _last = new();       // year -> last sequence issued

    public async Task<string> Next(int year)
    {
        var prefix = $"REQ-{year}-";
        await _lock.WaitAsync();
        try
        {
            if (!_last.TryGetValue(year, out var seq))
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                // The suffix is zero-padded to a fixed width, so the lexical max IS the numeric max —
                // one indexed row, and no client-side scan to prime from.
                var highest = await db.Requests.IgnoreQueryFilters()   // archived rows still hold their code
                    .Where(x => x.Code!.StartsWith(prefix))
                    .OrderByDescending(x => x.Code)
                    .Select(x => x.Code!)
                    .FirstOrDefaultAsync();
                seq = highest is null ? 0 : int.Parse(highest[prefix.Length..]);
            }
            _last[year] = ++seq;
            return $"{prefix}{seq:D5}";
        }
        finally { _lock.Release(); }
    }
}
// Register once: services.Services.AddSingleton<RequestCodeGenerator>() inside an Add{Entities}(), or
// services.AddSingleton<RequestCodeGenerator>() in the root AddEntityServices; then inject it into the primer that stamps Code on create
```

⚠️ **Prime from the highest code, never from a row count.** `CountAsync()` reads as the same thing and is
wrong the moment a row is hard-deleted: with `00001`–`00005` on file and `00003` deleted, the count is 4 and
the next mint is `00005` — a duplicate that dies on the unique index. `IgnoreQueryFilters()` covers *archived*
rows; nothing covers deleted ones, so the sequence has to be derived from what the codes actually say.

Two constraints come with the shape:

- **Register it as a singleton** — one counter per process. The in-memory sequence is therefore only correct
  while a single process mints codes; behind two instances or a scale-out, the counters prime independently
  and then collide. A multi-writer deployment needs a database sequence (`HasSequence`) or an insert-time
  retry, not this.
- **The unique index is still the guarantee.** The counter only keeps a wave from colliding with itself;
  keep the index and let a genuine collision surface as a 409.

Stamp from a primer exactly as above: mint on `Added`, restore from `entry.OriginalValues` on `Modified`.

<!-- no-compile -->
```csharp
public class RequestCodePrimer(RequestCodeGenerator codes) : EntityPrimerBase<Request>
{
    public override async Task PrepareAsync(Request entity, EntityEntry entry, CancellationToken token = default)
    {
        if (entry.State == EntityState.Added && string.IsNullOrEmpty(entity.Code))
            entity.Code = await codes.Next(DateTime.UtcNow.Year);                 // create — mint
        else if (entry.State == EntityState.Modified)
            entity.Code = (string?)entry.OriginalValues[nameof(entity.Code)];      // update — the stored code, whatever the body said
    }
}
// Registration: the generator's singleton as above; e.AddPrimer<RequestCodePrimer>();
```

The restore holds on the service's `Modify` path too: it tracks the stored row's values as the entry's originals, so
`OriginalValues` is the stored code even for an entity that arrived detached.
The primer also keeps refused creates from using a number: it runs inside `SaveChanges()`, after the validators.
Minted in a prepper or with `e.ServerOwned(x => x.Code, mint)`, which run before the validators, a refused create has
already taken its number. A number the primer hands out is still spent for the life of the process when the save then
fails in the database or a surrounding transaction rolls back, so the codes are unique and ordered, not gapless. Where
numbers must be gapless (invoices), keep the counter in a table and increment it inside the insert's transaction, so a
rollback returns the number.

A `[Normalized]` property or `e.AddNormalizer<>()` sees a value a primer set: the normalizer interceptor runs after the
primer interceptor in the same `SaveChanges` (`entities.instructions` → *Write-pipeline order*).

⚠️ **Primer vs prepper when a second writer exists.** A prepper runs only on the entity-service write path
(`IEntityService.Add`/`Modify`/`Save` — so `original` is `null` on create, the stored row on update). A
**primer is an EF `SaveChangesInterceptor`** — it *also* runs when a domain/workflow service saves through the
raw `DbContext`. So a primer that restores a field from `entry.OriginalValues` **reverts that service's own
legitimate write**. If a field is server-owned *and* transitioned by such a service (a status/state machine),
guard it with a **prepper**; reserve the primer for fields nothing outside the entity pipeline writes
(`Created`, `Code`).

## Public (anonymous) attachment downloads

`<img src>` / `<a href>` requests carry no `Authorization` header, so on a secured API
(`MapControllers().RequireAuthorization()` or `[Authorize]`) every image renders as a 401. The attachment
controller's download actions are `virtual` — re-expose **both** download overloads anonymously; uploads,
deletes, and the attachment CRUD stay guarded:

<!-- no-compile -->
```csharp
[Authorize]
[Route("articles")] // the owner base path — the base declares no class route (§Attachments step 4)
public class ArticleAttachmentController : EntityAttachmentControllerBase<ArticleAttachment>
{
    // UseAttachmentUris() DTO Uris target THIS overload whenever the attachment has a FileName
    // (the normal case for uploads): GET articles/{objectId}/files/{fileName}
    [AllowAnonymous]
    public override Task<IActionResult> GetFile(int objectId, string fileName, bool inline = true)
        => base.GetFile(objectId, fileName, inline);

    // Fallback DTO Uri (no FileName) and direct id-based links: GET articles/files/{id}
    [AllowAnonymous]
    public override Task<IActionResult> GetFile(int id, bool inline = true) => base.GetFile(id, inline);
}
```

Overriding only the id overload is the trap: the generated `Uri` points at the filename route, which stays
guarded — the `<img>` still 401s. (Authorization is evaluated on the *routed* action only.) On mapped endpoints
(§Mapped entity endpoints) the owner's registration opens both downloads at once:
`e.Endpoints(o => o.AllowAnonymous(EntityEndpoint.Download))`. Reserve this for genuinely public assets
(product/article pictures) — the routes are guessable; sensitive documents stay on the authenticated path
(download them through the shared axios, which sends the bearer, and show an image from an object URL).

## An entity that references one of its own children

An owner with an optional foreign key to one of its own child rows — while the child's foreign key back is
required, and therefore cascades — makes the two tables reference each other. Two independent things break, and
neither failure names the relationship (§Troubleshooting in `entities.instructions` lists both symptoms).

**Prefer marking the child over pointing at it.** A flag or a rank column on the child identifies the same row
with no foreign key and neither failure below; an attachment link entity's `SortOrder` (assigned from the
incoming array position) often already answers it. The rest of this section is for a reference that has to stay.

### Wall 1 — SQL Server refuses the schema

```
Introducing FOREIGN KEY constraint 'FK_ArticleImages_Articles_ArticleId' on table
'ArticleImages' may cause cycles or multiple cascade paths.  (Msg 1785)
```

The child's required foreign key cascades, so a reference mapped `SetNull` or `Cascade` is a second cascade path
between the same two tables. Map it **`ClientSetNull`**: `NO ACTION` in the database, EF nulls the reference on
the tracked owner. SQLite does not enforce this, so an app that develops on SQLite meets it at the migration.

### Wall 2 — the owner can no longer be deleted

```
Unable to save changes because a circular dependency was detected in the data to be saved:
'Article [Deleted] ForeignKeyConstraint { 'CoverImageId' } <-
 ArticleImage [Deleted] ForeignKeyConstraint { 'ArticleId' } <- Article [Deleted]'
```

`IEntityService.Remove` + `SaveChanges` — the `DELETE` route of `EntityControllerBase` — answers **500** for
every owner whose children are loaded. Two dead ends, so they are not rediscovered:

- **A primer nulling the property does nothing.** Primers *do* run for `Deleted` entries (preppers don't run on
  a delete at all), so they look like the hook. EF builds the delete order from the entry's **original** foreign-key values, and mutating the
  current value of a deleted entry is silently ignored — no error, no warning, the same exception.
- **Faking the original value only moves the failure.** With the edge gone EF orders the deletes happily and the
  database rejects them: the stored row still holds the reference while the row it points at is deleted.

Dropping the reference needs an `UPDATE` before the `DELETE`s, so it cannot happen inside one `SaveChanges`.
Override **both** save methods and delegate:

```csharp
using System.Threading;
using Regira.Entities.EFcore.Extensions;

public class Article : IEntityWithSerial
{
    public int Id { get; set; }
    public int? CoverImageId { get; set; }
    public ICollection<ArticleImage>? Images { get; set; }
}
public class ArticleImage : IEntityWithSerial
{
    public int Id { get; set; }
    public int ArticleId { get; set; }
}

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Article> Articles { get; set; } = null!;
    public DbSet<ArticleImage> ArticleImages { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Article>(entity =>
        {
            entity.HasMany(x => x.Images).WithOne()
                .HasForeignKey(x => x.ArticleId).HasPrincipalKey(x => x.Id);
            entity.HasOne<ArticleImage>().WithMany()
                .HasForeignKey(x => x.CoverImageId)
                .OnDelete(DeleteBehavior.ClientSetNull);   // Wall 1
        });

    // Wall 2 — both overloads: overriding only the async one leaves every synchronous caller broken.
    // acceptAllChangesOnSuccess goes to the extension, not into the delegate.
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
        => this.SaveChangesBreakingDeleteCycles(base.SaveChanges, acceptAllChangesOnSuccess);

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken token = default)
        => this.SaveChangesBreakingDeleteCyclesAsync(base.SaveChangesAsync, acceptAllChangesOnSuccess, token);
}
```

`SaveChangesBreakingDeleteCycles` (`Regira.Entities.EFcore.Extensions`) scans the change tracker for pairs of
rows deleted together that reference each other, nulls the optional side with a direct `UPDATE`, tells the
tracker the database no longer holds that reference, and then runs the save once — one transaction, through
the context's execution strategy. Nothing is accepted before that save returns: if the database rejects it,
the rollback and the tracker agree, every change is still pending, and the retry (EF's own or the caller's)
drops the reference again and completes the whole unit of work. Direct pairs only; a longer ring
(`A → B → C → A`) is left to EF's own exception.

> **Pass `base.SaveChanges` itself as the delegate** and give `acceptAllChangesOnSuccess` to the extension,
> which hands it to the one save unchanged. `SaveChanges(false)` + `AcceptAllChanges()` therefore behaves
> exactly as it does without the extension: the deletes stay pending until the caller accepts them.

> **Already in a transaction?** One the caller began, or an ambient `TransactionScope`, already spans both
> saves, so the extension joins it rather than opening a second one. That is what keeps the shape working under
> `EnableRetryOnFailure()`, the standard SQL Server setting: EF's recipe for combining a retrying strategy with
> an explicit transaction puts the save inside `CreateExecutionStrategy().Execute(...)`, and a second transaction
> in there is a second unit of work the retry cannot replay. A bare `BeginTransaction()` with no strategy around
> it is refused by EF's own `SaveChanges` — *does not support user-initiated transactions* — extension or not.

> **Only the pair matters.** A save without one calls the real save exactly once and opens no transaction. An
> owner deleted without its children loaded has no edge and takes that path — the database cascade still removes
> the child rows. Deleting only a child is untouched too: one row, no cycle, and EF's own `ClientSetNull` fixup
> nulls the owner's reference. The change tracker is read only when the model has two entity types referencing
> each other and the provider is relational: a context without the shape pays a cached lookup per save, and the
> in-memory provider — which enforces no foreign keys and orders no deletes — is passed straight through.

## Audit Trail with Custom Primer

Use a global `EntityPrimerBase<TInterface>` to stamp `CreatedBy`/`ModifiedBy` on every entity that implements a shared auditing interface. The primer runs inside EF Core's `SaveChanges` interceptor and resolves the current user via `IHttpContextAccessor`.

- Define an audit interface (e.g. `IAuditable`) with `CreatedBy` and `ModifiedBy` properties
- Implement `EntityPrimerBase<IAuditable>` — check `EntityState.Added` vs `Modified`
- Register globally via `options.AddPrimer<UserTrackingPrimer>()`
- Runs via the primer interceptor — auto-wired by `UseDefaults()`; without it, select `options.WireDbContext(DbContextWiring.PrimerInterceptors)` on the `UseEntities` options

An audit kept outside the database (MongoDB, a log service) is a reactor instead: it runs once the save is committed,
and never for a rolled-back one (`entities.instructions` → *Reactors — after the commit*).

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Additional Patterns > Primers (the mechanism; read the user from `IHttpContextAccessor` in `PrepareAsync`)

## Hierarchical Data (Self-referencing)

Add Parent, and Children navigation properties. Filter on `ParentId` or `ChildId` in the query builder; use `x.ParentId == null` to return only root items. This is the **single-parent tree** shape (one `ParentId` per node).

> **Multi-parent?** A node under several parents is a many-to-many self-reference, not a tree: use a self-referencing join entity (`ParentEntities`/`ChildEntities` collections) instead of `ParentId`. See the `RelatedCategory` recipe in [`entities.examples.md`](./entities.examples.md) — Category entity, with full wiring in [`entities.advanced.example.md`](./entities.advanced.example.md).

> **`QuerySplittingBehavior` warning.** Eager-loading two or more *collection* navigations in one query (e.g. `ParentEntities` + `ChildEntities`) trips EF Core's Cartesian-explosion warning. Harmless for small data; otherwise add `.AsSplitQuery()` inside `Includes(...)`, or set `UseQuerySplittingBehavior(SplitQuery)` on the provider.

> **Delete behaviour on a required self-referencing FK.** Deleting an in-use node comes back as **409**
> under either `Restrict` or `ClientNoAction` — they differ in who refuses it. `Restrict` also has EF fix the
> relationship up **client-side**, and a hierarchy eager-loads its own children, so the dependents are
> tracked and the change tracker rejects the delete before the provider is reached. `ClientNoAction` skips
> that and lets the database decide, which is the simpler contract for a tree:
> ```csharp
> builder.HasOne(x => x.Parent).WithMany(x => x.Children)
>     .HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.ClientNoAction);
> ```
> A nullable `ParentId` is the other valid answer: orphaned children survive as new roots.

> **Beyond direct relations** — *"everything under X, any depth"* filters (`AncestorId`/`OffspringId` on the SearchObject), tree endpoints, and in-memory tree assembly with `Regira.TreeList`: see [`entities.blueprints.md`](./entities.blueprints.md) — Recursive entities (layer 2, `Regira.TreeList`, on SQLite; layer 3, recursive-CTE functions composed inside query filters, on SQL Server).

> **→ See:** [`entities.examples.md`](./entities.examples.md) — Category entity

## Auto truncate

Use `AddAutoTruncateInterceptors()` when registering DbContext to prevent string truncation exceptions

## DbContext Interceptors — Quick Reference

**`UseEntities<TContext>(e => e.UseDefaults())` wires all of these (plus the UTC date convention) into the
context's options automatically** — `AddDbContext` only needs the provider. Without `UseDefaults()`, take the
full set with `e.AddDefaultInterceptors()` or select pieces à la carte with `e.WireDbContext(DbContextWiring …)` flags.

| `DbContextWiring` flag | What it wires |
|---|---|
| `PrimerInterceptors` | Runs Primers during EF Core `SaveChanges` (timestamps, soft-delete, audit, custom primers) |
| `NormalizerInterceptors` | Runs entity normalizers during `SaveChanges` to populate `NormalizedContent` and other `[Normalized]` fields |
| `AutoTruncateInterceptors` | Silently truncates `string` values to their `[MaxLength]` before `SaveChanges` to prevent DB exceptions |
| `UtcDateTimeConvention` | Rounds all `DateTime` properties through the database as UTC |
| `ArchivedQueryFilter` | Applies the soft-delete filter (`e => !e.IsArchived`) to every `IArchivable` entity type — see §Soft Delete |
| `ConcurrencyTokens` | Declares `IHasConcurrencyToken.ConcurrencyToken` a concurrency token on every implementing entity type — see §Optimistic concurrency |
| `Reactors` | Runs registered reactors once a save's changes are committed (entities.instructions §Step 9 → Reactors) |

The three interceptor rows run in table order inside `SaveChanges`; reactors run after the commit; the conventions
shape the model and run at no save (`entities.instructions` → *Write-pipeline order*).

> **À-la-carte pattern (no `UseDefaults()`):**
> ```csharp
> builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
> builder.Services.UseEntities<AppDbContext>(e =>
> {
>     e.AddDefaultPrimers();
>     e.WireDbContext(DbContextWiring.PrimerInterceptors | DbContextWiring.UtcDateTimeConvention);
> });
> ```
>
> `AddAutoTruncateInterceptors()` and `AddUtcDateTimeConvention()` also exist as plain
> `DbContextOptionsBuilder` extensions (`Regira.DAL.EFcore`) for EF usage without the entities stack, as do
> `AddArchivedQueryFilter()` and `AddConcurrencyTokenConvention()` (`Regira.Entities.EFcore.Extensions`) — the
> ones to reach for on a `DbContext` you construct yourself, which no service-collection wiring can reach.
