# ADR-0035: Many-to-many collections through a join table

- **Status:** Accepted (2026-12-21; owner approved recommended defaults)
- **Date:** 2026-12-21
- **Issue:** #94 (milestone `Mapping breadth`)
- **Amends** [ADR-0032](0032-read-only-entities.md) (Decision 5: a promotion is refused while an owning many-to-many holds a list whose join rows the session does not know; see Decision 2; confirmed by the owner on 2026-12-23).
- **Diagnostics:** TORP0170 to TORP0189 (reserved; none allocated in `72d3fbb`, highest allocated
  is TORP0136, highest reserved is TORP0144 by ADR-0033)
- **Builds on:**
  [ADR-0002](0002-mapping-dsl.md) (mapping DSL and static extraction),
  [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (dialects, binding, runtime contract),
  [ADR-0006](0006-query-runtime-contract.md) (neutral SQL AST, staging, statement guard),
  [ADR-0007](0007-session-delete.md) (session delete and flush write ordering),
  [ADR-0008](0008-many-to-one.md) (many-to-one edges, `EntityAssociations`, `FlushRanks`),
  [ADR-0009](0009-one-to-many.md) (one-to-many collections, `PersistentBag`, cascade pass),
  [ADR-0010](0010-optimistic-concurrency.md) (optimistic concurrency by version column),
  [ADR-0013](0013-multi-tenancy.md) (column and database/schema multi-tenancy),
  [ADR-0016](0016-database-generated-version.md) (database-generated `xmin` version),
  [ADR-0017](0017-fetch-strategies.md) (batched lazy loading and query-level `Fetch`),
  [ADR-0019](0019-unidirectional-one-to-many.md) (key-owning collections and checked writes),
  [ADR-0021](0021-enum-mappings.md) (integer, text, and native PostgreSQL enum mappings),
  [ADR-0022](0022-explicit-reference-state.md) (explicit reference state and key-only members),
  [ADR-0024](0024-owner-version-on-collection-change.md) (owner version guard phase),
  [ADR-0026](0026-composite-keys.md) (composite primary keys, shared columns, `#96` references),
  [ADR-0028](0028-statement-observability.md) (statement logging, tracing, and metrics),
  [ADR-0029](0029-schema-validation.md) (schema validation against compiled catalog),
  [ADR-0031](0031-evict-clear-contains.md) (`Evict`, `Clear`, `Contains`, `QueuedRowRegistry`),
  [ADR-0032](0032-read-only-entities.md) (read-only queries, read-only and immutable entities),
  [ADR-0033](0033-stateless-session.md) (stateless sessions and read-only collection `Fetch`).
- **Evidence:** code at `72d3fbb` (`docs/94-many-to-many-adr` base):
  - `src/Torpor/Sessions/Associations/CollectionEdges.cs:L19-L340`,
    `OneToManyEdge.cs:L1-L67`, `EntityAssociations.cs:L1-L91` (`L78`),
    `OneToManyAssociation.cs:L1-L71`, `IAssociationVisitor.cs:L4-L12`;
  - `src/Torpor/Sessions/Collections/PersistentBag.cs:L22-L1220` (`Add` `L138-L160`,
    `Accepted` `L286-L331`, `KeepUntrackedQueued` `L320`/`L337-L348`, `Rebaseline` `L350-L397`
    (method `L363-L397`), `RemoveEvictedWithRow` `L415-L443`, `Fill` `L635-L637`,
    `Rebound` `L671-L716`, `AdoptAdded` `L784-L813` with `_snapshot = null` at `L800`,
    `AdoptUnseen` `L827`), `QueuedRowRegistry.cs:L13-L268`,
    `CollectionCascadePass.cs:L24-L937` (`EnsureNonPersistingMembership` call `L192`/method
    `L238-L273`, `ReadOnlyOwnerChanged` `L225-L237`, `CascadeMembership` `L303-L349`,
    `RecordOwnerWhenVersionDue` `L382-L393`, `Persist` `L470-L515`, `RemoveMembers` `L552-L570`),
    `CollectionLoader.cs:L16-L147` (`L66`), `OwnerVersionChange.cs:L13-L36`;
  - `src/Torpor/Sessions/Queries/CollectionBatchQuery.cs:L42-L408` (`L262`),
    `GroupedEntityList.cs:L16-L75` (`L66`), `CollectionChildrenReader.cs:L1-L351` (`L260`, `L289`),
    `EntityRows.cs:L1-L100`;
  - `src/Torpor/Sessions/EntityStatements.cs:L27-L293` (`RenderCollections` `L226-L242`),
    `src/Torpor/Sql/Syntax/EntityStatementSyntax.cs:L1-L571` (`KeyValueTypes` `L546-L571`),
    `src/Torpor/Sql/Dialects/PostgreSqlDialect.cs:L325-L360` and `L580-L750`
    (`WriteCastUnnest` `L699-L725`), `src/Torpor/Sql/Syntax/ISqlDialect.cs`;
  - `src/Torpor/Sessions/Tracking/FlushRanks.cs:L17-L154`,
    `FlushOrder.cs:L1-L122` (`Kinds` `L34-L40`), `PendingWriteCursor.cs:L23-L119` (`L105`),
    `OwnerGuards.cs:L18-L91` (`MarkDue` `L42-L48`), `EntityWriter.cs:L23-L194` (`ReturnsVersion`
    `L74-L75`, `FoundNoRow` `L165-L180`), `EntityTracker.cs` (`RefreshTracked`/`TrackLoaded`/
    `Tracked` `L1421-L1491`, `MarkVersionDue` `L1642-L1658`, `PrepareInsert` `L1762-L1801`,
    `AcceptWrites` `L1812-L1860`, `MayNeed` `L2009-L2016`, `NeedsWrite` `L2123-L2148`);
  - `src/Torpor/Sessions/Writes/FlushProfile.cs:L22-L27`, `WriteExecution.cs:L1-L240` (`L126`),
    `WriteKind.cs:L7-L26`, `WriteKindExtensions.cs:L9`, `WriteSource.cs:L14-L67`,
    `BatchWriteChecks.cs:L42-L55` (`L44`), `src/Torpor/Sessions/Session.cs:L1193-L1194`,
    `src/Torpor/Sessions/StaleObjectStateException.cs:L23-L28`,
    `src/Torpor/Sessions/Stateless/StatelessWriteSender.cs:L299-L305` (`L303`);
  - `src/Torpor/Sessions/CompiledCatalog.cs:L24-L523` (`NamedSchemas` `L86-L113`,
    `ExpectedTables` `L118-L205`, `VerifyAssociationOwnership` `L432-L474`,
    `VerifyReferenceIdentifier` `L480`, `VerifyGlobalTarget` `L507-L520`);
  - `src/Torpor/Sessions/Loading/StatelessCollectionLoader.cs:L21-L103` (`L24-L28`, `L80`),
    `CollectionFetchOfT.cs:L12-L140`, `KeyCollector.cs:L19-L228` (`L28-L49`),
    `CompositeKeyBatch.cs:L1-L161`, `KeyBatchOfT.cs:L1-L96`;
  - `src/Torpor/Sessions/Stateless/StatelessCollectionSource.cs:L1-L73` (`L26-L72`),
    `UntrackedOrderedRows.cs:L8-L21`, `UntrackedEntitiesOfEntity.cs:L37-L38`;
  - `src/Torpor/Sql/Schema/SchemaComparer.cs:L14-L348`,
    `PostgreSqlSchemaReader.cs:L93-L98`, `ExpectedTable.cs:L11-L39`,
    `SchemaMismatchKind.cs:L4-L35`;
  - `src/Torpor/Mapping/ClassMapping.cs:L1-L204` (`OneToMany` `L195-L196`),
    `OneToManyMapping.cs:L1-L73`, `Cascade.cs:L11-L36`;
  - `src/Torpor.Generators/Mapping/Reading/MappingDiagnostics.cs:L620-L711`,
    `docs/guide/diagnostics-reference.md:L424-L428` (`TORP0043`).
- **NHibernate facts:** NHibernate 5.7.1 mapping-by-code behaviors cited below are **pinned** by
  executable PostgreSQL probes in `tests/Torpor.Reference.NHibernate/ManyToMany/`
  (`ManyToManyReference.cs` and `CourseTagMapping.cs`) unless marked otherwise.

## Context

Torpor supports `ManyToOne` (ADR-0008, ADR-0022), bidirectional inverse `OneToMany` (ADR-0009),
and unidirectional key-owning `OneToMany` (ADR-0019), including composite keys (ADR-0026). It has
no collection association backed by a separate join table (`course_tags`, `user_roles`,
`article_labels`). Today, domains must model even a payload-free link table as a full entity with
`ComponentAsId` and two `ManyToOne` references.

Twelve runtime pieces in `72d3fbb` assume a foreign key resides on the child entity's own table:

1. **`CollectionEdges` (`src/Torpor/Sessions/Associations/CollectionEdges.cs:L19-L340`)**
   resolves only `OneToManyEdge`s: an inverse edge requires a child `ManyToOne` referencing the
   owner, and a key-owning edge attaches an unmapped column to the child shape (at most one owner
   per child type, `TORP0063`). There is no join-table edge and no matching validation for
   opposite collection sides.
2. **`PersistentBag` (`src/Torpor/Sessions/Collections/PersistentBag.cs:L22-L1220`)** keeps an
   instance-reference snapshot (`T[]? _snapshot`) only when `KeepsSnapshot` is true — which
   `CollectionLoader.cs:L66` restricts to `Cascade.DeleteOrphans`. It has no typed key snapshot
   for diffing join-table pairs without retaining removed target instances.
3. **`QueuedRowRegistry` (`src/Torpor/Sessions/Collections/QueuedRowRegistry.cs:L13-L268`)**
   tracks unloaded bags holding queued members with database rows (`TrackQueuedWithRow`,
   `PersistentBag.cs:L158`, `L376`). It does not index queued `New` targets (`PersistentBag.cs:
   L151-L159`). On `Evict(member)` or flush delete (`EntityTracker.cs:L1852`),
   `RemoveEvictedWithRow` (`PersistentBag.cs:L415-L443`) drops the member and can reset
   `_modified` to `false`. On an owning many-to-many bag, dropping an evicted `Loaded` target
   would silently discard the owner's pending join-table `INSERT`.
4. **`CollectionCascadePass` (`src/Torpor/Sessions/Collections/CollectionCascadePass.cs:L24-L937`)**
   handles `CascadeMembership` (`L303-L349`), `RecordOwnerWhenVersionDue` (`L382-L393`),
   `ReadOnlyOwnerChanged` (`L225-L237`), `Persist` (`L470-L515`), and `RemoveMembers`
   (`L552-L570`). `RemoveMembers` returns early when `!removesMembers && !loader.KeepsSnapshot`
   (both `false` for many-to-many), and the pass emits no join-table writes.
5. **`CollectionBatchQuery` (`src/Torpor/Sessions/Queries/CollectionBatchQuery.cs:L42-L408`)**
   prepares single-owner and array-keyed collection selects. At `L262`, `PrepareBatch` creates
   `new KeyCollector(binder, request.ForeignKey.Count)` without `allowDatabaseTypes: true`, so
   composite keys with native-enum leaves (ADR-0021, ADR-0026) cannot bind cast `unnest` arrays
   through collection batching yet.
6. **`GroupedEntityList` (`src/Torpor/Sessions/Queries/GroupedEntityList.cs:L16-L75`)** calls
   `_keys.ReadKeysFrom(reader, _foreignKey)` (`L66`), which uses `reader.GetOrdinal(name)`
   case-insensitively (`CompositeKeyBatch.cs:L77-L83`, `KeyBatchOfT.cs:L92`). In a joined query,
   an unaliased join owner key collides with any target column of the same name (such as `id` or
   `tenant_id`), causing `GetOrdinal` to read the target column instead of the join key.
7. **`EntityStatements` (`src/Torpor/Sessions/EntityStatements.cs:L27-L293`)** renders
   `CollectionSelects` and `CollectionArraySelects` in `RenderCollections` (`L226-L242`) by
   calling `SelectByColumns` / `SelectByColumnsIn` without `columnDefinitions`, unlike
   `SelectByKeys(_columnDefinitions)` (`EntityStatementSyntax.cs:L126-L143`). `Torpor.Sql.Syntax`
   has no `JOIN`, table alias, or column alias AST nodes, and there are no join `INSERT`,
   `DELETE`, or bulk owner `DELETE` statements.
8. **`FlushRanks` (`src/Torpor/Sessions/Tracking/FlushRanks.cs:L17-L154`)** ranks types from
   `ManyToOne` and key-owning `OneToMany` edges only. Cycles fail with `TORP0031`. Because join
   rows sit in dedicated flush phases outside entity rank order, many-to-many edges do **not**
   add rank edges — cycles and self-references are naturally acyclic.
9. **`OwnerGuards` (`src/Torpor/Sessions/Tracking/OwnerGuards.cs:L18-L91`)** and
   `WriteExecution.EndsGuardPhase` (`src/Torpor/Sessions/Writes/WriteExecution.cs:L126`) run
   `WriteKind.VersionOnly` guards first and alone before all other writes. Owning-side
   many-to-many changes reuse this guard mechanism; `.Inverse(...)` sides never mark a guard.
10. **`CompiledCatalog` (`src/Torpor/Sessions/CompiledCatalog.cs:L24-L523`)** builds
    `NamedSchemas()` (`L86-L113`), `ExpectedTables()` (`L118-L205`), and
    `VerifyAssociationOwnership()` (`L432-L474`) for entity tables and key-owning child columns
    only. `SchemaComparer` (`src/Torpor/Sql/Schema/SchemaComparer.cs:L14-L348`) and
    `PostgreSqlSchemaReader` (`L93-L98`) read only tables, columns, native enums, and
    `contype = 'c'` check constraints; they do not validate primary keys, unique constraints, or
    foreign keys today.
11. **`EntityTracker` (`src/Torpor/Sessions/Tracking/EntityTracker.cs`)** marks version guards
    (`MarkVersionDue`, `L1642-L1658`), binds entity writes (`PrepareInsert`, `L1762-L1801`),
    checks `MayNeed` (`L2009-L2016`), handles `AcceptWrites` (`L1812-L1860`), and governs
    identity-map reuse and ADR-0032 promotion (`RefreshTracked` / `TrackLoaded` / `Tracked`,
    `L1421-L1491`).
12. **`StatelessCollectionLoader`
    (`src/Torpor/Sessions/Loading/StatelessCollectionLoader.cs:L21-L103`)** serves read-only
    stateless `Query().Fetch` (ADR-0033 `#140`) over `OneToManyEdge` using a compact 3-field
    layout (`_associations`, `_support`, `_index`, kept under 64 bytes per `L24-L28`). It passes
    `ReadMode.NoPromotion` (`L80`), which `StatelessCollectionSource` (`L26-L72`) ignores because
    stateless reads never track entities.

`FlushOrder` (`src/Torpor/Sessions/Tracking/FlushOrder.cs:L34-L40`) currently walks
`[VersionOnly, Insert, Update, Delete]`, `PendingWrite` holds `(Source, Index, Kind, Changes)`,
`PendingWriteCursor.Next()` advances `_nextEntry = write.Index + 1` over `FlushOrder._trackers`,
`WriteKindExtensions.ChecksRows` (`WriteKindExtensions.cs:L9`) is `kind != WriteKind.Insert`, and
`EntityWriter.ReturnsVersion` (`EntityWriter.cs:L74-L75`) is
`IsVersionGenerated && kind != WriteKind.Delete`.

## Decision 1: Mapping DSL on `ClassMapping<T>`

### NHibernate names first, Torpor symmetry second

In NHibernate mapping-by-code, an illustrative many-to-many bag reads (`CourseTagMapping.cs`
omits `Schema`/`BatchSize` and splits `Inverse(false)` + `Cascade`/`OptimisticLock` on
`CourseMap` from `Inverse(true)` on `TagMap`):

```csharp
Bag(x => x.Tags, c =>
{
    c.Schema("catalog");
    c.Table("course_tags");
    c.Key(k => k.Column("course_id"));
    c.Inverse(true);
    c.BatchSize(32);
    c.Cascade(Cascade.Persist);
    c.OptimisticLock(true);
}, r => r.ManyToMany(m => m.Column("tag_id")));
```

Fluent NHibernate spells the entry point `HasManyToMany` (and `HasMany` for one-to-many). On
Torpor's `ClassMapping<T>` (`src/Torpor/Mapping/ClassMapping.cs:L195-L196`), the existing
collection method is `OneToMany<TChild>(string field)`. ADR-0009 Decision 1 chose the relation
name over `Bag` so `Bag` remains reserved — both for `Bag<TElement>` element collections
(ADR-0036) and for any future `Set`/`List` collection-kind split.

Following that convention, this ADR specifies **`ManyToMany<TTarget>(string field)`** returning
`ManyToManyMapping<TTarget>` (owner approved Question 1 default):

```csharp
public sealed class CourseMapping : ClassMapping<Course>
{
    public CourseMapping()
    {
        Table("courses");
        Id<CourseId>("_id");
        ManyToMany<Tag>("_tags")
            .Table("course_tags")
            .Key("course_id")
            .ManyToMany("tag_id")
            .Cascade(Cascade.Persist)
            .BatchSize(32);
    }
}

public sealed class TagMapping : ClassMapping<Tag>
{
    public TagMapping()
    {
        Table("tags");
        Id<TagId>("_id");
        ManyToMany<Course>("_courses")
            .Inverse("_tags");
    }
}
```

### Modifiers on `ManyToManyMapping<TTarget>`

- **`.Schema(string name)`** — optional schema for the join table (compile-time constant,
  non-empty, quoted separately like `ClassMapping.Schema`). Without it, the join table is
  unqualified and resolved via `search_path`.
- **`.Table(string name)`** — required on the owning side; single unparsed identifier, like
  `ClassMapping.Table` (TORP0171). Forbidden on `.Inverse(...)` (derived from the owning side so
  the two sides cannot disagree).
- **`.Key(params string[] columns)`** — owner foreign-key column(s) in the owner's key-leaf
  order (ADR-0026). Required on the owning side (TORP0172); forbidden on `.Inverse(...)`. Count
  must equal the owner's key-leaf count (TORP0173).
- **`.ManyToMany(params string[] columns)`** — target foreign-key column(s) in the target's
  key-leaf order (ADR-0026), matching NHibernate's `ManyToMany` relation mapper. Required on the
  owning side (TORP0172); forbidden on `.Inverse(...)`. Count must equal the target's key-leaf
  count (TORP0173).
- **`.TenantColumn(string column)`** — optional explicit tenant column name on the join table
  for `TenantIsolation.Column` (Decision 4). Defaults to the owner's mapped tenant column name
  when the owner is tenant-scoped. Per ADR-0026 (`docs/adr/0026-composite-keys.md:L139-L141`,
  `L341-L343`), `TenantId(...)` lends no column (`TORP0006`): a join table tenant column cannot
  share a composite FK leaf of a `TenantId(...)`-mapped entity (TORP0181), and is forbidden when
  both endpoints are global. Any sharing with `TenantId(...)` would require explicitly amending
  ADR-0026 with a non-null `Guid` `leaf == sessionTenant` check on write.
- **`.Inverse(string targetField)`** — declares the non-owning side of a bidirectional
  many-to-many, naming the `ManyToMany<TOwner>` field on `TTarget` that owns the join table
  (parallel to ADR-0009's `OneToMany.Inverse(string childField)`). The generator resolves the
  join schema, table, tenant column, and swapped key columns from that owning field, verifies
  that the opposite side is not also `.Inverse` (TORP0177), and emits zero join-write metadata.
  See Open question 2 for parameterless `.Inverse()` vs `.Inverse(string targetField)`.
- **`.BatchSize(int size)`** — lazy batch loading size, compile-time constant `>= 1`
  (default `1`; TORP0183), reusing ADR-0017's batch loading strategy.
- **`.OptimisticLock(bool enabled)`** — owning side only; default `true` (ADR-0024). Constant
  boolean; refused on `.Inverse(...)` (TORP0179).
- **`.Cascade(Cascade styles)`** — Torpor's `Cascade` enum (`src/Torpor/Mapping/Cascade.cs:L11-L36`)
  defines `None`, `Persist`, `Remove`, `DeleteOrphans`, and `All = Persist | Remove` (note:
  Torpor names NHibernate's `delete` flag `Remove`, not `Delete`).
  - `Cascade.None` (default): allowed on owning and inverse sides.
  - `Cascade.Persist`: allowed on the **owning** side (admits transient targets added to the
    bag before join `INSERT`s run). Refused on `.Inverse(...)` (TORP0178) because the inverse
    side writes no join row, so cascading `Persist` there would insert an unlinked target row.
  - `Cascade.DeleteOrphans`: **refused** on both sides (TORP0178). Targets are shared across
    owners; removing a link from one owner does not orphan the target row.
  - `Cascade.Remove` (and therefore `Cascade.All`): **refused** on both sides by default
    (TORP0178). Deleting one owner removes its join rows, never shared target rows. See Open
    question 3 if the owner wants opt-in `Cascade.Remove` for NHibernate parity.

### Composite primary keys and shared join-table columns

Either endpoint (or both) may use `ComponentAsId` (ADR-0026), including native PostgreSQL enum
leaves (ADR-0021). Columns pair by position: `.Key("tenant_id", "course_id")` matches the
owner's key leaves `(TenantId, Id)`, and `.ManyToMany("tenant_id", "tag_id")` matches the
target's key leaves `(TenantId, Id)`.

A tenant-first schema typically gives `course_tags` **three** columns
`(tenant_id, course_id, tag_id)` rather than four:

- An **exact ordinal name match** between an owner FK column and a target FK column on the join
  table is allowed and marks that column **shared**. Both leaves must bind the same provider
  type (and same native enum type if enum-backed; otherwise TORP0175). This applies under RLS
  without `TenantId(...)` (ADR-0026); when `TenantId(...)` is mapped, it lends no column
  (`TORP0006` on entity tables, `TORP0181` on the join table if `TenantColumn` names an FK leaf).
- A **case-only** collision (`tenant_id` vs `Tenant_Id`) is refused (TORP0174, cf. TORP0026).
- Any non-shared duplicate column within `.Key(...)` alone, within `.ManyToMany(...)` alone, or
  across both sides of a self-referential mapping (for example reusing `"user_id"` for both
  `.Key` and `.ManyToMany`) is refused (TORP0174, cf. TORP0006).
- On `INSERT`, a shared column is written **once**, and the runtime checks before SQL that the
  owner leaf and target leaf hold equal values (parallel to `SharedOwnerKeyCheck` inside
  `PrepareInsert` at `EntityTracker.cs:L1762-L1801`, ADR-0026 Decision 4). On `DELETE` and
  `SELECT`, the shared column is predicated once.

### Join-table payload columns

Join tables with payload columns (`enrolled_at`, `grade`, `role`, `position`, `version`) are
**explicitly out of scope**. Map them as a first-class join entity (for example `Enrollment`)
using `ComponentAsId` (ADR-0026) with `ManyToOne` references to both endpoints (composite-key
full references are supported since `#96`, 2026-12-21). Payload columns that are `NOT NULL`
without a default are also caught during schema validation as `UnmappedRequiredColumn`
(ADR-0029).

A column the database fills by itself (a default, a trigger) is not refused, and it survives only
while its row does. Editing the list Torpor gave keeps the rows of the links that stay; replacing
the list deletes every link of the owner and inserts the current ones, so their values are lost.
The owner confirmed this behaviour on 2026-12-23.

### Field and mapping rules

- The member field must be a private `IList<TTarget>` (non-nullable; `readonly` allowed),
  swapped via `[UnsafeAccessor]` under Native AOT (ADR-0001, ADR-0009 Decision 2).
- `TTarget` must be mapped in the same compilation (TORP0170) and accessible to generated code
  (TORP0017).
- Two owning-side mappings cannot claim the same `(schema, table)` join table, and no owning
  join table may collide with a mapped entity table (or an element collection table if ADR-0036
  lands), normalized by exact `(schema ?? "", table)` equality with case-only collision refused
  (TORP0176, cf. TORP0026).
- One owner cannot map two collections to the same join table and target, and two `.Inverse(...)`
  fields on the target cannot reference the same owning field (TORP0182).
- Self-referential many-to-many (`User` -> `User` through `user_follows`) is allowed when
  `.Key(...)` and `.ManyToMany(...)` name distinct non-shared columns.

## Decision 2: Runtime collection, `JoinKeyState<TTargetId>`, and queue lifecycle

### Reusing `PersistentBag<TTarget>` with `JoinKeyState<TTargetId>`

Many-to-many collections reuse `PersistentBag<TTarget>` (`IList<TTarget>`) so the domain sees
only `IList<TTarget>` / `IEnumerable<TTarget>` with zero Torpor references.

Do **not** overload `PersistentBag<T>._snapshot` (`T[]?`), which stores object references solely
for `Cascade.DeleteOrphans`. Do **not** add fields to `PersistentBag<T>` for `OneToMany` or
`.Inverse` bags. Instead, each owning many-to-many loader has an `OwningJoin<TTarget, TTargetId>`
with a `ConditionalWeakTable<PersistentBag<TTarget>, JoinKeyState<TTargetId>>` (zero extra bytes on
non-owning bags, zero boxing even for composite `readonly record struct` keys):

```csharp
internal sealed class JoinKeyState<TTargetId>(Action<TTargetId, ParameterSink> bind) : IJoinKeys
    where TTargetId : notnull, IEquatable<TTargetId>
{
    public HashSet<TTargetId>? Snapshot;          // the links the database holds; null when unknown
    public HashSet<TTargetId>? PendingInsertIds;  // queued links of targets evicted since
    public HashSet<TTargetId>? UnwrittenIds;      // added while read-only, no DB row yet
    public HashSet<TTargetId>? UnlinkedIds;       // removed while read-only, DB row remains
    public HashSet<TTargetId>? Next;              // the Snapshot once this flush is accepted
    public bool Writes;                           // whether this flush writes a link
    public List<TTargetId>? Inserting;            // this flush's inserts, created with the first
    public List<TTargetId>? Deleting;             // this flush's deletes, created with the first
}
```

- When an owning bag loads from the database (lazy, batch, `Initialize`, or `Fetch`), the
  loader records `Snapshot` as the loaded set of `TTargetId`s.
- When a new owner is `Add`ed (`EntityOrigin.Added`), there is no `Snapshot` (`null`) until a flush
  is accepted: the flush knows the owner is added (`JoinOwner.IsAdded`), so every target id in the
  bag is an addition.
- On a modified **loaded** owning bag, the diff is computed from `TTargetId` values:
  - `toInsert = (currentIds \ Snapshot) \ UnwrittenIds`
  - `toDelete = (Snapshot \ currentIds) \ UnlinkedIds`
  (If an id in `UnlinkedIds` is present in `currentIds` again, it is removed from `UnlinkedIds`
  with no `INSERT` and no `23505`. If an id in `UnwrittenIds` is absent from `currentIds`, it is
  removed from `UnwrittenIds` with no `DELETE` and no false `StaleObjectStateException`.)
- On a modified **unloaded** owning bag, `toInsert` comes from the queued items' ids plus
  `PendingInsertIds` (the queued links of targets evicted since) and `toDelete` is empty (`Snapshot`
  is `null`).
- An `.Inverse(...)` bag allocates **no** `JoinKeyState<TTargetId>`.
- On `AcceptWrites` after a successful flush:
  - `Snapshot` advances by adding `toInsert` and removing `toDelete` (when loaded).
  - `PendingInsertIds` clears.
  - Any settled `UnwrittenIds` still absent from DB remain in `UnwrittenIds`, and any settled
    `UnlinkedIds` still in DB remain in `UnlinkedIds` (matching ADR-0032 Decision 5).
  - `_modified` clears.
- On a failed flush, the four link sets (`Snapshot`, `PendingInsertIds`, `UnwrittenIds`,
  `UnlinkedIds`) keep their pre-flush values and `_modified` stays `true`, so retry recomputes the
  exact same diff idempotently.

### Duplicates in a bag vs `(owner_fk, target_fk)` primary key

This ADR assumes the join table represents a **set of links** with
`PRIMARY KEY (<owner_fk...>, <target_fk...>)` (or an equivalent unique constraint). Three
policies were weighed:

1. *Delete all rows for the owner and reinsert current items* (NHibernate's classic `<bag>`
   behavior without a PK): supports duplicate links, but amplifies a 1-tag add on a 500-tag
   owner into 501 writes and increases contention.
2. *Let PostgreSQL reject duplicates (`23505`)*: leaks a driver exception on flush after already
   admitting the bag as valid, and produces no clear message naming the duplicate target key.
3. **Recommended default: refuse duplicate target keys in a modified owning bag before any SQL**
   (`InvalidOperationException` naming owner, collection, and duplicate target id).

This check also catches re-adding a distinct instance carrying the same `TTargetId` as an
already queued or evicted pending link before flush. Duplicate-allowing join tables remain out
of scope (see Open question 4).

### Queued additions, `Removed` checks, `Accepted()`, and `QueuedRowRegistry` (`#132`)

Just like ADR-0009, calling `Add(target)` on an **uninitialized** owning bag queues `target`
without issuing a `SELECT`. `PendingInsertIds` takes its `TTargetId` only if it is evicted before
the flush:

- **Target standing check runs regardless of `Cascade.Persist`:** for **every** modified owning
  many-to-many bag (loaded or unloaded), `CollectionCascadePass` checks `EntityStanding.Removed`
  before SQL and throws `InvalidOperationException` — **not** inside `Persist(...)` at
  `CollectionCascadePass.cs:L470-L515`, which is skipped when `Cascade.Persist` is unset.
- If `target` is `New` (admitted via `Cascade.Persist` or explicit `Session.Add`), the entity
  `INSERT` runs first and the join `INSERT` follows in `JoinInsert`.
- If `target` is `Loaded` (already persisted), the join `INSERT` runs directly. If the link
  already existed in the database because the bag was never loaded, PostgreSQL raises `23505`
  (we do **not** emit `ON CONFLICT DO NOTHING` silently; see Open question 5).
- If `target` is `Untracked` and the owning bag has `Cascade.Persist`, the cascade admits it
  and inserts both entity and join row. Without `Cascade.Persist`, the owning bag validates
  tenant ownership (if tenant-scoped) and emits the join `INSERT` using `target`'s key (a
  nonexistent target fails with PostgreSQL `23503`; see Open question 6).
- On a **loaded** owning bag, removing and re-adding a target in the same flush produces zero
  join writes; because `_modified` is still `true`, ADR-0024 still bumps a loaded versioned
  owner's version (matching ADR-0024 H8).

**`Accepted()` for `Untracked` targets with `Cascade.None`:**
In `72d3fbb`, `PersistentBag.Accepted()` calls `KeepUntrackedQueued()` (call at `L320`; method
`L337-L348`), which leaves `Untracked` members in `_queued`, and `Fill` matches queued items
against loaded rows by `ReferenceEquals`. On an owning many-to-many bag, an `Untracked` target
whose `JoinInsert` just committed now has a link row in the database, so leaving it in `_queued`
would cause a later lazy load to return both the freshly tracked DB instance and the queued
instance — triggering a duplicate-key refusal on the next flush. Therefore, on an owning
many-to-many bag:
1. `Accepted()` removes every accepted `JoinInsert` member from `_queued`.
2. `Fill` deduplicates any remaining queued entries against loaded rows by `TTargetId` (not
   `ReferenceEquals` alone).

**Interaction with `QueuedRowRegistry` (ADR-0031 Decision 3 & Decision 6, `#132`):**

- On an **`.Inverse(...)`** bag, `QueuedRowRegistry` behavior is **unchanged**.
- On an **owning** many-to-many bag:
  - **`Evict(owner)`**: `EntityEviction` invokes `bag.Detach()` for **both** initialized and
    uninitialized owning bags (in addition to `QueuedRowRegistry.DetachOwnedBy(owner)` for
    registered unloaded bags). `bag.Detach()` invokes a virtual cleanup hook on
    `CollectionLoader<T>` (keeping `PersistentBag<T>` free of `TTargetId`) that clears and
    removes the bag's `JoinKeyState<TTargetId>` entry from the loader's table, discarding
    snapshot, `PendingInsertIds`, `UnwrittenIds`, and `UnlinkedIds` (ADR-0031 Decision 2).
  - **`Evict(target)`**:
    - First, `RemoveEvictedWithRow` runs tenant membership verification
      (`EnsurePending` / `EnsureMembership(target)`) **before** dropping the object reference,
      so a cross-tenant violation cannot be hidden by eviction.
    - If `target` is **`New`** (including one added as `Untracked` and later passed to
      `session.Add(target)`): `QueuedRowRegistry` today only indexes `withRow`
      (`Loaded`/`Removed`, `PersistentBag.cs:L151-L159`). **For owning many-to-many bags,
      register the bag in `QueuedRowRegistry` whenever any `Untracked`, `New`, `Loaded`, or
      `Removed` item is queued** (keeping it registered while `_queued` or `PendingInsertIds`
      is non-empty). On `Evict(target)`, remove the `New` target from `_queued`; if dropping the
      last queued item leaves no post-baseline entries and `!_holdsDomainMembers`, reset `_modified = false` so ADR-0024 emits no spurious owner
      version guard (no row will exist, avoiding `23503`).
    - If `target` already has a row (**`Loaded`**): drop the evicted object reference from
      `_queued` so a later lazy load returns a fresh tracked instance rather than the evicted
      object. **Only when the removed queued occurrence is marked `PostBaseline`**, preserve
      `target`'s `TTargetId` in `PendingInsertIds`, keep `_modified = true`, and keep the bag
      registered in `QueuedRowRegistry` so a subsequent `Evict(owner)` detaches it cleanly via
      `DetachOwnedBy(owner)` (a pre-baseline occurrence leaves `PendingInsertIds` and
      `_modified` untouched). On a later lazy load before flush, **`Fill` checks before mutating
      `_items`, `_queued`, `Snapshot`, `UnwrittenIds`, or `PendingInsertIds`**: if
      `PendingInsertIds` still holds evicted ids absent from the DB rows, **`Fill` refuses the
      lazy load with `InvalidOperationException`** (naming owner and collection, instructing the
      caller to flush or evict the owner first) rather than hiding a second `SELECT` inside
      `Fill` or silently losing the pending link, leaving the bag uninitialized and safe to flush
      or evict. Only when that check passes does `Fill` populate `Snapshot` from DB rows, strip
      from `UnwrittenIds` any id already present in `Snapshot` (mirroring
      `PersistentBag.cs:L635-L637`), and drop from `PendingInsertIds` any id already in
      `Snapshot`. Re-adding a distinct
      instance with the same `TTargetId` before flush is caught as a duplicate key and refused
      before SQL.
  - **Accepted flush delete of `target` (`EntityTracker.cs:L1852`)**: removes `target` from
    unloaded inverse queues as today; on an owning bag, flush already refused a queued `Removed`
    target before SQL.
- **`Clear()`**: calls `QueuedRowRegistry.Clear()`, detaches every bag, and clears every
  owning loader's `JoinKeyState` table.

### Detached, rebound, and promoted bags (ADR-0031, ADR-0032, ADR-0033)

- **Detached bag**: reading or mutating an uninitialized detached bag throws
  `LazyInitializationException`; an initialized detached bag remains readable in memory.
- **`AdoptAdded` (`PersistentBag.cs:L784-L813`, `bag._snapshot = null` at `L800`)**: calls
  `Rebound(loader, forcePostBaseline: true)`, clears `JoinKeyState<TTargetId>` (empty
  `Snapshot`), and marks the bag modified, treating all current target ids as join `INSERT`s
  for the new owner.
- **`AdoptUnseen` (`PersistentBag.cs:L827`)**: wraps as uninitialized and emits only the
  owner-wide `JoinDeleteByOwner` (Decision 3); it does **not** load existing join rows.
- **`Adopt` of an existing owner (`!forcePostBaseline`) from a loaded read-only or
  stateless-fetched bag** (`PersistentBag.cs:L671-L716`, `fromLoadedReadOnly`): such a bag
  carries no snapshot. The decision was to refuse it with `InvalidOperationException` (see Open
  question 7). **The refusal was not built, and the owner confirmed this deviation on
  2026-12-23:** the code treats the bag as a replacement, deleting every link of the owner and
  inserting the current members. A session builds its own instances, so a loaded owner cannot hold
  the bag another reader gave the same instance; assigned by hand, it is another owner's bag
  (refused) or a replacement, which needs no links to compare with.
- **`Rebaseline()` (ADR-0032 Decision 5, promoting a read-only owner; mirroring
  `PersistentBag.cs:L350-L397`, method `L363-L397`)**: does **not** overwrite `Snapshot` with
  current in-memory ids. Instead, it keeps `Snapshot` strictly as DB-read ids and updates deltas
  in `JoinKeyState<TTargetId>`:
  - Loaded bag: `UnwrittenIds = currentIds \ Snapshot` and
    `UnlinkedIds = Snapshot \ currentIds`; clears `_modified`.
  - Unloaded queued bag: clears `PostBaseline`, recomputes row flags (including `New` and
    `Untracked` targets for owning M:N), moves queued ids not known to be in DB into
    `UnwrittenIds`, and updates `QueuedRowRegistry` registration (mirroring
    `PersistentBag.Rebaseline()`).
- **A replaced list refuses the promotion.** A read-only owner is not made writable while an owning
  many-to-many field holds a list of its own that Torpor already wrapped, loaded and without a
  `Snapshot`: `SetReadOnly(entity,
  false)`, and a call that would promote the owner at an identity-map hit, throw
  `InvalidOperationException` naming the entity, the collection and the way out (put back the list
  Torpor gave, the last one it read or wrote, or evict the entity and load it again). The check runs
  before the promotion changes anything, so the owner stays read-only and usable. A list that was
  never read has no `Snapshot` either, but it knows no rows and loads them when read, so it passes.
  A plain list put in the field is not refused: the promotion passes and the next flush writes it as
  a replacement. A locked `Get` that would promote is refused before its statement.
  This narrows ADR-0032 Decision 5, under which "a bag changed while the owner was read-only becomes
  unmodified, and its members become its snapshot": the session cannot take as baseline links it
  does not know. Promoting such a list left the database holding the links of another list while
  the session reported nothing to write, and marking the other lists stale closed one such path at
  a time. The owner confirmed this restriction, and the `Adopt` deviation above, on 2026-12-23.

## Decision 3: Flush order, dedicated `WriteSource`, and owner version guards

### Flush phases (coexisting with element collections)

`FlushOrder` (`src/Torpor/Sessions/Tracking/FlushOrder.cs`) orders the kinds of one flush:

```text
1. VersionOnly        (ADR-0024 owner guards, sent first and alone)
2. Insert             (all entity INSERTs, ascending FlushRank)
3. Update             (all entity UPDATEs, ascending FlushRank)
4. JoinDeleteByOwner  (unchecked DELETE WHERE owner_fk = ... for deleted owners and replaced lists)
5. JoinDelete         (checked DELETE WHERE owner_fk = ... AND target_fk = ...)
6. JoinInsert         (unchecked INSERT of one link)
7. ElementDelete      (ADR-0036)
8. ElementInsert      (ADR-0036)
9. Delete             (all entity DELETEs, descending FlushRank)
```

`FlushOrder.StepAfterGuards` remains `1`. `WriteKind` adds `JoinDeleteByOwner = 7`,
`JoinDelete = 8` and `JoinInsert = 9`; `5` and `6` are ADR-0036's element kinds.

**Which flushes walk the join kinds.** The same rule as for element rows (ADR-0036, Section 4). Join
rows have a set of their own, `WriteKindSet.JoinRows`, declared by
`EntityTracker.PossibleWrites` of a type that owns a many-to-many
(`EntityAssociations.OwnsJoinTables`). The tracker of a type with only `.Inverse` sides does not
declare it. A type with element collections and an owning many-to-many declares both sets.
`PossibleWrites` is abstract, so no tracker takes a default: the writes of a kind nobody declares
would never be sent.

**No `FlushRanks` edges are added.** Because join writes run after all entity `Insert`s and
before all entity `Delete`s, mutual many-to-many associations (`Student` <-> `Course`) and
self-references (`User` <-> `User`) never trigger `TORP0031`.

### Dedicated `JoinWriteSource` and `PendingWriteCursor`

A single owner may produce many join inserts and deletes, across several owning edges, so join
writes are not entries of the `EntityTracker`s. Each session creates one `JoinWriteSource` when a
cascade pass first changes an owning many-to-many collection or deletes its owner:

- The cascade pass appends to three lists of the source, one per join kind, before the write walk
  starts. An entry holds the owner (`JoinOwner`), the bag's keys (`IJoinKeys`) and a position, so
  there is no delegate per edge and no boxed key.
- `PendingWrite.Index` is the position in the list of its kind. `PendingWriteCursor` reads the three
  join kinds from the source and not from the trackers, in `Next`, `HasNext` and
  `HasCheckedWrite`. The source only executes: whether a kind is walked is the trackers' answer.
- The lists are cleared when a flush is settled (`EntityTrackers.AcceptElementWrites`,
  `RejectElementWrites` and `ResetElementWrites`, which keep their names). This does not depend on
  the walk or on a tracker's declaration. The bags advance their `JoinKeyState` when the pass
  accepts them; a rejected flush leaves them as they were, so a retry computes the writes again.

### Which writes are checked

`WriteKindExtensions.ChecksRows` is an exhaustive switch: updates, deletes, owner guards, element
inserts and `JoinDelete` are checked; entity inserts, `ElementDelete`, `JoinDeleteByOwner` and
`JoinInsert` are not. `EntityWriter.ReturnsVersion` names the kinds that return a version (`Insert`,
`Update`, `VersionOnly`), and `JoinWriteSource.ReturnsVersion` is always `false`.
`EntityTracker.MayNeed` answers `false` for any kind it does not name, the join kinds included.

### `Session.Delete(owner)`, `.Inverse(...)`, and self-references

- **Deleting an owning-side entity (`Session.Delete(owner)`):**
  - `RemoveMembers` (`CollectionCascadePass.cs:L552-L570`) returns early when
    `!removesMembers && !loader.KeepsSnapshot` (both `false` for many-to-many). Note that
    `CollectionCascadePass.cs:L192` already calls `EnsureNonPersistingMembership`
    (`L238-L273`) before `switch (visit.Mode)`, so the owning-many-to-many branch in
    `CascadeMode.Removed` (placed **before** `RemoveMembers`'s early return) does not call it a
    second time; it:
    1. queues one `JoinDeleteByOwner` write (no `SELECT` of existing rows; works for
       `EntityOrigin.Unseen` deletes too), and
    2. supersedes any pairwise `JoinDelete`, `JoinInsert`, or `VersionOnly` guard for that
       owner.
  - The owner's own `DELETE`, in the final `Delete` phase, checks `affected == 1` and its version (if versioned).
- **Deleting an `.Inverse(...)` entity or an unmapped target (`Session.Delete(target)`):**
  - **Matches NHibernate:** the `.Inverse(...)` side **never** writes or deletes join rows,
    even on `Session.Delete(target)`. If join rows still reference `target` without
    `ON DELETE CASCADE`, PostgreSQL raises `23503`. Callers either unlink from the owning side
    first or declare `ON DELETE CASCADE` on the target FK (see Open question 8).
- **Self-referential example (`u1.Follows.Add(u2); session.Delete(u2);`):**
  - In the same flush, `u1`'s modified owning bag sees `u2` in `EntityStanding.Removed` and
    refuses before SQL (Decision 2).
  - If `(u1, u2)` was already persisted in a prior flush and only `u2` is deleted now,
    `JoinDeleteByOwner` deletes only `WHERE follower_id = u2` (`u2`'s outgoing rows), **not**
    `WHERE followee_id = u2`. Without unlinking `u1` first or `ON DELETE CASCADE` on
    `followee_id`, deleting `u2` fails with `23503` — identical to the inverse/target rule.

### Join-table SQL, `StaleObjectStateException`, and batching

For single-row commands (default in Slice 3):

```sql
-- Pair insert (shared FK columns appear once; tenant column appended when scoped)
INSERT INTO "schema"."course_tags" ("course_id", "tag_id")
VALUES ($1, $2)

-- Pair delete (affected rows checked: expected 1)
DELETE FROM "schema"."course_tags"
WHERE "course_id" = $1 AND "tag_id" = $2

-- Bulk owner delete (affected rows unchecked: expected >= 0)
DELETE FROM "schema"."course_tags"
WHERE "course_id" = $1
```

- **Checked-write failure:** Torpor has only `Torpor.Sessions.StaleObjectStateException`
  (`src/Torpor/Sessions/StaleObjectStateException.cs:L23-L28`, ADR-0019 D6). When a pairwise
  `JoinDelete` affects `0` rows, `JoinWriteSource.VerifyAffected` throws
  `new StaleObjectStateException(typeof(TOwner), ownerId)` (aggregate ownership belongs to
  `TOwner`). If the provider reports a negative row count, it throws
  `InvalidOperationException` (matching `WriteSource.VerifyAffected` at `WriteSource.cs:L30-L41`).
- **Batching:** one `DbBatchCommand` per join write, or one for all the inserts, or all the
  deletes, of a join table from the Slice 5 thresholds, inside `WriteExecution`'s existing
  `BatchInTransaction` / `AtomicBatch` / `StatementsInTransaction` / `AutocommitStatement`
  pipeline.
- **`unnest` write coalescing (Slice 5, built):** from a number of rows, the inserts, and
  separately the deletes, of one join table are one command each. The SQL and the rules are under
  [Slice 5](#implementation-slices).
- **`FlushProfile` (`src/Torpor/Sessions/Writes/FlushProfile.cs:L22-L27`):**
  - `Several` counts join writes alongside entity writes.
  - `HasCheckedWrite` is `true` for pairwise `JoinDelete` (plus `VersionOnly`, `Update`,
    `Delete`), so several writes outside an explicit transaction run in an implicit transaction
    via `BatchInTransaction`. Bulk `JoinDeleteByOwner` is unchecked, but the owner's `DELETE` in
    the same flush is checked, so the implicit transaction still wraps both.
  - `JoinWriteSource.ReturnsVersion` is always `false`, so `WriteExecution.ReadingVersions`
    (ADR-0016) skips result readers for join writes even in a session with `xmin` entities. The
    delete of several links (Slice 5) is the one join write whose result is read.
  - Join statements emit ADR-0028 statement observability events via the session connection.

### ADR-0024 owner version guard, read-only, and immutable owners

- **Owning side on a loaded, versioned owner:** any modification (add, remove, clear, queued
  add, or remove-and-re-add) triggers `OwnerVersionChange.IsDue` (`OwnerVersionChange.cs:L13-L36`)
  and `OwnerGuards.MarkDue` (`OwnerGuards.cs:L42-L48`). The `VersionOnly` guard runs first and
  alone (`WriteExecution.cs:L126`); a stale owner throws `StaleObjectStateException` before any
  join row is written, preventing join-table deadlocks just like ADR-0024. For `xmin`-versioned
  owners, the existing `SET "<first_key>" = "<first_key>" ... RETURNING "xmin"` guard runs
  unchanged.
- **`.OptimisticLock(false)`** opts an owning many-to-many collection out (no guard sent).
- **`.Inverse(...)` side:** **never** writes join rows, **never** calls
  `RecordOwnerWhenVersionDue`, and **never** bumps the inverse entity's version.
- **Read-only owner (ADR-0032 Decision 4):** modifying either an owning or inverse bag on a
  read-only owner is refused at flush (`InvalidOperationException`, matching
  `ReadOnlyOwnerChanged` at `CollectionCascadePass.cs:L225-L237`); `IsDirty()` reports `true`
  without throwing (ADR-0025).
- **Immutable owner (`Mutable(false)`, ADR-0032 Decision 7):** an owning many-to-many bag may
  be populated before initial `Insert`, but cannot be modified after load.

## Decision 4: Loading, SQL AST, `BatchSize`, `Fetch`, tenancy, schema, stateless, and AOT

### Joined `SELECT` statements, SQL AST, and synthetic alias disambiguation

Single-owner load (scalar parameters, no array binding needed):

```sql
SELECT t."id", t."name"
FROM "tags" AS t
INNER JOIN "course_tags" AS j
  ON j."tag_id" = t."id"
WHERE j."course_id" = $1
  [AND j."<join_tenant>" = $2]
  [AND t."<target_tenant>" = $2]
```

Multi-owner batch or `Fetch` load (`>= 2` owners, single-column owner key):

```sql
SELECT t."id", t."name",
       j."course_id" AS "__torpor_owner_0"
FROM "tags" AS t
INNER JOIN "course_tags" AS j
  ON j."tag_id" = t."id"
WHERE j."course_id" = ANY($1)
  [AND j."<join_tenant>" = $2]
  [AND t."<target_tenant>" = $2]
```

Multi-owner batch or `Fetch` load (composite owner key `(region, course_id)` where `region` is a
native enum, ADR-0021; `TenantId` is always non-null `Guid`, never a native enum):

```sql
SELECT t."tenant_id", t."id", t."name",
       j."region" AS "__torpor_owner_0",
       j."course_id" AS "__torpor_owner_1"
FROM "tags" AS t
INNER JOIN "course_tags" AS j
  ON j."tenant_id" = t."tenant_id" AND j."tag_id" = t."id"
WHERE (j."region", j."course_id") IN (
  SELECT v."p0"::"schema"."tenant_region", v."p1"
  FROM unnest($1, $2) AS v("p0", "p1")
)
  [AND j."tenant_id" = $3]
  [AND t."tenant_id" = $3]
```

Three rules make joined loading exact:

1. **Never use `SELECT t.*`, and always append aliased join owner-key columns *after* all
   `t."<col>"` columns.** `GroupedEntityList` (`GroupedEntityList.cs:L66`) resolves group key
   ordinals via `reader.GetOrdinal(name)` ignoring case, so aliasing `j."<owner_fk_i>" AS
   "__torpor_owner_i"` (disambiguated with a suffix if a target ever maps that literal name)
   prevents collision with target columns like `id` or `tenant_id`. Placing all
   `__torpor_owner_i` columns **strictly after** `t."<col>"` (`0..ColumnCount-1`) guarantees
   `OrderedColumns` (`UntrackedOrderedRows.cs:L21`, `UntrackedEntitiesOfEntity.cs:L37-L38`)
   stays aligned for stateless reads. `CollectionBatchRequest` / `FetchSelects` carry the
   synthetic `GroupColumns` aliases separately from parameter-binding metadata (`OneToMany`
   keeps using `ForeignKey` directly).
2. **Reuse `EntityStatementSyntax.KeyValueTypes` for composite native-enum keys.**
   `KeyValueTypes` (`EntityStatementSyntax.cs:L546-L571`) already accepts
   `(EntityShape, IReadOnlyList<ColumnDefinition>?)`. Pass the owner's `Shape` and
   `ColumnDefinitions` through `EntityStatements.RenderCollections` (`L226-L242`) / the
   join-select builder, reuse `PostgreSqlDialect.WriteCastUnnest` (`L699-L725`), and pass
   `allowDatabaseTypes: true` to `KeyCollector` (`KeyCollector.cs:L28-L49`) when the owner has
   a database-typed composite key leaf. **Single-column native-enum PKs stay excluded**
   (`KeyValueTypes` requires `keys.Length >= 2`, and `KeyCollector` rejects
   `width == 1 && allowDatabaseTypes`).
3. **Add minimal join AST nodes in `Torpor.Sql.Syntax`.** Today `SelectStatement` has no
   `JOIN`, table alias, or column alias nodes, and `ISqlDialect` renders only single-table
   statements. Add:
   - `TableAlias` / `QualifiedColumnReference` / `AliasedColumn` (projection & `ON`/`WHERE`),
   - `InnerJoinClause` (or `JoinSelectStatement` holding target table, alias, join table,
     alias, `ON` predicate, `WHERE` predicate, and projected columns),
   - `JoinInsertStatement` / `JoinDeleteStatement` (or reuse `InsertStatement` /
     `DeleteStatement` over the join table).
   Extend `ISqlDialect` with the new `Write` overloads (breaking change implemented by
   `PostgreSqlDialect` and test dialects; see Consequences and Slice 2).

### Identity-map deduplication, staging, `Fetch`, and `ReadOnly` mode

- Every returned row hydrates through `EntityRows<TTarget>` and `EntityTracker<TTarget>`
  (`EntityTracker.cs:L1421-L1491`). When owners A and B both link `tag1`, row 1 hydrates and
  tracks `tag1`, and row 2 hits the identity map and returns the **same instance** without
  overwriting loaded state.
- Outside an explicit transaction, `CallStaging` stages hydrated targets across the batch or
  fetch and publishes only on success (ADR-0006 Decision 9, ADR-0017 Decision 8).
- `CollectionChildrenReader.WithoutRemoved` (`CollectionChildrenReader.cs:L260`, `L289`) omits
  targets marked `EntityStanding.Removed` from loaded bags, matching ADR-0009.
- `Get(id, association)` and `ICriteria<TOwner>.Fetch(association)` expose a generated
  `ManyToManyAssociation<TOwner, TTarget>` descriptor, adding a `ManyToMany` branch on
  `internal interface IAssociationVisitor<TEntity, out TResult>` (`IAssociationVisitor.cs:L4-L12`),
  parallel to ADR-0017 (not ADR-0008/0009).
- **`ReadOnly` mode (ADR-0032 Decision 4 R1 & Decision 5):**
  - A read-only query `.SetReadOnly(true).Fetch(...)` loads targets in read-only mode; a target
    already tracked writable stays **writable**.
  - A writable explicit query `.Fetch(...)` loads targets writable with promotion; a target
    already tracked read-only is **promoted** with a snapshot from its current state.
  - A lazy load, batched load, `Initialize`, or `Get(id, association)` uses `ImplicitMode`
    (`DefaultReadOnly`, `promotes: false`): a target already tracked read-only is **not**
    promoted even when the triggering owner is writable; a writable target stays writable.
  - When a read-only owner and a writable owner share a target in one batch, that target's
    tracking mode follows R1 alone — never which owner triggered the batch.

### Multi-tenancy (`TenantIsolation.Column` and `TenantIsolation.Database`, ADR-0013)

| Owner | Target | Join table tenant column | Reads | Writes / validation |
|---|---|---|---|---|
| Global | Global | None | Unfiltered | Global session allowed |
| Tenant | Tenant | Required (default: owner's tenant column; cannot share a `TenantId(...)` column per ADR-0026) | `j.<join_tenant> = $t AND t.<target_tenant> = $t` | Writes `j.<join_tenant> = $t`; verifies owner and target belong to `$t` before SQL |
| Tenant | Global | Required (owner's tenant column; links belong to tenant) | `j.<join_tenant> = $t` (target unfiltered) | Writes `j.<join_tenant> = $t`; verifies owner belongs to `$t`; `.Inverse` on global target refused (`CompiledCatalog.VerifyGlobalTarget`, `L507-L520`) |
| Global | Tenant | Refused | Refused | Compile error (TORP0180, cf. TORP0043) + `CompiledCatalog.VerifyGlobalTarget` guard |
| Any (`Database` routing) | Same | None needed | Route isolation (ADR-0013 Decision 2) | Same as Global/Global within routed pool |

**Critical `ITenantBinder` detail:** in `72d3fbb`, `CollectionChildrenReader` and
`StatelessCollectionSource` pass the **target's** tracker/reader as `ITenantBinder` — which is
a no-op when `target` is Global! For many-to-many queries, whenever the **owner** is
tenant-scoped (including Tenant -> Global), `CollectionBatchQuery` must bind the **owner's**
(session's) `ITenantBinder` instead so `j.<join_tenant> = $t` always receives the session's
tenant parameter.

Under `TenantScope.Global`, reading or writing a tenant-scoped owning many-to-many collection
is refused just like `OneToMany`. For tenant-first composite keys (ADR-0026) under RLS without
`TenantId(...)`, `tenant_id` is simply a shared composite-key leaf on the join table.

### Schema validation (ADR-0029)

- `CompiledCatalog.NamedSchemas()` (`CompiledCatalog.cs:L86-L113`) adds each owning join
  table's explicit `.Schema(...)`.
- `CompiledCatalog.ExpectedTables()` (`CompiledCatalog.cs:L118-L205`) emits an `ExpectedTable`
  for each owning join table with non-nullable (`ComparesNullability: true`,
  `isNullable: false`) expected columns for:
  - each owner FK column (derived from `owner.ColumnDefinitions[owner.Shape.KeyOrdinals[i]]`),
  - each target FK column (derived from `target.ColumnDefinitions[target.Shape.KeyOrdinals[i]]`),
  - the join tenant column (when tenant-scoped; never shared with a `TenantId`-mapped FK leaf
    per ADR-0026).
- Shared columns are added once (if both leaves agree, TORP0175). `UnmappedRequiredColumn`
  automatically flags unexpected `NOT NULL` payload columns without defaults.
- **Current ADR-0029 boundary:** `SchemaComparer`
  (`src/Torpor/Sql/Schema/SchemaComparer.cs:L14-L348`) and `PostgreSqlSchemaReader` (`L93-L98`)
  read only tables, columns, native enums, and `contype = 'c'` check constraints — they do **not**
  validate foreign keys, primary keys, or unique constraints today. Join-table FK/PK validation is
  therefore tracked as an optional follow-up ADR-0029 amendment (Slice 4 / Open question 9).

### Stateless read-only `Query().Fetch` (ADR-0033 `#140`)

- `IStatelessSession.Query<TOwner>().Fetch(association)` supports many-to-many join queries via
  `CollectionBatchQuery.Fetch` and `StatelessCollectionSource` (`L26-L72`), reusing
  `UntrackedOrderedRows<TTarget>` (`L8-L9`, `L21`). Note that `StatelessCollectionLoader`
  (`L80`) passes `ReadMode.NoPromotion` to `CollectionFetch`, which `StatelessCollectionSource`
  ignores because stateless reads never track entities.
- Fetched bags are initialized **read-only** (`IsReadOnly == true`; mutations throw
  `NotSupportedException`); unfetched bags throw `LazyInitializationException.Stateless`.
- **No deduplication:** because `IStatelessSession` has no identity map
  (`UntrackedOrderedRows.cs:L8-L9`), if two fetched owners link the same target row, each bag
  receives its own distinct `TTarget` instance (consistent with ADR-0033 Decision 5).
- Stateless join-table **writes** are not part of this ADR.
- To preserve the 64-byte loader budget noted at `StatelessCollectionLoader.cs:L24-L28`, the
  stateless many-to-many loader keeps the exact 3-field layout (`_associations`, `_support`,
  `_index`), verified by `Torpor.Allocations.Tests`.

### Native AOT (zero reflection)

- Private `IList<TTarget>` field access uses `[UnsafeAccessor]` (ADR-0001).
- All generic instantiations — `ManyToManyEdge`, `JoinKeyState<TTargetId>` (closed by the
  target's tracker), and join reader — are closed at compile time from `TOwner`, `TOwnerId`, `TTarget`, and `TTargetId`. Zero `MakeGenericType`, zero reflection,
  zero boxing of composite `readonly record struct` keys, and zero AOT/trim warnings.

## NHibernate comparison and deviations

| Area | NHibernate 5.7.1 (pinned) | Torpor ADR-0035 | Reason for deviation |
|---|---|---|---|
| Entry DSL | `Bag(x => x.Tags, ..., r => r.ManyToMany(...))` (`CourseTagMapping.cs`) | `ManyToMany<TTarget>("_tags").Table(...).Key(...).ManyToMany(...)` | Matches `ManyToOne` / `OneToMany` on `ClassMapping<T>`; keeps `Bag` reserved for `Bag<TElement>` (ADR-0036) and `Set`/`List` (ADR-0009) |
| Inverse declaration | `Inverse(true)` boolean on the bag (`CourseTagMapping.cs`) | `.Inverse("targetField")` naming the opposite owning field | Enables build-time verification of table, schema, swapped columns, and non-double-inverse (TORP0177) |
| Join-table `Cascade` | Allows `all`, `delete`, `save-update`; `delete-orphan` unsupported/unsafe (documented) | `None` and `Persist` (owning side only); refuses `DeleteOrphans`, `Remove`, `All`, and inverse `Persist` | Prevents deleting shared targets or inserting unlinked targets silently |
| Duplicate entries in bag | Default `SchemaExport` has no PK; allows duplicates (`[tag1, tag1]` inserts 2 rows) and recreates via `DELETE` + `INSERT`; explicit PK throws `23505` (`ManyToManyReference.DuplicateTargetsInBagWithAndWithoutPrimaryKey`) | Assumes `(owner_fk..., target_fk...)` PK; diffs pairs; refuses duplicate target keys before SQL | Avoids write amplification, keeps memory and DB consistent, fails loudly |
| Delete of owner | Deletes join rows (`DELETE WHERE course_id = ?`) without loading uninitialized bag, then deletes owner (`ManyToManyReference.DeletingOwnerRemovesJoinRowsWithoutLoadingBag`) | Same: unchecked bulk `JoinDeleteByOwner` before owner `DELETE` | Parity; skips loading uninitialized collection |
| Delete of inverse target | Emits zero join deletes; fails with `GenericADOException` / PostgreSQL `23503` when FK exists (`ManyToManyReference.DeletingInverseTargetWithExistingJoinRowsFailsWithFkViolation`) | Same: `.Inverse` never writes join rows | Parity; single-writer ownership |
| Owner version guard | Increments counter version after target `INSERT`s and before join `DELETE`+`INSERT` (`OptimisticLock(false)` disables it); **also bumps inverse `Tag.Version` on `Tag.Courses.Add`** even with zero join writes (`ManyToManyReference.OwningWriteOrderVsInverseOnlyWrite`, `OwnerVersionBumpOnOwningAndInverseChanges`) | Leading `VersionOnly` guard before join/entity writes, for counter and `xmin`; `.Inverse` refuses `OptimisticLock` (`TORP0179`) and never bumps | Matches ADR-0024 deadlock prevention; avoids spurious version bumps on non-writing inverse side |
| Unloaded bag `Add` | Loads the bag via `SELECT` immediately on `Add` (`initializedAfterAdd=True`), then recreates on commit (`ManyToManyReference.UnloadedAddLoadsBagAndConcurrentExternalDeleteSucceeds`) | Queues without `SELECT`; preserves `Loaded` link id on `Evict(target)`; drops `New` target link on `Evict(target)` | Preserves ADR-0009 zero-SELECT append and ADR-0031 eviction semantics |
| Pair delete row check | Unchecked whole-collection `DELETE WHERE course_id = ?` + `INSERT`; external join-row delete does **not** throw `StaleStateException` (`ManyToManyReference.UnloadedAddLoadsBagAndConcurrentExternalDeleteSucceeds`) | Checks `affected == 1` via `StaleObjectStateException(typeof(TOwner), ownerId)`; unchecked on `JoinDeleteByOwner` | Detects concurrent unlinks loudly; matches ADR-0019 Decision 6 |
| Composite keys | Supported with positional columns (documented) | Supported with positional columns, shared leaf (e.g. `tenant_id`), and cast `unnest` for composite native enums | Matches ADR-0026 and ADR-0021 |
| Shared target read-only | Returns tracked mode unchanged (no promotion, documented) | ADR-0032 R1: explicit writable fetch promotes; implicit load never promotes | Matches ADR-0032 Decision 5 |
| Stateless fetch | `IStatelessSession` has no eager bag dedup / different API (documented) | Read-only `Query().Fetch`, distinct instances per row | Matches ADR-0033 `#140` |

## Diagnostics (`TORP0170`–`TORP0189`, reserved)

`trail grep` and raw `grep` across `docs/`, `src/`, and `tests/` confirm none of `TORP0170`–
`TORP0189` appear in `72d3fbb`. All codes are `Error` in category `Torpor.Mapping`.

| ID | Severity | Condition | Parallel |
|---|---|---|---|
| `TORP0170` | Error | `ManyToMany` target entity has no mapping in this compilation | `TORP0033` |
| `TORP0171` | Error | Owning `ManyToMany` lacks `.Table(...)`, or `.Inverse(...)` also declares `.Table(...)` / `.Schema(...)` | `TORP0034` |
| `TORP0172` | Error | Owning `ManyToMany` lacks `.Key(...)` or `.ManyToMany(...)`, or `.Inverse(...)` declares them | `TORP0061` |
| `TORP0173` | Error | `.Key(...)` count differs from owner key leaves, or `.ManyToMany(...)` count differs from target key leaves | `TORP0112` |
| `TORP0174` | Error | Duplicate join column within one side, self-ref reusing a non-shared column, or case-only collision on join table | `TORP0006`, `TORP0026` |
| `TORP0175` | Error | Shared owner/target join column binds incompatible provider or native-enum types | `TORP0114` |
| `TORP0176` | Error | Owning join table `(schema, table)` collides with another owning join table, mapped entity table, or element table (ADR-0036) | `TORP0063` |
| `TORP0177` | Error | `.Inverse(targetField)` does not name a non-inverse `ManyToMany<TOwner>` field on `TTarget` | `TORP0035` |
| `TORP0178` | Error | Unsupported `Cascade` (`DeleteOrphans`, `Remove`, `All`, inverse `Persist`, or non-constant) | `TORP0036`, `TORP0062` |
| `TORP0179` | Error | `OptimisticLock` called on `.Inverse(...)` or argument is not a compile-time constant bool | `TORP0101` |
| `TORP0180` | Error | Global owner declares `ManyToMany` to a tenant-scoped target | `TORP0043` |
| `TORP0181` | Error | Invalid `Schema(...)` or `TenantColumn(...)` (non-constant, empty, collides with any FK column including under `TenantId(...)` per ADR-0026, or set for global/global) | `TORP0002`, `TORP0019` |
| `TORP0182` | Error | Duplicate `ManyToMany` mapping for the same owner, target, and join table, or two `.Inverse(...)` targeting the same owning field | `TORP0037` |
| `TORP0183` | Error | `BatchSize` argument is not a compile-time constant `>= 1` | `TORP0059` |
| `TORP0184`–`TORP0189` | Reserved | Held for open-question outcomes, ordered collections, join-table FK/PK rules, and `unnest` join writes | — |

Hand-built catalogs bypass the generator, so `CollectionEdges.Of` and `CompiledCatalog.Compile`
mirror the semantic rules of `TORP0170`–`TORP0182` with `InvalidOperationException` guards.
Compile-time constant checks (`TORP0178`, `TORP0179`, `TORP0181` non-constant arguments) have no
runtime equivalent, and `TORP0183` is enforced via `BatchSize.IsValid` in
`EntityAssociations.Create` (`src/Torpor/Sessions/Associations/EntityAssociations.cs`), and for
a many-to-many in the constructor of `ManyToManyEdge`.

## Implementation slices

**Built: Slices 1 to 5.**

Schema validation looks at join tables since Slice 4, and the derived schema model (ADR-0040
slice 1) describes them for the creation script too.

### Table-per-hierarchy (ADR-0034)

Slices 1 and 2 refused a many-to-many with a type of a hierarchy on either side. Slice 3 lifted it,
resolving both sides through `HierarchyRoots`: `TORP0166`, `ManyToManyHierarchyRefusal` and
`ManyToManyHierarchyLimit` are gone.

| Shape | Behaviour |
|---|---|
| Declared on a hierarchy root, its field on the root or on a CLR base of it | Every type of the hierarchy has it |
| Declared on a subtype | `SubclassMapping` has no `ManyToMany`, so it does not compile |
| Target is a hierarchy root | Loads rows of every type |
| Target is a subtype | The join select narrows by the discriminator: its values are bound after the owner key and before the tenant |

The schema of such a join table references the root's table, on either side: a target subtype is
stood in for by its root, and a subtype adds no table of its own as an owner.

A flat entity whose collection field is declared on an abstract CLR base is not in a hierarchy and
gets no diagnostic of its own: `ManyToMany` has no `DeclaredOn`, the field is not found on the
mapped type, and startup verification refuses the mapping (`MappingMismatchException`), as for any
field named without `DeclaredOn`.

`IStatelessSession` writes ignore collections as ADR-0033 documents: a stateless insert writes no
join row, and a stateless delete of an owner leaves its join rows to the database's constraints.
(Until Slice 3, a session refused with `NotSupportedException` whatever would have to write a join
table.)

What Slice 2 decided where the text above was silent or could not be followed as written. Each was
decided by the implementation, not confirmed; those about the read-only list ended with Slice 3:

- A loaded bag is a `PersistentBag<TTarget>` whose loader is read-only. `Add` on a bag not yet
  loaded throws too, where a writable bag queues the member: nothing would write it.
- The list of an added entity is not wrapped in a bag: it stays the list that refuses every use,
  after the flush too. Another session loads the collection.
- A detached entity that reaches another session with the bag of an earlier one, or the session
  that evicted it, gets a fresh, unloaded bag. The old one was read-only, so nothing is lost.
- A change to a read-only list not yet loaded is refused without selecting it first.
- A one-to-many and a many-to-many loader of an entity share one array, the many-to-many ones last.
  The many-to-many loaders, of a session and stateless, are subclasses, so that a one-to-many
  loader keeps its size.
- The generated-code contract gained `AssociationLoaders.ManyToMany<TTarget>(int)`, and
  `ManyToManyAttachment.Attach` and `EnsureUnchanged` changed their parameters.
- Single-column native-enum owner keys stay outside batch and fetch, as Decision 4 says. No
  scenario maps one.

Where the built code differs from, or completes, the text above:

- Each side of a join table keeps at least one column the other side does not use: a side made only
  of shared columns is `TORP0174`, as the join metadata of `#161` already refuses it at run time.
- On the inverse side, `.TenantColumn` is `TORP0181`; `.Table` and `.Schema` are `TORP0171`; `.Key`
  and `.ManyToMany` are `TORP0172`.
- A `.Table` argument that is not a non-empty constant is `TORP0171`. A key column list keeps
  `TORP0113`, and an `.Inverse` argument keeps `TORP0002` and `TORP0019`, as elsewhere in the DSL.
- The `Cascade` rule of `TORP0178` is enforced on a hand-built catalog by `ManyToManyEdge` itself.
  The other catalog guards are in `ManyToManyEdges`, which `CollectionEdges.Of` calls. A shared
  column's types are compared there only when both entities describe their columns.
- A tenant column omitted on a hand-built edge stands for the one of the entity that owns the join
  table, on either side.

1. **Slice 1 (built) — DSL, diagnostics, metadata, and generator (`TORP0170`–`TORP0183`):**
   - `ManyToManyMapping<TTarget>`, `ClassMapping.ManyToMany<TTarget>`, `ManyToManyEdge`,
     `ManyToManyAssociation<TOwner, TTarget>`, `IAssociationVisitor.ManyToMany`,
     `CollectionEdges` validation, and `MappingDiagnostics`.
   - NHibernate 5.7.1 reference probes pinned in
     `tests/Torpor.Reference.NHibernate/ManyToMany/ManyToManyReference.cs` (write order, inverse
     deletion, version bump incl. inverse bump, duplicates, unloaded add, and concurrent delete).
   - Gate: `Torpor.Generators.Tests` (every diagnostic + incremental caching + half-typed probe
     without `CS8785`) and `Torpor.Tests` catalog-guard tests pass.
2. **Slice 2 (built) — SQL join AST, `ISqlDialect`, loading, `Fetch`, native-enum keys, and stateless:**
   - Add join/alias AST nodes to `Torpor.Sql.Syntax` and corresponding `Write` overloads to
     `ISqlDialect` (`PostgreSqlDialect` and test dialects).
   - Joined `SELECT` builder with explicit `t."<col>"` followed by `__torpor_owner_i` aliases;
     reuse `EntityStatementSyntax.KeyValueTypes` + `KeyCollector(allowDatabaseTypes: true)` for
     composite native-enum owner keys; bind owner/session `ITenantBinder` for Tenant -> Global;
     `EntityRows` deduplication; `ReadOnly` R1 behavior; stateless loader preserving 3-field
     64-byte layout.
   - Left by Slice 1 and unchanged: the emitters keep a list per collection kind side by side
     (`PersistenceEmitter`, `AssociationMembersWriter`, `AssociationsEmitter`), and
     `ManyToManyReader`'s primary constructor takes each of the mapping reader's services separately.
   - Gate: `Torpor.Npgsql.Scenarios` (single/composite/native-enum keys, `id`/`tenant_id` name
     collision, Tenant -> Global, shared target dedup, `BatchSize`, `Fetch`, `ReadOnly`,
     stateless `Fetch` column alignment), `Torpor.Allocations.Tests` unchanged on existing
     stateless list pins.
3. **Slice 3 — `JoinKeyState`, `JoinWriteSource`, `FlushOrder`, `QueuedRowRegistry`, ADR-0024 (built):**
   - Noted by Slice 2 and not changed: the many-to-many loader derives from the one-to-many one,
     whose constructors repeat their assignments, and a loader's slot is a plain `int` beside an
     edge's position. `Delete` in a second session of an entity the first still tracks replaces its
     bag, so the first session's flush then refuses the list.
   - `JoinWriteSource` and `ElementCollectionWriteSource` share no contract of their own beyond
     `WriteSource`, and are settled by separate code. Open.
   - `JoinKeyState<TTargetId>`, duplicate refusal (incl. re-added distinct instance),
     `WriteKind.JoinDeleteByOwner` / `JoinDelete` / `JoinInsert`, an exhaustive switch for
     `ChecksRows`, `JoinWriteSource.ReturnsVersion` answering `false`, `JoinWriteSource` +
     `PendingWriteCursor` sub-cursor, `CascadeMode.Removed` hook, `Removed` check independent of `Cascade.Persist`,
     `Accepted()` removing committed `Untracked` items + `Fill` dedup by `TTargetId`,
     `QueuedRowRegistry` tracking `New` targets + `Evict(owner)` / `Evict(target)` rules,
     `Rebaseline()` deltas, ADR-0024 owner guard, `TenantIsolation.Column`/`Database`, ADR-0028 observability.
   - Gate: `Torpor.Npgsql.Scenarios` (cycles, self-ref delete/add, deadlock-preventing guard,
     concurrent unlink `StaleObjectStateException`, `Evict(owner)` initialized/uninitialized,
     `Evict(target)` `Loaded`/`New`, `Clear`, `Rebaseline` add+promote+remove and
     remove+promote+re-add, RLS/tenancy, implicit transaction rollback), plus Native AOT publish
     (`aot-spikes` / scenarios, zero trim/AOT warnings).
   - **Generated-code contract:** `CollectionCascade.VisitManyToMany<TTarget>(int index, ref
     IList<TTarget> field)` follows `Visit` and `VisitElement`. Attaching and the adoption check
     are `CollectionAttachment`'s, as for a one-to-many, so `ManyToManyAttachment` is gone.
   - **A replaced list** on a loaded owning side has no links to compare with, so every link of the
     owner is deleted (`JoinDeleteByOwner`, scoped by the owner's key and tenant) and the current
     members are inserted, in the same flush and under the owner guard, as ADR-0036 does for a
     replaced element collection. The same instance assigned back before a flush is not a replacement, another
     owner's list is refused, a replaced inverse list writes nothing, and a read-only owner is
     refused. `null` stands for an empty list. Confirmed by the owner on 2026-12-23.
   - The list of an added entity is now a bag, as a one-to-many's: it can be read and changed.
   - The join state is a `ConditionalWeakTable` per owning loader, closed over the target's
     identifier by the target's tracker; `JoinWriteSource` keeps it through `IJoinKeys`, not
     through per-edge delegates. `FlushOrder` holds the source.
   - `EntityTracker.MayNeed` was not made exhaustive (see Which writes are checked).
   - No refusal for `Adopt` of a loaded read-only or stateless-fetched bag: a session builds its
     own instances, so a loaded owner cannot hold the bag another reader gave the same instance.
     Assigned by hand, it is another owner's bag (refused) or a replacement (above), which needs no
     links to compare with. This departs from Open question 7; the owner confirmed it on 2026-12-23.
   - The read-only marks (`UnwrittenIds`, `UnlinkedIds`) are voided by the change that undoes them,
     in the bag, not at flush: an id leaves `UnwrittenIds` with its last occurrence and leaves
     `UnlinkedIds` when it comes back. A null member is refused by the flush.
   - `Cascade.Persist` does not take a target the join table already links for a new one, though its
     instance was evicted.
   - An accepted delete of an owner detaches its many-to-many bags (`UntrackedOwnerCollections`, the
     former `ElementBagDetacher`), so adding the same instance again writes its links.
   - `Session.Delete(owner)` of a many-to-many writes `JoinDeleteByOwner` from the cascade pass's
     `Removed` mode.
4. **Slice 4 — Schema validation (ADR-0029) and docs:**
   - Left by Slice 1: claimed table names are kept in separate registries (`JoinTableNames` in the
     generator, `ManyToManyEdges` and `CompiledCatalog` at run time), which the join-table entries
     below have to agree with.
   - Join-table entries in `CompiledCatalog.NamedSchemas()` and `ExpectedTables()`. Per accepted
     Question 9, PK/unique/FK reading (`contype IN ('p', 'u', 'f')`) is deferred to a separate
     ADR-0029 amendment.
   - Update `docs/guide/mapping.md`, `docs/guide/diagnostics-reference.md`, and
     `docs/specification.md` (with `DiagnosticsReferenceTests` green).
   - **Built.** `Torpor.Sessions.Schema.MappedJoinTable` lists the join table of each owning side
     from the statements that read it, so validation and the script agree with them on the columns,
     the shared ones and the tenant column. The columns are expected in the order owner key, target
     key, tenant column, a shared column once, each typed as the key or tenant column it holds and
     `NOT NULL`. The same slice gives the table its primary key, foreign keys and index in the
     creation script (ADR-0040, Decision 4), and removes the refusal. An inverse side adds nothing.
     `docs/guide/diagnostics-reference.md` says nothing about join tables in the schema, so it did
     not change.
5. **Slice 5 (optional, benchmark-gated) — Coalesced `unnest` join writes:**
   - Benchmark `DbBatch` vs `INSERT ... SELECT FROM unnest` / `DELETE ... IN (SELECT ... FROM
     unnest)` on 10 / 100 / 1,000 join rows in `Torpor.Benchmarks`; ship only if measurably
     faster with zero regression on 1–5 rows.
   - **Measured** ([benchmark 0025](../benchmarks/0025-join-writes-unnest.md), one machine with
     PostgreSQL beside it). One statement against the batch by hand, `long` keys, median P50: at 1 and
     2 rows it is slower (insert +19.5% and +11.1%, delete +51.5% and +9.4%). Delete is faster from 5
     rows (-14.4% at 5, -57.7% at 100, -78.6% at 1,000). Insert is faster at 1,000 rows (-28.9%) and
     not distinguishable at 5, 10 (-12.8%) and 100 (-25.0%); at 100 rows it is faster for `Guid` keys,
     many owners and a tenant column. So coalescing would need a threshold: the figures support 5 rows
     of the same kind for delete; for insert they do not fix a number.
   - The delete measured keeps the check:
     `DELETE ... USING unnest($1, $2) WITH ORDINALITY ... RETURNING` the position, not the `IN` form
     above. Against comparing the count, returning positions shows no cost up to 100 rows; at 1,000
     links it costs +45.7% on the small table and shows no cost on the large one. On a join table of
     13,200 rows (100 links) and of 42,000 (1,000 links) PostgreSQL reads the whole table; on about
     200,000 it uses the primary key (-82.1% and -90.7%).
   - A native enum key needs a per-element cast in the `SELECT` (checked for insert only) or a
     `DataTypeName` on the array parameter (checked for insert and delete), and a data source without
     `EnableArrays` cannot send the arrays.
   - Not built by this measurement; the threshold is decided in #202.
   - **Built**, with the thresholds below. **As built:**

     ```sql
     INSERT INTO "j" ("a", "b", "tenant")
     SELECT "v"."c0", "v"."c1"::type, $3 FROM unnest($1, $2) AS "v"("c0", "c1")

     DELETE FROM "j" AS "j" USING unnest($1, $2) WITH ORDINALITY AS "v"("c0", "c1", "ord")
     WHERE "j"."a" = "v"."c0" AND "j"."b" = "v"."c1" AND "j"."tenant" = $3
     RETURNING "v"."ord"
     ```

     - **Thresholds.** Deletes from 7 links of one join table in a flush, inserts from 10
       (`JoinArrayThresholds`, internal; no setting). Below them the commands are unchanged. The
       figures are in [benchmark 0025](../benchmarks/0025-join-writes-unnest.md), "Through the
       flush, as built". The delete
       threshold is not the 5 that measurement by hand suggested: through the flush, one statement
       was slower at 5 rows, and with a composite key at 6.
     - **Delete.** The `IN` form above was not built: it cannot say which link is missing. The
       positions returned name the owner of the first missing link in write order, as a command per
       link does. A position returned twice is the error a row count above 1 was. A flush with such
       a delete runs in a transaction, also when it is its only write, so Torpor commits no part of it.
       One case differs from a command per link: see the behaviour note below.
     - **Behaviour note: the owner named when two join tables are stale.** A command takes the
       place of its first link, so it runs before later writes of other join tables. When links are
       already gone in more than one join table in one flush,
       `StaleObjectStateException` can name the owner from the table whose command ran first, not
       the first in write order. The owner named always has a link that is really gone and the flush
       still fails. Torpor's own transaction keeps nothing of it, a session transaction can then
       only roll back, and in a transaction the application supplied the session is discarded and the
       rollback is the application's. With one stale table the owner is the first in write order.
       Below the thresholds nothing differs. Keeping today's order would mean grouping a table only
       when no other join table deletes between its links, which loses grouping whenever several
       owners each change two collections.
     - **Order.** The command takes the place of its first link among the writes of its kind.
     - **Which tables.** Every pair column must be described, with a provider type on an allow list
       (`long`, `int`, `short`, `Guid`, `string`, `decimal`, `bool`, `DateOnly`); a native enum is
       sent as `text[]` and cast. `DateTime`, whose array type depends on the values, `byte`, whose
       array is `bytea`, and any other type keep a command per link, decided when the statements are
       built. The parameter binder must also implement `IColumnArrayBinder`. In the flush that asks a
       supplied connection about arrays, only groups of 50 links or more are merged.
     - **A data source without arrays** keeps a command per link. Torpor asks before the first
       group is sent, with `SELECT 1` holding an empty array parameter and an output parameter,
       which Npgsql refuses while it prepares the parameters; a second such command with a type no
       driver writes checks that the driver still looks at the parameters in that order. Nothing
       reaches the database. The answer is kept per data source, or per connection when the
       application supplied it, since its data source is not known. Asking costs two refused
       commands, and an application may supply a new connection for each unit of
       work, so a supplied connection not yet asked is asked only from 50 links
       (`JoinArrayThresholds.WorthAsking`); below that it keeps a command per link. No public
       member was added.
     - **Dialect.** `PostgreSqlDialect` implements the internal `IJoinArrayDialect`; no public AST
       node was added.
     - **Buffers.** The key arrays and the delete's tally are rented. The command and the positions
       of its links (4 bytes a link) are allocated per flush, and so is one `SharedOwnerKeyCheck` per
       link when the two keys share a column, against hundreds of bytes a link that
       a command per link allocates.
     - **Limits.** One array parameter per column, so PostgreSQL's limit on parameters does not grow
       with the links. A flush of 100,000 links inserts them in
       one statement in about 0.21 s and deletes them in about 0.15 s (1.19 s and 2.89 s with a
       command per link).
     - `JoinDeleteByOwner` is unchanged.

## Consequences and not built

**Consequences:**

- Domains map payload-free link tables without boilerplate join entities or `FlushRanks` cycles.
- Owning-side changes gain ADR-0024 deadlock-free optimistic concurrency and ADR-0017 batched
  loading automatically, with zero reflection under Native AOT.
- Breaking internal/contract updates (parallel to ADR-0017/0019/0024):
  - `ISqlDialect` gains `Write` overloads for join/alias SQL AST nodes;
  - `IAssociationVisitor<TEntity, out TResult>` gains `ManyToMany`;
  - `WriteKind` gains `JoinDeleteByOwner`, `JoinDelete`, `JoinInsert`; `FlushOrder` orders nine
    kinds, ADR-0036's two included;
  - `WriteKindExtensions.ChecksRows` becomes an exhaustive switch;
  - `CollectionCascade` gains `VisitManyToMany`, which generated persistence calls for each
    many-to-many field, and `ManyToManyAttachment` is removed (`CollectionAttachment` attaches).

**Explicitly not built in this ADR:**

- Ordered / indexed / set join tables (`Set`, `List` with index column, `OrderBy`).
- Element collections (`Bag<TElement>` — covered by ADR-0036).
- Payload columns on join tables (use an explicit join entity + `ComponentAsId` + `#96`).
- Single-column native-enum primary keys in array batching (`KeyValueTypes` / `KeyCollector`).
- `extra-lazy` operations (`Contains` / `Count` SQL without loading the bag).
- Duplicate-allowing join tables without a unique `(owner_fk, target_fk)` key.
- Stateless writes to join tables (`IStatelessSession`).
- Automatic cascade deletion of linked target rows on owner delete.

## Open questions for the owner

> Owner approved all recommended defaults below on `2026-12-21` (kept as the decision record).

1. **DSL entry name:** keep `ManyToMany<TTarget>(string field)` to match `ManyToOne` /
   `OneToMany` and keep `Bag` reserved for `Bag<TElement>` (ADR-0036) and `Set`/`List`
   (recommended), or adopt NHibernate's `Bag` / Fluent's `HasManyToMany` / `HasMany`?
2. **`.Inverse` signature:** take `targetField` (`.Inverse("_tags")`) so the generator verifies
   table, schema, swapped columns, and non-double-inverse at build time (recommended), or allow
   parameterless `.Inverse()` with `.Table` / `.Key` / `.ManyToMany` repeated on both sides?
3. **`Cascade.Remove` / `Cascade.All`:** refuse on many-to-many (recommended — shared targets
   must not be deleted when one owner is deleted), or permit opt-in `Cascade.Remove` for strict
   NHibernate parity?
4. **Duplicate target entries in a modified owning bag:** refuse before SQL assuming a
   `(owner_fk..., target_fk...)` PK (recommended), deduplicate silently, or adopt NHibernate's
   `DELETE ALL + INSERT ALL`?
5. **Unloaded owning bag `Add(existing)` colliding with an existing DB row:** let PostgreSQL
   raise `23505` (recommended — never swallow conflicts), or opt into `ON CONFLICT DO NOTHING`?
6. **Untracked target in a modified owning bag without `Cascade.Persist`:** validate tenant and
   emit join `INSERT` using the target's id, letting DB FK catch missing rows (recommended —
   matches `.KeyOnly()` references and NHibernate), or refuse untracked targets before SQL?
7. **`Adopt` of an existing owner (`!forcePostBaseline`) from a loaded read-only / stateless
   bag:** refuse until re-loaded because it carries no snapshot (recommended), or treat it as
   insert-only?
   *Slice 3 did not build the refusal (Decision 2): such a list counts as a replacement, confirmed
   by the owner on 2026-12-23.*
8. **Deleting an `.Inverse(...)` target while join rows exist:** match NHibernate (inverse never
   writes join rows; require unlink or `ON DELETE CASCADE`) (recommended), or have the owning
   metadata register a reverse bulk delete on the target?
9. **Schema validation scope (ADR-0029):** validate join-table existence, columns, types, and
   nullability now and defer PK/unique/FK reading (`contype IN ('p', 'u', 'f')`) to an ADR-0029
   amendment (recommended), or bundle FK/PK validation into Slice 4?
10. **`.TenantColumn(...)` default for tenant-scoped owning M:N:** default to the owner's
    tenant column name without sharing `TenantId(...)` with any FK leaf (matching ADR-0026's
    rule that `TenantId(...)` lends no column; recommended), or require `.TenantColumn(...)`
    explicitly (and optionally amend ADR-0026 separately for `TenantId(...)` sharing)?

Open notes of the Slice 3 review:

- A many-to-many that targets a subclass cannot have an inverse side: the inverse must name the
  target's own type, and a subclass declares none (`TORP0177`).
- A list that had been read when a flush replaced it counts as a replacement again when it is
  assigned back. A lazy list that had not been read is not: it reads the links the database holds
  when it is read, and assigning it back writes only the links it still had to write.
- Limit: a lazy list that was never read is not tracked among its owner's lists. If it holds an
  add that was not flushed when another list replaces it, and that list writes the same link,
  assigning the first one back inserts the link again and the database refuses it on the primary
  key. After the owner is deleted and added again, such a list writes only
  the links added to it, not the ones the database held.

A second weak table, by owner, holds the lists that know its rows. A load and an accepted flush add
to it. A flush that writes a link, and the deletion or eviction of the owner, empty it. Until then
it keeps a replaced list alive as long as its owner.
