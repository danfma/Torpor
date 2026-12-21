# ADR-0036: Element collections (value-object and scalar bags)

- **Status:** Proposed
- **Date:** 2026-12-21
- **Issue:** [#95](https://github.com/danfma/torpor/issues/95) (milestone "Mapping breadth")
- **Diagnostics:** TORP0190 to TORP0209 (reserved; TORP0190 to TORP0202 assigned below,
  TORP0203 to TORP0209 held for future element-collection shapes)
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
- **Evidence:** the codebase at `72d3fbb` (branch `docs/95-element-collections-adr`). NHibernate
  mapping-by-code names follow NHibernate's documented API (`Bag`, `Table`, `Key`, `Element`,
  `Component`, `BatchSize`, `OptimisticLock`); collection behavior statements for NHibernate are
  marked **documented** because no reference test for element collections exists in
  `tests/Torpor.Reference.NHibernate` yet (adding one is part of Slice 2).

## Context

Torpor supports two ways to persist a collection owned by an entity today:

1. **A child entity table** via `ClassMapping<TEntity>.OneToMany<TChild>(string)`
   (`src/Torpor/Mapping/ClassMapping.cs:L195-L196`, ADR-0009 and ADR-0019), which requires the
   element to be a mapped entity with its own class, table, primary key, identity-map slot, and
   `ClassMapping<TChild>`.
2. **A `jsonb` column** via `JsonbColumnMapping.AsJsonb<TDocument>`
   (`src/Torpor/Mapping/JsonbColumnMapping.cs:L30-L43`, ADR-0027), which stores a serialized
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
  and `QueuedItems` for unloaded entity additions (lines `150-163`). None of those mechanisms
  applies to value-type or non-entity elements, and `where T : class` blocks `int`, `Guid`,
  enums, and `readonly record struct` elements directly.
- **`CollectionLoader<TChild>`** (`src/Torpor/Sessions/Collections/CollectionLoader.cs:L17-L147`):
  also constrained to `where TChild : class`, owns `Cascade`, `IsReadOnly`, `OptimisticLock`,
  `OwnedKey`, `LinkLoaded`, `KeepsSnapshot`, `TrackQueuedWithRow`, `UntrackQueuedWithRow`, and
  `StandingOf`.
- **`CollectionCascadePass`** (`src/Torpor/Sessions/Collections/CollectionCascadePass.cs:L24-L937`):
  walks entity collections for `Persist`/`Remove`/`DeleteOrphans`, back-reference checks,
  `ReadOnlyOwnerChanged` (lines `225-237`), and `RecordOwnerWhenVersionDue` (lines `382-394`).
  `VerifyThenMakeGuardsDue` (lines `401-422`) verifies owner links and then marks versioned owners
  due via `ICascadeTrackers.MarkVersionDue`.
- **`OwnerGuards<TEntity, TId, TSnapshot>`** (`src/Torpor/Sessions/Tracking/OwnerGuards.cs:L18-L91`)
  and **`OwnerVersionChange`** (`src/Torpor/Sessions/Collections/OwnerVersionChange.cs:L13-L36`):
  already decouple the ADR-0024 guard flag (`VersionDue.Due` / `Writing`) from what kind of
  collection became dirty. `EntityTracker.MarkVersionDue`
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1642-L1658`) accepts any loaded, versioned,
  writable owner.
- **`FlushOrder`** (`src/Torpor/Sessions/Tracking/FlushOrder.cs:L32-L122`) and **`WriteKind`**
  (`src/Torpor/Sessions/Writes/WriteKind.cs:L7-L26`): walk `VersionOnly` (index `0`, with
  `StepAfterGuards = 1` at line `64`), `Insert` (ascending rank), `Update` (ascending rank), and
  `Delete` (descending rank). `EndsGuardPhase` (`src/Torpor/Sessions/Writes/WriteExecution.cs:L126`)
  flushes owner guards alone before any other write proceeds.
- **`QueuedRowRegistry`** (`src/Torpor/Sessions/Collections/QueuedRowRegistry.cs:L13-L268`):
  weakly tracks unloaded `IQueuedRowBag` instances whose queues contain tracked child entities so
  evicting a child strips it from unloaded bags. Element collections hold no tracked entities and
  must not register there.
- **`EntityTracker.Evict` / `Clear`**
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1175-L1225`) and **`EntityEviction`**
  (`src/Torpor/Sessions/Collections/EntityEviction.cs:L16-L117`): detach owned bags on eviction or
  clear when `_hasCollections` is true.
- **`CollectionBatchQuery`** (`src/Torpor/Sessions/Queries/CollectionBatchQuery.cs:L42-L408`):
  constrained to `where TChild : class` and `IEntityRows<TChild>`. It calls
  `new KeyCollector(binder, request.ForeignKey.Count)` (line `262`) without enabling
  `allowDatabaseTypes` on `KeyCollector` (`src/Torpor/Sessions/Loading/KeyCollector.cs:L32`).
- **`EntityStatements`** (`src/Torpor/Sessions/EntityStatements.cs:L47-L293`) and
  **`EntityStatementSyntax`** (`src/Torpor/Sql/Syntax/EntityStatementSyntax.cs:L94-L144`):
  `SelectByKeys(IReadOnlyList<ColumnDefinition>?)` (lines `128-144`) passes
  `KeyValueTypes(_shape, definitions)` (lines `546-570`) to `KeyPredicate.In`
  (`src/Torpor/Sql/Syntax/KeyPredicate.cs:L36-L61`) so composite keys with database-typed leaves
  (such as native PostgreSQL enums) emit casts on `unnest`. However,
  `SelectByColumnsIn(KeyColumns)` (lines `112-117`) and `EntityStatements.RenderCollections`
  (lines `229-246`) do not yet pass `valueTypes`.
- **`StatelessCollectionLoader<TChild>`**
  (`src/Torpor/Sessions/Loading/StatelessCollectionLoader.cs:L21-L103`) and
  **`StatelessCollectionSource`**
  (`src/Torpor/Sessions/Stateless/StatelessCollectionSource.cs:L19-L73`): implement ADR-0033
  `#140` read-only collection fetching on `IStatelessSession.Query().Fetch(...)`, constrained to
  `where TChild : class`.
- **`CompiledCatalog`** (`src/Torpor/Sessions/CompiledCatalog.cs:L86-L205`): `NamedSchemas()`
  collects explicit table and native enum schemas; `ExpectedTables()` builds `ExpectedTable`
  (`src/Torpor/Sql/Schema/ExpectedTable.cs:L11-L39`) and `ExpectedColumn`
  (`src/Torpor/Sql/Schema/ExpectedColumn.cs:L7-L11`) entries for every mapped entity table and
  for key-owning `OneToMany` FK columns (setting `ComparesNullability: false` at line `196`).
- **`JsonbConversion`** (`src/Torpor.Generators/Mapping/Documents/JsonbConversion.cs:L14-L60`):
  source-generator conversion record backing ADR-0027 (with runtime helpers `JsonbDocuments`,
  `JsonbSnapshot`, `JsonbClassConversion`, `JsonbStructConversion`, and
  `NullableJsonbStructConversion`). It explicitly sets `AllowsCriteria => false` and forbids
  component leaves (`JsonbColumnMapping.cs:L15-L17`, `TORP0120`).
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

// Component / value-object element collection (reuses ComponentMapping<T>)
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

Proposed public surface in `Torpor.Mapping`:

- `ClassMapping<TEntity>.Bag<TElement>(string field)` returning `BagMapping<TElement>` (no
  `where TElement : class` constraint; field must be declared `IList<TElement>`).
  `OneToMany<TChild>` is untouched, avoiding overload ambiguity and keeping entity collections
  distinct from element collections.
- `BagMapping<TElement>` fluent modifiers (all read statically by the source generator, never run):
  - `Schema(string name)` — optional schema for the child table. If omitted, the table name is
    unqualified and resolved via search path, matching `ClassMapping.Schema` (ADR-0002).
  - `Table(string name)` — required owning child table name. Must be a non-empty compile-time
    constant (`TORP0191`). It must not collide with any mapped entity table or any other element
    collection's table (`TORP0192`).
  - `Key(params string[] columns)` — required foreign key column(s) referencing the owner's key,
    in owner key leaf order. Reuses ADR-0019 and ADR-0026 rules and diagnostics (`TORP0112`,
    `TORP0113`): single-column owner keys take one column, composite owner keys take one column
    per key leaf (including a shared `tenant_id` leaf under ADR-0026). Foreign key columns are
    always `NOT NULL` and never updated.
  - `TenantColumn(string name)` — optional override for the tenant discriminator column on the
    child table when the owner uses ADR-0013 `TenantIsolation.Column` (see Decision 6). Defaults to
    the owner's tenant column name; refused on non-tenant-scoped owners (`TORP0199`).
  - `Element(Action<ColumnMapping<TElement>> map)` — declares a single-column scalar, enum, or
    converted element. Reuses `ColumnMapping<TElement>` (`.Column(...)`, `.ConvertedBy<T, P>()`)
    and `EnumColumnMapping` extensions (`.AsInteger()`, `.AsString(...)`, `.AsNativeEnum(...)`).
    Explicit `.Column("...")` is required (`TORP0198`), matching `.Key(...)`'s explicitness in
    ADR-0019. `.DeclaredOn<TDeclaring>()` and `.AsJsonb(...)` are refused (`TORP0196`).
  - `Component(Action<ComponentMapping<TElement>> map)` — declares a multi-column value-object
    element reusing `ComponentMapping<TComponent>` (`where TComponent : struct`, ADR-0002).
    `.Element(...)` and `.Component(...)` are mutually exclusive and exactly one is required
    (`TORP0197`).
  - `BatchSize(int size)` — compile-time constant `>= 1`, default `1`, same contract as
    `OneToManyMapping<TChild>.BatchSize` (ADR-0017).
  - `OptimisticLock(bool enabled)` — compile-time constant `bool`, default `true` (`TORP0101`
    reused), same contract as `OneToManyMapping<TChild>.OptimisticLock` (ADR-0024).

**Nullability rules:**

- **Element itself (`TElement`):** always non-nullable (`NOT NULL`), matching NHibernate's
  `<element not-null="true"/>`. Nullable element types (`string?`, `int?`, `Tag?`) are refused
  (`TORP0193`) because an unkeyed bag has no surrogate identity to distinguish NULL rows reliably.
- **Component leaves:** individual fields/properties inside `.Component(...)` may be nullable
  (for example `string? Note` or `decimal? Discount`), unlike `ComponentAsId` leaves (ADR-0026,
  `TORP0111`). However, **at least one leaf must be non-nullable** (`TORP0195`), preventing
  degenerate all-NULL rows whose hydration produces ambiguous default structs.
- **Column collisions:** no element or component-leaf column may collide with any `.Key(...)`
  column or with the tenant column (`TORP0195` / `TORP0199`, ordinal comparison; case-only
  differences remain `TORP0026`).

**Disallowed leaves inside element components (`TORP0196`):**

- **`AsJsonb` leaves and scalar `AsJsonb` elements:** refused. `JsonbColumnMapping` already forbids
  `AsJsonb` on component leaves (`TORP0120`, ADR-0027 Decision 3); storing JSONB blobs as child
  table rows also defeats the reason to choose a normalized child table over an `AsJsonb`
  `IList<T>` column on the owner.
- **`ManyToOne` / `.KeyOnly()` reference leaves:** refused in v1. `ComponentMapping<T>` only
  exposes `Field` and `Property` (`ComponentMapping.cs:L16-L23`). Storing a plain FK value such as
  `Guid TagId` works today without changing `ComponentMapping<T>` or `FlushRanks`.
- **Nested collections (`OneToMany` or `Bag`), `Id`, `Version`, and `DeclaredOn`:** refused.

### 2. Element equality, collection representation, and dirty checking

**Element type requirements (`TORP0194`):**

- Scalar/converted elements must be a provider value type, an enum, `string`, or a type
  implementing `IEquatable<TElement>`. Mutable reference types, `object`, `byte[]` (reference
  equality in `EqualityComparer<byte[]>.Default`), and non-`IEquatable<T>` structs are refused.
- Component elements must be `readonly struct` types implementing `IEquatable<TElement>` (matching
  `ComponentAsId`, ADR-0026 Decision 1). Requiring `readonly struct` prevents silent in-place
  mutation bugs where mutating an element copy inside a list or holding a mutable reference escapes
  dirty tracking.
- **No reflection, no boxing:** equality uses `EqualityComparer<TElement>.Default` (zero-cost
  intrinsic dispatch for `IEquatable<T>` value types and enums on modern .NET).

**Dedicated `PersistentElementBag<TElement>` and `ElementCollectionLoader<TElement>`:**

Rather than loosening `where T : class` on `PersistentBag<T>` and `CollectionLoader<TChild>`
(which would ripple through `QueuedRowRegistry`, `IQueuedRowBag<T>`, `CollectionCascadePass`,
`EntityEviction`, and `CollectionBatchQuery`), introduce a lean sibling pair:

- `PersistentElementBag<TElement> : IList<TElement>, IPersistentCollection` — no
  `where TElement : class`, no `IQueuedRowBag<T>`, no `QueuedItems`, no `StandingOf`, no
  `_unwrittenCount`, and no `TElement[]` snapshot copy. Stores only `_owner`, `_loader`, `_items`
  (`IList<TElement>?`), `_hasStoredRows`, `_modified`, and `_detached`.
- `ElementCollectionLoader<TElement>` (abstract), with `SessionElementCollectionLoader<TElement>`
  and `StatelessElementCollectionLoader<TElement>`.
- **Zero `QueuedRowRegistry` registration:** element values are never tracked entities and cannot
  be individually evicted, so `QueuedRowRegistry` (`QueuedRowRegistry.cs:L13-L268`) is untouched.

**Bag semantics and mutation rules:**

- **Unordered, duplicates allowed:** matching NHibernate `<bag>`. Indexed lists (`ListIndex`) and
  maps/dictionaries are deferred (see *Not built*).
- **Dirty flag (`_modified`):** mutating an initialized bag (`Add`, `Insert`, `Remove`, `RemoveAt`,
  `Clear`, indexer setter) or replacing the field with another `IList<TElement>` sets
  `_modified = true`. Clean flushes check `!bag.Modified` in O(1) with zero snapshot scans or
  allocations, matching `PersistentBag<T>` and ADR-0024 (`H8`, where removing and re-adding a
  member still marks the bag modified and bumps the owner's version).
- **Empty baseline tracking:** `_hasStoredRows` is set to `rows.Count > 0` on load and
  `items.Count > 0` on flush acceptance (`false` for an unloaded bag or a newly added owner). That
  lets the flush skip `DELETE` when the database holds zero rows without issuing a probe `SELECT`
  and without allocating a `TElement[]` snapshot on every load (see Decision 3 and Open Question
  6).
- **`Add` on an uninitialized bag:** initializes (loads) the bag first before appending, matching
  NHibernate's documented behavior for non-inverse collections. This prevents an uninitialized
  `Add` from accidentally replacing unseen database rows on flush and keeps `_hasStoredRows`
  accurate. (Append-only queueing without a `SELECT` is deferred as an open question.)
- **Re-baseline on `SetReadOnly(owner, false)` promotion (ADR-0032, Decision 5):** sets
  `_modified = false` so edits performed while the owner was read-only are not flushed; if the
  collection is already loaded, `_hasStoredRows` stays intact from the load so a later writable
  change still deletes the rows the database actually holds.

### 3. Write strategy: whole-collection replacement vs keyed diff

**Decision: whole-collection replacement.** When a bag is dirty at flush:

1. **Delete existing rows** (skipped when the owner is newly inserted, `CascadeMode.Added`, or when
   `_hasStoredRows` is `false` on a loaded owner):
   ```sql
   DELETE FROM <child_table>
   WHERE <owner_fk_predicates> [AND <tenant_col> = $t]
   ```
2. **Insert current elements** (skipped when the current list has `Count == 0`):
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
  edge, and matches NHibernate's documented non-inverse `<bag>` recreate behavior.
- Under `WriteBatching.Atomic` (Npgsql default, ADR-0004), the `DELETE` and `N INSERT`s batch into
  the flush's `DbBatch` without extra network round trips.
- **Honest trade-off:** changing 1 element in a 50-element bag sends `1 DELETE + 50 INSERT`s and
  fires `DELETE`/`INSERT` row triggers for unchanged rows. If an application needs frequent
  single-element edits on large lists without child-row rewrite triggers, `AsJsonb` `IList<T>`
  (ADR-0027) or a child entity mapped with `OneToMany` (ADR-0019) is the better fit (see the
  guidance table below). A keyed multiset diff can be revisited in a follow-up ADR if benchmarks
  show demand.

### 4. Flush order, concurrency, and lifecycle

**Flush order (`FlushOrder.cs:L32-L40`, `WriteKind.cs:L7-L26`):**

Insert element-collection write steps between `Update` and `Delete` so every foreign key
constraint is satisfied on insert, update, and delete:

1. `WriteKind.VersionOnly` (index `0`, `StepAfterGuards = 1` unchanged) — owner guards for both
   entity collections and element collections (`OptimisticLock(true)` default, ADR-0024). Sent
   and verified alone before step 2 begins (`EndsGuardPhase`, `WriteExecution.cs:L126`).
2. `WriteKind.Insert` — entity inserts (ascending `FlushRank`).
3. `WriteKind.Update` — entity updates (ascending `FlushRank`; `VersionWrite.AlreadyWritten`
   when step 1 already bumped the owner).
4. `WriteKind.ElementDelete` — set-based `DELETE FROM <child_table> WHERE <owner_fk> ...` for
   loaded owners whose bag is dirty and has stored rows, **and** for removed owners
   (`Session.Delete(owner)`), **without loading the collection**. Forgotten owners (added then
   deleted before flush) emit nothing.
5. `WriteKind.ElementInsert` — element `INSERT`s for added/loaded owners whose bag is dirty and
   non-empty.
6. `WriteKind.Delete` — entity deletes (descending `FlushRank`).

**Affected-row checks (ADR-0019, Decision 6):**

- `ElementDelete` is set-based (`0..K` rows) and **must not** throw `StaleObjectStateException` on
  `0` affected rows. Owner concurrency is enforced by the owner's `VersionOnly` guard in step 1.
- `ElementInsert` expects `1` affected row per inserted element row.

**Optimistic concurrency (ADR-0024, ADR-0010, ADR-0016):**

- A dirty element bag on a loaded, versioned owner triggers `OwnerVersionChange.IsDue` exactly
  like a dirty `OneToMany` bag. `OwnerGuards` (`OwnerGuards.cs:L18-L91`) and
  `EntityTracker.MarkVersionDue` (`EntityTracker.cs:L1642-L1658`) need no structural change.
- For counter versions, step 1 increments and checks the version once per flush. For PostgreSQL
  `xmin`, step 1 runs `SET <first_key_col> = <first_key_col> ... RETURNING xmin`, taking
  `FOR NO KEY UPDATE` and preventing concurrent-edit deadlocks before any element `DELETE` or
  `INSERT` runs.
- `OptimisticLock(false)` opts a bag out of bumping the owner's version.

**Read-only and `Mutable(false)` owners (ADR-0032):**

- Modifying an element bag of a loaded read-only owner (`SetReadOnly(owner, true)`,
  `DefaultReadOnly`, `ICriteria.SetReadOnly(true)`, or `Mutable(false)`) throws at flush before
  any SQL runs, matching `CollectionCascadePass.ReadOnlyOwnerChanged`
  (`CollectionCascadePass.cs:L225-L237`).
- `Mutable(false)` owners **may** have element collections (inserted with the owner and read back
  later); only post-load mutations are refused. `TORP0200` warns (non-blocking, matching
  `TORP0136`'s tag) only if `.OptimisticLock(true)` is written explicitly on a `Mutable(false)`
  or unversioned owner where it can never fire.

**`Evict`, `Clear`, and `Contains` (ADR-0031):**

- `EntityEviction` (`EntityEviction.cs:L60-L117`) detaches each `PersistentElementBag<TElement>`
  belonging to the evicted or cleared owner (`_detached = true`).
- An initialized detached bag remains readable in memory as an ordinary list; an uninitialized
  detached bag throws `LazyInitializationException` on read or mutation.
- No recursive element eviction occurs (elements are values) and `QueuedRowRegistry` receives zero
  entries.
- An entity whose only collections are element collections still sets its tracker's collection
  flag (or a dedicated `_hasElementCollections` flag) so `Evict`, `Clear`, `FlushOrder`, and
  `CollectionCascadePass` visit it.

**Observability (ADR-0028):**

- Every element `SELECT`, `DELETE`, and `INSERT` runs through `SessionConnection`, so logging,
  tracing, metrics, and parameter masking apply with zero new observability seam.

### 5. Loading, `BatchSize`, fetch, and stateless sessions

Element collections emit generated `Association<TOwner>` descriptors (ADR-0017) so every existing
eager-load API accepts them uniformly:

- **`BatchSize(n)`** (`n > 1`): lazily reading an uninitialized element bag loads up to `n`
  tracked owners whose same element edge is uninitialized in one array/`unnest` query.
- **`ICriteria<TEntity>.Fetch(association)`**
  (`src/Torpor/Sessions/Queries/Criteria/ICriteria.cs:L47`), **`ISession.Get` / `GetAsync(id,
  association)`** (`src/Torpor/Sessions/Session.cs:L257,L297`), and **`ISession.Initialize` /
  `InitializeAsync`** (`Session.cs:L616-L690`).
- **`IStatelessSession.Query().Fetch(association)`** (ADR-0033 `#140`,
  `src/Torpor/Sessions/Stateless/StatelessCriteria.cs:L43-L48`): unfetched element bags carry
  `StatelessElementCollectionLoader<TElement>` (`readOnly: true`, throws
  `LazyInitializationException` on read or mutation). Fetched element bags initialize read-only
  and throw `NotSupportedException` on mutation, matching `StatelessCollectionLoader<TChild>`
  (`StatelessCollectionLoader.cs:L21-L103`). Stateless writes ignore element collections, matching
  ADR-0033's rule that stateless sessions ignore collections.

**Required composite-key fix for batched/fetched loads:**

At `72d3fbb`, `EntityStatementSyntax.SelectByKeys(IReadOnlyList<ColumnDefinition>?)`
(`EntityStatementSyntax.cs:L128-L144`) passes `KeyValueTypes(_shape, definitions)`
(`EntityStatementSyntax.cs:L546-L570`) to `KeyPredicate.In` (`KeyPredicate.cs:L36-L61`), but
`SelectByColumnsIn(KeyColumns)` (`EntityStatementSyntax.cs:L112-L117`) and
`EntityStatements.RenderCollections` (`EntityStatements.cs:L229-L246`) do not pass `valueTypes`,
and `CollectionBatchQuery.PrepareBatch` (`CollectionBatchQuery.cs:L262`) constructs `KeyCollector`
without `allowDatabaseTypes`.

Slice 4 MUST propagate the owner's `KeyValueTypes` into element collection `SelectByColumnsIn`
calls and pass `allowDatabaseTypes: ownerHasDatabaseTypedKeys` to `KeyCollector` so composite
owner keys containing database-typed leaves (such as native PostgreSQL enums) stitch and cast
correctly in `BatchSize`, `ICriteria.Fetch`, `Get(id, association)`, `Initialize`, and
`IStatelessSession.Query().Fetch`.

### 6. Multi-tenancy, schema validation, and Native AOT

**Multi-tenancy (ADR-0013 and ADR-0026):**

- **`TenantIsolation.Column` (owner has `TenantId(...)`):** the element child table carries a
  tenant column (defaulting to the owner's tenant column name; overridable with
  `.TenantColumn(...)`). Every `SELECT`, `DELETE`, and `INSERT` includes it automatically, bound
  from `Session.TenantIdentifier`.
- **Composite key `tenant_id` (ADR-0026, RLS or plain column):** `.Key("tenant_id", "order_id")`
  already includes `tenant_id` in every `SELECT`, `DELETE`, and `INSERT`.
- **Both `TenantId(...)` and `ComponentAsId` containing `tenant_id`:** the shared column is
  written once in `INSERT` and filtered once in `WHERE`, matching ADR-0026 Decision 3/4.
- **`TenantIsolation.Database`:** routes automatically through `SessionConnection` with zero SQL
  changes.

**Schema validation (ADR-0029):**

- `CompiledCatalog.ExpectedTables()` (`CompiledCatalog.cs:L118-L205`) emits an `ExpectedTable`
  (`ExpectedTable.cs:L11-L39`) for each element collection's child table containing:
  - each owner FK column (`key.For(column, isNullable: false)`, `ComparesNullability: true`);
  - the tenant column, if `TenantIsolation.Column` adds one not already in `ForeignKey`
    (`isNullable: false`, `ComparesNullability: true`);
  - the element column (or component leaf columns) with its `ColumnDefinition` (provider type,
    database type for native enums, and leaf nullability).
- `CompiledCatalog.NamedSchemas()` (`CompiledCatalog.cs:L86-L112`) includes each element table's
  explicit schema, and `EnumColumns` includes enum element/leaf definitions so ADR-0021 DDL and
  validation cover child tables automatically.

**Native AOT (zero reflection):**

- The source generator emits an `ElementCollectionEdge<TOwner, TElement>` (or typed descriptor
  plus static read/bind delegates) directly on the owner's generated persistence:
  - typed element reader `(DbDataReader, int[] ordinals) -> TElement`,
  - typed element binder `(in TElement, ParameterSink) -> void`,
  - static `ElementTable` metadata (`TableName`, `ForeignKey`, tenant column, element columns,
    `ColumnDefinition[]`),
  - field accessor returning `ref IList<TElement>`.
- Zero reflection, zero `MakeGenericType`, zero runtime expression trees, and zero boxing for
  value-type elements.

## Guidance: Element collection child table vs `AsJsonb` `IList<T>` (ADR-0027)

| Criterion | Element collection (`Bag<T>`) | `AsJsonb` `IList<T>` column (ADR-0027) |
|---|---|---|
| SQL joins, `WHERE`, `GROUP BY`, indexes | Native relational rows; standard B-tree/GIN indexes | Requires JSON operators (deferred `#106`) |
| Foreign keys, `CHECK`, native enums | Full database constraints on child columns | None inside the JSON payload |
| Read cost with owner | Separate query (or `BatchSize` / `Fetch`) | Loaded inline with owner row (1 query) |
| Write cost (edit 1 of 50 elements) | `1 DELETE + 50 INSERT`s (batched in `DbBatch`) | `1 UPDATE` rewriting the single `jsonb` column |
| Row triggers on unchanged elements | Fires `DELETE` + `INSERT` for all rows | Fires `UPDATE` on owner row only |
| Element order | Unordered bag (indexed list deferred) | Preserves JSON array order |
| Duplicates | Allowed | Allowed |
| Schema evolution & migrations | Explicit child columns validated by ADR-0029 | Flexible document schema via STJ metadata |
| AOT metadata required | None beyond mapping (reuses `ColumnMapping`) | Requires `JsonSerializerContext` metadata |
| Mutable element protection | Enforced (`readonly struct` / `IEquatable<T>`) | Handled by UTF-8 snapshot comparison |
| Best fit | Tags, roles, codes, allocations queried or constrained in SQL | Self-contained document lists read/written as a unit |

## NHibernate comparison and deviations

| Aspect | NHibernate (5.7.1, documented) | Torpor (this ADR) | Reason |
|---|---|---|---|
| Entry method | `Bag(x => x.Tags, m => ..., r => ...)` | `Bag<TElement>(field)...Element(...)` / `.Component(...)` | Flattened style matching ADR-0009 `OneToMany` |
| Table / FK config | `m.Table(...)`, `m.Key(k => k.Column(...))` | `.Table(...)`, `.Schema(...)`, `.Key(params string[])` | Same NH names; supports composite keys (ADR-0026) |
| Element nullability | `<element not-null="true"/>` | Element always `NOT NULL` (`TORP0193`) | Unkeyed bags have no surrogate row identity |
| Element column default | Defaults to `elt` / `element` | Explicit `.Column("...")` required (`TORP0198`) | Matches ADR-0019 requiring explicit `.Key(...)` |
| Component elements | Class or struct, mutable allowed | `readonly struct` + `IEquatable<T>` (`TORP0194`) | Prevents silent in-place mutation bugs; reuses ADR-0002 |
| All-null component row | Allowed (skips or nulls row) | At least one non-nullable leaf (`TORP0195`) | Avoids phantom all-NULL rows in value structs |
| Write strategy | Non-inverse `<bag>`: `DELETE` + `INSERT` | Whole-collection `DELETE` + `INSERT`; skip `DELETE` on new owner or empty baseline | Same NH strategy, fewer wasted `DELETE`s |
| Owner version bump | Counter versions only; owner `UPDATE` after child writes | Counter **and** `xmin`; leading guard phase (ADR-0024) | Deadlock prevention and parity with ADR-0024 |
| Delete owner | Loads elements unless `on-delete="cascade"` | Set-based `DELETE` by FK without loading | Eliminates wasted `SELECT` on delete |
| `Add` on unloaded bag | Loads for non-inverse collections | Loads first before appending | Matches non-inverse semantics; accurate `_hasStoredRows` |
| Multi-tenancy | Manual filter / `where` clause | Automatic `TenantIsolation.Column` on child table | Parity with ADR-0013 |
| Schema validation | `SchemaValidator` includes element tables | `CompiledCatalog.ExpectedTables()` with `ComparesNullability: true` | Catches nullable FK mistakes early (ADR-0029) |
| Indexed lists / maps | `<list>`, `<map>`, `<set>` supported | Deferred (`Not built`) | Keep v1 scope minimal |

## Diagnostics (`TORP0190` to `TORP0209`)

Confirmed unused across `src/`, `tests/`, and `docs/` at `72d3fbb`. Existing diagnostics `TORP0026`
(case-only duplicate), `TORP0044` (multiple `Schema`), `TORP0101` (non-constant `OptimisticLock`),
`TORP0112` (key column count mismatch), and `TORP0113` (invalid column list) are reused as-is.

| Code | Severity | Trigger |
|---|---|---|
| `TORP0190` | Error | `Bag<TElement>` field is not declared `IList<TElement>` or is inaccessible |
| `TORP0191` | Error | Missing, empty, non-constant, or repeated `.Table(...)` on `Bag<TElement>` |
| `TORP0192` | Error | Child table collides with a mapped entity table or another element collection |
| `TORP0193` | Error | Nullable element type (e.g. `string?`, `int?`); bag elements must be non-nullable |
| `TORP0194` | Error | Invalid element type (mutable class, `byte[]`, `object`, non-`readonly` struct, or missing `IEquatable<T>`) |
| `TORP0195` | Error | Invalid component element (all leaves nullable, unmapped field, duplicate column, or key/tenant collision) |
| `TORP0196` | Error | Unsupported leaf/modifier (`AsJsonb`, `DeclaredOn`, `ManyToOne`/`.KeyOnly()`, `Id`, `Version`, nested collection) |
| `TORP0197` | Error | Missing both `.Element(...)` and `.Component(...)`, or calling both on one `Bag` |
| `TORP0198` | Error | Missing/invalid element `.Column(...)`, or repeated/conflicting storage (`ConvertedBy` + enum storage) |
| `TORP0199` | Error | Invalid `.TenantColumn(...)` (non-constant, empty, collides with key/element, or owner is not tenant-scoped) |
| `TORP0200` | Warning | Explicit `.OptimisticLock(true)` on a `Mutable(false)` or unversioned owner (non-blocking, like `TORP0136`) |
| `TORP0201` | Error | Missing or invalid `.Key(...)` on `Bag<TElement>` |
| `TORP0202` | Error | Unreadable `.Element(...)` / `.Component(...)` lambda or non-constant modifier argument |
| `TORP0203`–`TORP0209` | Reserved | Held for future element-collection shapes (indexed lists, maps, sets, keyed diff) |

## Implementation slices

1. **Slice 1 — DSL, generator, diagnostics, and schema validation.**
   Add `Bag<TElement>`, `BagMapping<TElement>`, generator reader/validation (`TORP0190`–`TORP0202`),
   typed element reader/binder emission, `CompiledCatalog.ExpectedTables()` / `NamedSchemas()` /
   `EnumColumns` support. *Gate:* generator unit tests for every diagnostic and valid shape,
   `ValidateSchemaAsync` PostgreSQL tests (including missing table, nullable FK, native enum).
2. **Slice 2 — Runtime bag, lazy load, and whole-collection writes.**
   Add `PersistentElementBag<TElement>`, `ElementCollectionLoader<TElement>`,
   `SessionElementCollectionLoader<TElement>`, `WriteKind.ElementDelete` / `ElementInsert`,
   `FlushOrder` integration, set-based delete without loading on owner removal, empty-baseline and
   new-owner `DELETE` skip, and NHibernate reference tests in `tests/Torpor.Reference.NHibernate`.
   *Gate:* PostgreSQL integration tests covering scalar, converted, `AsString`, `AsNativeEnum`,
   component elements with nullable leaves, duplicates, `Clear`, and FK enforcement on owner delete.
3. **Slice 3 — Concurrency, lifecycle, and multi-tenancy.**
   Wire ADR-0024 owner guard triggering (counter + `xmin` + `OptimisticLock(false)`), ADR-0032
   read-only refusal & `Rebaseline`, ADR-0031 `Evict`/`Clear` detachment (verify zero
   `QueuedRowRegistry` registration), ADR-0013 `TenantIsolation.Column` & `Database`, and ADR-0026
   composite owner keys with shared `tenant_id`. *Gate:* two-connection concurrency test, eviction
   registry-count assertion, and tenant isolation tests (column + database routing).
4. **Slice 4 — Batching, fetch, stateless read-only fetch, and composite enum key casts.**
   Propagate owner `KeyValueTypes` into `EntityStatementSyntax.SelectByColumnsIn` and
   `allowDatabaseTypes` into `KeyCollector` inside `CollectionBatchQuery`; add
   `StatelessElementCollectionLoader<TElement>` and descriptor wiring for `BatchSize(n)`,
   `ICriteria.Fetch`, `Get`/`GetAsync(id, association)`, `Initialize`/`InitializeAsync`, and
   `IStatelessSession.Query().Fetch`. *Gate:* statement-count tests (no N+1), composite native-enum
   owner fetch tests, and stateless read-only refusal tests.
5. **Slice 5 — Native AOT, benchmarks, and docs.**
   Add Native AOT publish smoke test covering scalar + component + enum element collections,
   BenchmarkDotNet runs for clean-flush overhead (0 B extra on unmodified owners) and replacement vs
   `AsJsonb` `IList<T>`, and update `docs/specification.md`, `docs/guide/`, and diagnostics docs.
   *Gate:* zero trim/AOT warnings, clean-flush pin green, benchmark note committed.

## Consequences and Not built

**Consequences:**

- **Positive:** scalar and value-object lists gain real relational tables, FKs, `CHECK` constraints,
  native enums, schema validation, multi-tenancy, batch/fetch loading, and ADR-0024 concurrency
  without inventing fake entity primary keys or polluting the identity map. `PersistentBag<T>` and
  `QueuedRowRegistry` stay lean and untouched.
- **Negative:** a second persistent bag hierarchy (`PersistentElementBag<TElement>`) adds parallel
  loader/fetch plumbing. Whole-collection replacement rewrites unchanged sibling rows on every dirty
  flush and fires row triggers for all rows. `Add` on an unloaded element bag incurs a `SELECT`.

**Not built:**

- **Indexed lists** (`ListIndex` / NHibernate `<list>`) and order-preserving child-table columns.
- **Maps / dictionaries** (NHibernate `<map>`) and unique sets (`<set>`).
- **Nested element collections** (a `Bag` inside a `Component` element).
- **`OneToMany` or `ManyToOne` / `.KeyOnly()` references** inside element components.
- **`AsJsonb` elements or leaves** inside element components (use ADR-0027 directly on the owner).
- **Keyed incremental / multiset diff** and multi-row `INSERT` / `unnest` write optimization.
- **Criteria filtering / joins directly on element tables** (use native SQL or follow-up `#106`).
- **Stateless writes of element collections** (consistent with ADR-0033).

## Open questions for the owner

1. **DSL entry method name:** `Bag<TElement>(string field)` (**recommended** — matches NHibernate
   mapping-by-code and avoids collision with `OneToMany<TChild>`) vs
   `ElementCollection<TElement>(string field)` (JPA/EF terminology).
2. **Element column name:** require explicit `.Column("...")` inside `.Element(...)`
   (**recommended** — matches `.Key(...)` in ADR-0019) vs defaulting to `"element"`.
3. **Element type constraints:** require `readonly struct` + `IEquatable<T>` for components and
   `IEquatable<T>` (or provider/enum type) for scalars/converters (**recommended** — prevents silent
   in-place mutation and reference-equality bugs) vs allowing mutable classes or arbitrary structs.
4. **Component leaf nullability:** require at least one non-nullable leaf (**recommended** — avoids
   phantom all-NULL rows) vs allowing all leaves to be nullable.
5. **`Add` on an uninitialized element bag:** initialize (load) first (**recommended** — matches
   non-inverse NHibernate bags and keeps `_hasStoredRows` exact) vs queueing append-only `INSERT`s
   without a `SELECT`.
6. **Dirty checking after remove-then-re-add:** flag-based `_modified` (**recommended** — O(1)
   clean flush, matches `PersistentBag<T>` and ADR-0024 `H8`) vs keeping a `TElement[]` snapshot
   for multiset equality diffing.
7. **Write strategy in v1:** whole-collection `DELETE` + `INSERT`, skipping `DELETE` on new owners
   and empty baselines (**recommended**) vs keyed multiset diff.
8. **Default tenant column name under `TenantIsolation.Column`:** inherit the owner's tenant
   column name, overridable via `.TenantColumn(...)` (**recommended**) vs requiring
   `.TenantColumn(...)` explicitly.
9. **`AsJsonb` and `.KeyOnly()` reference leaves inside element components:** refuse both in v1
   (**recommended**, `TORP0196` / `TORP0120`) vs allowing `.KeyOnly()` reference leaves.
10. **Schema validation `ComparesNullability` on element FK columns:** `true` (**recommended** —
    element FKs are strictly `NOT NULL`) vs `false` (matching `OneToMany` in
    `CompiledCatalog.cs:L196`).
11. **`TORP0200` warning scope:** warn only when `.OptimisticLock(true)` is written explicitly on
    a `Mutable(false)` or unversioned owner (**recommended** — immutable aggregates may still own
    read-only element collections) vs warning on every `Bag` declared on a `Mutable(false)` owner.
12. **Default schema when `.Schema(...)` is omitted:** unqualified table name resolved via search
    path, matching `ClassMapping` (**recommended**) vs inheriting the owner's `.Schema(...)`.
13. **Criteria querying inside element tables:** deferred to `Not built` (**recommended**) vs
    adding element join/exists criteria predicates in this ADR.
