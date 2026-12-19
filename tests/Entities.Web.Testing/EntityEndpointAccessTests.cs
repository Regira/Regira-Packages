using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Regira.Entities.DependencyInjection.Extensions;
using Regira.Entities.EFcore.Extensions;
using Microsoft.AspNetCore.Http;
using Regira.Entities.Mapping.Abstractions;
using Regira.Entities.Models;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.DependencyInjection;
using Regira.Entities.Web.Endpoints;
using Regira.Utilities;

namespace Entities.Web.Testing;

/// <summary>
/// Who may do what on a mapped entity: <c>POST</c> an upsert by default and create-only when asked, one endpoint
/// authorized apart, and archived rows reserved by an <see cref="IArchivedReadPolicy"/>.
/// </summary>
public class EntityEndpointAccessTests
{
    private sealed class JsonMapper : IEntityMapper
    {
        public TTarget Map<TTarget>(object source) => JsonSerializer.Deserialize<TTarget>(JsonSerializer.Serialize(source))!;
        public TTarget Map<TSource, TTarget>(TSource source, TTarget target) => ObjectUtility.Fill(target, source!);
    }

    /// <summary>Signs a caller in with the roles its X-Roles header names.</summary>
    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Roles", out var roles))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }
            var claims = roles.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => new Claim(ClaimTypes.Role, r));
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class Host(WebApplication app, SqliteConnection connection) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();

        public static async Task<Host> CreateAsync(Action<EntityEndpointOptions> configure, Action<IServiceCollection>? services = null, bool groupPolicy = true)
        {
            var connection = new SqliteConnection("Filename=:memory:");
            connection.Open();
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Services.AddDbContext<EndpointContext>(db => db.UseSqlite(connection));
            builder.Services.AddSingleton<IEntityMapper, JsonMapper>();
            builder.Services.AddAuthentication("Header").AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>("Header", null);
            builder.Services.AddAuthorization(o =>
            {
                o.AddPolicy("Users", p => p.RequireAuthenticatedUser());
                o.AddPolicy("Updaters", p => p.RequireRole("Updater"));
            });
            builder.Services.UseEntities<EndpointContext>(o => o.UseDefaults())
                .For<Note>(e => e.Endpoints(o =>
                {
                    o.UseDtos<Note, Note>();
                    configure(o);
                }))
                .For<Ticket, TicketSearchObject, TicketSortBy, TicketIncludes>(e => e.Endpoints(o => o.Disable()))
                .For<InterventionType>(e => e.Endpoints(o => o.Disable()))
                .For<Orphan>(e => e.Endpoints(o => o.Disable()));
            services?.Invoke(builder.Services);
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            var group = app.MapEntityEndpoints();
            if (groupPolicy)
            {
                group.RequireAuthorization("Users");
            }
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<EndpointContext>();
                await db.Database.EnsureCreatedAsync();
                db.Notes.AddRange(new Note { Title = "kept" }, new Note { Title = "archived", IsArchived = true });
                await db.SaveChangesAsync();
            }
            await app.StartAsync();
            return new Host(app, connection);
        }

        public Task<HttpResponseMessage> Send(HttpMethod method, string url, string roles, object? body = null)
        {
            var request = new HttpRequestMessage(method, url) { Content = body == null ? null : JsonContent.Create(body) };
            request.Headers.Add("X-Roles", roles);
            return Client.SendAsync(request);
        }

        public async Task<string?> Title(int id)
        {
            var response = await Client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/notes/{id}") { Headers = { { "X-Roles", "Reader" } } });
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("item").GetProperty("title").GetString();
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
            connection.Close();
        }
    }

    // today's documented behaviour, kept as the default: an input with an existing id updates that row
    [Fact]
    public async Task By_Default_A_Post_With_An_Existing_Id_Updates_That_Row()
    {
        await using var host = await Host.CreateAsync(_ => { });

        var response = await host.Send(HttpMethod.Post, "/notes", "Creator", new Note { Id = 1, Title = "overwritten" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("overwritten", await host.Title(1));
    }

    [Fact]
    public async Task Create_Only_Refuses_An_Input_That_Names_An_Existing_Row_And_Saves_Nothing()
    {
        await using var host = await Host.CreateAsync(o => o.CreateOnly = true);

        var refused = await host.Send(HttpMethod.Post, "/notes", "Creator", new Note { Id = 1, Title = "overwritten" });
        var created = await host.Send(HttpMethod.Post, "/notes", "Creator", new Note { Title = "new" });

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var problem = JsonDocument.Parse(await refused.Content.ReadAsStringAsync()).RootElement;
        Assert.Contains(problem.GetProperty("errors").EnumerateObject(), p => string.Equals(p.Name, "Id", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("kept", await host.Title(1));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal("new", await host.Title(3));
    }

    [Fact]
    public async Task One_Endpoint_Can_Require_A_Policy_Of_Its_Own()
    {
        await using var host = await Host.CreateAsync(o => o
            .RequireAuthorization(EntityEndpoint.Modify, "Updaters")
            .RequireAuthorization(EntityEndpoint.Save, "Updaters"));

        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Post, "/notes", "Creator", new Note { Title = "new" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Put, "/notes/1", "Creator", new Note { Id = 1, Title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, "/notes/save", "Creator", new Note { Id = 1, Title = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Put, "/notes/1", "Updater", new Note { Id = 1, Title = "updated" })).StatusCode);
        Assert.Equal("updated", await host.Title(1));
    }

    // no policy named: the default policy, an authenticated caller; AllowAnonymous on the same endpoint lets anyone in
    [Fact]
    public async Task One_Endpoint_Without_A_Policy_Name_Requires_An_Authenticated_Caller()
    {
        await using var host = await Host.CreateAsync(o => o
            .RequireAuthorization(EntityEndpoint.Modify)
            .AllowAnonymous(EntityEndpoint.Delete).RequireAuthorization(EntityEndpoint.Delete, "Updaters"), groupPolicy: false);

        var anonymous = await host.Client.PutAsJsonAsync("/notes/1", new Note { Id = 1, Title = "anonymous" });
        var signedIn = await host.Send(HttpMethod.Put, "/notes/1", "Creator", new Note { Id = 1, Title = "signed in" });
        var anonymousDelete = await host.Client.DeleteAsync("/notes/2");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, anonymousDelete.StatusCode);
    }

    private static readonly string[] ArchivedReads =
    [
        "/notes?archived=Only", "/notes?archived=Included", "/notes/search?archived=Only", "/notes/2?archived=Included"
    ];

    // today's behaviour, kept as the default: without a policy any reader may ask for archived rows
    [Fact]
    public async Task Without_A_Policy_Any_Reader_Reads_Archived_Rows()
    {
        await using var host = await Host.CreateAsync(_ => { });

        foreach (var url in ArchivedReads)
        {
            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, url, "Reader")).StatusCode);
        }
        var only = JsonDocument.Parse(await (await host.Send(HttpMethod.Get, "/notes?archived=Only", "Reader")).Content.ReadAsStringAsync());
        Assert.Equal("archived", only.RootElement.GetProperty("items")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_Policy_Reserves_Archived_Rows_On_Every_Read_And_Leaves_The_Rest_Alone()
    {
        await using var host = await Host.CreateAsync(_ => { }, services => services
            .AddHttpContextAccessor()
            .AddSingleton<IArchivedReadPolicy>(sp =>
            {
                var http = sp.GetRequiredService<IHttpContextAccessor>();
                return new ArchivedReadPolicy((_, _) => http.HttpContext?.User.IsInRole("Admin") == true);
            }));

        foreach (var url in ArchivedReads)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, url, "Reader")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, url, "Admin")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/notes", "Reader")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/notes?archived=Excluded", "Reader")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, "/notes/1", "Reader")).StatusCode);
    }
}
