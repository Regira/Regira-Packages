using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Regira.DAL.Paging;
using Regira.Entities.DependencyInjection.Mapping;
using Regira.Entities.Mediator.Abstractions;
using Regira.Entities.Mediator.Requests;
using Regira.Entities.Models;
using Regira.Entities.Models.Abstractions;
using Regira.Entities.Services;
using Regira.Entities.Services.Abstractions;
using Regira.Entities.Web.Models;

namespace Regira.Entities.Mediator.Handlers;

/// <summary>The default handler of <see cref="PatchCommand{TEntity,TKey,TDto,TInputDto}"/>.</summary>
public class PatchHandler<TEntity, TKey, TDto, TInputDto>(IServiceProvider services)
    : IEntityRequestHandler<PatchCommand<TEntity, TKey, TDto, TInputDto>, SaveResult<TDto>>
    where TEntity : class, IEntity<TKey>
    where TDto : class
    where TInputDto : class
{
    // enums read by name or by number: a sender outside HTTP writes a patch either way, and the merge base is written
    // with these options too, so the round trip never meets a representation it cannot read
    private static readonly JsonSerializerOptions DefaultSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Converters = { new JsonStringEnumConverter() }
    };

    protected IServiceProvider Services { get; } = services;

    public virtual async Task<SaveResult<TDto>?> Handle(PatchCommand<TEntity, TKey, TDto, TInputDto> request, CancellationToken token = default)
    {
        if (request.Patch.ValueKind != JsonValueKind.Object)
        {
            throw new EntityInputException<TEntity>("A JSON merge patch is a JSON object.")
            {
                Errors = [new EntityInputError(string.Empty, "A JSON merge patch is a JSON object.")]
            };
        }

        // a default id is none: the list skips its id filter, and the first row in scope would take the patch
        if (EqualityComparer<TKey>.Default.Equals(request.Id, default))
        {
            return null;
        }
        var service = Services.GetRequiredEntityService<IEntityService<TEntity, TKey>>();
        // List instead of Details to avoid loading related entities (Details fetches max includes).
        // Archived-inclusive: patching an archived row (e.g. to restore it) must reach it. The lookup runs
        // through the regular query pipeline, so every other global filter (tenant/owner row security) still
        // applies — and so does every EF query filter the app configured itself, on both target frameworks
        // (see QueryExtensions.FilterArchivable).
        // the row asked for, never another: a lookup that answers another row (the id filter not registered) throws
        // without processors: what one changed for display would be merged, and saved
        var existing = await WriteReads.Read(() => service.FetchRow(request.Id, ArchivedFilter.Included, token));
        if (existing == null)
        {
            return null;
        }

        var serializerOptions = request.SerializerOptions ?? DefaultSerializerOptions;
        // serializing TEntity and deserializing as TInputDto keeps TInputDto as the write boundary
        // (or the input DTO the app maps the row to, whose members need not be named as the entity's)
        var baseJson = Services.GetService<EntityInputMap<TEntity, TInputDto>>() is { } toInput
            ? JsonSerializer.Serialize(toInput.Map(existing), serializerOptions)
            : JsonSerializer.Serialize(existing, serializerOptions);
        var mergedJson = ApplyJsonMergePatch(baseJson, request.Patch, serializerOptions);
        TInputDto mergedInput;
        try
        {
            mergedInput = JsonSerializer.Deserialize<TInputDto>(mergedJson, serializerOptions)!;
        }
        catch (JsonException ex)
        {
            // a value of the wrong type is the client's input, refused as a validator refuses it
            throw new EntityInputException<TEntity>("The input is not valid.", ex)
            {
                Errors = [new EntityInputError(ToInputKey(ex.Path), "The value is not valid.")]
            };
        }

        Services.ThrowIfInvalidInput<TEntity>(mergedInput);
        // the SaveCommand handler the sender would pick, so an app's save override covers PATCH too; called rather
        // than sent, so the behaviours run once, around the patch
        var save = EntityRequestHandlers.Resolve<SaveCommand<TEntity, TKey, TDto, TInputDto>, SaveResult<TDto>>(Services);
        return await save.Handle(new SaveCommand<TEntity, TKey, TDto, TInputDto>(mergedInput, request.Id, ValidateInput: false), token);
    }

    // "$.stock" → "Stock", the key a validator gives that property; a deeper path keeps its JSON spelling
    private static string ToInputKey(string? path)
    {
        var key = path is { Length: > 2 } && path.StartsWith("$.") ? path[2..] : string.Empty;
        return typeof(TInputDto).GetProperties().FirstOrDefault(p => string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase))?.Name ?? key;
    }

    private static string ApplyJsonMergePatch(string baseJson, JsonElement patch, JsonSerializerOptions serializerOptions)
    {
        using var baseDoc = JsonDocument.Parse(baseJson);
        var result = baseDoc.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

        foreach (var prop in patch.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.Null)
                result.Remove(prop.Name);
            else
                result[prop.Name] = prop.Value;
        }

        return JsonSerializer.Serialize(result, serializerOptions);
    }
}
