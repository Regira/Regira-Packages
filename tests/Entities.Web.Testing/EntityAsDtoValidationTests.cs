using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.DependencyInjection.Validation;
using Regira.Entities.Models;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Web.Controllers.Abstractions;
using Regira.Entities.Web.Endpoints;
using Testing.Library.Contoso;
using Testing.Library.Data;

namespace Entities.Web.Testing;

/// <summary>
/// The startup warning for an entity served as its own DTO: an entity-typed controller base, or mapped endpoints with
/// <c>UseDtos&lt;TEntity, TEntity&gt;()</c>. It warns, never throws, and <c>AllowEntityAsDto</c> silences it.
/// </summary>
public class EntityAsDtoValidationTests
{
    // internal on purpose: invisible to the default ControllerFeatureProvider, so no other host picks them up
    internal class EntityTypedCourseController : EntityControllerBase<Course>;
    internal class DtoTypedCourseController : EntityControllerBase<Course, CourseOutput, CourseInput>;
    internal class OutputOnlyCourseController : EntityControllerBase<Course, Course, CourseInput>;
    internal class InputOnlyCourseController : EntityControllerBase<Course, CourseOutput, Course>;
    internal class DerivedDtoCourseController : EntityControllerBase<Course, CourseFull, CourseFull>;
    internal class KeyedEntityTypedCourseController : EntityControllerBase<Course, int>;
    internal class ComplexEntityTypedCourseController
        : EntityControllerBase<Course, int, SearchObject<int>, CourseSortBy, CourseIncludes, Course, Course>;
    internal enum CourseSortBy { Title }
    [Flags]
    internal enum CourseIncludes { None = 0 }
    /// <summary>The shortcut that still carries every column both ways.</summary>
    internal class CourseFull : Course;
    internal class CourseOutput
    {
        public int Id { get; set; }
        public string? Title { get; set; }
    }
    internal class CourseInput
    {
        public string? Title { get; set; }
    }

    private const string Warning = "is its own DTO";

    private sealed class FixedControllerFeatureProvider(params TypeInfo[] controllers) : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in controllers)
            {
                feature.Controllers.Add(controller);
            }
        }
    }

    private sealed class FakeMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => (TTarget)source;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => target;
    }

    private sealed class LogCapture : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();
        public ILogger CreateLogger(string categoryName) => new Logger(this);
        public void Dispose() { }

        private sealed class Logger(LogCapture capture) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => capture.Entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    // the startup checks as UseEntities() registers them, over the given controllers
    private static Task<string[]> Warnings(Type controller, bool allowEntityAsDto = false)
        => Warnings([controller], allowEntityAsDto);
    private static async Task<string[]> Warnings(Type[] controllers, bool allowEntityAsDto = false)
    {
        var capture = new LogCapture();
        var services = new ServiceCollection().AddDbContext<ContosoContext>();
        services.AddLogging(l => l.AddProvider(capture));
        services.AddSingleton<IEntityMapper>(new FakeMapper());
        var partManager = new ApplicationPartManager();
        partManager.FeatureProviders.Add(new FixedControllerFeatureProvider(controllers.Select(c => c.GetTypeInfo()).ToArray()));
        services.AddSingleton(partManager);
        services.UseEntities<ContosoContext>(o => o.ConfigureValidation(v =>
            {
                v.Enabled = true;
                v.ThrowOnError = false;
                v.AllowEntityAsDto = allowEntityAsDto;
            }))
            .For<Course>();

        await using var provider = services.BuildServiceProvider();
        foreach (var hosted in provider.GetServices<IHostedService>())
        {
            await hosted.StartAsync(CancellationToken.None);
        }
        return capture.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains(Warning)).Select(e => e.Message).ToArray();
    }

    [Fact]
    public async Task An_Entity_Typed_Controller_Is_Warned_About()
    {
        var warnings = await Warnings(typeof(EntityTypedCourseController));

        var warning = Assert.Single(warnings);
        Assert.Contains(nameof(EntityTypedCourseController), warning);
        Assert.Contains("output and input", warning);
        Assert.Contains("AllowEntityAsDto", warning);
    }

    [Fact]
    public async Task A_Dto_Typed_Controller_Is_Not()
    {
        Assert.Empty(await Warnings(typeof(DtoTypedCourseController)));
    }

    [Theory]
    [InlineData(typeof(OutputOnlyCourseController), "output DTO is the entity")]
    [InlineData(typeof(InputOnlyCourseController), "input DTO is the entity")]
    [InlineData(typeof(DerivedDtoCourseController), "output DTO CourseFull derives from the entity, input DTO CourseFull derives from the entity")]
    [InlineData(typeof(KeyedEntityTypedCourseController), "output and input DTO are the entity")]
    [InlineData(typeof(ComplexEntityTypedCourseController), "output and input DTO are the entity")]
    public async Task Each_Side_And_Each_Arity_Is_Warned_About(Type controller, string exposure)
    {
        var warning = Assert.Single(await Warnings(controller));

        Assert.Contains($"{controller.Name} ({exposure})", warning);
    }

    [Fact]
    public async Task Several_Surfaces_Share_One_Warning()
    {
        var warning = Assert.Single(await Warnings([typeof(EntityTypedCourseController), typeof(InputOnlyCourseController)]));

        Assert.Contains(nameof(EntityTypedCourseController), warning);
        Assert.Contains(nameof(InputOnlyCourseController), warning);
    }

    [Fact]
    public async Task AllowEntityAsDto_Silences_The_Warning()
    {
        Assert.Empty(await Warnings(typeof(EntityTypedCourseController), allowEntityAsDto: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mapped_Endpoints_With_The_Entity_As_Dto_Are_Warned_About_Without_Mvc(bool allowEntityAsDto)
    {
        var capture = new LogCapture();
        var connection = new SqliteConnection("Filename=:memory:");
        connection.Open();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(capture);
        builder.Services.AddDbContext<ContosoContext>(db => db.UseSqlite(connection));
        builder.Services.AddSingleton<IEntityMapper>(new FakeMapper());
        builder.Services
            .UseEntities<ContosoContext>(o => o.ConfigureValidation(v =>
            {
                v.Enabled = true;
                v.ThrowOnError = false;
                v.AllowEntityAsDto = allowEntityAsDto;
            }))
            .For<Course>(e => e.Endpoints(o => o.UseDtos<Course, Course>()));

        await using var app = builder.Build();
        app.MapEntityEndpoints();
        await app.StartAsync();
        connection.Close();
        // a minimal-API host: no MVC, so the validator has no ApplicationPartManager and judges the mapped endpoints only
        Assert.Null(app.Services.GetService<ApplicationPartManager>());

        var warnings = capture.Entries.Where(e => e.Level == LogLevel.Warning && e.Message.Contains(Warning)).ToArray();
        if (allowEntityAsDto)
        {
            Assert.Empty(warnings);
        }
        else
        {
            Assert.Contains("the mapped endpoints of Course", Assert.Single(warnings).Message);
        }
    }
}
