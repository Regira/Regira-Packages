using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Entities.Attachments.Abstractions;
using Regira.Entities.Attachments.Models;
using Regira.Entities.DependencyInjection.Attachments;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.DependencyInjection.ServiceCollections;
using Regira.Entities.Mapping;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Mapping.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Attachments.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;

namespace Entities.Web.Testing;

/// <summary>What the startup checks of <c>UseManualMapping()</c> and of <c>PATCH</c> report, and what they leave alone.</summary>
public class ManualMappingValidationTests
{
    public class Order : IEntity<int>
    {
        public int Id { get; set; }
        public string? Title { get; set; }
        public ICollection<OrderLine>? Lines { get; set; }
        public List<string>? Tags { get; set; }
    }
    public class OrderLine : IEntity<int>
    {
        public int Id { get; set; }
        public int OrderId { get; set; }
    }
    public class OrderDto { public int Id { get; set; } }
    public class OrderInputDto { public int Id { get; set; } }
    /// <summary>A related collection, a reference, a stored list and a column, each under a name the entity does not have.</summary>
    public class RenamedOrderInputDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public List<string>? Labels { get; set; }
        public ICollection<OrderInputDto>? Items { get; set; }
        public OrderInputDto? Origin { get; set; }
    }

    public class TagBase : IEntity<int> { public int Id { get; set; } }
    public class Tag : TagBase;
    public class TagInput : Tag;

    public class Document : IEntity<int>, IHasAttachments<DocumentAttachment>
    {
        public int Id { get; set; }
        public bool? HasAttachment { get; set; }
        public ICollection<DocumentAttachment>? Attachments { get; set; }
    }
    public class DocumentAttachment : EntityAttachment;
    public record CaptionedDto : EntityAttachmentDto;

    public class LongAttachment : Attachment<long>;
    public class LongLink : EntityAttachment<long, long, long, LongAttachment>;
    public class LongDocument : IEntity<long>, IHasAttachments<LongLink, long, long, long, LongAttachment>
    {
        public long Id { get; set; }
        public bool? HasAttachment { get; set; }
        public ICollection<LongLink>? Attachments { get; set; }
    }

    public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options);

    // internal on purpose: invisible to the default ControllerFeatureProvider, so no other host picks them up
    internal class RenamedOrderController : EntityControllerBase<Order, OrderDto, RenamedOrderInputDto>;
    internal class TagController : EntityControllerBase<Tag, TagBase, TagInput>;
    internal class LongLinkController
        : EntityControllerBase<LongLink, long, EntityAttachmentSearchObject<long, long>, EntityAttachmentDto, EntityAttachmentInputDto>;
    internal class CaptionedController : EntityAttachmentControllerBase<DocumentAttachment, CaptionedDto, EntityAttachmentInputDto>;

    private sealed class FixedControllerFeatureProvider(Type[] controllers) : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in controllers)
            {
                feature.Controllers.Add(controller.GetTypeInfo());
            }
        }
    }

    private sealed class OtherMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => (TTarget)source;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => target;
    }

    private sealed class LogCapture : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(LogCapture capture) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => capture.Messages.Enqueue(formatter(state, exception));
        }
    }

    private static async Task<string[]> Issues(string about, Type[] controllers, Action<EntityServiceCollection<ShopContext>> register,
        Action<IServiceCollection>? then = null)
    {
        var capture = new LogCapture();
        var services = new ServiceCollection().AddDbContext<ShopContext>(o => o.UseSqlite("Filename=:memory:"));
        services.AddLogging(l => l.AddProvider(capture));
        var partManager = new ApplicationPartManager();
        partManager.FeatureProviders.Add(new FixedControllerFeatureProvider(controllers));
        services.AddSingleton(partManager);
        register(services.UseEntities<ShopContext>(o =>
        {
            o.UseManualMapping();
            o.ConfigureValidation(v => (v.Enabled, v.ThrowOnError) = (true, false));
        }));
        then?.Invoke(services);

        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }
        return capture.Messages.Where(m => m.Contains(about)).ToArray();
    }

    private const string NoMap = "has no map for";

    [Fact]
    public async Task An_Attachment_Controllers_Dto_Without_A_Map_Is_Reported()
    {
        var issue = Assert.Single(await Issues(NoMap, [typeof(CaptionedController)], s => s.For<Document>(e =>
            e.HasAttachments<ShopContext, Document, DocumentAttachment>(x => x.Attachments))));

        Assert.Contains("DocumentAttachment → CaptionedDto", issue);
        // the input pair is the library's
        Assert.DoesNotContain("EntityAttachmentInputDto", issue);
    }

    [Fact]
    public async Task And_Not_With_One()
    {
        Assert.Empty(await Issues(NoMap, [typeof(CaptionedController)], s => s.For<Document>(e =>
            e.HasAttachments<ShopContext, Document, DocumentAttachment>(x => x.Attachments, a => a.UseMapping<CaptionedDto, EntityAttachmentInputDto>(
                link => new CaptionedDto { Id = link.Id }, input => input.ToEntity<DocumentAttachment>())))));
    }

    [Fact]
    public async Task The_Default_Dtos_Of_A_Link_With_Another_Key_Are_Not_Reported()
    {
        // HasAttachments() registers them itself
        Assert.Empty(await Issues(NoMap, [], s => s.For<LongDocument, long>(e =>
            e.HasAttachments<ShopContext, LongDocument, long, LongLink, long, EntityAttachmentSearchObject<long, long>, long, LongAttachment>())));
    }

    [Fact]
    public async Task Unless_A_Controller_Serves_Them()
    {
        var issue = Assert.Single(await Issues(NoMap, [typeof(LongLinkController)], s => s.For<LongDocument, long>(e =>
            e.HasAttachments<ShopContext, LongDocument, long, LongLink, long, EntityAttachmentSearchObject<long, long>, long, LongAttachment>())));

        Assert.Contains("LongLink → EntityAttachmentDto", issue);
        Assert.Contains("EntityAttachmentInputDto → LongLink", issue);
    }

    [Fact]
    public async Task A_Dto_The_Entity_Already_Is_Needs_No_Map()
    {
        Assert.Empty(await Issues(NoMap, [typeof(TagController)], s => s.For<Tag>()));
    }

    [Fact]
    public async Task Maps_Another_Mapper_Overrides_Are_Reported()
    {
        void Register(EntityServiceCollection<ShopContext> s)
            => s.For<Order>(e => e.UseMapping((Order o) => new OrderDto { Id = o.Id }, (OrderInputDto i) => new Order { Id = i.Id }));

        Assert.Empty(await Issues("never run", [], Register));
        Assert.Single(await Issues("never run", [], Register, s => s.AddTransient<IEntityMapper, OtherMapper>()));
    }

    [Fact]
    public async Task A_Patch_Warning_Leaves_Out_A_Related_Collection()
    {
        var issue = Assert.Single(await Issues("A PATCH that leaves", [typeof(RenamedOrderController)], s => s.For<Order>()));

        Assert.Contains("RenamedOrderInputDto.Name (Order)", issue);
        // a list of values is a column
        Assert.Contains("RenamedOrderInputDto.Labels (Order)", issue);
        // a reference takes its foreign key with it
        Assert.Contains("RenamedOrderInputDto.Origin (Order)", issue);
        // null reads as "not sent": the rows stay
        Assert.DoesNotContain("RenamedOrderInputDto.Items", issue);
    }
}
