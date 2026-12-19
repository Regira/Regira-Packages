using Microsoft.AspNetCore.Routing;

namespace Regira.Entities.Web.Endpoints;

/// <summary>
/// How <c>MapEntityEndpoints()</c> maps one entity, set with <c>e.Endpoints(o => …)</c> on its <c>For&lt;&gt;()</c>
/// registration. Without it the entity maps every endpoint under the kebab-case plural of its name.
/// </summary>
public class EntityEndpointOptions
{
    private readonly HashSet<EntityEndpoint> _excluded = [];
    private readonly HashSet<EntityEndpoint> _anonymous = [];
    private readonly Dictionary<EntityEndpoint, string[]> _policies = [];

    /// <summary>
    /// The entity's route, relative to the prefix <c>MapEntityEndpoints()</c> takes. <c>null</c> = the kebab-case plural of the
    /// entity's name (<c>Product</c> → <c>products</c>, <c>InterventionType</c> → <c>intervention-types</c>); an irregular
    /// plural (<c>Person</c>) needs it.
    /// </summary>
    public string? Route { get; set; }
    /// <summary>Whether <c>MapEntityEndpoints()</c> leaves the entity out (<see cref="Disable"/>).</summary>
    public bool IsDisabled { get; private set; }
    /// <summary>The endpoints <c>MapEntityEndpoints()</c> leaves out of the entity's set (<see cref="Exclude"/>).</summary>
    public IReadOnlySet<EntityEndpoint> Excluded => _excluded;
    /// <summary>The endpoints open to anonymous callers whatever policy secures the rest (<see cref="AllowAnonymous"/>).</summary>
    public IReadOnlySet<EntityEndpoint> Anonymous => _anonymous;
    /// <summary>The authorization policies an endpoint requires on top of the group's own (<see cref="RequireAuthorization"/>).</summary>
    public IReadOnlyDictionary<EntityEndpoint, string[]> Policies => _policies;
    /// <summary>
    /// Whether <c>POST</c> (<see cref="EntityEndpoint.Create"/>) only creates. <c>false</c> by default: an input carrying
    /// the id of an existing row updates it, so a caller allowed to create can update. <c>true</c> refuses any input that
    /// carries an id (a non-default key, stored or not) with a 400 on <c>Id</c> and saves nothing, so <c>POST</c> only
    /// creates rows whose key the server assigns. <c>POST save</c> (<see cref="EntityEndpoint.Save"/>) stays an upsert:
    /// exclude it, or give it the policy <c>PUT</c> has.
    /// </summary>
    public bool CreateOnly { get; set; }
    /// <summary>
    /// Whether the file uploads (<see cref="EntityEndpoint.Upload"/>, <see cref="EntityEndpoint.ReplaceFile"/>) validate an
    /// antiforgery token. <c>false</c> by default, for API clients, which send none. A host that authenticates with a
    /// cookie sets it: a cross-site page can post a multipart form, with that cookie, without a CORS preflight. It then
    /// calls <c>AddAntiforgery()</c> and <c>app.UseAntiforgery()</c>, and its client sends the token.
    /// </summary>
    public bool UploadAntiforgery { get; set; }
    /// <summary>
    /// The largest request body, in bytes, the file uploads take; a larger one is refused before the handler runs.
    /// <c>null</c> by default: the server's own limits apply (Kestrel: 30,000,000 bytes per request; a form's multipart
    /// body: 128 MiB).
    /// </summary>
    public long? MaxUploadSize { get; set; }
    /// <summary>
    /// Decides, from the file name and the content type the client declares, whether the file uploads take a file; a
    /// refused file answers 400 on <c>file</c> and nothing is stored. <c>null</c> by default: every file is taken. Both values
    /// are the client's word, not the file's content: a host that serves the files back checks the content where it
    /// matters.
    /// </summary>
    public Func<string, string?, bool>? AcceptFile { get; set; }
    /// <summary>The read DTO the endpoints answer with; <c>null</c> = the one <c>UseMapping&lt;TDto, TInputDto&gt;()</c> declared.</summary>
    public Type? DtoType { get; private set; }
    /// <summary>The input DTO the endpoints bind; <c>null</c> = the one <c>UseMapping&lt;TDto, TInputDto&gt;()</c> declared.</summary>
    public Type? InputDtoType { get; private set; }

    /// <summary>Keeps the entity off the mapped surface — for one served by a controller of its own or by nothing at all.</summary>
    public EntityEndpointOptions Disable()
    {
        IsDisabled = true;
        return this;
    }

    /// <summary>Leaves these endpoints out of the entity's set.</summary>
    public EntityEndpointOptions Exclude(params EntityEndpoint[] endpoints)
    {
        _excluded.UnionWith(endpoints);
        return this;
    }

    /// <summary>
    /// Opens these endpoints to anonymous callers when a policy secures the rest — any <see cref="EntityEndpoint"/>, e.g.
    /// <see cref="EntityEndpoint.List"/>, <see cref="EntityEndpoint.Search"/> and <see cref="EntityEndpoint.Details"/> for
    /// public reads, or <see cref="EntityEndpoint.Download"/> for files an <c>&lt;img&gt;</c> loads. The attachment
    /// endpoints follow the owner's registration.
    /// </summary>
    public EntityEndpointOptions AllowAnonymous(params EntityEndpoint[] endpoints)
    {
        _anonymous.UnionWith(endpoints);
        return this;
    }

    /// <summary>
    /// Requires these authorization policies on one endpoint, on top of what secures the group: a role that may read but
    /// not write, or create but not update (<see cref="EntityEndpoint.Modify"/>, <see cref="EntityEndpoint.Patch"/>,
    /// <see cref="EntityEndpoint.Save"/>, and <see cref="EntityEndpoint.Create"/> unless <see cref="CreateOnly"/>).
    /// Calling it again for an endpoint adds policies; every one must be met. Without a policy name it requires the
    /// default policy: an authenticated caller, unless the host sets another default. <see cref="AllowAnonymous"/> on
    /// the same endpoint lets every caller in, these policies included.
    /// </summary>
    public EntityEndpointOptions RequireAuthorization(EntityEndpoint endpoint, params string[] policyNames)
    {
        _policies[endpoint] = _policies.TryGetValue(endpoint, out var existing) ? [.. existing, .. policyNames] : policyNames;
        return this;
    }

    /// <summary>
    /// The DTO pair the endpoints answer with and bind, when the entity declares none with <c>UseMapping</c>.
    /// <c>UseDtos&lt;Product, Product&gt;()</c> serves the entity as itself.
    /// </summary>
    public EntityEndpointOptions UseDtos<TDto, TInputDto>()
        where TDto : class
        where TInputDto : class
    {
        DtoType = typeof(TDto);
        InputDtoType = typeof(TInputDto);
        return this;
    }

    internal bool Maps(EntityEndpoint endpoint) => !_excluded.Contains(endpoint);
}

/// <summary>The <see cref="EntityEndpointOptions"/> of one entity, as <c>e.Endpoints(…)</c> registers them.</summary>
public sealed record EntityEndpointRegistration(Type EntityType, EntityEndpointOptions Options);

/// <summary>What <c>MapEntityEndpoints()</c> applies to all of the entities it maps.</summary>
public class EntityEndpointsOptions
{
    private readonly Dictionary<Type, Action<RouteGroupBuilder>> _groups = [];

    /// <summary>A base path for every entity route — what a route-prefix convention is for the controllers. Empty by default.</summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>
    /// Configures one entity's route group — a policy, a rate limit or a filter that differs from the rest; what applies
    /// to all of them goes on the group <c>MapEntityEndpoints()</c> returns.
    /// </summary>
    public EntityEndpointsOptions ConfigureGroup<TEntity>(Action<RouteGroupBuilder> configure)
    {
        _groups[typeof(TEntity)] = _groups.TryGetValue(typeof(TEntity), out var existing) ? existing + configure : configure;
        return this;
    }

    internal void ApplyGroup(Type entityType, RouteGroupBuilder group)
    {
        if (_groups.TryGetValue(entityType, out var configure))
        {
            configure(group);
        }
    }
}
