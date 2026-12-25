using System.ComponentModel.DataAnnotations.Schema;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.DependencyInjection.Attachments;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.DependencyInjection.ServiceBuilders;
using Regira.Entities.Mapping;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Attachments.DependencyInjection;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Regira.IO.Storage.FileSystem;

namespace Entities.Web.Testing;

public class ManualProductAttachment : EntityAttachment
{
    public ManualProductAttachment() => ObjectType = nameof(ManualProduct);
}
public class ManualVariant : IEntity<int>
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public string? Name { get; set; }
}
public class ManualProduct : IEntity<int>, IHasAttachments, IHasAttachments<ManualProductAttachment>
{
    public int Id { get; set; }
    public string? Title { get; set; }
    public string? Origin { get; set; }
    public ICollection<ManualVariant>? Variants { get; set; }

    [NotMapped]
    public bool? HasAttachment { get; set; }
    public ICollection<ManualProductAttachment>? Attachments { get; set; }
    ICollection<IEntityAttachment>? IHasAttachments.Attachments
    {
        get => Attachments?.Cast<IEntityAttachment>().ToArray();
        set => Attachments = value?.Cast<ManualProductAttachment>().ToArray();
    }
}

/// <summary>Records without settable members, whose <c>Name</c> is the entity's <c>Title</c>.</summary>
public record ManualVariantDto(int Id, string? Name);
public record ManualProductDto(int Id, string? Name, string? Origin, IReadOnlyList<ManualVariantDto>? Variants, IReadOnlyList<EntityAttachmentDto>? Attachments);
public record ManualProductInputDto(int Id, string? Name, string? Origin, IReadOnlyList<ManualVariantDto>? Variants, IReadOnlyList<EntityAttachmentInputDto>? Attachments);

public record ManualRenamedInputDto(int Id, string? Name, string? Origin, IReadOnlyList<ManualVariantDto>? Options);
public record CaptionedAttachmentDto : EntityAttachmentDto
{
    public string? Caption { get; set; }
}

public static class ManualProductMaps
{
    public static ManualProductDto ToDto(ManualProduct product) => new(product.Id, product.Title, product.Origin,
        product.Variants?.Select(v => new ManualVariantDto(v.Id, v.Name)).ToList(),
        product.Attachments?.Select(a => a.ToDto()).ToList());
    public static ManualProduct ToEntity(ManualProductInputDto input) => new()
    {
        Id = input.Id,
        Title = input.Name,
        Origin = input.Origin,
        Variants = input.Variants?.Select(v => new ManualVariant { Id = v.Id, Name = v.Name }).ToList(),
        Attachments = input.Attachments?.Select(a => a.ToEntity<ManualProductAttachment>()).ToList()
    };
    public static ManualProductInputDto ToInput(ManualProduct product) => new(product.Id, product.Title, product.Origin, null, null);
}

public class ManualContext(DbContextOptions<ManualContext> options) : DbContext(options)
{
    public DbSet<ManualProduct> Products => Set<ManualProduct>();
    public DbSet<Attachment> Attachments => Set<Attachment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ManualProduct>().HasMany(x => x.Variants).WithOne().HasForeignKey(x => x.ProductId);
        modelBuilder.Entity<ManualProduct>().HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.ObjectId);
        modelBuilder.Entity<ManualProductAttachment>().HasOne(x => x.Attachment).WithMany().HasForeignKey(x => x.AttachmentId);
    }
}

/// <summary>Top-level and public because MVC only discovers controllers that are.</summary>
[ApiController]
[Route("controller/products")]
public class ManualProductsController : EntityControllerBase<ManualProduct, ManualProductDto, ManualProductInputDto>;

/// <summary>
/// <c>UseManualMapping()</c> over HTTP, on a controller and on mapped endpoints: hand-written maps for an entity with a
/// synced collection and attachments, and the startup checks around them.
/// </summary>
public class ManualMappingTests
{
    private const string Controller = "controller/products";
    private const string Mapped = "mapped/manual-products";
    private const string NoMap = "UseManualMapping() has no map for";
    private const string PatchLoss = "A PATCH that leaves these input members out";

    private sealed class LogCapture : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(LogCapture capture) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => capture.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    private sealed class Host(WebApplication app, SqliteConnection connection, LogCapture log, string files) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();
        public string[] Issues(string text) => log.Entries.Where(e => e.Message.Contains(text)).Select(e => e.Message).Distinct().ToArray();

        public static async Task<Host> Start(Action<EntityIntServiceBuilder<ManualContext, ManualProduct>> map, bool withController = true,
            Action<EntityAttachmentServiceBuilder<ManualContext, ManualProduct, int, ManualProductAttachment, int, EntityAttachmentSearchObject, int, Attachment>>? attachments = null)
        {
            var files = Directory.CreateTempSubdirectory("manual-mapping").FullName;
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();
            var log = new LogCapture();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders().AddProvider(log);
            builder.Services.AddDbContext<ManualContext>(o => o.UseSqlite(connection));
            builder.Services.AddControllers().AddApplicationPart(typeof(ManualProductsController).Assembly)
                .ConfigureApplicationPartManager(m =>
                {
                    m.FeatureProviders.Clear();
                    if (withController)
                    {
                        m.FeatureProviders.Add(new OnlyController());
                    }
                });
            builder.Services.AddHttpContextAccessor()
                .UseEntities<ManualContext>(o =>
                {
                    o.UseDefaults();
                    o.UseManualMapping();
                    o.UseAttachmentUris();
                    o.ConfigureValidation(v => (v.Enabled, v.ThrowOnError) = (true, false));
                })
                .WithAttachments(_ => new BinaryFileService(new FileSystemOptions { RootFolder = files }))
                .For<ManualProduct>(e =>
                {
                    map(e);
                    e.Includes((query, _) => query.Include(x => x.Variants).Include(x => x.Attachments!).ThenInclude(x => x.Attachment));
                    e.Related(x => x.Variants);
                    e.HasAttachments<ManualContext, ManualProduct, ManualProductAttachment>(x => x.Attachments, attachments);
                });
            var app = builder.Build();
            app.MapControllers();
            app.MapEntityEndpoints(o => o.Prefix = "mapped");
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<ManualContext>().Database.EnsureCreatedAsync();
            }
            await app.StartAsync();
            return new Host(app, connection, log, files);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            await connection.DisposeAsync();
            Directory.Delete(files, true);
        }
    }

    private sealed class OnlyController
        : Microsoft.AspNetCore.Mvc.ApplicationParts.IApplicationFeatureProvider<Microsoft.AspNetCore.Mvc.Controllers.ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<Microsoft.AspNetCore.Mvc.ApplicationParts.ApplicationPart> parts,
            Microsoft.AspNetCore.Mvc.Controllers.ControllerFeature feature)
            => feature.Controllers.Add(System.Reflection.IntrospectionExtensions.GetTypeInfo(typeof(ManualProductsController)));
    }

    // an entity a controller serves gets no mapped endpoints, so each surface has a host of its own
    private static Task<Host> StartMapped(string route)
        => Host.Start(e => e.UseMapping<ManualProductDto, ManualProductInputDto>(ManualProductMaps.ToDto, ManualProductMaps.ToEntity, ManualProductMaps.ToInput),
            withController: route == Controller);

    private static async Task<JsonElement> Item(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {response.RequestMessage?.RequestUri} {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("item");
    }

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task Hand_Written_Maps_Serve_Every_Read_And_Write(string route)
    {
        await using var host = await StartMapped(route);

        var created = await Item(await host.Client.PostAsJsonAsync(route, new
        {
            name = "Hammer", origin = "BE",
            variants = new[] { new { id = 0, name = "S" }, new { id = 0, name = "L" } },
            attachments = new[] { new { newFileName = "a.txt", newBytes = "aGk=" } }
        }));
        var id = created.GetProperty("id").GetInt32();
        var keptVariant = created.GetProperty("variants")[0].GetProperty("id").GetInt32();
        var updated = await Item(await host.Client.PutAsJsonAsync($"{route}/{id}", new { name = "Mallet", origin = "BE", variants = new[] { new { id = keptVariant, name = "S2" } } }));
        var list = await host.Client.GetFromJsonAsync<JsonElement>(route);

        Assert.Equal("Hammer", created.GetProperty("name").GetString());
        Assert.Equal(2, created.GetProperty("variants").GetArrayLength());
        Assert.Equal("Mallet", updated.GetProperty("name").GetString());
        var variant = Assert.Single(updated.GetProperty("variants").EnumerateArray());
        Assert.Equal((keptVariant, "S2"), (variant.GetProperty("id").GetInt32(), variant.GetProperty("name").GetString()));
        // not sent, so left alone; and its Uri is set after the app's own map ran
        var attachment = Assert.Single(updated.GetProperty("attachments").EnumerateArray());
        Assert.Equal("a.txt", attachment.GetProperty("attachment").GetProperty("fileName").GetString());
        if (route == Mapped) // the controller's host has no download route to link to
        {
            Assert.Contains("a.txt", attachment.GetProperty("uri").GetString());
        }
        Assert.Equal("Mallet", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Patch_Keeps_A_Renamed_Member_It_Leaves_Out(string route)
    {
        await using var host = await StartMapped(route);
        var id = (await Item(await host.Client.PostAsJsonAsync(route, new { name = "Hammer", origin = "BE", variants = new[] { new { id = 0, name = "S" } } }))).GetProperty("id").GetInt32();

        var origin = await Item(await host.Client.PatchAsJsonAsync($"{route}/{id}", new { origin = "NL" }));
        var name = await Item(await host.Client.PatchAsJsonAsync($"{route}/{id}", new { name = "Mallet" }));
        var cleared = await Item(await host.Client.PatchAsJsonAsync($"{route}/{id}", new { origin = (string?)null }));

        Assert.Equal(("Hammer", "NL"), (origin.GetProperty("name").GetString(), origin.GetProperty("origin").GetString()));
        Assert.Equal(("Mallet", "NL"), (name.GetProperty("name").GetString(), name.GetProperty("origin").GetString()));
        Assert.Equal(("Mallet", null), (cleared.GetProperty("name").GetString(), cleared.GetProperty("origin").GetString()));
        Assert.Single(cleared.GetProperty("variants").EnumerateArray());
        Assert.Empty(host.Issues(PatchLoss));
    }

    [Fact]
    public async Task Without_An_Input_Map_A_Patch_Clears_A_Renamed_Column_And_Keeps_A_Renamed_Collection()
    {
        await using var host = await Host.Start(e => e.UseMapping(
            (ManualProduct p) => ManualProductMaps.ToDto(p),
            (ManualRenamedInputDto i) => new ManualProduct
            {
                Id = i.Id, Title = i.Name, Origin = i.Origin,
                Variants = i.Options?.Select(v => new ManualVariant { Id = v.Id, Name = v.Name }).ToList()
            }), withController: false);
        var id = (await Item(await host.Client.PostAsJsonAsync(Mapped, new { name = "Hammer", origin = "BE", options = new[] { new { id = 0, name = "S" } } }))).GetProperty("id").GetInt32();

        var patched = await Item(await host.Client.PatchAsJsonAsync($"{Mapped}/{id}", new { origin = "NL" }));

        Assert.Equal(JsonValueKind.Null, patched.GetProperty("name").ValueKind);
        Assert.Single(patched.GetProperty("variants").EnumerateArray());
    }

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task An_Update_Keeps_Reorders_And_Drops_Attachments(string route)
    {
        await using var host = await StartMapped(route);
        var created = await Item(await host.Client.PostAsJsonAsync(route, new
        {
            name = "Hammer",
            attachments = new[] { "a.txt", "b.txt", "c.txt" }.Select(f => new { newFileName = f, newBytes = "aGk=" })
        }));
        var id = created.GetProperty("id").GetInt32();
        var stored = created.GetProperty("attachments").EnumerateArray()
            .ToDictionary(a => a.GetProperty("attachment").GetProperty("fileName").GetString()!, a => (Id: a.GetProperty("id").GetInt32(), AttachmentId: a.GetProperty("attachmentId").GetInt32()));

        var updated = await Item(await host.Client.PutAsJsonAsync($"{route}/{id}", new
        {
            name = "Hammer",
            attachments = new[] { "c.txt", "a.txt" }.Select(f => new { id = stored[f].Id, objectId = id, attachmentId = stored[f].AttachmentId })
        }));

        var links = updated.GetProperty("attachments").EnumerateArray().OrderBy(a => a.GetProperty("sortOrder").GetInt32()).ToArray();
        Assert.Equal(["c.txt", "a.txt"], links.Select(a => a.GetProperty("attachment").GetProperty("fileName").GetString()));
        Assert.Equal([stored["c.txt"].Id, stored["a.txt"].Id], links.Select(a => a.GetProperty("id").GetInt32()));
        Assert.Equal([0, 1], links.Select(a => a.GetProperty("sortOrder").GetInt32()));
    }

    [Fact]
    public async Task An_Attachment_Dto_Of_The_App_Takes_Its_Own_Maps_And_Still_Gets_Its_Uri()
    {
        await using var host = await Host.Start(
            e => e.UseMapping<ManualProductDto, ManualProductInputDto>(ManualProductMaps.ToDto, ManualProductMaps.ToEntity, ManualProductMaps.ToInput),
            withController: false,
            attachments: a => a.UseMapping<CaptionedAttachmentDto, EntityAttachmentInputDto>(
                link => new CaptionedAttachmentDto { Id = link.Id, ObjectId = link.ObjectId, Caption = $"File {link.Attachment?.FileName}" },
                input => input.ToEntity<ManualProductAttachment>()));
        var id = (await Item(await host.Client.PostAsJsonAsync(Mapped, new
        {
            name = "Hammer", attachments = new[] { new { newFileName = "a.txt", newBytes = "aGk=" } }
        }))).GetProperty("id").GetInt32();

        var links = await host.Client.GetFromJsonAsync<JsonElement>($"{Mapped}/{id}/attachments");

        var link = Assert.Single(links.GetProperty("items").EnumerateArray());
        Assert.Equal("File a.txt", link.GetProperty("caption").GetString());
        Assert.Contains("a.txt", link.GetProperty("uri").GetString());
    }

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task Complete_Maps_Start_Without_An_Issue(string route)
    {
        await using var host = await StartMapped(route);

        Assert.Empty(host.Issues(NoMap));
    }

    [Fact]
    public async Task A_Declared_Pair_Without_Maps_Is_Reported_At_Startup()
    {
        await using var host = await Host.Start(e => e.UseMapping<ManualProductDto, ManualProductInputDto>());

        var issue = Assert.Single(host.Issues(NoMap));
        Assert.Contains("ManualProduct → ManualProductDto", issue);
        Assert.Contains("ManualProductInputDto → ManualProduct", issue);
        // the attachment pairs are the library's
        Assert.DoesNotContain(nameof(ManualProductAttachment), issue);
    }

    [Theory]
    [InlineData(Controller)]
    [InlineData(Mapped)]
    public async Task A_Renamed_Input_Member_Without_An_Input_Map_Is_Warned_About(string route)
    {
        await using var host = await Host.Start(e => e.UseMapping<ManualProductDto, ManualProductInputDto>(ManualProductMaps.ToDto, ManualProductMaps.ToEntity),
            withController: route == Controller);

        var issue = Assert.Single(host.Issues(PatchLoss));
        Assert.Contains("ManualProductInputDto.Name (ManualProduct)", issue);
        Assert.DoesNotContain("ManualProductInputDto.Origin", issue);
    }

    [Fact]
    public async Task An_Entity_That_Serves_No_Patch_Is_Not()
    {
        await using var host = await Host.Start(e =>
        {
            e.UseMapping<ManualProductDto, ManualProductInputDto>(ManualProductMaps.ToDto, ManualProductMaps.ToEntity);
            e.Endpoints(o => o.Exclude(EntityEndpoint.Patch));
        }, withController: false);

        Assert.Empty(host.Issues(PatchLoss));
    }
}
