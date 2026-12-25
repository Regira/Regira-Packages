# Regira Entities — Namespace Reference

> **AI Agent Rule**: You MUST use the exact namespaces listed in this file.
> You are NOT allowed to guess, invent, or assume any namespace.
> If a type is not listed here, look it up in the codebase before using it.

---

## Entity Interfaces & Base Models

| Namespace | Types |
|---|---|
| `Regira.Entities.Models` | `SearchObject<>`, `EntitySortBy`, `EntityInputException` *(the non-generic base: the one to `catch`)*, `EntityInputException<>`, `EntityForbiddenException`, `EntityNotFoundException`, `EntityConstraintException`, `EntityConcurrencyException`, `EntityIncludes`, `RefetchAfterSave`, `EntityReadOptions`, `EntityListOptions`, `ArchivedFilter` *(`Excluded`/`Included`/`Only` — `ISearchObject.Archived`, bound from `?archived=`)* |
| `Regira.Entities.Models.Abstractions` | `IEntity<>`, `IEntityWithSerial`, `ISearchObject<>`, `IHasTimestamps`, `IHasCreated`, `IHasLastModified`, `IHasTitle`, `IHasNormalizedTitle`, `IHasDescription`, `IHasCode`, `IHasNormalizedContent`, `IHasLastNormalized`, `IArchivable`, `IHasConcurrencyToken`, `ISortable`, `IHasObjectId<>`, `IHasAggregateKey`, `IHasDefault<>`, `IHasParentEntity<>`, `IHasPassword`, `IHasEncryptedPassword`, `IHasSlug`, `IHasStartDate`, `IHasEndDate`, `IHasStartEndDate`, `IHasUri`, `IHasUserId` |

---

## Services

| Namespace | Types |
|---|---|
| `Regira.Entities.Services.Abstractions` | `IEntityService<>`, `IEntityReadService<>`, `IEntityWriteService<>`, `IEntityRepository<>`, `IEntityManager<>`, `EntityWrappingServiceBase<>` |
| `Regira.Entities.Services` | `EntityManager<>`, `EntityRowLookup` |
| `Regira.Entities.EFcore.Services` | `EntityRepository<>`, `EntityReadService<>`, `EntityWriteService<>` |

---

## Query Builders

| Namespace | Types |
|---|---|
| `Regira.Entities.QueryBuilders.Abstractions` | `IQueryBuilder<>`, `IFilteredQueryBuilder<>`, `IGlobalFilteredQueryBuilder<>`, `ISortedQueryBuilder<>`, `IIncludableQueryBuilder<>`, `FilteredQueryBuilderBase<>`, `GlobalFilteredQueryBuilderBase<>` |
| `Regira.Entities.EFcore.QueryBuilders` | `QueryBuilder<>`, `EntityQueryFilter<>`, `SortedQueryBuilder<>`, `IncludableQueryBuilder<>` |
| `Regira.Entities.EFcore.QueryBuilders.GlobalFilterBuilders` | `FilterIdsQueryBuilder`, `FilterArchivablesQueryBuilder`, `FilterHasCreatedQueryBuilder`, `FilterHasLastModifiedQueryBuilder`, `FilterHasNormalizedContentQueryBuilder` |
| `Regira.Entities.EFcore.Extensions` | `QueryExtensions` *(EF Core LINQ helpers: `FilterId`, `FilterIds`, `FilterExclude`, `FilterCode`, `FilterTitle`, `FilterNormalizedTitle`, `FilterCreated`, `FilterLastModified`, `FilterTimestamps`, `FilterQ`, `FilterArchivable`, `FilterHasAttachment`, `FilterIsActiveOn`, `SortQuery`, `OrderOrThenBy`, `OrderOrThenByDescending`)*, `ModelBuilderExtensions` *(`SetArchivedQueryFilter()` — the `OnModelCreating` route to the archived filter, optional since `UseDefaults()` wires it; `ArchivedQueryFilterName` = `"Regira:Archived"`)*, `DbContextOptionsBuilderExtensions` *(`AddArchivedQueryFilter()` — the same filter from an options builder, for a `DbContext` constructed outside DI)* |
| `Regira.DAL.Paging` | `QueryExtensions` *(`PageQuery`)* |

---

## Processors

| Namespace | Types |
|---|---|
| `Regira.Entities.Processing.Abstractions` | `IEntityProcessor<>` |
| `Regira.Entities.EFcore.Processing` | `EntityProcessor<>` |

---

## Preppers

| Namespace | Types |
|---|---|
| `Regira.Entities.Preppers.Abstractions` | `IEntityPrepper<>`, `EntityPrepperBase<>` |
| `Regira.Entities.Preppers` | `ServerOwnedPrepper<,>`, `AutoServerOwnedPrepper` |
| `Regira.Entities.EFcore.Preppers` | `EntityPrepper<>`, `RelatedCollectionPrepper<>`, `INestedWriteDeclaration`, `NestedWriteDeclaration` |
| `Regira.Entities.Attributes` | `ServerOwnedAttribute` (`[ServerOwned]`), `VersionStampAttribute` (`[VersionStamp]`), `WriteNestedAttribute` (`[WriteNested]`) |

---

## Validators

| Namespace | Types |
|---|---|
| `Regira.Entities.Validators.Abstractions` | `IEntityValidator`, `IEntityValidator<>`, `EntityValidatorBase<>`, `ISelectiveEntityValidator`, `IEntityValidatorContext`, `IEntityValidatorContext<>`, `EntityWriteOperation` |
| `Regira.Entities.Validators` | `EntityValidatorContext<>` *(build one to unit-test a validator)*, `EntityValidatorExtensions` *(`ValidateItem()` — for a custom repository; `AnyApplyTo()`)*, `EntityScopeTypes` |
| `Regira.Entities.Models` | `EntityInputError` |
| `Regira.Entities.EFcore.Validators` | `EntityValidator<>`, `EntityValidator<,>` *(what `e.Validate(...)` registers)* |
| `Regira.Entities.DependencyInjection.Validators` | `ServiceCollectionValidatorExtensions` *(`AddValidator<>()` — on `IServiceCollection` and `EntityServiceCollectionOptions`)* |
| `Regira.Entities.Validation.FluentValidation` | `EntityServiceCollectionOptionsExtensions` *(`UseFluentValidation()`)*, `EntityRuleSets`, `ValidationContextExtensions` *(`GetOriginal()`, `GetOperation()`)*, `FluentEntityValidator` — package `Regira.Entities.Validation.FluentValidation` |

---

## Primers (EF Core SaveChanges Interceptors)

| Namespace | Types |
|---|---|
| `Regira.Entities.EFcore.Primers` | `ArchivablePrimer`, `HasCreatedDbPrimer`, `HasLastModifiedDbPrimer`, `HasConcurrencyTokenDbPrimer`, `EntityPrimerContainerInterceptor`; obsolete: `AutoTruncatePrimer`, `AutoNormalizingPrimer` |
| `Regira.Entities.EFcore.Primers.Abstractions` | `IEntityPrimer<>`, `EntityPrimerBase<>` |
| `Regira.Entities.DependencyInjection.Primers` | `ServiceCollectionPrimerExtensions` *(`AddPrimer<>()`, `AddDefaultPrimers()` — on `IServiceCollection` and `EntityServiceCollectionOptions`; obsolete: `AddAutoTruncatePrimer()`, `AddDefaultEntityNormalizerPrimer()`)* |

---

## Reactors (after the commit)

| Namespace | Types |
|---|---|
| `Regira.Entities.Reactors.Abstractions` | `IEntityReactor`, `IEntityReactor<>`, `EntityReactorBase<>`, `IEntityBatchReactor`, `IEntityBatchReactor<>`, `EntityBatchReactorBase<>`, `IEntityChange`, `IEntityChange<>`, `EntityChangeKind`, `EntityChangeExtensions` *(`HasChanged()`, `ChangedTo()`)* |
| `Regira.Entities.Reactors` | `EntityChange<>` *(build one to unit-test a reactor)*, `EntityReactor<>`, `EntityBatchReactor<>` |
| `Regira.Entities.EFcore.Reactors` | `EntityReactorInterceptor` |
| `Regira.Entities.DependencyInjection.Reactors` | `ServiceCollectionReactorExtensions` *(`AddReactor<>()` — on `IServiceCollection` and `EntityServiceCollectionOptions`)* |

---

## Normalizing

| Namespace | Types |
|---|---|
| `Regira.Normalizing` | `[NormalizedAttribute]`, `ObjectNormalizer`, `DefaultNormalizer`, `NormalizingDefaults` |
| `Regira.Normalizing.Abstractions` | `INormalizer`, `IObjectNormalizer` |
| `Regira.Normalizing.Models` | `NormalizingOptions` |
| `Regira.Entities.EFcore.Normalizing` | `DefaultEntityNormalizer`, `EntityNormalizerContainerInterceptor` |
| `Regira.Entities.Normalizing.Abstractions` | `IEntityNormalizer<>`, `EntityNormalizerBase<>`, `EntityNormalizingOptions` |
| `Regira.Entities.DependencyInjection.Normalizers` | `ServiceCollectionNormalizerExtensions` *(`AddNormalizer<>()`, `AddDefaultEntityNormalizer()`, `AddDefaultQKeywordHelper()` — on `IServiceCollection` and `EntityServiceCollectionOptions`)*, `EntityDefaultNormalizingOptions` |
| `Regira.Entities.Keywords` | `QKeywordHelper`, `QKeywordHelperOptions`, `QKeyword`, `ParsedKeywordCollection` |
| `Regira.Entities.Keywords.Abstractions` | `IQKeywordHelper` |

---

## Dependency Injection

| Namespace | Types |
|---|---|
| `Regira.Entities.DependencyInjection.Extensions` | `ServiceCollectionExtensions` *(`UseEntities<TContext>()` — on `IServiceCollection`; `GetServices<TContext>()` — on `IEntityServiceCollection<TContext>`, returns the underlying `IServiceCollection`)*, `EntityServiceCollectionExtensions` *(`UseDefaults()` — on `EntityServiceCollectionOptions`)* |
| `Regira.Licensing.DependencyInjection` | `ServiceCollectionExtensions` *(`UseRegira(configuration)` / `UseRegira(params string?[] licenseKeys)` — on `IServiceCollection`; comes transitively via `Regira.Entities.DependencyInjection`)* |
| `Regira.Entities.DependencyInjection.ServiceCollections` | `EntityServiceCollection<>`, `EntityRepositoryRegistry` *(the types `UseRepository()` sets)* |
| `Regira.Entities.DependencyInjection.ServiceBuilders` | `EntityServiceBuilder<>`, `EntityIntServiceBuilder<>`, `EntitySearchObjectServiceBuilder<>`, `ComplexEntityServiceBuilder<>`, `ComplexEntityIntServiceBuilder<>` |
| `Regira.Entities.DependencyInjection.ServiceBuilders.Abstractions` | `IEntityServiceBuilder` *(every `For<>()` builder: `Services`, `EntityType`)*, `IEntityServiceBuilder<,,>` |
| `Regira.Entities.DependencyInjection.ServiceCollections.Models` | `EntityServiceCollectionOptions` |
| `Regira.Entities.DependencyInjection.ServiceCollections.Abstractions` | `IEntityServiceCollection<>` |
| `Regira.Entities.DependencyInjection.QueryBuilders` | `ServiceCollectionQueryFilterExtensions` *(`AddFilter<>()` and `RemoveGlobalQueryFilters()` — on `IServiceCollection`, the `UseEntities<TContext>()` builder included; `AddGlobalFilterQueryBuilder<>()` — on `IServiceCollection` and `EntityServiceCollectionOptions`; `AddDefaultGlobalQueryFilters()` — on `EntityServiceCollectionOptions`)* |
| `Regira.Entities.DependencyInjection.Preppers` | `ServiceCollectionPrepperExtensions` *(`AddPrepper<>()` — on `IServiceCollection` and `EntityServiceCollectionOptions`)* |
| `Regira.Entities.DependencyInjection.Processors` | `ServiceCollectionProcessorExtensions` *(`AddProcessor<>()` — on `IServiceCollection`; the per-entity `e.AddProcessor<>()` verb rides the `For<>()` builder)* |
| `Regira.Entities.DependencyInjection.Mapping` | `ServiceCollectionMappingExtensions` *(`AddMapping<>()`, `AddAfterMapper<>()`, `AfterMap<>()` — on `EntityServiceCollectionOptions`)*, `MappedEntityServiceBuilder<>` |
| `Regira.Entities.Web.DependencyInjection` | `EntityServiceCollectionJsonExtensions` *(`ConfigureDefaultJsonOptions()` — extension on `IServiceCollection`; applies cycles/nulls/enum-names and the UTC read of request-body `DateTime`s to both the MVC and `Http.Json` options, and registers the entity-exception filter — see `entities.setup` → P3)*, `EntityServiceCollectionExceptionExtensions` *(`MapEntityExceptions()` — the filter on its own, for a host configuring JSON itself)* |

---

## Mapping

| Namespace | Types | Notes |
|---|---|---|
| `Regira.Entities.Mapping.Mapster` | `UseMapsterMapping()` | **Default** mapping provider |
| `Regira.Entities.Mapping.AutoMapper` | `UseAutoMapper()` | Alternative mapping provider |
| `Regira.Entities.DependencyInjection.Mapping` | `UseManualMapping()`, `AddMapping<>()`, `AddAfterMapper<>()`, `AfterMap<,>()` (on `EntityServiceCollectionOptions`) | `UseManualMapping()`: the app's own maps, no mapping package |
| `Regira.Entities.Mapping` | `ToDto()` on `Attachment` and an attachment link, `ToEntity<TEntityAttachment>()` on `EntityAttachmentInputDto` | For an owner's hand-written maps |
| `Regira.Entities.Mapping.Abstractions` | `IEntityMapper`, `IEntityAfterMapper<>`, `IEntityMapConfigurator`, `EntityAfterMapperBase<>`, `EntityAfterMapper<>` |  |
| `Regira.Entities.Mapping.Models` | `EntityAttachmentDto`, `EntityAttachmentInputDto`, `AttachmentDto`, `AttachmentInputDto` — the `int`-keyed records the guides use — and their generic bases `EntityAttachmentDto<,,>`, `EntityAttachmentInputDto<,,>`, `AttachmentDto<>`, `AttachmentInputDto<>` | DTO records for mapping |
| `Regira.Entities.Attachments.Mapping.Abstractions` | `IEntityAttachmentInput` (`int`-keyed), `IEntityAttachmentInput<,>`, `IEntityAttachmentInput<,,>` | Attachment input contracts |

---

## EF Core Extensions & Interceptors

| Namespace | Types |
|---|---|
| `Regira.DAL.EFcore.Extensions` | `SetDecimalPrecisionConvention(int precision, int scale)`, `SetUtcDateTimeConvention()` *(ModelBuilder / ModelConfigurationBuilder extensions)*, `AddUtcDateTimeConvention()` *(DbContextOptionsBuilder extension — standalone EF; auto-wired by `UseDefaults()`)* |
| `Regira.DAL.EFcore.Conversions` | `UtcDateTimeConverter` *(DateTime round-trips as UTC while the policy is enabled)* |
| `Regira.Utilities` | `DateTimeDefaults` *(process-wide UTC date policy — honored by primers, filters and the converter)* |
| `Regira.DAL.EFcore.Services` | `AddAutoTruncateInterceptors()` *(DbContextOptionsBuilder extension)* |
| `Regira.DAL.Paging` | `PagingInfo` |

---

## Attachments

| Namespace | Types |
|---|---|
| `Regira.Entities.Attachments.Abstractions` | `IAttachment<>`, `IEntityAttachment<>`, `IHasAttachments<>`, `IAttachmentService<>`, `IAttachmentFileService<>`, `IAttachmentSearchObject<>`, `IEntityAttachmentSearchObject<>`, `IAttachmentUriResolver<>`, `IFileIdentifierGenerator` |
| `Regira.Entities.Attachments.Models` | `Attachment<>`, `EntityAttachment<>`, `AttachmentSearchObject<>`, `EntityAttachmentSearchObject<>` |
| `Regira.Entities.Attachments` | `EntityAttachmentUriAfterMapper<>`, `NullAttachmentUriResolver<>` |
| `Regira.Entities.EFcore.Attachments` | `ITypedAttachmentService`, `TypedAttachmentService<>`, `AttachmentFilteredQueryBuilder<>`, `EntityAttachmentFilteredQueryBuilder<>`, `AttachmentProcessor<>`, `EntityAttachmentProcessor<>`, `AttachmentPrimer`, `EntityAttachmentPrimer`, `AttachmentFileReactor<>`, `DefaultFileIdentifierGenerator<>` |
| `Regira.Entities.DependencyInjection.Attachments` | `EntityAttachmentServiceBuilder<>`, `EntityServiceBuilderExtensions` *(`HasAttachments<>()` — on `EntityServiceBuilder<>`)*, `IEntityAttachmentServiceBuilder<>` |
| `Regira.Entities.DependencyInjection.Attachments.Abstractions` | `IAttachmentUriResolverRegistrar` |
| `Regira.Entities.Web.Attachments.Abstractions` | `EntityAttachmentControllerBase<>`, `AttachmentControllerBase`, `AttachmentAccess` |
| `Regira.Entities.Web.Attachments.DependencyInjection` | `AspNetAttachmentUriResolverRegistrar`, `UseAttachmentUris()` *(on `EntityServiceCollectionOptions`)* |
| `Regira.IO.Storage.Abstractions` | `IFileService` |
| `Regira.IO.Storage.FileSystem` | `BinaryFileService`, `FileSystemOptions` |
| `Regira.IO.Storage.Azure` | `BinaryBlobService`, `AzureOptions`, `AzureCommunicator` |
| `Regira.IO.Storage.SSH` | `SftpService`, `SftpCommunicator`, `SftpConfig` |

---

## Extensions

| Namespace | Types |
|---|---|
| `Regira.Entities.Extensions` | `EntityExtensions` *(`IsNew<TKey>()` — on `IEntity<TKey>`; `SetSortOrder()` — on `IEnumerable<ISortable>`)* |

---

## Controllers

| Namespace | Types |
|---|---|
| `Regira.Entities.Web.Controllers.Abstractions` | `EntityControllerBase<>` |
| `Regira.Entities.Web.Controllers` | `ControllerExtensions` *(`this.Details/List/Search/Save/Patch/Delete<…>(…)` on any `ControllerBase`: a custom action that answers like the generated ones)* |
| `Regira.Entities.Web.Models` | `SaveResult<>`, `DeleteResult<>`, `DetailsResult<>`, `ListResult<>`, `SearchResult<>` *(the generated actions' return types — needed to override one)* |
| `Microsoft.AspNetCore.Mvc` | `[ApiController]`, `[Route]`, `ControllerBase` |
| `Regira.Entities.Web.Endpoints` | `MapEntityEndpoints()` *(on `IEndpointRouteBuilder`)*, `Endpoints()` *(on the `For<>()` builders)*, `EntityEndpointOptions`, `EntityEndpointsOptions`, `EntityEndpoint`, `EntityEndpointMetadata`, `EntityExceptionEndpointFilter` — the mapped endpoints, instead of controllers (`entities.patterns` → *Mapped entity endpoints*) |

---

## Entity Operations (requests the endpoints send)

| Namespace | Types |
|---|---|
| `Regira.Entities.Mediator.Abstractions` | `IEntitySender`, `IEntityRequest`, `IEntityRequest<>`, `IEntityRequestHandler<,>`, `IEntityPipelineBehavior<,>`, `EntityRequestDelegate<>` — package `Regira.Entities.Mediator`, brought by `Regira.Entities.Web` |
| `Regira.Entities.Mediator.Requests` | `DetailsQuery<,,>`, `ListQuery<,,,>`, `ListQuery<,,,,,>`, `SearchQuery<,,,>`, `SearchQuery<,,,,,>`, `SaveCommand<,,,>`, `PatchCommand<,,,>`, `DeleteCommand<,,>`; an owner's attachment routes: `UploadAttachmentCommand<,,>`, `UpdateAttachmentCommand<,,>`, `ReplaceAttachmentFileCommand<,>`, `AttachmentFileQuery<>` |
| `Regira.Entities.Mediator.Handlers` | `DetailsHandler<,,>`, `ListHandler<,,,>`, `ListHandler<,,,,,>`, `SearchHandler<,,,>`, `SearchHandler<,,,,,>`, `SaveHandler<,,,>`, `PatchHandler<,,,>`, `DeleteHandler<,,>`, `UploadAttachmentHandler<,,>`, `UpdateAttachmentHandler<,,>`, `ReplaceAttachmentFileHandler<,>`, `AttachmentFileHandler<>` *(the defaults — derive from one to change an operation)* |
| `Regira.Entities.Mediator` | `EntityOperation`, `EntitySender`, `DataAnnotationsEntityInputValidator`, `EntityServiceProviderExtensions` *(`GetEntitySender()`)* |
| `Regira.Entities.Mediator.DependencyInjection` | `EntityMediatorServiceCollectionExtensions` *(`AddEntityMediator()` — `UseEntities()` calls it)* |

---

## Common .NET / EF Core Namespaces

| Namespace | Types |
|---|---|
| `System.ComponentModel.DataAnnotations` | `[Required]`, `[MaxLength]`, `[Range]` |
| `Microsoft.EntityFrameworkCore` | `DbContext`, `DbSet<T>`, `ModelBuilder`, `EntityState`, `EF.Functions.Like(...)`, `Include(...)`, `ThenInclude(...)`, `OrderBy(...)` |
| `Microsoft.EntityFrameworkCore.ChangeTracking` | `EntityEntry` |
| `Microsoft.Extensions.DependencyInjection` | `IServiceCollection`, `IServiceProvider` |

---

## Grouped by Use Case (Quick Lookup)

### Setting up a new project
```
Regira.Licensing.DependencyInjection                             → UseRegira(configuration) (on IServiceCollection)
Regira.Entities.DependencyInjection.Extensions                   → UseEntities<TContext>() (on IServiceCollection)
Regira.Entities.DependencyInjection.Extensions                   → UseDefaults() (on EntityServiceCollectionOptions)
Regira.Entities.Mapping.Mapster                                  → UseMapsterMapping()
Regira.Entities.DependencyInjection.ServiceCollections.Models    → DbContextWiring (à-la-carte flags for e.WireDbContext(...))
Regira.DAL.EFcore.Services                                       → AddAutoTruncateInterceptors()    (standalone EF — auto-wired by UseDefaults())
Regira.DAL.EFcore.Extensions                                     → AddUtcDateTimeConvention()       (standalone EF — auto-wired by UseDefaults())
Regira.DAL.EFcore.Extensions                                     → SetDecimalPrecisionConvention()
Regira.Entities.EFcore.Extensions                                → AddArchivedQueryFilter()        (DbContextOptionsBuilder — auto-wired by UseDefaults(); needed on a hand-built DbContext)
Regira.Entities.EFcore.Extensions                                → AddConcurrencyTokenConvention() (DbContextOptionsBuilder — auto-wired by UseDefaults(); needed on a hand-built DbContext)
Regira.Entities.EFcore.Extensions                                → SetArchivedQueryFilter()        (OnModelCreating — optional alternative to the wiring)
```

### Creating an entity
```
Regira.Entities.Models.Abstractions          → IEntityWithSerial, IHasTimestamps, IHasTitle,
                                               IHasDescription, IHasCode, IArchivable,
                                               ISortable, IHasNormalizedContent
Regira.Entities.Attachments.Abstractions     → IHasAttachments
Regira.Normalizing                           → [NormalizedAttribute]
System.ComponentModel.DataAnnotations        → [Required], [MaxLength], [Range]
System.ComponentModel.DataAnnotations.Schema → [NotMapped], [Table], [Column]
```

### Creating SearchObject / SortBy / Includes

*When no custom implementation is provided, a default implementation is used.*

| Type | Default |
|---|---|
| SearchObject | `SearchObject<TKey>` (`SearchObject` = `SearchObject<int>`) |
| SortBy | `EntitySortBy` |
| Includes | `EntityIncludes` |

```
Regira.Entities.Models   → SearchObject<>, EntitySortBy, EntityIncludes
```

### Full-text search (Q / keywords)
```
Regira.Entities.Keywords            → QKeyword, ParsedKeywordCollection, QKeywordHelper, QKeywordHelperOptions
Regira.Entities.Keywords.Abstractions → IQKeywordHelper
Regira.Entities.EFcore.Extensions   → QueryExtensions (FilterQ)
```

### Building a query builder
```
Regira.Entities.QueryBuilders.Abstractions          → IFilteredQueryBuilder<TEntity, TKey, TSearchObject>
                                                       ISortedQueryBuilder<TEntity, TKey, TSortBy>
                                                       IIncludableQueryBuilder<TEntity, TKey, TIncludes>
                                                       FilteredQueryBuilderBase<TEntity, TKey, TSearchObject>
                                                       GlobalFilteredQueryBuilderBase<TEntity, TKey>
Regira.Entities.EFcore.Extensions                  → QueryExtensions (FilterId, FilterQ, etc.)
Regira.DAL.Paging                                  → QueryExtensions (PageQuery)
Regira.Entities.Keywords.Abstractions              → IQKeywordHelper
Microsoft.EntityFrameworkCore                      → EF.Functions.Like(...)
```

### Creating a processor
```
Regira.Entities.Processing.Abstractions   → IEntityProcessor<TEntity, TIncludes>
```

### Creating a prepper
```
Regira.Entities.Preppers.Abstractions   → EntityPrepperBase<TEntity>, IEntityPrepper<TEntity>
```

### Creating a validator
```
Regira.Entities.Validators.Abstractions         → EntityValidatorBase<T>, IEntityValidatorContext<T>, EntityWriteOperation
Regira.Entities.DependencyInjection.Validators  → AddValidator<T>()  // global: options.AddValidator<T>(); per entity: e.AddValidator<T>() / e.Validate(...) need no using
```

### Marking a field server-owned
```
Regira.Entities.Attributes   → ServerOwnedAttribute   // [ServerOwned] on the entity property
                             → VersionStampAttribute  // [VersionStamp] beside [ConcurrencyCheck] on a token a primer sets; Required = true refuses an update without it (400)
                             → WriteNestedAttribute   // [WriteNested] on a navigation written with its owner (rows with no endpoint of their own); opens that navigation only
```

### Creating a primer
```
Regira.Entities.EFcore.Primers.Abstractions   → EntityPrimerBase<T>, IEntityPrimer<T>
Microsoft.EntityFrameworkCore.ChangeTracking  → EntityEntry
Microsoft.EntityFrameworkCore                 → EntityState
```

### Creating a reactor
```
Regira.Entities.Reactors.Abstractions         → EntityReactorBase<T>, EntityBatchReactorBase<T>, IEntityChange<T>, EntityChangeKind, HasChanged(), ChangedTo()
Regira.Entities.DependencyInjection.Reactors  → AddReactor<T>()  // global: options.AddReactor<T>(); per entity: e.AddReactor<T>() needs no using
```

### Creating a normalizer
```
Regira.Entities.Normalizing.Abstractions   → EntityNormalizerBase<T>, IEntityNormalizer<T>
Regira.Normalizing.Abstractions            → INormalizer
Regira.Normalizing.Models                  → NormalizingOptions
```

### Creating a wrapping service
```
Regira.Entities.Services.Abstractions   → EntityWrappingServiceBase<...>, IEntityService<...>
Regira.Entities.Models                  → EntityInputException<T>
Regira.DAL.Paging                       → PagingInfo
```

### Creating a controller
```
Regira.Entities.Web.Controllers.Abstractions   → EntityControllerBase<...>
Microsoft.AspNetCore.Mvc                       → [ApiController], [Route]
```

### Mapping endpoints instead of controllers
```
Regira.Entities.Web.Endpoints                  → MapEntityEndpoints(), e.Endpoints(o => ...)
```

### Registering an entity in DI
```
Regira.Entities.DependencyInjection.ServiceCollections              → EntityServiceCollection<TContext> (returned by UseEntities())
Regira.Entities.DependencyInjection.ServiceCollections.Models       → EntityServiceCollectionOptions
Regira.Entities.DependencyInjection.ServiceCollections.Abstractions → IEntityServiceCollection<TContext>
Microsoft.EntityFrameworkCore                                       → DbContext (constraint)
```

### Setting up attachments
```
Regira.Entities.Attachments.Abstractions            → IHasAttachments, IHasAttachments<TEntityAttachment>, IEntityAttachment, IAttachmentFileService<TAttachment, TKey>
Regira.Entities.Attachments.Models                  → EntityAttachment (base; = EntityAttachment<int,int,int,Attachment>), Attachment, Attachment<TKey>
Regira.Entities.DependencyInjection.Attachments     → HasAttachments<…>() (extension on the For<>() builder), EntityServiceBuilderExtensions
Regira.Entities.DependencyInjection.ServiceCollections → WithAttachments(), ConfigureTypedAttachmentService()   // instance methods on EntityServiceCollection<TContext> (the UseEntities return) — no extra using
Regira.Entities.EFcore.Attachments                  → ToDescriptor<TOwner>(), ITypedAttachmentService
Regira.Entities.Mapping.Models                      → EntityAttachmentDto, EntityAttachmentInputDto
Regira.Entities.Web.Attachments.Abstractions        → EntityAttachmentControllerBase<TEntity>
Regira.IO.Storage.FileSystem                        → BinaryFileService, FileSystemOptions
Regira.IO.Storage.Azure                             → BinaryBlobService, AzureOptions, AzureCommunicator
Regira.IO.Storage.SSH                               → SftpService, SftpCommunicator, SftpConfig
Regira.IO.Storage.Abstractions                      → IFileService
Regira.Entities.Web.Attachments.DependencyInjection → UseAttachmentUris()   // web apps only — wiring: instructions.md §Attachments
```

---

## Naming convention — avoid entity ↔ namespace-segment collisions

> ⚠️ **Don't name an entity the same as a namespace segment it lives under.** An entity `ShoppingList` inside
> a namespace like `ShoppingList.Api.Entities` (or any namespace whose segment is literally `ShoppingList`)
> makes the type name and the namespace segment collide. The compiler then resolves `ShoppingList` to the
> *namespace* in many positions — generic arguments (`For<ShoppingList>()`, `EntityControllerBase<ShoppingList, …>`),
> `DbSet<ShoppingList>`, `using` aliases — producing confusing CS0118 ("namespace used like a type") errors,
> and breaks IntelliSense navigation.
>
> Fix by renaming the **type** (e.g. `ShoppingListEntity`, `ShoppingCart`) or by nesting it under a differently
> named folder/namespace segment (e.g. `Shopping.Entities.ShoppingList`). Renaming the type is the simplest.
