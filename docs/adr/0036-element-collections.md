# ADR-0036: Element collections (value-object and scalar bags)

- **Status:** Accepted and built (accepted 2026-12-21, owner approved recommended defaults; slices
  1-5 built by 2026-12-22)
- **Date:** 2026-12-21
- **Issue:** [#95](https://github.com/danfma/torpor/issues/95) (milestone "Mapping breadth")
- **Diagnostics:** TORP0190 to TORP0209 (reserved; TORP0190 to TORP0202 assigned below,
  TORP0203 to TORP0209 held for future element-collection shapes)
- **Amends:** [ADR-0019](0019-unidirectional-one-to-many.md) (Decision 6: set-based
  `WriteKind.ElementDelete` is excluded from affected-row checks; `ElementInsert` stays checked);
  pre-1.0 breaking surface change on `ISession.Initialize<TElement>` /
  `InitializeAsync<TElement>` (drops `where TElement : class`). `EntityAssociations.Create`
  preserves its 2-arg overload and adds a 3-arg overload; `AssociationLoaders` unseals internally
  and adds `ElementCollection<TElement>`; `IEntityPersistence` is unchanged in this slice.
- **Builds on:** [ADR-0002](0002-mapping-dsl.md) (mapping DSL and `ComponentMapping<T>`),
  [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (dialect binding, `WriteBatching`,
  runtime contract), [ADR-0006](0006-query-runtime-contract.md) (query runtime and value
  conversions), [ADR-0007](0007-session-delete.md) (session delete and flush write ordering),
  [ADR-0009](0009-one-to-many.md) (one-to-many bags and cascade pass),
  [ADR-0010](0010-optimistic-concurrency.md) (optimistic concurrency),
  [ADR-0013](0013-multi-tenancy.md) (column and database/schema multi-tenancy),
  [ADR-0016](0016-database-generated-version.md) (database-generated `xmin` version),
  [ADR-0017](0017-fetch-strategies.md) (`BatchSize`, `ICriteria.Fetch`, `Get` with fetch),
  [ADR-0019](0019-unidirectional-one-to-many.md) (key-owning collections and checked rows),
  [ADR-0021](0021-enum-mappings.md) (enum storage, native enums, database-typed binding),
  [ADR-0024](0024-owner-version-on-collection-change.md) (owner version guard phase),
  [ADR-0026](0026-composite-keys.md) (composite owner keys and shared columns),
  [ADR-0027](0027-jsonb-columns.md) (`jsonb` columns and UTF-8 snapshots),
  [ADR-0028](0028-statement-observability.md) (statement logging, tracing, metrics),
  [ADR-0029](0029-schema-validation.md) (schema validation and expected tables),
  [ADR-0031](0031-evict-clear-contains.md) (`Evict`, `Clear`, `Contains`),
  [ADR-0032](0032-read-only-entities.md) (read-only queries, read-only entities, `Mutable(false)`),
  [ADR-0033](0033-stateless-session.md) (stateless session and read-only collection fetch `#140`).
- **Evidence:** Context cites the codebase before the feature, at `72d3fbb` (branch
  `docs/95-element-collections-adr`) or `4f07e1cf`; Decisions cites the built code, at `a9b82a0b`,
  unless it names another commit. The same symbol can therefore have two line spans. NHibernate
  5.7.1 mapping-by-code behaviors cited below are **pinned** by executable PostgreSQL probes in
  `tests/Torpor.Reference.NHibernate/ElementCollections/` (`ElementCollectionsReference.cs` and
  `WorkOrderMapping.cs`) unless marked otherwise.

## Context

Torpor supports two ways to persist a collection owned by an entity today:

1. **A child entity table** via `ClassMapping<TEntity>.OneToMany<TChild>(string)`
   (`src/Torpor/Mapping/ClassMapping.cs:L195-L196`, ADR-0009 and ADR-0019), which requires the
   element to be a mapped entity with its own class, table, primary key, identity-map slot, and
   `ClassMapping<TChild>`.
2. **A `jsonb` column** via `JsonbColumnMapping.AsJsonb<TDocument>`
   (`src/Torpor/Mapping/JsonbColumnMapping.cs:L30-L44`, ADR-0027), which stores a serialized
   `IList<T>` inside one column of the owner's table with no child-table SQL, foreign keys,
   `CHECK` constraints, or per-value indexing.

What Torpor lacks is NHibernate's **element collection**: an unordered bag of scalar values
(`string`, `int`, enums, converted value types) or embedded value objects (`struct` components)
stored in a dedicated child table owned by the parent entity, with no primary key of its own, no
entity class mapping, and no identity-map tracking.

The survey at `72d3fbb` identified how every relevant subsystem behaves and where element
collections fit or diverge from entity collections:

- **`ComponentMapping<TComponent>`** (`src/Torpor/Mapping/ComponentMapping.cs:L7-L24`): sealed
  DSL constrained to `where TComponent : struct`, exposing only `Field<TField>(string)` and
  `Property<TMember>(Func<TComponent, TMember>)`, both returning `ColumnMapping<...>`. It is
  already reused by `Component` (`ClassMapping.cs:L202-L203`) and `ComponentAsId`
  (`ClassMapping.cs:L76-L87`).
- **`PersistentBag<T>`** (`src/Torpor/Sessions/Collections/PersistentBag.cs:L23-L24`):
  constrained to `where T : class` and implements `IQueuedRowBag<T>`. It tracks
  `_unwrittenCount` (line `43`), `_holdsDomainMembers` (line `33`), entity standing via
  `HasRow`/`StandingOf` (lines `443, 508`), instance-equality orphan checks (`ContainsInstance`),
  and `QueuedItems` for unloaded entity additions (lines `151-159`). None of those mechanisms
  applies to value-type or non-entity elements, and `where T : class` blocks `int`, `Guid`,
  enums, and `readonly record struct` elements directly.
- **`CollectionLoader<TChild>`** (`src/Torpor/Sessions/Collections/CollectionLoader.cs:L17-L147`):
  also constrained to `where TChild : class`, owns `Cascade`, `IsReadOnly`, `OptimisticLock`,
  `OwnedKey`, `LinkLoaded`, `KeepsSnapshot`, `TrackQueuedWithRow`, `UntrackQueuedWithRow`, and
  `StandingOf`.
- **`CollectionCascadePass`** (`src/Torpor/Sessions/Collections/CollectionCascadePass.cs:L24-L937`):
  walks entity collections for `Persist`/`Remove`/`DeleteOrphans`, back-reference checks,
  `ReadOnlyOwnerChanged` (lines `225-236`), and `RecordOwnerWhenVersionDue` (lines `382-394`).
  `VerifyThenMakeGuardsDue` (lines `401-422`) verifies owner links and then marks versioned owners
  due via `ICascadeTrackers.MarkVersionDue`.
- **`CollectionField`**, **`CollectionBaseline`**, and **`CollectionWriteInspection`**
  (`src/Torpor/Sessions/Collections/CollectionField.cs:L9-L49`,
  `CollectionBaseline.cs:L17-L45`, `CollectionWriteInspection.cs:L8-L166`): classify shared bags
  (`IsShared`), run `Rebaseline()` on read-only promotion, and implement `IsDirty()` inspection
  via `ICollectionInspection`.
- **`OwnerGuards<TEntity, TId, TSnapshot>`** (`src/Torpor/Sessions/Tracking/OwnerGuards.cs:L18-L91`)
  and **`OwnerVersionChange`** (`src/Torpor/Sessions/Collections/OwnerVersionChange.cs:L13-L36`):
  decouple the ADR-0024 guard flag (`VersionDue.Due` / `Writing`) from the collection kind, though
  `OwnerVersionChange.IsDue` (lines `27-36`) is constrained to `where TChild : class`.
  `EntityTracker.MarkVersionDue` (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1642-L1658`)
  accepts any loaded, versioned, writable owner.
- **`FlushOrder`**, **`WriteKind`**, **`WriteKindExtensions`**, **`PendingWrite`**, and
  **`PendingWriteCursor`** (`src/Torpor/Sessions/Tracking/FlushOrder.cs:L32-L122`,
  `src/Torpor/Sessions/Writes/WriteKind.cs:L7-L26`,
  `src/Torpor/Sessions/Writes/WriteKindExtensions.cs:L9`,
  `src/Torpor/Sessions/Writes/PendingWrite.cs:L19-L24`,
  `src/Torpor/Sessions/Tracking/PendingWriteCursor.cs:L23-L119`): walk `VersionOnly` (index `0`,
  `StepAfterGuards = 1` at `FlushOrder.cs:L64`), `Insert`, `Update`, and `Delete`.
  `PendingWrite` holds only `(Source, Index, Kind, Changes)`, and `PendingWriteCursor.Next`
  (line `66`) advances `_nextEntry = write.Index + 1`. `WriteKindExtensions.ChecksRows` is
  currently `kind != WriteKind.Insert` (read by `PendingWriteCursor.cs:L105`, `Session.cs:L1226`,
  `BatchWriteChecks.cs:L44`, `EntityWriter.cs:L167`, and `StatelessWriteSender.cs:L303`).
  `EntityWriter.ReturnsVersion` (`src/Torpor/Sessions/Tracking/EntityWriter.cs:L74-L75`) is
  currently `kind != WriteKind.Delete`. `EntityTracker.MayNeed`
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L2009-L2016`) defaults `_ => true`.
- **`EntityAssociations`** (`src/Torpor/Sessions/Associations/EntityAssociations.cs:L15-L91`) and
  **`AssociationLoaders`** (`src/Torpor/Sessions/Loading/AssociationLoaders.cs:L25-L471`): expose
  `HasCollections` (lines `42` and `51`), which `FlushOrder.Place` (`FlushOrder.cs:L83`) uses to
  register collection-owning trackers.
- **`QueuedRowRegistry`** (`src/Torpor/Sessions/Collections/QueuedRowRegistry.cs:L13-L268`):
  weakly tracks unloaded `IQueuedRowBag` instances whose queues contain tracked child entities.
  Element collections hold no tracked entities and must not register there.
- **`EntityTracker.Evict` / `Clear`**
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1175-L1225`) and **`EntityEviction`**
  (`src/Torpor/Sessions/Collections/EntityEviction.cs:L16-L117`): detach owned bags on eviction or
  clear when `_hasCollections` is true.
- **`CollectionBatchQuery`** (`src/Torpor/Sessions/Queries/CollectionBatchQuery.cs:L42-L408`):
  static helper whose executor interfaces (`lines 18-35`) and generic methods/executor
  (`lines 79-212, 299-364, 382-408`) constrain `where TChild : class` and `IEntityRows<TChild>`.
  `PrepareBatch` already passes `request.AllowDatabaseTypes` to `new KeyCollector(binder,
  request.ForeignKey.Count, request.AllowDatabaseTypes)` (`L262-L266`), while `KeyCollector`
  (`src/Torpor/Sessions/Loading/KeyCollector.cs:L32-L42`) still throws if
  `width == 1 && allowDatabaseTypes`. `CollectionBatchRequest`
  (`src/Torpor/Sessions/Loading/CollectionBatchRequest.cs:L23-L36`) carries
  `bool AllowDatabaseTypes = false` (`L30`).
- **`EntityStatements`** (`src/Torpor/Sessions/EntityStatements.cs:L47-L293`) and
  **`EntityStatementSyntax`** (`src/Torpor/Sql/Syntax/EntityStatementSyntax.cs:L95-L144`):
  `SelectByKeys(IReadOnlyList<ColumnDefinition>?)` (lines `128-144`) passes
  `KeyValueTypes(_shape, definitions)` (lines `546-570`) to `KeyPredicate.In`
  (`src/Torpor/Sql/Syntax/KeyPredicate.cs:L36-L60`) so composite keys with database-typed leaves
  (such as native PostgreSQL enums) emit casts on `unnest`. However,
  `SelectByColumnsIn(KeyColumns)` (`EntityStatementSyntax.cs:L112-L117`) and
  `EntityStatements.RenderCollections` (`EntityStatements.cs:L226-L242`) do not yet pass
  `valueTypes`.
- **`StatelessCollectionLoader<TChild>`**
  (`src/Torpor/Sessions/Loading/StatelessCollectionLoader.cs:L21-L103`) and
  **`StatelessCollectionSource`**
  (`src/Torpor/Sessions/Stateless/StatelessCollectionSource.cs:L19-L73`): implement ADR-0033
  `#140` read-only collection fetching on `IStatelessSession.Query().Fetch(...)`, constrained to
  `where TChild : class`.
- **`ISession.Initialize<TElement>` / `InitializeAsync<TElement>`**
  (`src/Torpor/Sessions/ISession.cs:L657-L678`) and **`Session.Initialize` / `PersistentOf`**
  (`src/Torpor/Sessions/Session.cs:L616-L643,L1401-L1419`): constrained to `where TElement : class`.
- **`CompiledCatalog`** (`src/Torpor/Sessions/CompiledCatalog.cs:L86-L205`) and **`SchemaComparer`**
  (`src/Torpor/Sql/Schema/SchemaComparer.cs:L35-L115`): `NamedSchemas()` collects explicit table
  and native enum schemas; `ExpectedTables()` builds `ExpectedTable`
  (`src/Torpor/Sql/Schema/ExpectedTable.cs:L11-L39`) and `ExpectedColumn`
  (`src/Torpor/Sql/Schema/ExpectedColumn.cs:L6-L11`) entries (setting
  `ComparesNullability: false` on key-owning `OneToMany` FK columns at
  `CompiledCatalog.cs:L196`). `SchemaComparer.Compare` (`lines 49-53, 57-75`) calls
  `CompareNativeEnum` (`lines 90-93`), which skips any table absent from `_expected`.
  `MappingCatalog.AddEnumColumn` (`src/Torpor/Sessions/MappingCatalog.cs:L112-L117`) already exists
  for enum DDL/validation.
- **`JsonbConversion`** (`src/Torpor.Generators/Mapping/Documents/JsonbConversion.cs:L14-L74`):
  source-generator conversion record backing ADR-0027 (with runtime helpers `JsonbDocuments`,
  `JsonbSnapshot`, `JsonbClassConversion`, `JsonbStructConversion`, and
  `NullableJsonbStructConversion`). It sets `AllowsCriteria => false` and forbids component leaves
  (`JsonbColumnMapping.cs:L15-L17`, `TORP0120`).
- **Diagnostic headroom:** the highest implemented mapping diagnostic is `TORP0136`
  (`src/Torpor.Generators/Mapping/Reading/MappingDiagnostics.cs:L703`, non-blocking warning for
  orphan deletion on `Mutable(false)` owners). ADR-0033 reserves `TORP0140` to `TORP0144`.
  `TORP0190` to `TORP0209` are completely unused across the repository.

## Decisions

### 1. Mapping DSL (`ClassMapping<TEntity>`)

Follow NHibernate's mapping-by-code names (`Bag`, `Table`, `Key`, `Element`, `Component`,
`BatchSize`, `OptimisticLock`), flattened to Torpor's non-nested fluent style (matching
`OneToMany<TChild>` in ADR-0009, Decision 1):

```csharp
// Scalar, enum, and converted element collections
Bag<string>("_tags")
    .Table("order_tags")
    .Key("order_id")
    .Element(e => e.Column("tag"));

Bag<OrderFlag>("_flags")
    .Table("order_flags")
    .Key("tenant_id", "order_id")           // composite owner key (ADR-0026)
    .Element(e => e.Column("flag").AsNativeEnum("order_flag"))
    .BatchSize(32);

Bag<TagCode>("_codes")
    .Table("order_codes")
    .Key("order_id")
    .Element(e => e.Column("code").ConvertedBy<TagCodeConverter, string>());

// Component / value-object element collection (extension method; TElement : struct)
Bag<OrderAllocation>("_allocations")
    .Schema("billing")
    .Table("order_allocations")
    .Key("order_id")
    .Component(c =>
    {
        c.Property(a => a.AccountCode).Column("account_code");
        c.Property(a => a.Amount).Column("amount");
        c.Property(a => a.Note).Column("note");   // nullable leaf allowed
    })
    .OptimisticLock(true);
```

Public surface in `Torpor.Mapping`:

- `ClassMapping<TEntity>.Bag<TElement>(string field)` returning `BagMapping<TElement>` (no
  `where TElement : class` constraint; field must be declared `IList<TElement>`).
  `OneToMany<TChild>` is untouched, avoiding overload ambiguity and keeping entity collections
  distinct from element collections.
- `BagMapping<TElement>` fluent modifiers (all read statically by the source generator, never run):
  - `Schema(string name)` — optional schema for the child table. Calling it more than once reuses
    `TORP0044`; empty or non-constant values report `TORP0191`. If omitted, the table name is
    unqualified and resolved via search path, matching `ClassMapping.Schema` (ADR-0002).
  - `Table(string name)` — required owning child table name. Must be a non-empty compile-time
    constant (`TORP0191`). It must not collide with any mapped entity table or any other element
    collection's table (`TORP0192`, keyed by `(schema ?? "", table)` with `StringComparer.Ordinal`;
    case-only differences reuse `TORP0026`).
  - `Key(params string[] columns)` — required foreign key column(s) referencing the owner's key,
    in owner key leaf order. Missing `.Key(...)` reports `TORP0201`; wrong leaf count reuses
    `TORP0112`; empty, duplicate, or non-constant column arguments reuse `TORP0113`. Supports
    single-column and composite owner keys (including a plain `tenant_id` leaf under ADR-0026).
    Foreign key columns are always `NOT NULL` and never updated.
  - `TenantColumn(string name)` — optional override for the tenant discriminator column on the
    child table when the owner uses ADR-0013 `TenantIsolation.Column` (see Decision 6). Defaults to
    the owner's `TenantId` column name. Refused (`TORP0199`) when the owner
    has no `TenantId(...)` mapping (including ADR-0026 RLS-only composite keys), when non-constant
    or empty, or when the effective tenant column collides with a `.Key(...)` column. A collision
    with the element column reports `TORP0198`, and with a component leaf `TORP0195`.
  - `Element(Action<ColumnMapping<TElement>> map)` — declares a single-column scalar, enum, or
    converted element. Reuses `ColumnMapping<TElement>` (`.Column(...)`, `.ConvertedBy<T, P>()`)
    and `EnumColumnMapping` extensions (`.AsInteger()`, `.AsString(...)`, `.AsNativeEnum(...)`).
    Explicit `.Column("...")` is required (`TORP0198`), matching `.Key(...)`'s explicitness in
    ADR-0019. Repeated/conflicting storage or collision with `.Key(...)` / tenant column is
    `TORP0198`. `.DeclaredOn<TDeclaring>()` and scalar `.AsJsonb(...)` are refused (`TORP0196`).
  - `BatchSize(int size)` — compile-time constant `>= 1`, default `1`, reusing `TORP0059`
    (`MappingDiagnostics.cs:L487`), same contract as `OneToManyMapping<TChild>.BatchSize`
    (ADR-0017).
  - `OptimisticLock(bool enabled)` — compile-time constant `bool`, default `true`, reusing
    `TORP0101`, same contract as `OneToManyMapping<TChild>.OptimisticLock` (ADR-0024).
- **`Component` as an extension method** (because `ComponentMapping<TComponent>` requires
  `where TComponent : struct`, `ComponentMapping.cs:L7-L8`; mirrors `JsonbColumnMapping.AsJsonb`
  and `EnumColumnMapping`):
  ```csharp
  public static class BagMappingExtensions
  {
      public static BagMapping<TElement> Component<TElement>(
          this BagMapping<TElement> bag,
          Action<ComponentMapping<TElement>> map
      )
          where TElement : struct => throw MappingIsCompiled.Error();
  }
  ```
  `.Element(...)` and `.Component(...)` are mutually exclusive and exactly one is required
  (`TORP0197`).

**Nullability rules:**

- **Element itself (`TElement`):** always non-nullable (`NOT NULL`), matching NHibernate's
  `<element not-null="true"/>`. Nullable element types (`string?`, `int?`, `Tag?`) are refused
  (`TORP0193`) because an unkeyed bag has no surrogate identity to distinguish NULL rows reliably.
  For reference-type elements such as `string`, `Add(null!)`, `Insert(_, null!)`, and the indexer
  setter throw `ArgumentNullException` at runtime before flush.
- **Component leaves:** individual fields/properties inside `.Component(...)` may be nullable
  (for example `string? Note` or `decimal? Discount`), unlike `ComponentAsId` leaves (ADR-0026,
  `TORP0111`). However, **at least one leaf must be non-nullable** (`TORP0195`), preventing
  degenerate all-NULL rows whose hydration produces ambiguous default structs.
- **Oblivious types:** a reference element or leaf type with unknown nullability is refused
  (`TORP0020`).
- **Leaf column names:** inside `.Component(...)`, `.Column(...)` is optional; an unnamed leaf takes
  the default column name.
- **Column collisions:** scalar `.Element(...)` collisions with `.Key(...)` or tenant column
  report `TORP0198`; component-leaf collisions with `.Key(...)`, tenant column, or another leaf
  report `TORP0195`. Comparisons are ordinal; case-only differences reuse `TORP0026`.

**Disallowed leaves inside element components:**

- **`AsJsonb` on a component leaf:** emits the existing `TORP0120` (`JsonbColumnMapping.cs:L15-L17`,
  ADR-0027 Decision 3) — no duplicate `TORP0196`. Scalar `AsJsonb` directly inside `.Element(...)`
  reports `TORP0196`.
- **`ManyToOne` / `.KeyOnly()` reference leaves:** refused in v1 (`TORP0196`).
  `ComponentMapping<T>` only exposes `Field` and `Property` (`ComponentMapping.cs:L16-L23`).
  Storing a plain FK value such as `Guid TagId` works today without changing `ComponentMapping<T>`
  or `FlushRanks`.
- **Nested collections (`OneToMany` or `Bag`), `Id`, `Version`, and `DeclaredOn`:** refused
  (`TORP0196`).

### 2. Element equality, collection representation, and dirty checking

**Element type requirements (`TORP0194`):**

- **Scalar / converted elements:** without a converter, accept provider value types, `string` and
  enums. With `.ConvertedBy<TConverter, TProvider>()`, also accept `readonly struct` types
  implementing `IEquatable<TElement>` and `sealed` classes implementing `IEquatable<TElement>` whose
  instance fields are all `readonly` (e.g. `sealed record` with `init`-only properties); such a type
  without a converter reports `TORP0198`. Refuse `object`, `byte[]` (reference equality in
  `EqualityComparer<byte[]>.Default`), non-`readonly` structs, non-`sealed` or mutable classes,
  and types missing `IEquatable<TElement>` (other than provider value types and enums).
- **Component elements:** must be `readonly struct` types implementing `IEquatable<TElement>`
  (matching `ComponentAsId`, ADR-0026 Decision 1), with all instance fields mapped (ADR-0002).
- **Shallow-immutability limit:** `readonly struct` + `IEquatable<T>` and `init`-only sealed
  classes guarantee only **shallow** immutability — a field holding a mutable reference object
  (for example `string[]` or `List<T>` inside a `readonly struct` or passed through
  `ConvertedBy<TConverter, TProvider>()`) can still be mutated in place without tripping
  `_modified`. The generator does not recursively inspect arbitrary object graphs; deep
  immutability of nested reference fields is the caller's contract.
- **No reflection, no boxing:** equality uses `EqualityComparer<TElement>.Default` (zero-cost
  intrinsic dispatch for `IEquatable<T>` value types and enums on modern .NET).

**Dedicated `PersistentElementBag<TElement>` and `ElementCollectionLoader<TElement>`:**

Rather than loosening `where T : class` on `PersistentBag<T>` and `CollectionLoader<TChild>`
(which would ripple through `QueuedRowRegistry`, `IQueuedRowBag<T>`, `CollectionCascadePass`,
`EntityEviction`, and `CollectionBatchQuery`), introduce a lean sibling pair:

- `PersistentElementBag<TElement> : IList<TElement>, IPersistentCollection` — no
  `where TElement : class`, no `IQueuedRowBag<T>`, no `QueuedItems`, no `StandingOf`, no
  `_unwrittenCount`, and no `TElement[]` snapshot copy. Its state is `_owner`, `_loader`,
  `_items` (`IList<TElement>?`), `_storedRows` (`StoredRowsState`), `_modified`, `_detached`, the
  loader's number it last saw (`_seen`) and the `Touched` flag; it also implements the internal `IElementCollectionBag` and
  `IElementList<TElement>`.
- `ElementCollectionLoader<TElement>` (abstract), with `SessionElementCollectionLoader<TElement>`
  and `StatelessElementCollectionLoader<TElement>`.
- **Zero `QueuedRowRegistry` registration:** element values are never tracked entities and cannot
  be individually evicted, so `QueuedRowRegistry` (`QueuedRowRegistry.cs:L13-L268`) is untouched.

**Ternary stored-row state (`StoredRowsState`):**

```csharp
internal enum StoredRowsState : byte
{
    Unknown = 0,   // unloaded, adopted from another list, or superseded: DELETE must run
    Empty = 1,     // confirmed 0 rows by load or accepted empty flush: DELETE may be skipped
    NonEmpty = 2,  // confirmed >= 1 row in database: DELETE must run
}
```

- **State transitions:**
  - Hydrated unloaded bag (`EntityOrigin.Loaded`): `_items = null`, `_storedRows = Unknown`.
  - Loaded from DB (`Fill`): `_items = rows`, `_storedRows = rows.Count > 0 ? NonEmpty : Empty`.
    `IsInitialized => _items is not null` is `true` even for an empty loaded bag (never reloads).
  - Newly added owner (`EntityOrigin.Added`): starts initialized with `_modified = true` and
    `_storedRows = Unknown` (never queries the database; a new owner never gets a `DELETE`, and the
    bag knows no rows until the insert is accepted). `CopyAndValidate` always copies any
    non-empty `IList<TElement>` (mutable, fixed-size, or read-only) into a new `List<TElement>`
    and rejects `null` elements via `ArgumentNullException` (`EnsureAdoptable` also rejects
    `null` on `Add`).
  - `EntityOrigin.Unseen` (deleted by identifier without loading): never loads and never inserts;
    on flush, step 4 emits `ElementDelete` unconditionally (never gated on `_storedRows`).
  - Field replaced with a plain `IList<TElement>` on a loaded owner (whether or not the previous bag
    was loaded): wraps it with `_modified = true` and `_storedRows = Unknown`, forcing `DELETE`
    before `INSERT`. Setting the field to `null` counts as an empty collection: the flush deletes
    the rows and puts an empty bag in the field.
  - After a successful flush, `ElementCollectionWriteSource.AcceptWrites()` calls `Accept()` on
    every modified bag of an added or loaded owner, except a loaded owner that became read-only
    mid-flush: `_modified = false` and, when initialized,
    `_storedRows = items.Count > 0 ? NonEmpty : Empty`. A failed flush calls no method on the bag,
    so `_modified` and `_storedRows` keep their values and the next flush retries.

- **A list that lost its place in the field (amended 2026-12-24).** A bag that loaded or wrote the
  rows of an owner still describes them after the field takes another list. Without more, the flush
  saw a clean bag when it was given back, `IsDirty()` answered `false` and the database kept the
  other list's rows. The record is kept by the loader, not by the bags, so that a load records
  nothing:
  - Each loader has an `ElementOwnerChanges`: a counter and a weak table from owner to the number of
    its last written list and that of its last removal. **Every accepted write of a list is
    recorded**, the insert of a new owner included, and so is every deletion or eviction of an owner.
    `Clear()` sets one loader-wide number and drops the table. Stateless loaders, whose lists are
    read-only, share one that is never written. A written owner costs one entry per
    collection written, and so does an evicted or deleted owner, one per element collection, even
    if nothing was written for it.
  - A bag keeps the counter it saw when it was created, filled or accepted. When it is looked at and
    the counter has moved, it looks its owner up. A clean flush compares `int`s and allocates
    nothing; after a write or a removal in the collection, each bag looks its owner up once.
  - **Written since it looked:** a loaded bag becomes `_modified = true`, `_storedRows = Unknown`.
    Giving it back is a replacement like any other: `DELETE`, then the inserts, and the owner's
    version is incremented as ADR-0024 says. An unread bag knows no rows and reads them when used.
  - **Removed since it looked:** every bag of the owner counts as detached, the one in the field and
    any it held before, read or not. A loaded one stays readable, and given to the instance before
    it is added again is adopted as a new list. An unread one throws `LazyInitializationException`
    when read, and given to the instance that is added again becomes an **empty list**: it never
    held the rows. Read a list before removing its owner if its contents matter.
  - Only an accepted write counts: after a rejected flush, the older list is still what the database
    holds, and giving it back writes nothing.
  - **Read-only owner:** a superseded bag given back is a change of a read-only collection, which the
    flush refuses. A promotion unloads it, as any modified bag (below): the old list is discarded and
    the next read comes from the database. A plain list put in while the owner was read-only is not
    a bag, and the next flush writes it. Many-to-many refuses to promote an owner whose list was
    replaced (ADR-0035, Decision 2); here the bag can be unloaded and no state diverges.

**Bag semantics and mutation rules:**

- **Unordered, duplicates allowed:** matching NHibernate `<bag>`. **Warning:** placing a
  `UNIQUE(<owner_fk>, <element_cols>)` constraint on a bag child table fails if duplicates are
  stored (use a non-unique table for bags, or wait for `<set>`).
- **Dirty flag and mutator guard order:** mutating an initialized bag sets `_modified = true` —
  **except** no-op mutations: `Clear()` on an already empty loaded bag (`items.Count == 0`) and
  `Remove(item)` returning `false` leave `_modified` unchanged, preventing spurious ADR-0024 owner
  version bumps. Clean flushes check `!bag.Modified` in O(1) with zero snapshot scans or
  allocations, matching `PersistentBag<T>` and ADR-0024 (`H8`, where removing an existing element
  and re-adding it still marks the bag modified and bumps the owner's version). Mutators on
  `PersistentElementBag<TElement>` check `ThrowIfReadOnly` before `ThrowIfNull` and `Loaded()`.
- **Shared bag refusal:** reusing the same `PersistentElementBag<TElement>` instance on two
  different owners is refused via an `IsShared` check (matching `CollectionField.IsShared` at
  `CollectionField.cs:L48-L49`) during both flush and `IsDirty()` inspection.
- **`Add` on an uninitialized bag:** initializes (loads) the bag first before appending, matching
  NHibernate's pinned behavior for non-inverse collections
  (`ElementCollectionsReference.OwnerVersionBumpUnloadedAddAndDelete`). This prevents an
  uninitialized `Add` from replacing unseen database rows on flush and keeps `_storedRows` accurate.
- **Re-baseline on `SetReadOnly(owner, false)` promotion (ADR-0032, Decision 5):**
  `CollectionBaseline` (`CollectionBaseline.cs:L17-L62`) calls `bag.Rebaseline()`. When the bag
  is modified, `Rebaseline()` sets `_modified = false`, **unloads `_items = null`**, and sets
  `_storedRows = StoredRowsState.Unknown`. Keeping `_items` while clearing `_modified` would leak
  pre-promotion edits into a subsequent writable mutation's whole-collection replacement; unloading
  guarantees the next read or writable mutation starts from the database's true rows. When the bag
  is unmodified, `Rebaseline()` is a no-op and preserves `_items` and `_storedRows`.
- **`IsDirty()` integration:** `ICollectionInspection` / `CollectionWriteInspection`
  (`CollectionWriteInspection.cs:L8-L239`) visits element collections without loading or allocating:
  reporting `HasWrites = true` for shared, detached, or foreign-loader unmodified element bags,
  changed element bags on read-only owners, dirty element bags on writable owners whose flush would
  write rows (a loaded owner whose stored rows are not `Empty`, or a non-empty bag), and ADR-0024
  owner version bumps via `CountOwnerVersionWrite`. The sibling
  `OwnerVersionChange.IsElementDue<TElement>` (no `class` constraint) gives flush and `IsDirty()`
  one guard predicate.

### 3. Write strategy: whole-collection replacement vs keyed diff

**Decision: whole-collection replacement.** When a bag is dirty at flush:

1. **Delete existing rows** (skipped **only** when `CascadeMode.Added` or
   `_storedRows == StoredRowsState.Empty` on a non-removed owner; **never** skipped when
   `_storedRows == StoredRowsState.Unknown` or when the owner is `Removed` / `Unseen`):
   ```sql
   DELETE FROM <child_table>
   WHERE <owner_fk_predicates> [AND <tenant_col> = $t]
   ```
2. **Insert current elements** (skipped when the current list has `Count == 0` or when the owner
   is `Removed` / deleting):
   ```sql
   INSERT INTO <child_table> (<owner_fk_cols> [, <tenant_col>], <element_cols>)
   VALUES ($1, ..., $k)
   ```
3. **Unmodified bag (`!bag.Modified`):** zero SQL statements.

**Why whole-collection replacement instead of keyed diff:**

- Element tables have **no primary key / surrogate id**.
- Bags allow **duplicate values** (e.g. `["vip", "vip"]`). Deleting one copy of a duplicate in
  PostgreSQL requires matching every column with `IS NOT DISTINCT FROM` (for nullable component
  leaves), database-type casts for enums/converted values, and either `ctid` or a counted
  re-insert. Standard `DELETE FROM t WHERE col = $1` wipes every duplicate copy.
- Whole-collection replacement is deterministic, AOT-friendly, generates static SQL once per
  edge, and matches NHibernate's pinned non-inverse `<bag>` recreate behavior
  (`ElementCollectionsReference.WholeCollectionDeleteAndInsertOnScalarEnumAndComponentMutation`).
- **Batching and implicit transactions:** because `ElementInsert` is row-checked, `ElementDelete`
  + `ElementInsert` execute in **`BatchInTransaction`** (`BEGIN`, batch, `COMMIT`, verifying
  affected rows after execution) — or `StatementsInTransaction` when `WriteBatching.None` /
  `!CanCreateBatch` (`src/Torpor/Sessions/Writes/WriteExecutionFactory.cs:L109-L132`) — **not**
  `AtomicBatch` (which serves batches with no checked write, outside a transaction). Under
  autocommit, `several == true` and `HasCheckedWrite == true` (`Session.cs:L1204-L1226`) guarantee
  `ElementDelete` and `ElementInsert` (or `ElementDelete` and owner `Delete`) always share **one
  implicit transaction**, so a failed `INSERT` or stale owner delete never leaves orphaned empty
  rows.
- **Honest trade-off:** changing 1 element in a 50-element bag sends `1 DELETE + 50 INSERT`s and
  fires `DELETE`/`INSERT` row triggers for unchanged rows. If an application needs frequent
  single-element edits on large lists without child-row rewrite triggers, `AsJsonb` `IList<T>`
  (ADR-0027) or a child entity mapped with `OneToMany` (ADR-0019) is the better fit (see the
  guidance table below). [Benchmark 0022](../benchmarks/0022-element-collections.md) measured the
  edit of one value at 2.9× (10 values) and 5.2× (50 values) the time of the `jsonb` one, load
  included. A keyed multiset diff can be revisited in a follow-up ADR if an application needs it.

### 4. Flush order, concurrency, and lifecycle

**Flush order (`FlushOrder`, `WriteKind`; the join kinds of ADR-0035 go between 3 and 4):**

1. `WriteKind.VersionOnly` (index `0`, `StepAfterGuards = 1` unchanged) — owner guards for both
   entity collections and element collections (`OptimisticLock(true)` default, ADR-0024). Sent
   and verified alone before step 2 begins (`EndsGuardPhase`, `WriteExecution.cs:L126`).
2. `WriteKind.Insert` — entity inserts (ascending `FlushRank`).
3. `WriteKind.Update` — entity updates (ascending `FlushRank`; `VersionWrite.AlreadyWritten`
   when step 1 already bumped the owner).
4. `WriteKind.ElementDelete` — set-based `DELETE FROM <child_table> WHERE <owner_fk> ...
   [AND <tenant_col> = $t]` for loaded owners whose bag is dirty and `_storedRows != Empty`,
   **and unconditionally** for removed owners (including `EntityOrigin.Unseen`, `New`-from-`Unseen`,
   and children deleted via `OneToMany` cascade), **without loading the collection**. Forgotten
   new owners (added then deleted before flush) emit nothing.
5. `WriteKind.ElementInsert` — element `INSERT`s for added/loaded non-removed owners whose bag
   is dirty and non-empty. Never emitted for `Removed` / deleting owners.
6. `WriteKind.Delete` — entity deletes (descending `FlushRank`).

**Which kinds a flush walks (decided and built after the slice, Refs #93).** A session pays for a
write kind only when a type it tracks can write it. The first build walked all six kinds in every
session, which made the clean flush of one order about 25% slower though no type had an element
collection ([benchmark 0024](../benchmarks/0024-clean-flush-write-kinds.md)).

- Each tracker declares what it can write (`EntityTracker.PossibleWrites`, a `WriteKindSet`), fixed
  when the tracker is created: the entity row kinds, plus `WriteKindSet.ElementRows` when the
  tracker has an element write source.
- `FlushOrder` is the one place that joins them (`PossibleWrites`). `FlushOrder.WalkOf` gives the
  kinds of a set in the order above, from an array built once per process. A tracker placed later
  extends the set from the next walk. The element rows are recorded by the cascade pass, which runs
  before the walk, so a walk in progress never misses one.
- `ResetElementWrites`, `AcceptElementWrites` and `RejectElementWrites` visit the collection owners
  only when a tracked type can write collection rows (`FlushOrder.ElementWriteOwnerCount`).
- A session allocates nothing more than before the kinds were added: the choice is a value and a
  flag, not a list per session.
- The join rows of ADR-0035 take a set of their own, `WriteKindSet.JoinRows`, never `ElementRows`:
  a session with only element collections does not walk the join kinds, nor the reverse. The
  tracker of a type that owns a many-to-many declares it, the tracker of an `.Inverse` side does
  not, and the join write source only executes. The two sets compose for a type with both. The
  join lists are settled by the source itself, not by the trackers, and an empty source costs a
  flush one check. Join kinds are numbered `7` to `9`.

The order and the statements of a flush did not change. `FlushOrderWriteKindsTests` counts what a
clean flush asks each tracker for, so a kind walked by every session fails a test without timing.
Types that own no collection are back to their earlier clean-flush time. A type that owns one is
still about 6–8 ns per flush slower, in the cascade pass.

**Dedicated `ElementCollectionWriteSource` (no `PendingWrite` / `EntryState` pollution):**

`PendingWrite` (`PendingWrite.cs:L19-L24`) holds only `(Source, Index, Kind, Changes)`, and
`PendingWriteCursor.Next` (`PendingWriteCursor.cs:L66`) advances `_nextEntry = write.Index + 1`.
To keep `PendingWrite`, `PendingWriteCursor.Next`, and `EntryState` completely unchanged:

- Add a dedicated `ElementCollectionWriteSource` (inheriting `WriteSource`) per owner entity
  tracker that owns element collections. During each cascade round (reset at the start of the round)
  it records flat lists of
  `ElementWriteItem(int EntryIndex, int EdgeIndex, int ElementIndex, bool OwnerIsAdded)` for
  `ElementDelete` and `ElementInsert`.
- `PendingWrite.Index` indexes directly into that flat list, so `_nextEntry = write.Index + 1`
  works unchanged.
- `HasWrite`/`NextWrite` check `IsReadOnlyAt(item.EntryIndex)`, so a re-entrant
  `SetReadOnly(owner, true)` cannot emit element writes for an owner that became read-only mid-flush
  (the delete of a removed owner is still emitted). `EntityTracker.ReadOnly.cs` also checks
  `_loaders.ElementWrites?.IsWriting(index) == true` and throws `BeingWritten`.
- `ElementCollectionWriteSource.ReturnsVersion(WriteKind)` always returns `false`.
- Settlement is centralized exclusively in `CollectionCascadePass`: `Accepted`, `Rejected`,
  `Clear`, and `Run`/`RunAsync` `catch` call `_trackers.AcceptElementWrites()` /
  `_trackers.RejectElementWrites()` (backed by `ElementCollectionWriteSource._pendingBags`), and
  `Session.RejectFlush()` calls `_cascade?.Rejected()`. No redundant calls remain in
  `EntityTracker.AcceptWrites` / `RejectWrites`, so every touched bag — including empty bags on
  `EntityOrigin.Added` owners that emitted `0` commands — settles even when `_pendingWrites == 0`.
- `ElementCollectionWriteSource.RejectWrites()` clears its work lists only, preserving every bag's
  `_modified` and `_storedRows`.

**`ChecksRows`, `ReturnsVersion`, and `MayNeed` (amends ADR-0019 Decision 6):**

- `WriteKindExtensions.ChecksRows` is an exhaustive `switch`:
  - `WriteKind.Insert` or `WriteKind.ElementDelete` => `false` (set-based delete affects `0..K`
    rows and must not throw `StaleObjectStateException` on `0` rows).
  - `WriteKind.Update`, `WriteKind.Delete`, `WriteKind.VersionOnly`, or
    `WriteKind.ElementInsert` => `true` (`ElementInsert` expects `1` affected row per element).
  - `_ => throw new ArgumentOutOfRangeException(nameof(kind))`.
- `EntityWriter.ReturnsVersion` is an allow-list (`Insert`, `Update` or `VersionOnly`, on a
  generated version).
- `EntityTracker.MayNeed` is explicit (`Insert`, `Delete`, `VersionOnly` and `Update` arms,
  `_ => false`), so element write kinds never fall into the update scan.
- An element `INSERT` that affects 0 rows throws `StaleObjectStateException`; any other count but 1,
  or an unreported one, throws `InvalidOperationException`.

**`Session.Delete(owner)` safety and FK policy:**

- Every `ElementDelete` on a tenant-scoped owner includes `AND <tenant_col> = $t` and runs
  `TenantAssignment.Verify` / owner ownership verification so deleting an owner cannot delete
  rows belonging to another tenant.
- Step 4 (`ElementDelete`) executes **before** step 6's version-checked owner `DELETE`. If step 6
  throws `StaleObjectStateException`, any **user transaction** MUST be rolled back (consistent with
  ADR-0007 and ADR-0010); in autocommit mode both share one implicit transaction and roll back
  automatically.
- Both `ON DELETE RESTRICT` / `NO ACTION` (step 4 clears children before step 6) and
  `ON DELETE CASCADE` (step 4 deletes `0..K` unchecked rows, step 6 succeeds) work cleanly.

**Optimistic concurrency (ADR-0024, ADR-0010, ADR-0016):**

- A dirty element bag on a loaded, versioned owner triggers `OwnerVersionChange.IsElementDue`
  identically to `OneToMany`. `OwnerGuards` (`OwnerGuards.cs:L18-L91`) and
  `EntityTracker.MarkVersionDue` (`EntityTracker.cs:L1719-L1735`) need no structural change.
- For counter versions, step 1 increments and checks the version once per flush. For PostgreSQL
  `xmin`, step 1 runs `SET <first_key_col> = <first_key_col> ... RETURNING xmin`, taking
  `FOR NO KEY UPDATE` and preventing concurrent-edit deadlocks before step 4 or step 5 runs.
- `OptimisticLock(false)` opts a bag out of bumping the owner's version.

**Read-only and `Mutable(false)` owners (ADR-0032):**

- Modifying an element bag of a loaded read-only owner (`SetReadOnly(owner, true)`,
  `DefaultReadOnly`, `ICriteria.SetReadOnly(true)`, or `Mutable(false)`) throws at flush before
  any SQL runs, matching `CollectionCascadePass.ReadOnlyOwnerChanged`
  (`CollectionCascadePass.cs:L327-L352`).
- `Mutable(false)` owners **may** have element collections (inserted with the owner and read back
  later); only post-load mutations are refused. `TORP0200` warns (non-blocking, matching
  `TORP0136`'s tag) only if `.OptimisticLock(true)` is written explicitly on a `Mutable(false)`
  or unversioned owner where it can never fire.

**`Evict`, `Clear`, and `Contains` (ADR-0031):**

- Include element collections in `EntityAssociations.HasCollections` (`EntityAssociations.cs:L55`)
  and `AssociationLoaders.HasCollections` (`AssociationLoaders.cs:L51`) so `FlushOrder.Place`
  (`FlushOrder.cs:L85`) registers element-only owners and `EntityTracker.Evict`/`Clear` detach
  their `PersistentElementBag<TElement>` instances (`_detached = true`), those that lost their place
  in the field included (Decision 2). Delete acceptance on `EntryState.Deleting` also runs
  `UntrackedOwnerCollections.Instance` so re-adding a previously deleted owner re-wraps its list with
  `StoredRowsState.Unknown` and `Modified = true`. `Evict` and delete acceptance record the owner in
  its loaders; `Clear` records all of them at once.
- An initialized detached bag remains readable in memory as an ordinary list; an uninitialized
  detached bag throws `LazyInitializationException` on read or mutation.
- No recursive element eviction occurs (elements are values) and `QueuedRowRegistry` receives zero
  entries.

**Observability (ADR-0028):**

- Every element `SELECT`, `DELETE`, and `INSERT` runs through `SessionConnection`, so logging,
  tracing, metrics, and parameter masking apply with zero new observability seam.

### 5. Loading, `BatchSize`, fetch, stateless sessions, and binary breaks

Element collections emit generated `Association<TOwner>` descriptors (ADR-0017) so every existing
eager-load API accepts them uniformly:

- **`BatchSize(n)`** (`n > 1`): lazily reading an uninitialized element bag loads up to `n`
  tracked owners whose same element edge is uninitialized in one array/`unnest` query.
- **`ICriteria<TEntity>.Fetch(association)`**
  (`src/Torpor/Sessions/Queries/Criteria/ICriteria.cs:L47`), **`ISession.Get` / `GetAsync(id,
  association)`** (`src/Torpor/Sessions/Session.cs:L265,L305`), and **`ISession.Initialize` /
  `InitializeAsync`** (`Session.cs:L650-L750`).
- **Dropping `where TElement : class` on `Initialize(collection)` (declared breaking change):**
  `ISession.Initialize<TElement>(IEnumerable<TElement>)`, `ISession.InitializeAsync<TElement>`
  (`ISession.cs:L657-L678`), `Session.Initialize` / `InitializeAsync` (`Session.cs:L650-L675`),
  and `Session.PersistentOf<TElement>` (`Session.cs:L1493-L1510`) drop `where TElement : class`
  so value-type element bags work identically with both overloads. Update
  `tests/Torpor.Npgsql.Scenarios/NativeSql/RoutingSession.cs:L119,L122`,
  `tests/Torpor.Tests/Contexts/RecordingSession.cs:L148,L151`, and
  `tests/Torpor.Testing.Sessions/SessionCalls.cs:L70`.
- **Additive surface alongside the `Initialize` break:** `EntityAssociations.Create` preserves
  its 2-arg overload and adds a 3-arg overload (`EntityAssociations.cs:L68-L132`);
  `AssociationLoaders` (`AssociationLoaders.cs:L25-L471`) unseals internally and adds
  `ElementCollection<TElement>`; `IEntityPersistence` is unchanged. Generated code emits
  `ElementCollectionAssociation<TEntity, TElement>.Generated(shape, index, name)`,
  `CollectionAttachment.EnsureElementAdoptable` / `AttachElement`,
  `CollectionCascade.VisitElement`, and `ElementCollectionLoader<TElement>`.
- **Value-element fetch plumbing:** add `ElementCollectionFetch<TElement>` and
  `IElementCollectionFetchSource` (siblings of `CollectionFetch<TChild>` and
  `ICollectionFetchSource`), with `IElementCollectionSource` (implemented directly by `Session`
  via `ElementCollectionReader`) and `StatelessElementCollectionSource`. Deduplicate duplicate
  owner instances **by key** before
  calling `KeyCollector` in stateless `Fetch` (`CompositeKeyBatch.EndKey` / `KeyBatch` throw on
  duplicate keys when a query returns the same owner row more than once). Each duplicate owner
  instance receives its own copy of the list.
- **`IStatelessSession.Query().Fetch(association)`** (ADR-0033 `#140`,
  `src/Torpor/Sessions/Stateless/StatelessCriteria.cs:L43-L48`): unfetched element bags carry
  `StatelessElementCollectionLoader<TElement>` (`readOnly: true`; a read throws
  `LazyInitializationException`, a mutation throws `NotSupportedException`). Fetched element bags
  initialize with `IsInitialized == true` (even when empty), report
  `ICollection<TElement>.IsReadOnly => true`, and throw `NotSupportedException` on mutations,
  matching `StatelessCollectionLoader<TChild>` (`StatelessCollectionLoader.cs:L21-L103`). Stateless
  writes ignore element collections, matching ADR-0033.

**Required composite-key fix for batched/fetched loads:**

At `72d3fbb`, `EntityStatementSyntax.SelectByKeys(IReadOnlyList<ColumnDefinition>?)`
(`EntityStatementSyntax.cs:L128-L144`) passes `KeyValueTypes(_shape, definitions)`
(`EntityStatementSyntax.cs:L546-L570`) to `KeyPredicate.In` (`KeyPredicate.cs:L36-L60`), while
`SelectByColumnsIn(KeyColumns)` (`EntityStatementSyntax.cs:L112-L117`) and
`EntityStatements.RenderCollections` (`EntityStatements.cs:L226-L242`) did not pass `valueTypes`.
`CollectionBatchQuery.PrepareBatch` already passes `request.AllowDatabaseTypes` to `KeyCollector`
(`CollectionBatchQuery.cs:L262-L266`).

Reuse `bool AllowDatabaseTypes = false` on `CollectionBatchRequest`
(`CollectionBatchRequest.cs:L30`), sourced from `ownerStatements.HasDatabaseTypedKeys`
(`EntityStatements.cs:L108`, always `false` when `width == 1` — preserving `KeyCollector`'s guard
at `KeyCollector.cs:L37-L42`).
Single-column `AsNativeEnum` primary keys remain unsupported in batch/fetch.

### 6. Multi-tenancy, schema validation, layers, and Native AOT

**Multi-tenancy (ADR-0013 and ADR-0026):**

- **`TenantIsolation.Column` (owner has `TenantId(...)`):** the element child table carries a
  tenant column (defaulting to the owner's tenant column name; overridable with
  `.TenantColumn(...)`). Every `SELECT`, `DELETE`, and `INSERT` includes it automatically, bound
  from `Session.TenantIdentifier`.
- **Composite key `tenant_id` (ADR-0026, RLS or plain column):** `.Key("tenant_id", "order_id")`
  already includes `tenant_id` in every `SELECT`, `DELETE`, and `INSERT`, and `.TenantColumn(...)`
  is refused (`TORP0199`).
- **No `TenantId(...)` + `ComponentAsId` sharing on `tenant_id`:** matching ADR-0026
  (`docs/adr/0026-composite-keys.md:L139-L141,L341-L343`), the `TenantId(...)` member lends **no**
  column (sharing a column name with a key leaf is `TORP0006` today). On an element child table too,
  the tenant column under `TenantIsolation.Column` must be distinct from `.Key(...)` (`TORP0199`),
  element (`TORP0198`) and component-leaf (`TORP0195`) columns. Relaxing that rule requires a
  separate amendment to ADR-0026.
- **`TenantIsolation.Database`:** routes automatically through `SessionConnection` with zero SQL
  changes.

**Schema validation (ADR-0029):**

- `CompiledCatalog.ExpectedTables()` (`CompiledCatalog.cs:L132-L274`) emits an `ExpectedTable`
  (`ExpectedTable.cs:L11-L39`) for each non-entity element collection table **before**
  `SchemaComparer.Compare` runs its `enumColumns` loop (`SchemaComparer.cs:L49-L53,L57-L75,L90-L93`,
  which skips any table absent from `_expected`), containing:
  - each owner FK column (`key.For(column, isNullable: false)`, `ComparesNullability: true`);
  - the tenant column, if `TenantIsolation.Column` adds one (`isNullable: false`,
    `ComparesNullability: true`);
  - the element column (or component leaf columns) with its `ColumnDefinition` (provider type,
    database type for native enums, and leaf nullability).
- `ExpectedColumn.ComparesNullability` (`src/Torpor/Sql/Schema/ExpectedColumn.cs:L6`) is `true`
  for element FK columns (unlike `OneToMany` at `CompiledCatalog.cs:L212`). **Migration note:**
  existing child tables that define nullable FK columns will fail `ValidateSchemaAsync`.
- `CompiledCatalog.NamedSchemas()` (`CompiledCatalog.cs:L87-L126`) includes each element table's
  explicit schema, and generated registrations reuse the existing `MappingCatalog.AddEnumColumn`
  (`MappingCatalog.cs:L116-L121`) for enum elements and component enum leaves.

**Registration and catalog checks:**

- Generated registration calls `catalog.AddComponent<T>()` for a component element type, even one
  only a bag uses, and registers element converters and enum storages as it does column ones.
- Compiling the catalog throws `InvalidOperationException` for a foreign key count that differs from
  the owner key, a tenant column on a global owner, or an element table claimed twice (for example
  across assemblies).

**Target namespaces / layers and Native AOT (zero reflection):**

- `Torpor.Sql.Syntax`: `ElementTable` (`TableName`, `ForeignKey`, tenant column, element columns,
  `ColumnDefinition[]`).
- `Torpor.Sessions.Associations`: the public `ElementCollectionAssociation<TEntity, TElement>` that
  `Fetch`, `Get` and `Initialize` take, and `ElementCollectionEdge` (plus typed read/bind
  descriptors).
- `Torpor.Sessions.Collections`: `PersistentElementBag<TElement>`,
  `ElementCollectionLoader<TElement>`, `StoredRowsState`, `UntrackedOwnerCollections`,
  `ElementOwnerChanges`, `ElementOwnerState`,
  `OwnerVersionChange.IsElementDue`, and internal layer-cycle interfaces
  `IElementCollectionBag`, `IElementList<out TElement>`, `IElementCollectionLoaders`, and
  `IElementWriteRecorder`.
- `Torpor.Sessions.Loading`: `SessionElementCollectionLoader<TElement>`,
  `StatelessElementCollectionLoader<TElement>`, `ElementCollectionFetch<TElement>`,
  `IElementCollectionFetchSource`, `IElementCollectionSource`.
- `Torpor.Sessions.Queries`: `ElementCollectionReader`, `ElementCollectionQuery`.
- `Torpor.Sessions.Stateless`: `StatelessElementCollectionSource`.
- `Torpor.Sessions.Tracking`: `ElementCollectionWriteSource`, `ICollectionWriteHost`.
- Zero reflection, zero `MakeGenericType`, zero runtime expression trees, and zero boxing for
  value-type elements.

## Guidance: Element collection child table vs `AsJsonb` `IList<T>` (ADR-0027)

| Criterion | Element collection (`Bag<T>`) | `AsJsonb` `IList<T>` column (ADR-0027) |
|---|---|---|
| SQL joins, `WHERE`, `GROUP BY`, indexes | Native relational rows; standard B-tree/GIN indexes | Queried through generated criteria paths that render JSON operators (ADR-0037) |
| Foreign keys, `CHECK`, native enums | Full database constraints on child columns | None inside the JSON payload |
| Read cost with owner | Separate query (or `BatchSize` / `Fetch`) | Loaded inline with owner row (1 query) |
| Write cost (edit 1 of 50 elements) | `1 DELETE + 50 INSERT`s (batched in `BatchInTransaction`) | `1 UPDATE` rewriting the single `jsonb` column |
| Row triggers on unchanged elements | Fires `DELETE` + `INSERT` for all rows | Fires `UPDATE` on owner row only |
| Element order | Unordered bag (indexed list deferred) | Preserves JSON array order |
| Duplicates | Allowed (do not add `UNIQUE(fk, cols)`) | Allowed |
| Schema evolution & migrations | Explicit child columns validated by ADR-0029 | Flexible document schema via STJ metadata |
| AOT metadata required | None beyond mapping (reuses `ColumnMapping`) | Requires `JsonSerializerContext` metadata |
| Mutable element protection | Shallowly enforced (`TORP0194`) | Handled by UTF-8 snapshot comparison |
| Best fit | Tags, roles, codes, allocations queried or constrained in SQL | Self-contained document lists read/written as a unit |

## NHibernate comparison and deviations

| Aspect | NHibernate 5.7.1 (pinned) | Torpor (this ADR) | Reason |
|---|---|---|---|
| Entry method | `Bag(x => x.Tags, m => ..., r => ...)` (`WorkOrderMapping.cs`) | `Bag<TElement>(field)...Element(...)` / `.Component(...)` | Flattened style matching ADR-0009 `OneToMany` |
| Table / FK config | `m.Table(...)`, `m.Key(k => k.Column(...))` (`WorkOrderMapping.cs`) | `.Table(...)`, `.Schema(...)`, `.Key(params string[])` | Same NH names; supports composite keys (ADR-0026) |
| Element nullability | `NotNullable(true)` creates `NOT NULL` (`hasPK=False`; enum defaults to `integer`; nullable component leaf creates `NULL`, `ElementCollectionsReference.SchemaExportShapeAndEnumStorage`) | Element always `NOT NULL` (`TORP0193`, runtime `ArgumentNullException`) | Unkeyed bags have no surrogate row identity |
| Element column default | Defaults to `elt` / `element` (documented) | Explicit `.Column("...")` required (`TORP0198`) | Matches ADR-0019 requiring explicit `.Key(...)` |
| Component elements | Class or struct, mutable allowed (class observed in `WorkOrderModels.cs`) | `readonly struct` + `IEquatable<T>` (`TORP0194`) | Prevents silent in-place mutation bugs; reuses ADR-0002 |
| All-null component row | Allowed (documented) | At least one non-nullable leaf (`TORP0195`) | Avoids phantom all-NULL rows in value structs |
| Write strategy | Non-inverse `<bag>`: `DELETE` + `INSERT` on scalar/enum/component edits, duplicate removal, and remove+re-add; empty new bag emits owner `INSERT` only; `Clear()` on empty and `Remove(absent)` emit zero SQL (`ElementCollectionsReference.WholeCollectionDeleteAndInsertOnScalarEnumAndComponentMutation`, `EmptyBagFlushAndNoOpMutations`, `OwnerVersionBumpUnloadedAddAndDelete`) | Whole-collection `DELETE` + `INSERT`; skip `DELETE` on new or confirmed `Empty` | Parity with NH strategy and empty/no-op behavior |
| Owner version bump | Counter version `UPDATE` runs **before** child `DELETE`+`INSERT` (`OptimisticLock(false)` skips it; `ElementCollectionsReference.OwnerVersionBumpUnloadedAddAndDelete`) | Counter **and** `xmin`; leading guard phase (ADR-0024) | Deadlock prevention and parity with ADR-0024 |
| Delete owner | Direct `DELETE FROM child WHERE work_order_id = ?` with **zero `SELECT`s** even without `on-delete="cascade"`, then deletes owner (`ElementCollectionsReference.OwnerVersionBumpUnloadedAddAndDelete`) | Unconditional set-based `DELETE` by FK without loading | Parity; eliminates wasted `SELECT` on delete |
| `Add` on unloaded bag | Loads immediately via `SELECT` during `Add`, then recreates on commit (`ElementCollectionsReference.OwnerVersionBumpUnloadedAddAndDelete`) | Loads first before appending | Matches non-inverse semantics; accurate `_storedRows` |
| Multi-tenancy | Manual filter / `where` clause (documented) | Automatic `TenantIsolation.Column` on child table | Parity with ADR-0013 |
| Schema validation | `SchemaValidator` includes element tables (documented) | `CompiledCatalog.ExpectedTables()` with `ComparesNullability: true` | Catches nullable FK mistakes early (ADR-0029) |
| Indexed lists / maps | `<list>`, `<map>`, `<set>` supported (documented) | Deferred (`Not built`) | Keep v1 scope minimal |

## Diagnostics (`TORP0190` to `TORP0209`)

Confirmed unused across `src/`, `tests/`, and `docs/` at `72d3fbb`. Existing diagnostics reused
as-is: `TORP0008` (generated accessor collision), `TORP0013` (repeated `Key`, `TenantColumn`,
`BatchSize`, `OptimisticLock`, `Element` or `Component`), `TORP0014` (invalid leaf member name),
`TORP0015` (component field mismatch), `TORP0020` (oblivious element or leaf nullability),
`TORP0021` and `TORP0025` (converter nullability), `TORP0026` (case-only duplicate), `TORP0044`
(multiple `Schema`), `TORP0059` (invalid `BatchSize`), `TORP0101` (non-constant `OptimisticLock`),
`TORP0112` (key column count mismatch), `TORP0113` (invalid column list), `TORP0120` (`AsJsonb` on a
component leaf), and the enum-storage and type-visibility diagnostics. The cross-entity table check
runs before hierarchy rejection propagation, so a `TORP0192` or `TORP0026` on the root or a
subclass of a table-per-hierarchy mapping (ADR-0034) rejects the whole hierarchy. A
`SubclassMapping` has `Bag` too (ADR-0034, Section 4.2).

| Code | Severity | Trigger |
|---|---|---|
| `TORP0190` | Error | `Bag<TElement>` field name is not a non-empty constant or a valid member name, or the field is missing, static, const, or not a non-nullable `IList<TElement>` |
| `TORP0191` | Error | Missing, empty, non-constant, or repeated `.Table(...)`, or invalid `.Schema(...)` value |
| `TORP0192` | Error | Child `(schema ?? "", table)` collides ordinally with an entity table or another `Bag` |
| `TORP0193` | Error | Nullable element type (e.g. `string?`, `int?`); bag elements must be non-nullable |
| `TORP0194` | Error | Invalid element type (mutable/non-sealed class, `byte[]`, `object`, non-`readonly` struct, or missing `IEquatable<T>`) |
| `TORP0195` | Error | Component element error (all leaves nullable, unmapped field, duplicate leaf column, or key/tenant collision) |
| `TORP0196` | Error | Disallowed modifier/leaf (scalar `AsJsonb`, `DeclaredOn`, `ManyToOne`/`.KeyOnly()`, `Id`, `Version`, nested collection) |
| `TORP0197` | Error | Missing both `.Element(...)` and `.Component(...)`, or calling both on one `Bag` |
| `TORP0198` | Error | Scalar `.Element(...)` error (missing, empty or repeated `.Column(...)`, key/tenant collision, repeated/conflicting storage or converter, enum storage on a non-enum, or a non-provider type without `.ConvertedBy`) |
| `TORP0199` | Error | Invalid `.TenantColumn(...)` (non-constant or empty), a tenant column (explicit or inherited) colliding with a `.Key(...)` column, or `.TenantColumn(...)` on an owner with no `TenantId` |
| `TORP0200` | Warning | Explicit `.OptimisticLock(true)` on a `Mutable(false)` or unversioned owner (non-blocking, like `TORP0136`) |
| `TORP0201` | Error | Missing `.Key(...)` on `Bag<TElement>` (count/argument errors reuse `TORP0112`/`TORP0113`) |
| `TORP0202` | Error | Unreadable `.Element(...)` / `.Component(...)` lambda or non-constant modifier argument inside it |
| `TORP0203`–`TORP0209` | Reserved | Held for future element-collection shapes (indexed lists, maps, sets, keyed diff) |

## Implementation slices

1. **Slice 1 — DSL, generator, diagnostics, and schema validation.**
   Add `Bag<TElement>`, `BagMapping<TElement>`, `BagMappingExtensions.Component`, generator
   reader/validation (`TORP0190`–`TORP0202`), `ElementTable`, `ElementCollectionEdge`, typed
   element reader/binder emission, `EntityAssociations.Create` 3-arg overload (preserving the
   2-arg overload), `AddEnumColumn` reuse,
   and `CompiledCatalog.ExpectedTables()` ordering before `SchemaComparer`'s enum pass. *Gate:*
   generator unit tests for every diagnostic and valid shape, new contract pins in
   `PublicAssociationContractTests`, and `ValidateSchemaAsync` PostgreSQL tests (missing table,
   nullable FK, native enum).
2. **Slice 2 — Runtime bag, lazy load, and whole-collection writes.**
   Add `PersistentElementBag<TElement>`, `StoredRowsState`, `ElementCollectionLoader<TElement>`,
   `SessionElementCollectionLoader<TElement>`, `ElementCollectionWriteSource`, exhaustive
   `WriteKindExtensions.ChecksRows` / `EntityWriter.ReturnsVersion` / `EntityTracker.MayNeed`,
   `FlushOrder` integration, `BatchInTransaction` implicit-transaction guarantee, unconditional
   `ElementDelete` on removed/`Unseen` owners, `Add(null!)` refusal, fixed-array copy (NHibernate
   5.7.1 probes already pinned in
   `tests/Torpor.Reference.NHibernate/ElementCollections/ElementCollectionsReference.cs`). *Gate:*
   PostgreSQL tests
   for scalar, converted, `AsString`, `AsNativeEnum`, component elements with nullable leaves,
   duplicates (no `UNIQUE`), `Clear` on empty, `Remove(absent)`, `RejectWrites`, and FK policies.
3. **Slice 3 — Concurrency, lifecycle, inspection, and multi-tenancy.**
   Wire `OwnerVersionChange.IsElementDue`, ADR-0024 owner guard (counter + `xmin` +
   `OptimisticLock(false)`), ADR-0032 read-only refusal & unloading `Rebaseline`,
   `ICollectionInspection` / `IsDirty()`, `EntityAssociations`/`AssociationLoaders.HasCollections`,
   ADR-0031 `Evict`/`Clear` detachment (zero `QueuedRowRegistry` entries), ADR-0013
   `TenantIsolation.Column` (with `AND <tenant_col> = $t` and `TenantAssignment.Verify`) &
   `Database`, and ADR-0026 composite owner keys. *Gate:* two-connection concurrency test, rollback
   on stale owner delete in user tx, eviction registry-count assertion, and tenant isolation tests.
4. **Slice 4 — Batching, fetch, stateless read-only fetch, and `Initialize` break.**
   Drop `where TElement : class` on `ISession.Initialize` / `InitializeAsync` / `PersistentOf`
   (`!`), updating `RoutingSession`, `RecordingSession`, and `SessionCalls`; reuse
   `AllowDatabaseTypes` on `CollectionBatchRequest` (sourced from
   `EntityStatements.HasDatabaseTypedKeys`); add `ElementCollectionFetch<TElement>`,
   `IElementCollectionFetchSource`, `IElementCollectionSource` (implemented directly by `Session`),
   `StatelessElementCollectionLoader<TElement>`, `StatelessElementCollectionSource`, and key-based
   owner deduplication. *Gate:* statement-count tests (no N+1), composite native-enum owner fetch
   tests, duplicate-owner fetch test, and stateless read-only refusal tests.
5. **Slice 5 — Native AOT, benchmarks, and docs.**
   Add Native AOT publish smoke test covering scalar + component + enum element collections,
   BenchmarkDotNet runs for clean-flush overhead (0 B extra on unmodified owners) and replacement vs
   `AsJsonb` `IList<T>`, and update `docs/specification.md`, `docs/guide/`, and diagnostics docs.
   *Gate:* zero trim/AOT warnings, clean-flush pin green, benchmark note committed.
   A clean flush of flat entities went from 73.5 to 91.3 ns at #159
   ([benchmark 0023](../benchmarks/0023-table-per-hierarchy.md#flat-tables-before-and-after-the-hierarchy-work)).
   The cause was found and fixed
   ([benchmark 0024](../benchmarks/0024-clean-flush-write-kinds.md)): types without
   collections are back to about 1 ns of before, and a type that owns a collection keeps about 8%.

## Consequences and Not built

**Consequences:**

- **Positive:** scalar and value-object lists gain real relational tables, FKs, `CHECK` constraints,
  native enums, schema validation, multi-tenancy, batch/fetch loading, and ADR-0024 concurrency
  without fake entity primary keys or identity-map bloat. `PersistentBag<T>` and
  `QueuedRowRegistry` stay lean and untouched.
- **Negative:** a second persistent bag hierarchy (`PersistentElementBag<TElement>`) adds parallel
  loader/fetch plumbing. Whole-collection replacement rewrites unchanged sibling rows on every dirty
  flush, fires row triggers for all rows, and forces `BatchInTransaction` instead of `AtomicBatch`.
  `Add` on an unloaded element bag incurs a `SELECT`. Pre-1.0 binary breaks affect `ISession`
  implementers and generated association contracts. Existing nullable FK columns fail
  `ValidateSchemaAsync`.

**Not built:**

- **Indexed lists** (`ListIndex` / NHibernate `<list>`) and order-preserving child-table columns.
- **Maps / dictionaries** (NHibernate `<map>`) and unique sets (`<set>`).
- **Nested element collections** (a `Bag` inside a `Component` element).
- **`OneToMany` or `ManyToOne` / `.KeyOnly()` references** inside element components.
- **`AsJsonb` elements or leaves** inside element components (use ADR-0027 directly on the owner).
- **Keyed incremental / multiset diff** and multi-row `INSERT` / `unnest` write optimization.
- **Criteria filtering / joins directly on element tables** (use native SQL).
- **Single-column `AsNativeEnum` primary keys** in batch/fetch (`KeyCollector` width `>= 2`).
- **Stateless writes of element collections** (consistent with ADR-0033).

## Open questions for the owner

> Owner approved all recommended defaults below on `2026-12-21` (kept as the decision record).

1. **DSL entry method name:** `Bag<TElement>(string field)` (**recommended** — matches NHibernate
   mapping-by-code and avoids collision with `OneToMany<TChild>`) vs
   `ElementCollection<TElement>(string field)` (JPA/EF terminology).
2. **Element column name:** require explicit `.Column("...")` inside `.Element(...)`
   (**recommended** — matches `.Key(...)` in ADR-0019) vs defaulting to `"element"`.
3. **Element type constraints:** require `readonly struct` + `IEquatable<T>` for components and
   provider/enum/`string`/immutable `IEquatable<T>` for scalars/converters (**recommended**) vs
   allowing mutable classes or arbitrary structs.
4. **Component leaf nullability:** require at least one non-nullable leaf (**recommended** — avoids
   phantom all-NULL rows) vs allowing all leaves to be nullable.
5. **`Add` on an uninitialized element bag:** initialize (load) first (**recommended** — matches
   non-inverse NHibernate bags and keeps `_storedRows` exact) vs queueing append-only `INSERT`s
   without a `SELECT`.
6. **Dirty checking after remove-then-re-add:** flag-based `_modified` with ternary
   `StoredRowsState` (**recommended** — O(1) clean flush, no snapshot allocation, matches
   `PersistentBag<T>` and ADR-0024 `H8`) vs keeping a `TElement[]` snapshot for multiset diffing.
7. **Write strategy in v1:** whole-collection `DELETE` + `INSERT`, skipping `DELETE` only on new
   owners and confirmed `Empty` baselines (**recommended**) vs keyed multiset diff.
8. **Default tenant column name under `TenantIsolation.Column`:** inherit the owner's tenant
   column name, overridable via `.TenantColumn(...)` (**recommended**) vs requiring
   `.TenantColumn(...)` explicitly.
9. **`AsJsonb` and `.KeyOnly()` reference leaves inside element components:** refuse both in v1
   (**recommended**, `TORP0120` / `TORP0196`) vs allowing `.KeyOnly()` reference leaves.
10. **Schema validation `ComparesNullability` on element FK columns:** `true` (**recommended** —
    element FKs are strictly `NOT NULL`, though existing nullable FKs fail validation) vs `false`
    (matching `OneToMany` in `CompiledCatalog.cs:L212`).
11. **`TORP0200` warning scope:** warn only when `.OptimisticLock(true)` is written explicitly on
    a `Mutable(false)` or unversioned owner (**recommended** — immutable aggregates may still own
    read-only element collections) vs warning on every `Bag` declared on a `Mutable(false)` owner.
12. **Default schema when `.Schema(...)` is omitted:** unqualified table name resolved via search
    path, matching `ClassMapping` (**recommended**) vs inheriting the owner's `.Schema(...)`.
13. **`ISession.Initialize<TElement>(IEnumerable<TElement>)` constraint:** drop
    `where TElement : class` as a pre-1.0 break updating `RoutingSession`, `RecordingSession`, and
    `SessionCalls` (**recommended**) vs keeping the constraint and supporting value-type element
    bags only via `Initialize(owner, association)`.
14. **Criteria querying inside element tables:** deferred to `Not built` (**recommended**) vs
    adding element join/exists criteria predicates in this ADR.
