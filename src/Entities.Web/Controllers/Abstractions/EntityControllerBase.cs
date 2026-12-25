using Microsoft.AspNetCore.Mvc;
using Regira.DAL.Paging;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Web.Models;

namespace Regira.Entities.Web.Controllers.Abstractions;

/// <summary>
/// Basic EntityController without extra models.
/// <para>
/// ⚠️ The entity is its own DTO and input DTO: <c>GET</c> returns every column of the entity and of every related entity
/// it includes, and <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>POST save</c> write every column of the entity the client
/// sends (through an undeclared navigation, a nested object only sets a foreign key or is refused). <c>[ServerOwned]</c>
/// covers updates only, and only with the default preppers, and the endpoints are anonymous until the host requires
/// authorization. For a prototype or an internal tool; an API declares an output and an input DTO with <see cref="EntityControllerBase{TEntity, TDto, TInputDto}"/>.
/// The startup validation, in Development by default, warns for a subclass unless
/// <c>ConfigureValidation(v =&gt; v.AllowEntityAsDto = true)</c>.
/// </para>
/// </summary>
/// <typeparam name="TEntity"></typeparam>
public abstract class EntityControllerBase<TEntity> : EntityControllerBase<TEntity, SearchObject, TEntity, TEntity>
    where TEntity : class, IEntity<int>;
/// <summary>
/// Basic EntityController without extra models, for a key other than <see cref="int"/>.
/// <para>
/// ⚠️ The entity is its own DTO and input DTO: <c>GET</c> returns every column of the entity and of every related entity
/// it includes, and <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>POST save</c> write every column of the entity the client
/// sends (through an undeclared navigation, a nested object only sets a foreign key or is refused). <c>[ServerOwned]</c>
/// covers updates only, and only with the default preppers, and the endpoints are anonymous until the host requires
/// authorization. For a prototype or an internal tool; an API declares an output and an input DTO with <see cref="EntityControllerBase{TEntity, TDto, TInputDto}"/>.
/// The startup validation, in Development by default, warns for a subclass unless
/// <c>ConfigureValidation(v =&gt; v.AllowEntityAsDto = true)</c>.
/// </para>
/// </summary>
public abstract class EntityControllerBase<TEntity, TKey> : EntityControllerBase<TEntity, TKey, SearchObject<TKey>, TEntity, TEntity>
    where TEntity : class, IEntity<TKey>;
/// <summary>
/// Basic EntityController with DTO models
/// </summary>
/// <typeparam name="TEntity"></typeparam>
/// <typeparam name="TDto"></typeparam>
/// <typeparam name="TInputDto"></typeparam>
public abstract class EntityControllerBase<TEntity, TDto, TInputDto> : EntityControllerBase<TEntity, SearchObject, TDto, TInputDto>
    where TEntity : class, IEntity<int>
    where TDto : class
    where TInputDto : class;
/// <summary>
/// Default EntityController with custom <see cref="ISearchObject{TKey}"/> and DTO models
/// </summary>
/// <typeparam name="TEntity"></typeparam>
/// <typeparam name="TSearchObject"></typeparam>
/// <typeparam name="TDto"></typeparam>
/// <typeparam name="TInputDto"></typeparam>
public abstract class EntityControllerBase<TEntity, TSearchObject, TDto, TInputDto> : EntityControllerBase<TEntity, int, TSearchObject, TDto, TInputDto>
    where TEntity : class, IEntity<int>
    where TSearchObject : class, ISearchObject<int>
    where TDto : class
    where TInputDto : class;

/// <summary>
/// Default EntityController with custom <see cref="ISearchObject{TKey}"/> and DTO models
/// </summary>
/// <typeparam name="TEntity"></typeparam>
/// <typeparam name="TKey"></typeparam>
/// <typeparam name="TDto"></typeparam>
/// <typeparam name="TInputDto"></typeparam>
/// <typeparam name="TSearchObject"></typeparam>

[ApiController]
[EntityConstraintConflict]
public abstract class EntityControllerBase<TEntity, TKey, TSearchObject, TDto, TInputDto> : ControllerBase
    where TEntity : class, IEntity<TKey>
    where TSearchObject : class, ISearchObject<TKey>
    where TDto : class
    where TInputDto : class
{
    /// <summary>
    /// Whether <c>POST</c> (<see cref="Create"/>) only creates. <c>false</c> by default: an input carrying the id of an
    /// existing row updates it, so a caller allowed to create can update. <c>true</c> refuses any input that carries an id
    /// (a non-default key, stored or not) with a 400 on <c>Id</c>; <c>POST save</c> stays an upsert, so secure or override it as <c>PUT</c> is. To authorize one action
    /// apart, override it with an <c>[Authorize(Policy = …)]</c> of its own.
    /// </summary>
    protected virtual bool CreateOnly => false;

    // Details
    [HttpGet("{id}")]
    public virtual async Task<ActionResult<DetailsResult<TDto>>> Details([FromRoute] TKey id, [FromQuery] ArchivedFilter? archived = null)
        => await this.Details<TEntity, TKey, TDto>(id, archived) ?? NotFound();
    // List
    [HttpGet]
    public virtual Task<ActionResult<ListResult<TDto>>> List([FromQuery] TSearchObject so, [FromQuery] PagingInfo pagingInfo)
        => this.List<TEntity, TKey, TSearchObject, TDto>(so, pagingInfo);
    // Search
    [HttpGet("search")]
    public virtual Task<ActionResult<SearchResult<TDto>>> Search([FromQuery] TSearchObject so, [FromQuery] PagingInfo pagingInfo)
        => this.Search<TEntity, TKey, TSearchObject, TDto>(so, pagingInfo);

    // Save
    [HttpPost("save")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Save([FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model) ?? NotFound();
    // Add
    [HttpPost]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Create([FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model, default, CreateOnly) ?? NotFound();
    // Modify
    [HttpPut("{id}")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Modify([FromRoute] TKey id, [FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model, id) ?? NotFound();
    // Patch
    [HttpPatch("{id}")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Patch([FromRoute] TKey id)
        => await this.Patch<TEntity, TKey, TDto, TInputDto>(id) ?? NotFound();

    // Delete
    [HttpDelete("{id}")]
    public virtual async Task<ActionResult<DeleteResult<TDto>>?> Delete([FromRoute] TKey id)
        => await this.Delete<TEntity, TKey, TDto>(id) ?? NotFound();
}
/// <summary>
/// Complex EntityController
/// </summary>
/// <typeparam name="TEntity"></typeparam>
/// <typeparam name="TSo"></typeparam>
/// <typeparam name="TSortBy"></typeparam>
/// <typeparam name="TIncludes"></typeparam>
/// <typeparam name="TDto"></typeparam>
/// <typeparam name="TInputDto"></typeparam>
public abstract class EntityControllerBase<TEntity, TSo, TSortBy, TIncludes, TDto, TInputDto> : EntityControllerBase<TEntity, int, TSo, TSortBy, TIncludes, TDto, TInputDto>
    where TEntity : class, IEntity<int>
    where TSo : class, ISearchObject<int>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum
    where TDto : class
    where TInputDto : class;
/// <summary>
/// Complex EntityController
/// </summary>
/// <typeparam name="TEntity"></typeparam>
/// <typeparam name="TKey"></typeparam>
/// <typeparam name="TSo"></typeparam>
/// <typeparam name="TSortBy"></typeparam>
/// <typeparam name="TIncludes"></typeparam>
/// <typeparam name="TDto"></typeparam>
/// <typeparam name="TInputDto"></typeparam>

[ApiController]
[EntityConstraintConflict]
public abstract class EntityControllerBase<TEntity, TKey, TSo, TSortBy, TIncludes, TDto, TInputDto> : ControllerBase
    where TEntity : class, IEntity<TKey>
    where TSo : class, ISearchObject<TKey>, new()
    where TSortBy : struct, Enum
    where TIncludes : struct, Enum
    where TDto : class
    where TInputDto : class
{
    /// <summary>
    /// Whether <c>POST</c> (<see cref="Create"/>) only creates. <c>false</c> by default: an input carrying the id of an
    /// existing row updates it, so a caller allowed to create can update. <c>true</c> refuses any input that carries an id
    /// (a non-default key, stored or not) with a 400 on <c>Id</c>; <c>POST save</c> stays an upsert, so secure or override it as <c>PUT</c> is. To authorize one action
    /// apart, override it with an <c>[Authorize(Policy = …)]</c> of its own.
    /// </summary>
    protected virtual bool CreateOnly => false;

    // Details
    [HttpGet("{id}")]
    public virtual async Task<ActionResult<DetailsResult<TDto>>> Details([FromRoute] TKey id, [FromQuery] ArchivedFilter? archived = null)
        => await this.Details<TEntity, TKey, TDto>(id, archived) ?? NotFound();

    // List
    [HttpGet]
    public virtual Task<ActionResult<ListResult<TDto>>> List([FromQuery] TSo so,
        [FromQuery] PagingInfo pagingInfo, [FromQuery] TIncludes[] includes, [FromQuery] TSortBy[] sortBy)
        => List([so], pagingInfo, includes, sortBy);

    [HttpPost("list")]
    public virtual Task<ActionResult<ListResult<TDto>>> List([FromBody] TSo[] so,
        [FromQuery] PagingInfo pagingInfo, [FromQuery] TIncludes[] includes, [FromQuery] TSortBy[] sortBy)
        => this.List<TEntity, TKey, TSo, TSortBy, TIncludes, TDto>(so, pagingInfo, includes, sortBy);

    // Search
    [HttpGet("search")]
    public virtual Task<ActionResult<SearchResult<TDto>>> Search([FromQuery] TSo so,
        [FromQuery] PagingInfo pagingInfo, [FromQuery] TIncludes[] includes,
        [FromQuery] TSortBy[] sortBy)
        => Search([so], pagingInfo, includes, sortBy);

    [HttpPost("search")]
    public virtual Task<ActionResult<SearchResult<TDto>>> Search([FromBody] TSo[] so,
        [FromQuery] PagingInfo pagingInfo, [FromQuery] TIncludes[] includes, [FromQuery] TSortBy[] sortBy)
        => this.Search<TEntity, TKey, TSo, TSortBy, TIncludes, TDto>(so, pagingInfo, includes, sortBy);

    // Save
    [HttpPost("save")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Save([FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model) ?? NotFound();
    // Add
    [HttpPost]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Create([FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model, default, CreateOnly) ?? NotFound();
    // Modify
    [HttpPut("{id}")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Modify([FromRoute] TKey id, [FromBody] TInputDto model)
        => await this.Save<TEntity, TKey, TDto, TInputDto>(model, id) ?? NotFound();
    // Patch
    [HttpPatch("{id}")]
    public virtual async Task<ActionResult<SaveResult<TDto>>> Patch([FromRoute] TKey id)
        => await this.Patch<TEntity, TKey, TDto, TInputDto>(id) ?? NotFound();

    // Delete
    [HttpDelete("{id}")]
    public virtual async Task<ActionResult<DeleteResult<TDto>>?> Delete([FromRoute] TKey id)
        => await this.Delete<TEntity, TKey, TDto>(id) ?? NotFound();
}