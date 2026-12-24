# ADR-0034: Table-per-hierarchy inheritance

- **Status:** Accepted (2026-12-21; owner approved recommended defaults)
- **Date:** 2026-12-21
- **Issue:** [#93](https://github.com/danfma/torpor/issues/93) (milestone `Mapping breadth`)
- **Diagnostics:** `TORP0150` to `TORP0169` (reserved and all assigned in this ADR, `TORP0166`
  removed by ADR-0035 Slice 3 and not reused; none existed in the repository at `72d3fbb`)
- **Builds on:**
  [ADR-0001](0001-aot-member-access.md) (Native AOT member access),
  [ADR-0002](0002-mapping-dsl.md) (static mapping DSL),
  [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (dialect, binding and contract),
  [ADR-0006](0006-query-runtime-contract.md) (native SQL and neutral AST),
  [ADR-0007](0007-session-delete.md) (delete and flush ordering),
  [ADR-0008](0008-many-to-one.md) (many-to-one associations),
  [ADR-0009](0009-one-to-many.md) (one-to-many collections),
  [ADR-0010](0010-optimistic-concurrency.md) (version columns),
  [ADR-0011](0011-criteria-queries.md) (typed criteria queries),
  [ADR-0013](0013-multi-tenancy.md) (multi-tenancy),
  [ADR-0016](0016-database-generated-version.md) (`xmin` versions),
  [ADR-0017](0017-fetch-strategies.md) (batched loading and `Fetch`),
  [ADR-0019](0019-unidirectional-one-to-many.md) (key-owning collections),
  [ADR-0021](0021-enum-mappings.md) (enum storage and DDL),
  [ADR-0022](0022-explicit-reference-state.md) (explicit `Reference<T, TId>`),
  [ADR-0023](0023-session-context-and-repositories.md) (`SessionContext`, `[Aggregate]`, `[Sql]`),
  [ADR-0024](0024-owner-version-on-collection-change.md) (owner version guards),
  [ADR-0026](0026-composite-keys.md) (composite keys),
  [ADR-0027](0027-jsonb-columns.md) (`jsonb` columns),
  [ADR-0029](0029-schema-validation.md) (schema validation),
  [ADR-0031](0031-evict-clear-contains.md) (`Evict`, `Clear`, `Contains`),
  [ADR-0032](0032-read-only-entities.md) (read-only entities and `Mutable(false)`),
  [ADR-0033](0033-stateless-session.md) (stateless session and slice `#142` `unnest` updates).
- **Evidence:** the code at `72d3fbb` (`origin/main` on branch `docs/93-tph-inheritance-adr`).
  NHibernate 5.7.1 behaviours marked **pinned** below are verified by executable PostgreSQL probes
  in `tests/Torpor.Reference.NHibernate/Inheritance/` (`InheritanceReference.cs` and
  `PaymentMapping.cs`).

## Context

Torpor today maps every entity as a flat, single-class table. Inherited members can be reused on
one concrete class through `DeclaredOn<TBase>()`, as documented in
`src/Torpor/Mapping/ClassMapping.cs:L96-L103` and implemented in
`src/Torpor.Generators/Mapping/Reading/MappingReader.cs:L1718-L1762`, but there is no
polymorphic mapping: a session cannot store `CardPayment` and `WirePayment` in one `payments`
table, hydrate the right runtime subtype from a discriminator column, or query `Payment`
polymorphically.

The current architecture at `72d3fbb` encodes the single-class assumption in ten places:

1. **Generator reading and emission.** `MappingGenerator`
   (`src/Torpor.Generators/MappingGenerator.cs:L13-L23`) composes `MappingPipeline` and
   `ContextPipeline`. `MappingPipeline.Register`
   (`src/Torpor.Generators/Mapping/MappingPipeline.cs:L49-L166`) and
   `MappingPipeline.IsMappingCandidate` (`MappingPipeline.cs:L259-L264`, also called by
   `MappedFields.Candidates` at `src/Torpor.Generators/Mapping/MappedFields.cs:L128-L133`) read
   only `ClassMapping<TEntity>` candidates, require `Table` and `Id` on every mapping
   (`src/Torpor.Generators/Mapping/Reading/MappingReader.cs:L122-L137`), store a flat
   value-equal `EntityMap` (`src/Torpor.Generators/Mapping/EntityMap.cs:L22-L38`), and emit one
   `<Stem>Snapshot` / `<Stem>Persistence` pair
   (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:L16-L119`), one
   `<Stem>Columns` class (`src/Torpor.Generators/Mapping/Emission/ColumnsEmitter.cs:L7-L132`), and
   one `TorporMappings` registry
   (`src/Torpor.Generators/Mapping/Emission/MappingRegistryEmitter.cs:L23-L120`).
   `MappingDiagnostics` (`src/Torpor.Generators/Mapping/Reading/MappingDiagnostics.cs:L693-L710`)
   currently ends at `TORP0136`; ADR-0033 reserved `TORP0140`–`TORP0144`.
   `TorporNames.IsClassMapping` (`src/Torpor.Generators/Mapping/Reading/TorporNames.cs:L98-L99`)
   recognizes only ``ClassMapping`1``.
2. **Catalog, slots and shapes.** `EntitySlot<TEntity>`
   (`src/Torpor/Sessions/EntitySlot.cs:L14-L18`) assigns one process-global array index per CLR
   type. `MappingCatalog.Add<TPersistence, TEntity, TId, TSnapshot>`
   (`src/Torpor/Sessions/MappingCatalog.cs:L198-L223`) stores one `EntityModel` per slot.
   `CompiledCatalog` (`src/Torpor/Sessions/CompiledCatalog.cs:L23-L48`, `L316-L324`, `L364-L400`)
   assumes one `CompiledEntity` per slot. `EntityShape` (`src/Torpor/Sql/EntityShape.cs:L18-L45`,
   `L98`) describes one table, one ordered column array, one key, one optional version, one
   optional tenant and at most one `OwnerKeyColumns`.
3. **Statements and updates.** `EntityStatements`
   (`src/Torpor/Sessions/EntityStatements.cs:L27-L145`, `L202-L209`, `L244-L261`) renders one
   `SelectById`, one `Insert`, one `Delete`, one `FullUpdate` (excluding key, version and tenant
   via `UpdatableColumnsOf`), on-demand `SelectByIdLocked`, and up to `MaxCachedUpdates = 64`
   partial `UPDATE` texts. `EntityStatementSyntax.ValidateUpdatableOrdinal`
   (`src/Torpor/Sql/Syntax/EntityStatementSyntax.cs:L204`, `L271`, `L313-L346`) guards key,
   version and tenant ordinals only.
4. **Identity map and tracker.** `EntityTrackers`
   (`src/Torpor/Sessions/Tracking/EntityTrackers.cs:L17-L78`) indexes `_bySlot` directly by
   `EntitySlot<TEntity>.Index`, creating an independent `EntityTracker` and
   `EntityEntryTable<TEntity, TId, TSnapshot>`
   (`src/Torpor/Sessions/Tracking/EntityEntryTable.cs:L21-L65`) per CLR type. If `Payment` and
   `CardPayment` got separate entry tables, loading the same row through both would create two
   tracked instances for one row and break unit-of-work identity.
5. **Session entry points.** `Session.Get`, `Session.Add`, `Session.Delete`, `Session.Contains`,
   `Session.Evict`, `Session.IsReadOnly`, `Session.SetReadOnly`, and `Session.Query`
   (`src/Torpor/Sessions/Session.cs:L195-L215`, `L230-L265`, `L494-L556`, `L758-L767`) call
   `_trackers.For<TEntity>()` or `_trackers.ExistingFor<TEntity>()`. `Session.Clear`
   (`src/Torpor/Sessions/Session.cs:L558-L567`) calls `_trackers.Clear()`, which walks
   `_flushOrder`. `EntityTracker.ReadOnly.cs`
   (`src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs:L84-L100`, `L162-L212`) and
   `EntityTracker.Evict` (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1175-L1201`) operate
   on one tracker's entry table.
6. **Stateless session and `unnest` updates.** `StatelessSession`
   (`src/Torpor/Sessions/Stateless/StatelessSession.cs:L175-L268`) writes directly via
   `StatelessWrites<TEntity, ...>`
   (`src/Torpor/Sessions/Stateless/StatelessWritesOfEntity.cs:L21-L100`, `L361-L378`). Slice 8
   (`#142`) of ADR-0033 added `IEntityPersistence.SupportsUpdateSlices` and `BindUpdateSlices`
   (`src/Torpor/Sessions/IEntityPersistence.cs:L183-L207`), emitted once per mapping
   (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:L1211-L1242`) and executed via
   `ColumnArrayUpdateStatement` (`src/Torpor/Sql/Syntax/ColumnArrayUpdateStatement.cs:L19-L65`)
   and `ColumnArrayUpdateExecution`
   (`src/Torpor/Sessions/Stateless/ColumnArrayUpdateExecution.cs:L35-L100`).
   `StatelessWriteSender.TryColumnArrayUpdate`
   (`src/Torpor/Sessions/Stateless/StatelessWriteSender.cs:L272-L297`) requires `Count >= 2`.
   A single `ColumnArrayFullUpdate` SQL cannot update mixed concrete subtypes without overwriting
   sibling columns or mismatching slice layouts.
7. **Criteria and native SQL.** `CriteriaDefinition<TEntity>`
   (`src/Torpor/Sessions/Queries/Criteria/CriteriaDefinition.cs:L11-L55`),
   `CriteriaCommandShape` (`src/Torpor/Sessions/Queries/Criteria/CriteriaCommandShape.cs:L12-L36`),
   `CriteriaRenderContext` (`src/Torpor/Sessions/Queries/Criteria/CriteriaRenderContext.cs:L9-L45`),
   `CriteriaCommandBuilder.Fill`
   (`src/Torpor/Sessions/Queries/Criteria/CriteriaCommandBuilder.cs:L119-L143`), and
   `SelectShape<TEntity>` (`src/Torpor/Sessions/Queries/Criteria/SelectShape.cs:L11-L40`) select
   every column of `EntityShape` with no discriminator predicate. `Column<TEntity, TValue>`
   (`src/Torpor/Sessions/Queries/Criteria/Column.cs:L13-L35`), `Association<TEntity>`
   (`src/Torpor/Sessions/Associations/Association.cs:L13-L53`), and `IdentifierCriteria.Eq`
   (`src/Torpor/Sessions/Queries/Criteria/IdentifierCriteria.cs:L27-L32`) are invariant in
   `TEntity`. `Criterion.ValidateShape`
   (`src/Torpor/Sessions/Queries/Criteria/Criterion.cs:L19-L25`)
   and `Order.Validate` (`src/Torpor/Sessions/Queries/Criteria/Order.cs:L23`) require
   `ReferenceEquals(owner, shape)`. `SqlQuery.AddEntity<TEntity>`
   (`src/Torpor/Sessions/Queries/SqlQuery.cs:L110-L139`) and `SqlEntityQuery<TEntity, TRows>`
   (`src/Torpor/Sessions/Queries/SqlEntityQuery.cs:L28-L55`) bind rows directly through one
   entity's tracker or untracked row reader.
8. **Associations and guards.** `FlushRanks`
   (`src/Torpor/Sessions/Tracking/FlushRanks.cs:L17-L78`) and `CollectionEdges`
   (`src/Torpor/Sessions/Associations/CollectionEdges.cs:L25-L60`, `L93-L213`, `L316-L329`) key
   lookup dictionaries by exact `EntityModel.EntityType`. `ReferenceFetch`
   (`src/Torpor/Sessions/Loading/ReferenceFetch.cs:L21-L55`) reads targets through
   `_scope.Targets.Read<TTarget, TId>`. `CollectionFetch<TChild>.TryAddOwner`
   (`src/Torpor/Sessions/Loading/CollectionFetchOfT.cs:L113-L126`) reads the owner's collection
   field directly. `SessionCollectionLoader`
   (`src/Torpor/Sessions/Loading/SessionCollectionLoader.cs:L19-L55`) loads children via
   `CollectionSelects` / `CollectionArraySelects` with no discriminator filter. `OwnerGuards`
   (`src/Torpor/Sessions/Tracking/OwnerGuards.cs:L18-L60`) tracks `VersionDue` on one entry table.
9. **Multi-tenancy and schema validation.** `ColumnOwnership`
   (`src/Torpor/Sessions/Tracking/EntityOwnership.cs:L50-L98`) verifies the tenant column before
   reading the key, and `SessionOpeningPolicy`
   (`src/Torpor/Sessions/MultiTenancy/SessionOpeningPolicy.cs:L35-L55`) routes one provider per
   database. `CompiledCatalog.ExpectedTables`
   (`src/Torpor/Sessions/CompiledCatalog.cs:L118-L202`) marks every shape column with
   `ComparesNullability: true`, and `SchemaComparer.CompareColumn`
   (`src/Torpor/Sql/Schema/SchemaComparer.cs:L278-L299`) flags both `ColumnAllowsNull` and
   `ColumnRejectsNull` symmetrically. Under TPH, a non-nullable C# member on a subclass maps to a
   database column that **must** accept `NULL` for rows of sibling types.
10. **Session contexts.** `AggregateAttribute`
    (`src/Torpor/Contexts/AggregateAttribute.cs:L12-L29`),
    `AggregateRules` (`src/Torpor.Generators/Contexts/Binding/AggregateRules.cs:L13-L70`),
    `KnownEntity.Of` (`src/Torpor.Generators/Contexts/KnownEntity.cs:L12-L13`),
    `ContextEntity.Of` (`src/Torpor.Generators/Contexts/ContextEntity.cs:L55-L81`),
    `RepositoryForwarders.Of`
    (`src/Torpor.Generators/Contexts/Binding/RepositoryForwarders.cs:L20-L99`),
    `ContextBinder.BindRepository`
    (`src/Torpor.Generators/Contexts/Binding/ContextBinder.cs:L123-L148`), and `BoundRepository`
    (`src/Torpor.Generators/Contexts/Binding/BoundRepository.cs:L14-L41`) derive everything
    strictly from `EntityMap`.

This ADR specifies **table-per-hierarchy (TPH)** inheritance — NHibernate's single-table
`ClassMapping<T>` + `Discriminator` + `SubclassMapping<T>` strategy — with zero runtime
reflection, full Native AOT support, a single identity map per hierarchy root, and clean
composition with every existing ADR listed above.

## Decisions

### 1. Mapping DSL: `Discriminator`, `DiscriminatorValue`, and `SubclassMapping<TSub>`

#### 1.1 Evaluating `SubclassMapping<TSub>` vs inline `Subclass<TSub>(...)`

| Criterion | Separate `SubclassMapping<TSub>` (chosen) | Inline `Subclass<TSub>(...)` in `ClassMapping<TRoot>` |
|---|---|---|
| NHibernate familiarity | Exact match to NHibernate mapping-by-code `SubclassMapping<T>` | Departs from NHibernate's class-per-entity mapping style |
| Incremental Roslyn caching | Editing one subtype re-reads only that subtype's syntax node in `ReadMappings`; unchanged siblings stay cached (`MappingPipeline.cs:L52-L60`) | Editing any subtype invalidates the entire root mapping and re-reads every subtype |
| Generator pipeline fit | Mirrors `ReferenceResolver.Resolve` (`MappingPipeline.cs:L62-L98`): read independently, then join in one deterministic `ResolveHierarchies` step | Simpler read step, no cross-file join needed |
| Source organization | Subtypes live in cohesive, small files alongside or separate from the root mapping | Wide hierarchies bloat one constructor body |
| Native AOT / closure | Closed at compile time within the **same assembly** as `ClassMapping<TRoot>` | Closed at compile time within one file |

**Decision:** Use **separate `SubclassMapping<TSub>`** classes, matching NHibernate
mapping-by-code. All mappings of a hierarchy must reside in the **same mapping assembly** as
`ClassMapping<TRoot>`, because the generated root persistence compiles a closed discriminator
`switch` with zero reflection. Cross-assembly subclassing is rejected (`TORP0153`).

#### 1.2 Root and subclass syntax

```csharp
public sealed class PaymentMapping : ClassMapping<Payment>
{
    public PaymentMapping()
    {
        Schema("billing");
        Table("payments");
        Id<PaymentId>("_id").Column("id").ConvertedBy<PaymentIdConverter, Guid>();
        Discriminator<PaymentKind>("payment_kind").AsString(EnumNaming.SnakeCase);
        Version<uint>("_xmin").Column("xmin").Generated(VersionGeneration.Always);
        TenantId<TenantId>("_tenantId").ConvertedBy<TenantIdConverter, Guid>();
        Property(p => p.Amount);
        // Required whenever Payment is concrete (even with zero subclasses):
        // DiscriminatorValue(PaymentKind.Generic);
    }
}

public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
{
    public CardPaymentMapping()
    {
        DiscriminatorValue(PaymentKind.Card);
        Field<string>("_lastFour").Column("last_four");
        ManyToOne<CardNetwork, CardNetworkId>("_network").Column("card_network_id");
    }
}

public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
{
    public CreditCardPaymentMapping()
    {
        DiscriminatorValue(PaymentKind.CreditCard);
        Field<int>("_installments").Column("installments");
    }
}

public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
{
    public WirePaymentMapping()
    {
        DiscriminatorValue(PaymentKind.Wire);
        Field<string>("_iban").Column("iban");
    }
}
```

- **Parent resolution without an extra type argument:** `SubclassMapping<TSub>` takes only
  `TSub`, identical to NHibernate's `SubclassMapping<T>`. During `ResolveHierarchies`, the
  generator walks `TSub.BaseType` across all mappings in the compilation to attach `TSub` to its
  nearest mapped ancestor (`TParent`) and root (`TRoot`).
  - Zero mapped `ClassMapping<TRoot>` ancestor: `TORP0150`.
  - Root `ClassMapping<TRoot>` lacks `Discriminator`: `TORP0151`.
  - An entity has both `ClassMapping<T>` and `SubclassMapping<T>`, or multiple
    `SubclassMapping<T>`: `TORP0156`.
  - A `SubclassMapping<TSub>` calls `Table`, `Schema`, `Id`, `ComponentAsId`, `Version`,
    `TenantId`, `Mutable` or `Discriminator`: `TORP0157`. Those belong solely to the root.
- **Cross-assembly detection (`TORP0153`):** when `ResolveHierarchies` finds no in-assembly
  `ClassMapping<TRoot>` ancestor for `TSub` (and no rejected root matching an ancestor), it runs
  a fallback lookup against the compilation's referenced assemblies via `CompilationProvider` to
  check whether an ancestor type is mapped by a `ClassMapping<T>` in a referenced assembly. If
  found, it emits `TORP0153` instead of `TORP0150`. Valid in-assembly hierarchies never run this
  referenced-assembly scan.
- **Pipeline ordering and rejected roots:** `MappingPipeline` runs
  `ReadMappings -> ResolveHierarchies -> ResolveReferences`. Both
  `MappingPipeline.IsMappingCandidate`
  (`MappingPipeline.cs:L259-L264`) and `MappedFields.Candidates` (`MappedFields.cs:L128-L133`)
  recognize `SubclassMapping` alongside `ClassMapping` so subclass mappings are discovered and
  their backing fields participate in unused-field suppression. Like `rejected` in
  `MappingPipeline.cs:L70-L78`, a rejected root `ClassMapping<TRoot>` stays in a `rejectedRoots`
  set collected inside `HierarchyResolver.ResolveAll`, suppressing cascading
  `TORP0150`/`TORP0151` on its subclasses.
- **Incremental caching equality:** `SubclassMap` is a value-equal record containing only
  strings, primitives, enums, `EquatableArray`, and value-equal mapping records (including
  `SourceSpan?`) — zero `Location` or Roslyn `ISymbol` references. Editing `WirePaymentMapping`
  re-reads only `WirePaymentMapping` (siblings stay cached in `ReadMappings`). Note that because
  canonical subtype ordering groups columns by metadata name, adding or removing a column in
  `WirePaymentMapping` can shift ordinals of later-ordered sibling subtypes and re-emit their
  `<SubStem>Columns`; editing the root `PaymentMapping` re-emits every `<SubStem>Columns` because
  inherited columns are re-emitted on each.
- **Discriminator column is persistence-only (shadow column):** it is not mapped to a CLR field
  or property on `TRoot`, holds no snapshot slot, and is never mutated. The CLR runtime type is
  already the discriminator in memory; storing a second copy would risk disagreement (the same
  principle as ADR-0022).
- **Supported discriminator types (`TDisc`):** `string`, `int`, `char`, and enums stored via
  ADR-0021 (`AsInteger()` default, `AsString(EnumNaming)` / custom names, and
  `AsNativeEnum(typeName, ...)` reusing `EnumStorageReader`). Other types (`bool`, `Guid`,
  `decimal`, `byte[]`, custom classes, etc.) are rejected (`TORP0152`). `DiscriminatorValue` must
  be a compile-time constant assignable to `TDisc` (`TORP0160`), and unique among all concrete
  types in the hierarchy (`TORP0161`).
- **Abstract vs concrete, sealed vs unsealed:**
  - **Abstract root** (`abstract class Payment`): must **not** call `DiscriminatorValue`
    (`TORP0155`); cannot be inserted directly.
  - **Concrete root with `Discriminator`** (`class Payment`, even with zero mapped subclasses):
    **must** call `DiscriminatorValue` (`TORP0154`); may be unsealed and inserted directly.
  - **Abstract intermediate** (`abstract class ElectronicPayment : Payment`): mapped with
    `SubclassMapping<ElectronicPayment>`, must **not** call `DiscriminatorValue` (`TORP0155`).
    Shared mapped columns/associations live here; `Query<ElectronicPayment>()` filters
    `WHERE disc IN (<concrete descendant values>)`.
  - **Concrete intermediate** (`class CardPayment : Payment` with `CreditCardPayment` deriving
    from it): unsealed, **must** call `DiscriminatorValue` (`TORP0154`). May be inserted directly;
    `Query<CardPayment>()` filters `WHERE disc IN ('card', 'credit_card')`.
  - **Sealed leaf** (`sealed class WirePayment : Payment`): **must** call `DiscriminatorValue`
    (`TORP0154`). `Query<WirePayment>()` filters `WHERE disc = 'wire'`.
  - **Hierarchy with no concrete mapped type** (abstract root, zero concrete subclasses): rejected
    (`TORP0162`).
  - **Unmapped CLR subclasses:** allowed in C#, but passing an unmapped CLR subtype to `Add`,
    `Delete`, `SetReadOnly`, `Insert`, `Update`, or `AttachLoaders` throws
    `InvalidOperationException` via `TypeTagOf(entity)` rather than silently slicing it to its
    base class.
  - **Non-TPH unsealed entities:** unchanged. Existing flat `ClassMapping<T>` with no
    `Discriminator` keeps working with `DeclaredOn<TBase>()`.
- **Naming and duplicate members:** `SubclassMapping<TSub>` enforces the same `Mapping` suffix
  (`TORP0011`), non-generic non-partial non-nested class rules, and parameterless constructor
  rules as `ClassMapping<T>`. It emits `<SubStem>Columns.g.cs` and `<SubStem>Associations.g.cs`
  (when associations exist), with no separate persistence or snapshot file. `TORP0008`
  (`MappingDiagnostics.cs:L73-L80`) is checked **per inheritance chain** (root + ancestors +
  `TSub`), so sibling subtypes may independently declare private `_code` fields mapped to
  distinct columns (e.g. `card_code` vs `wire_code`).
- **Mapping `Mutable(false)`:** declared on the root only (`ADR-0032`); applies to the entire
  hierarchy (every subtype is immutable, keeps an empty snapshot, and refuses `SetReadOnly(false)`).
- **Discriminator column naming:** `Discriminator<TDisc>("payment_kind")` requires an explicit
  column name so SQL stays visible, matching `Column("...")`. It may not collide with any mapped
  column (`TORP0158`).
- **Duplicate columns across subclasses:** two sibling subclasses mapping the same physical column
  name are rejected (`TORP0158`). Shared columns belong on the common ancestor mapping, keeping
  `EntityShape` 1-to-1 with physical columns.

### 2. Schema and nullability (ADR-0029)

All classes in a hierarchy share the root's single `Schema` and `Table`.

| Column origin | C# member nullability | Required database nullability | ADR-0029 check |
|---|---|---|---|
| Root (`TRoot`) | non-nullable | `NOT NULL` | `ColumnAllowsNull` if DB allows `NULL` |
| Root (`TRoot`) | nullable | `NULL` allowed | `ColumnRejectsNull` if DB is `NOT NULL` |
| Discriminator | persistence-only | `NOT NULL` | `ColumnAllowsNull` if DB allows `NULL` |
| Subtype (`TSub`, incl. intermediate) | non-nullable | **`NULL` allowed** | `ColumnRejectsNull` if DB is `NOT NULL`; **`NULL` passes** |
| Subtype (`TSub`, incl. intermediate) | nullable | `NULL` allowed | `ColumnRejectsNull` if DB is `NOT NULL`; `NULL` passes |

Why subtype columns must be DB-nullable even when the C# field is non-nullable: inserting a
`WirePayment` writes no value for `CardPayment.last_four`, so a `NOT NULL` constraint on
`last_four` rejects every sibling `INSERT`.

**Explicit layer decision (`PersistenceEmitter.cs:L301-L316` vs
`CompiledCatalog.cs:L118-L202`):**

- **Generated `ColumnDefinitions`** (`IEntityPersistence.ColumnDefinitions`) retain each C#
  member's declared nullability (faithful to `ColumnDefinition.cs:L24`) and mark the
  discriminator column `isNullable: false`.
- **`CompiledCatalog.ExpectedTables()`** applies the relational TPH nullability contract using
  `EntityShape.RootColumnCount` and `EntityShape.DiscriminatorOrdinal`:
  - `ordinal < shape.RootColumnCount`: keep `definitions[ordinal]` unchanged
    (`ComparesNullability: true`).
  - `ordinal == shape.DiscriminatorOrdinal`: emit `definitions[ordinal].For(name, isNullable:
    false)` (`ComparesNullability: true`).
  - `ordinal > shape.DiscriminatorOrdinal`: emit `definitions[ordinal].For(name, isNullable:
    true)` (`ColumnDefinition.cs:L90`, `ComparesNullability: true`).
- Thus, a `NOT NULL` subtype column in PostgreSQL triggers `ColumnRejectsNull`, while a nullable
  subtype column passes — **never** flagged as `ColumnAllowsNull`, even when the C# member on
  `TSub` is non-nullable.
- If a row whose discriminator matches `CardPayment` nevertheless contains SQL `NULL` in a
  non-nullable `CardPayment` member, hydration throws `InvalidOperationException` immediately
  (same runtime contract as any corrupt `NULL` in a non-nullable column today).
- `UnmappedRequiredColumn` (`SchemaComparer.cs:L231-L241`) works automatically because the single
  `ExpectedTable` holds the union of root, discriminator, and subtype columns. The exception is the
  owner key of a key-owning `OneToMany<TSub>`: it is a mapped column that only some rows write, so
  it is reported when it is `NOT NULL` without a default (§4.2).
- Enum discriminators reuse `MappingCatalog.EnumColumns` and ADR-0021's `MissingEnumType`,
  `EnumTypeLabels`, `MissingEnumConstraint` and `EnumConstraintValues` checks unchanged,
  attached to the root table.
- Optional PostgreSQL conditional constraints such as
  `CHECK ((payment_kind <> 'card') OR (last_four IS NOT NULL))` are left to application
  migrations and are not required or parsed by `ValidateSchemaAsync`.

### 3. Hydration, writes, and Native AOT (zero reflection)

The generator emits **one** `<RootStem>Persistence` implementing
`IEntityPersistence<TRoot, TId, <RootStem>Snapshot>` (zero reflection, zero `Activator`, zero
expression compilation, and `[UnsafeAccessor]` field access per ADR-0001).

#### 3.1 Shape, type tags, and snapshot

- **Public `EntityShape` additions:**
  - `public int RootColumnCount { get; }` (equals `ColumnCount` for flat entities; equals `R` for
    a TPH hierarchy).
  - `public int DiscriminatorOrdinal { get; }` (`-1` for flat entities; equals `R` for a TPH
    hierarchy).
- **Shape column order:**
  1. Root columns (identifier, tenant, version, root fields/components/references): `0 .. R-1`.
  2. Discriminator column: `D = R`.
  3. Subtype columns grouped by subtype in canonical metadata-name order: `D+1 .. N-1`.
- **Type tags:** the generator assigns a `byte` constant `TypeTag` to each concrete mapped type
  (`0` for concrete root or first concrete subclass, `1..K-1` for the rest; max 255 concrete
  types per hierarchy, refused above that with `TORP0163`). `TypeTagOf(TRoot entity)` compares
  `entity.GetType()` **exactly** with each concrete type, so a CLR subtype that nothing maps throws
  `InvalidOperationException` instead of being written as its mapped base.
- **Snapshot (`<RootStem>Snapshot`) and member disambiguation:**
  - If `Mutable(false)` on root: empty struct (same as `PersistenceEmitter.cs:L97-L102`).
  - Otherwise: a `readonly struct` containing the type tag `__typeTag`, root member fields
    (unchanged names), and one field per subtype member, `__s{subtypeIndex}_{member.Name}`, where
    the index is that of the declaring subtype in canonical order, abstract subtypes included. The
    prefix `__` grows by `_` until no root member starts with it, so a root member can never
    collide. Qualifying subtype fields prevents `CS0100`/`CS0102` when two sibling subtypes
    declare `_code`.
  - **`new` shadowing is refused today:** a subtype member whose accessor name matches one of its
    ancestors, compared without letter case, is `TORP0008`, whether or not the class hides the
    member with `new`.
  - **Do not use `[StructLayout(LayoutKind.Explicit)]`** to overlap subtype fields: CoreCLR and
    Native AOT reject overlapping object references with value types or mismatched offsets. Flat
    fields are GC-safe, zero-allocation, and trivial to compare.

#### 3.2 `Hydrate`, `WrongClassException`, and `Refresh`

- **`WrongClassException`** (`Torpor.Sessions.WrongClassException : InvalidOperationException`):
  new public sealed exception (named after NHibernate's `WrongClassException`, inheriting
  `InvalidOperationException` just like `ObjectNotFoundException` at
  `src/Torpor/Sessions/ObjectNotFoundException.cs:L10` because Torpor has no
  `HibernateException` base class). Properties: `Type RootType`, `Type? ExpectedType`,
  `object Identifier`, `object? DiscriminatorValue`.
- **`ReadId(reader, columns)`:** reads only the root's key columns (unchanged).
- **`Hydrate(reader, columns, id)`:** reads the discriminator at `columns[D]` using the typed
  getter (or ADR-0021 `EnumConversion.ReadCall` for enum discriminators; throws
  `WrongClassException` on `NULL` or unknown value), switches on compile-time constants, creates
  the concrete instance with `new` (via `[UnsafeAccessor]` constructor helper emitted in
  `WriteAccessors` at `PersistenceEmitter.cs:L1458-L1475`), fills root members then **only** that
  concrete type's own and inherited members, and returns it as `TRoot`. Sibling columns are never
  read.
- **`Refresh(entity, reader, columns)`:** reads the discriminator and verifies it equals the
  constant for `TypeTagOf(entity)`. A mismatch throws `WrongClassException` (an external writer
  mutated the immutable discriminator; NHibernate 5.7.1 instead filters by discriminator and
  leaves the instance unchanged — **pinned** in
  `InheritanceReference.RefreshAfterExternalDiscriminatorChangeLeavesInstanceUnchanged`).
  Otherwise refreshes root members plus that concrete type's chain only.
- **`Capture(entity)` and `Changes(entity, in snapshot)`:** switch on `TypeTagOf(entity)`, which
  compares runtime types exactly, capturing/comparing only root members plus that subtype's chain.
  `Changes` returns a `ColumnSet` containing only those ordinals — never the discriminator
  ordinal. If `snapshot.__typeTag != TypeTagOf(entity)`, throws `InvalidOperationException`.

#### 3.3 `INSERT`, `UPDATE`, `DELETE`, `EntityStatements`, and `IEntityPersistence`

`EntityStatements` (internal) adds per-`TypeTag` statement slots when a hierarchy is registered
(flat entities keep their single slot unchanged):

- **`InsertFor(byte typeTag)`:** pre-rendered `INSERT` listing only `root columns + discriminator
  + concrete subtype chain columns`. The discriminator is bound as a parameter carrying the
  subtype's compile-time constant (reusing the exact same binder path for `string`, `int`, `char`,
  and ADR-0021 native enums). For a key-owning child (ADR-0019), the owner key columns append
  **only on `TypeTag`s inside `edge.Child`'s subtree** (see §4.2), and
  `StatelessWritesOfEntity.RefuseInsert` (`StatelessWritesOfEntity.cs:L349-L359`) checks membership
  in `edge.Child`'s subtree per `TypeTag` so siblings are not refused (Slice 5).
- **`Update(ColumnSet changes, VersionWrite version)`:** already keyed by `ColumnSet`
  (`EntityStatements.cs:L35-L36`). `EntityStatements.UpdatableColumnsOf`
  (`EntityStatements.cs:L244-L261`) and `EntityStatementSyntax.ValidateUpdatableOrdinal`
  (`EntityStatementSyntax.cs:L204`, `L271`, `L313-L346`) exclude `shape.DiscriminatorOrdinal`,
  so no tracked or stateless `UPDATE` ever mutates the discriminator.
- **`FullUpdateFor(byte typeTag)`:** rendered on first use per concrete `typeTag` (outside the
  `MaxCachedUpdates = 64` cache). Sets only that concrete type's updatable columns (never
  sibling columns, never the discriminator).
- **`Delete` / `SelectById` / `SelectByKeys` / `SelectByIdLocked`:** single root statement
  shared by every subtype (`SelectByIdLocked` at `EntityStatements.cs:L202-L209`) because key,
  version, and tenant live on `TRoot`.
- **`IEntityPersistence` member split:**
  - **Root-only members (unchanged, operate on `TRoot` fields):** `BindId`, `BindVersion`,
    `RefreshVersion`, `MatchesRowVersion`, `AdvanceVersion`, `AcceptGeneratedVersion`,
    `AcceptInsertedVersion`, `VerifyGeneratedVersion`, and `FillTenant`.
  - **Polymorphic members (dispatch on `TypeTagOf(entity)`, the exact runtime type):**
    `AttachLoaders` (`WriteAttachLoaders`, `WriteCollectionChecks`, `WriteCollectionAttachments`
    at `PersistenceEmitter.cs:L1140-L1190`), `BindUpdate` (validates every ordinal in `changes`
    belongs to `TypeTagOf(entity)` — rejecting sibling ordinals with
    `ArgumentOutOfRangeException`), `Verify` (`MappingVerificationWriter.WriteVerify` /
    `WriteProbes` at `MappingVerificationWriter.cs:L47-L112`, called from
    `PersistenceEmitter.cs:L1421-L1436`), `EnsureTenant`, and `CascadeCollections`.
  - **Additive `static virtual` members (safe defaults for flat entities, zero emission overhead
    when unused):**
    - `static virtual int ConcreteTypeCount => 1;`
    - `static virtual byte TypeTagOf(TEntity entity) => 0;`
    - `static virtual ColumnSet InsertColumnsFor(byte typeTag) => default;`
      (the subtype columns of the `INSERT` of that tag, which `EntityStatements` renders
      `InsertFor` from).
    - `static virtual void VerifyTypeTag<TColumns>(DbDataReader reader, TColumns columns, TId id,
      byte expectedTag, Type expectedType) where TColumns : struct, IColumnMap { }`
      (throws `WrongClassException` when the discriminator of the row is not that of the tag).
    - `static virtual ColumnSet UpdatableColumnsFor(byte typeTag) => default;`
      (callers branch on `shape.DiscriminatorOrdinal >= 0`, using
      `EntityStatements.UpdatableColumns`
      for flat entities; generated TPH persistences override this and preserve the invariant
      `UpdatableColumns == UpdatableColumnsFor(0)` when `ConcreteTypeCount == 1`).
    - `static virtual void BindInsertFor(byte typeTag, TEntity entity, ParameterSink sink) =>
      throw new NotSupportedException(...);`
      (avoids `CS8926`, because `BindInsert` is `static abstract` at
      `IEntityPersistence.cs:L151`; callers call `TPersistence.BindInsert(entity, sink)` when
      `ConcreteTypeCount == 1`, or generated TPH persistences override both).
    - `static virtual bool IsInstanceOfTag(TEntity entity, byte expectedTag) => true;`
    - `static virtual bool SupportsUpdateSlicesFor(byte typeTag) => false;`
      (avoids `CS8926`: callers branch on `shape.DiscriminatorOrdinal >= 0` or check
      `TPersistence.SupportsUpdateSlices` when `ConcreteTypeCount == 1`; generated TPH
      persistences override both and preserve the invariant
      `SupportsUpdateSlices == SupportsUpdateSlicesFor(0)` when `ConcreteTypeCount == 1`).
    - `static virtual ColumnSliceLease BindUpdateSlicesFor(byte typeTag, ReadOnlySpan<TEntity>
      entities, Guid? tenant, DbParameterCollection parameters, IColumnArrayBinder binder) =>
      throw new NotSupportedException(...);`
  - **`SubclassModel` is the origin of a subclass's `DiscriminatorFilter`**, never a
    `System.Type` dispatch method on `IEntityPersistence`.

    Built in Slice 4: criteria read the filter through `CriteriaSource`, the projection of the
    model (the root shape and the filter) that a session factory builds once per mapped type.

    Built in Slices 4 and 5: the public, immutable `Torpor.Sessions.DiscriminatorFilter`
    (`Of(string[] | int[] | short[] | long[] | char[])` and `NativeEnum(databaseType, labels)`,
    one provider type per filter, non-empty, without duplicates, value equality that ignores
    order) and `MappingCatalog.AddSubclass<TRoot, TSub>(DiscriminatorFilter)`, which hands it to
    `SubclassModel`. The filter lists the values of every concrete type in the subtree of `TSub`
    and holds no column: the column is the root shape's `DiscriminatorOrdinal`.

    Built in Slice 4: `TorporMappings.AddTo` passes the filter in every call, computed from the
    laid-out hierarchy; an enum value goes through the storage converter that binds it. The
    parameterless overload is removed. An abstract subclass with no concrete type below it has no
    value to filter by and no row to read: it is not registered (`TORP0168`).
    `CompiledCatalog.Compile` refuses a filter whose provider type, or native enum type, is not
    that of the root's discriminator column, when the persistence describes its columns. Which
    values the filter lists stays the duty of a caller of `AddSubclass`.

#### 3.4 `IStatelessSession` writes, `UpdateMultiple` (`unnest`), and `InsertMultiple`

- **Unmapped CLR subtype guard:** `StatelessWritesOfEntity.Begin` and `TryBeginMany` call
  `TPersistence.TypeTagOf(entity)` for **every** `WriteKind` (`Insert`, `Update`, `Delete`)
  before any statement executes.
- **Per-`TypeTag` `RefuseUpdate`:** `StatelessWritesOfEntity.RefuseUpdate`
  (`StatelessWritesOfEntity.cs:L361-L378`) runs **per `TypeTag` present in the batch** rather
  than on the root alone. A concrete root with no updatable columns (and no version) does not
  block a batch whose rows are all subtypes that have updatable columns.
  `ColumnArrayUpdateStatement.Of` (`EntityStatementSyntax.cs:L301`) is guarded against empty
  assignments with no version.
- **Disabled column-array cache:** `_disabledColumnArraySources`
  (`EntityStatements.cs:L37-L38`) is keyed by `(DbDataSource, TypeTag)` (inside each
  `ConditionalWeakTable<DbDataSource, FallbackState>` entry, holding one bitset/`bool[]` per
  `TypeTag`), so an array rejection on one subtype never disables `unnest` on other subtypes.
- **Homogeneous `UpdateMultiple` batch** (all elements share one `TypeTag`, including any
  `UpdateMultiple<TLeaf>(leaves)`): runs **one** PostgreSQL `unnest` `ColumnArrayUpdateStatement`
  for that `TypeTag` (`ColumnArrayFullUpdateFor(typeTag)`), bound by
  `BindUpdateSlicesFor(typeTag, ...)`.
- **Mixed concrete subtypes in `UpdateMultiple<TRoot>(entities)`:**
  - All elements are validated and tenant-filled first, identically to
    `StatelessWritesOfEntity.cs:L155-L175`.
  - Elements are partitioned into per-`TypeTag` buckets, each storing `int[] originalIndices`
    alongside its entities.
  - Inside **one transaction** (the caller's transaction, or one implicit transaction started
    before the first bucket executes):
    - **Bucket size `1`:** a column-array update (`StatelessWriteSender.StrategyOf`) requires
      `Count >= 2`, so a single-element bucket runs one `FullUpdateFor(typeTag)` command inside
      the shared transaction rather than `unnest`.
    - **Bucket size `>= 2`:** runs one `unnest` `ColumnArrayUpdate` for that `TypeTag`.
    - **Fallback:** when `SupportsUpdateSlicesFor(typeTag)` is `false` or the driver rejects
      array binding locally, that bucket falls back to `BatchInTransaction` (or
      `StatementsInTransaction` when batching is disabled, per ADR-0033), passing
      `InTransaction: _transactions.Current is not null || _implicitTransaction.IsActive` so it
      stays inside the already-active implicit or user transaction.
  - **Multi-bucket `TryExecuteReader` caveat:** if bucket 1 already succeeded inside the
    transaction and bucket 2 throws `InvalidCastException` / `NotSupportedException` locally
    before writing to the wire (e.g. missing `EnableArrays()` on a subtype column type), bucket
    2 falls back cleanly inside the same transaction; pre-probing array support per
    `(DbDataSource, TypeTag)` avoids partial execution altogether if a custom `DbCommand` wrapper
    throws after sending bytes.
  - **Attribution:** bucket ordinal `k` maps through `originalIndices[k]` so
    `StaleAt(originalIndex)` and returned `xmin` versions always identify the exact input element.
    Across buckets, the session collects the **minimum stale `originalIndex`** (or raises each
    bucket's first stale index only after scanning all buckets) before throwing
    `StaleObjectStateException`, preserving `ColumnArrayUpdateExecution.VerifyOutcome`'s
    lowest-input-index promise instead of throwing in `TypeTag` bucket order.
- **Mixed `InsertMultiple<TRoot>`:** `InsertFor(typeTag)` differs per `TypeTag`, but the call is
  sent as a flat entity's: an insert checks no affected rows, so under `WriteBatching.Atomic`
  outside a transaction it is one `AtomicBatch` (all or nothing by that contract, with no `BEGIN`
  or `COMMIT`), and otherwise it uses `BatchInTransaction` (or `StatementsInTransaction` when
  batching is disabled). Each element is bound with `BindInsertFor(typeTag, entity, sink)`.
- **`SubtypeStatelessWrites<TRoot, TSub>` and `SubtypeUntrackedEntities<TRoot, TSub, TId>`:**
  thin adapters (see §4.1) satisfy invariant `StatelessWrites<TSub>` and
  `UntrackedEntities<TSub, TId>` while delegating to the root persistence and checking
  `entity is TSub` / `WrongClassException`.

  Built in Slice 6 (PR #169: `Get`, `Refresh`, `AddEntity`): `SubtypeUntrackedEntities`, which
  gives `Refresh`/`RefreshAsync` of a subtype, with and without a lock. A refresh whose row has
  another class throws `WrongClassException` and leaves the instance unchanged; a missing row
  throws `ObjectNotFoundException`. Slice 4 adds the criteria predicate over it, for stateless
  subtype queries and native queries.

**Built in Slice 6 (runtime).** Where the code differs from the text above, this is what it does:

- A subclass has no `SubtypeStatelessWrites` deriving from `StatelessWrites<TSub>`. Admission is
  its own contract, `IStatelessAdmission<TEntity>`; `SubtypeStatelessAdmission<TRoot, TSub>`
  implements it and the root's source writes, so no adapter repeats the members that send.
- The type tag stays a `byte`, as §3.1 and the `IEntityPersistence` surface have it, rather than
  a value object.
- `RefuseInsert` refuses by the root when the collection's member type is the root. When it is one
  subtype, Slice 5 narrowed it to that subtree (see §4).
- A mixed `InsertMultiple` needs no transaction of its own: statement texts that differ do not
  change the all-or-nothing guarantee of an atomic batch. Under `WriteBatching.Atomic` a returned
  version that fails conversion therefore discards the session, the insert being committed, as
  for a flat entity.
- What a kind of write is refused for is checked before the caller's `Count` is read, for a
  subclass too (`StatelessWrites<TEntity>.TryBeginFrom`).
- The guard and the per-`TypeTag` update refusal run as each element is admitted
  (`StatelessWritesOfEntity.AdmitType`, overridden by `HierarchyStatelessWrites`), from `Begin`
  and `TryBeginCounted`. The root-level refusal stays: the root's columns are those of every
  type, so it applies only to a hierarchy in which no type has a column to set.
- A mixed `UpdateMultiple` is bucketed (`TypeBucketedUpdateExecution`) when batching is
  enabled, the driver binds arrays, and at least one type has two or more rows that can go as
  column arrays. Otherwise it takes the ordinary path of a flat entity: one batch, or one
  statement per element.
- A stale bucket does not stop the later ones; the lowest input index is thrown after the last
  bucket. Any other failure stops at once.
- Array support is **not** pre-probed per `(DbDataSource, TypeTag)`.
- A stateless `Get<TSub>` checks `entity is TSub` after hydrating the root, so a row of a
  descendant of `TSub` is returned. `VerifyTypeTag` compares one exact concrete tag and would
  refuse it.
- A stateless `Query<TSub>()` reads through the same `SubtypeUntrackedEntities` as `Get`,
  `Refresh` and `AddEntity<TSub>()`, with the discriminator predicate of §5.
- `EntityStatements.FullUpdate` and `ColumnArrayFullUpdate` throw for a hierarchy, which has
  only the per-`TypeTag` statements.
- The generator emits `SupportsUpdateSlicesFor` and `BindUpdateSlicesFor` for each concrete type
  whose columns can be bound as arrays, so a generated hierarchy updates as a hand-written one
  does. The PostgreSQL scenarios of Slice 6 run over hand-written persistences and over a
  generated hierarchy. They cannot show that each returned version reached its own object, since
  one transaction gives every row the same `xmin`; a scripted test pins that.

### 4. Session identity map and associations

#### 4.1 Single identity map, `SubtypeTracker`, and root `EntityShape` reuse

`EntitySlot<TSub>` stays a process-global index for O(1) lookup, **but a subclass owns no
`EntityEntryTable` and no second root tracker**:

- **`MappingCatalog.AddSubclass<TRoot, TSub>(...)`** registers a `SubclassModel` at
  `EntitySlot<TSub>.Index` (calling `_conversions.AddEntity<TSub>()`) pointing to
  `RootSlot = EntitySlot<TRoot>.Index`.
- **Exact root `EntityShape` reuse:** `SubclassModel` reuses the **exact root `EntityShape`
  instance** (no separate shape view) and stores `DiscriminatorFilter` separately. That
  preserves `ReferenceEquals(owner, shape)` required by `Criterion.ValidateShape`
  (`src/Torpor/Sessions/Queries/Criteria/Criterion.cs:L19-L25`), `Order.Validate`
  (`src/Torpor/Sessions/Queries/Criteria/Order.cs:L23`), `IdentifierCriterion.Validate`
  (`src/Torpor/Sessions/Queries/Criteria/IdentifierCriteria.cs:L42`), and
  `Association.SameEdge`.
- **Thin adapters for type invariance:** because `EntityTracker<TSub>`,
  `EntityTracker<TSub, TId>`, `ICascadeMembers<TSub>`, `IOwnerLinks<TSub>`,
  `UntrackedEntities<TSub, TId>`, and `StatelessWrites<TSub>` are invariant, returning
  `EntityTracker<TRoot, ...>` directly does not compile. Instead:
  - `EntityTrackers._bySlot[EntitySlot<TRoot>.Index]` holds the **one**
    `EntityTracker<TRoot, TId, <RootStem>Snapshot, <RootStem>Persistence, TOwnership>`.
  - `EntityTrackers._bySlot[EntitySlot<TSub>.Index]` holds a thin
    `SubtypeTracker<TRoot, TSub, TId> : EntityTracker<TSub, TId>` (also implementing
    `ICascadeMembers<TSub>` and `IOwnerLinks<TSub>`), created lazily on first `TSub` access.
  - **`SubtypeTracker` is excluded from `FlushOrder`**, so `Flush`, `TrackedCount`, `Clear`,
    `CompactIfSparse`, `BeginFlush`, `VerifyOwnership`, and `IsWriting` never double-count or
    double-visit the hierarchy.
  - **`CallStaging` delegation:** add a virtual `StagingTarget` property on `EntityTracker`
    (returning `this` by default, overridden on `SubtypeTracker` to return the root tracker) and
    pass `StagingTarget` at all three `CallStaging.Open` sites (`EntityRows.cs:L102`,
    `CollectionChildrenReader.cs:L247-L258`, and `ReferenceTargetsReader.cs:L86-L97`).
    `CallStaging.Open` (`src/Torpor/Sessions/Tracking/CallStaging.cs:L17-L31`,
    `EntityTracker.cs:L491`, `L987`) then deduplicates under `ReferenceEquals` and never calls
    `OpenStaging()` twice (pinned by a `CallStagingTests` unit test opening root and
    `SubtypeTracker` together).
  - Every typed method on `SubtypeTracker` checks `entity is TSub` (and throws
    `WrongClassException` on mismatch) before returning or mutating any tracker state.

#### 4.2 Hot-path ordering and step-by-step composition proof

**Pre-mutation subtype guard:** on every `TSub` load/get/fetch/lock path, the discriminator check
and `entity is TSub` verification run **before** `Hit` (`EntityTracker.ReadOnly.cs:L162-L179`),
`Promote` (`EntityTracker.ReadOnly.cs:L189-L212`), `RefreshTracked`
(`EntityTracker.cs:L1421-L1453`), `TrackLoaded`, `Stage`, `TryFindStaged`, locking a tracked
entry (`LockMode`), `Admits`, and `Admit` (`EntityTracker.cs:L2222-L2232`). Thus
`Get<WirePayment>(cardId)` can never promote a read-only `CardPayment`, refresh it, stage it, or
send `FOR UPDATE` / bump a version before throwing `WrongClassException`.

| Operation | Execution path | Identity / safety guarantee |
|---|---|---|
| `Get<TRoot>(id)` then `Get<TSub>(id)` | First call loads row via `SelectById`, switches on disc, stores `CardPayment` in root `_entries[id]`. Second call goes through `SubtypeTracker`, hits root `_entries[id]`, checks `entity is CardPayment` (`true`). | Exact same reference (`ReferenceEquals`); 1 SQL total. |
| `Get<TSub>(id)` then `Get<TRoot>(id)` | First call loads row via `SelectById`, sees `'card'`, stores `CardPayment` in root `_entries[id]`, returns as `CardPayment`. Second call hits root `_entries[id]`. | Exact same reference; 1 SQL total. |
| `Get<TOtherSub>(id)` (cold session) | Queries `SelectById` (no disc filter), sees `'card'`, fails `is WirePayment`, throws `WrongClassException` **before** `TrackLoaded` / `Stage`. | Session stays clean; cold and warm sessions agree. |
| `Get<TOtherSub>(id)` (warm session, live entry) | Hits root `_entries[id]` holding `CardPayment`, fails `is WirePayment`, throws `WrongClassException` **before** `Hit` / `Promote` / lock / refresh. | No side effect on tracked `CardPayment`; cold/warm parity. |
| `Get<TOtherSub>(id)` (warm session, `EntryState.Removed`) | Matches `TryFind` / `Tracked(index, mode)` behaviour: returns `null` before checking subtype because the row is deleted in this unit of work. | Consistent with `Delete<Payment>(c)` hiding `c` everywhere. |
| `LoadLocked` precedence (`EntityTracker.cs:L828-L840`) | Discriminator + `is TSub` (`WrongClassException`) runs **before** `IsStaleRow` (`StaleObjectStateException`). | Wrong-subtype row never raises a misleading stale error. |
| `TryFindEntryOfRow` (`EntityTracker.cs:L1400-L1413`) | On non-binary collation collision where DB returns a row whose decoded `id` matches a different tracked entry, verifies `is TSub` on that collided entry before returning, promoting, or refreshing it. | Prevents silent cross-subtype aliasing. |
| `Add<TSub>(e)` / `Delete<TSub>(e)` | Calls `TPersistence.TypeTagOf(e)` (including `TrackUnseenRemoved` at `EntityTracker.cs:L2185-L2208` and `Add` at `EntityTracker.cs:L1061-L1112`) and forwards to root tracker. | Unmapped CLR subtype throws; one entry, one `EntryState`, one flush rank. |
| `Contains<T>(e)` / `Evict<T>(e)` | Forwards to root tracker. `Contains<T>(e)` requires tracked (not `Removed`) **and** `e is T`. `Evict<T>(e)` forgets the single entry, detaches root + subtype collections, and cascades through concrete subtype's collections. | No ghost entry under another CLR type. |
| `IsReadOnly<T>(e)` / `SetReadOnly<T>(e, flag)` | Calls `TypeTagOf(e)` and forwards to root tracker; flips `EntryFlags` / snapshot on the single entry. | `SetReadOnly<Payment>(c, true)` makes `IsReadOnly<CardPayment>(c) == true`. |
| `Reference<TRoot, TId>` & `Reference<TSub, TId>` (ADR-0022, `#96`) | Target slot redirects to `RootSlot`. `Targets.Read<TSub, TId>` probes root `_entries` and root `StagedEntities<TRoot, TId, TSnapshot>`. Dangling key throws `ObjectNotFoundException`; wrong-subtype row throws `WrongClassException`. | Single and composite keys (`#96`) share one identity map. |
| `FlushRanks` (`FlushRanks.cs:L17-L78`) | Both outgoing `ManyToOne` declared on `TSub` and owner edges targeting `TSub` resolve to `RootSlot`. Cycles through a subtype are caught by `TORP0031` and `FlushRanks`. | One canonical flush rank per hierarchy. |
| `CollectionEdges.Of` (`CollectionEdges.cs:L25-L60`, `L93-L213`, `L316-L329`) | `byType`, `owners.TryAdd`, `ReferenceColumns`, `RequireNewBackReference`, and `VerifyKeyOwningChildren` all redirect subtype keys to `RootSlot`. Sharing one back-reference FK across `OneToMany<TRoot>` and `OneToMany<TSub>` is refused in v1 by `RequireNewBackReference` (`TORP0037`). | No ambiguous dual collection over one FK. |
| `CompiledCatalog` redirections | `ExpectedTables` (`ModelOf(edge.Child)` at `CompiledCatalog.cs:L169`), `VerifyAssociationOwnership` (`L432-L474`), `VerifyReferenceIdentifier` (`L480-L505`), `VerifyGlobalTarget` (`L507-L522`), and `EntityStatements` `edges.OwnerKeys[index]` (`L382`, `L386`, `L423`) resolve subtype types to `RootSlot`. | Consistent catalog checks across hierarchy. |
| `EntityModel` & collection owner guards | `EntityModel` validations (`EntityModel.cs:L39-L72`) accept `ManyToOne`/`OneToMany` declared on subtypes in the hierarchy. `ICollectionOwners.Collect`, `CollectionFetch<TChild>.TryAddOwner` (`CollectionFetchOfT.cs:L113-L126`), and `Association.Validate` guard declaring type (`IsInstanceOfTag` / `is TOwner`). | Collections declared on `CardPayment` never touch `WirePayment`. |
| `OneToMany<TRoot>` / `OneToMany<TSub>` (`BatchSize` / `Fetch`, ADR-0017) | `TRoot` collection selects have no disc filter; `TSub` collection selects append `AND disc = @p` (or `IN (...)`) with parameter order **ownerKey -> discriminator -> tenant**. Rows probe root `_entries`. | Sibling subtypes coexist in `PersistentBag<Payment>`; batched loads work. |
| Unidirectional key-owning `OneToMany` (ADR-0019) | Owner key columns live on the root table (`TORP0159` allows at most one key-owning edge per hierarchy). `OwnerKeyColumns` append on `INSERT`, `VerifyOwnerLinks` runs, and `StatelessWritesOfEntity.RefuseInsert` (`StatelessWritesOfEntity.cs:L349-L359`) refuses inserts **only** for `TypeTag`s inside `edge.Child`'s subtree (Slice 5), so sibling `WirePayment` neither hits `UnownedChild` (`EntityTracker.cs:L1359-L1380`, `L1804-L1810`) nor fails stateless insert. | Preserves `EntityShape.OwnerKeyColumns` (`EntityShape.cs:L98`). |
| `OwnerGuards` (ADR-0024) | Lives on the single root tracker. Changes on root or subclass collections set `VersionDue.Due` on that entry, sending one version-only `UPDATE` first and alone, then switching the column update to `VersionWrite.AlreadyWritten`. | Single guard, single row version. |
| `MultiTenancy` (ADR-0013) | `TenantId` lives only on `TRoot` (`TORP0157` on subclasses). `ColumnOwnership.VerifyRow` runs **before** `ReadId` and **before** discriminator switching, so a foreign tenant row throws `TenantMismatchException` without leaking its subtype via `WrongClassException`. `EnsureTenant` dispatches by type tag. | No cross-tenant subtype oracle. |
| `SessionContext` `[Aggregate]` / `[Sql]` (ADR-0023) | `ContextPipeline` receives both root and subclass entries. `[Aggregate(typeof(Payment))]` and `[Aggregate(typeof(CardPayment))]` may appear on one context as distinct repositories (`SameEntity` compares CLR types); both delegate to the same root identity map. | Zero duplicate instances across repositories. |

Built in Slice 5 (runtime half). The rows above that redirect a subtype to its root are done by one
collaborator, `HierarchyRoots`, used by `CompiledCatalog`, `FlushRanks` and `CollectionEdges`, and
it differs from the text above as follows:

- The session factory refuses an association declared by a subtype that is not registered with
  `AddSubclass`, and an `Association` descriptor whose entity type does not have the member.
- `ExpectedTables` needed no change for tables: they are keyed by name, and a subtype shares the
  root shape. It changed for one column: the owner key of a key-owning `OneToMany<TSub>` has to be
  nullable or have a default, and schema validation reports one that is not
  (`UnmappedRequiredColumn`, or `ColumnRejectsNull` when a nullable member maps the column too:
  ADR-0029, Decision 2). The keys and indexes of an edge to a subtype, or declared on one, are those
  of the root's table (ADR-0040, slice 3).
  The rule is deliberately conservative: it applies to every edge whose child is a subtype, even
  when all concrete types are under that subtype and so no insert omits the column. The catalog
  cannot tell, because it does not know which concrete type a type tag stands for.
- A hierarchy has one flush rank, its root's. A many-to-one reference or a key-owning collection
  between two of its types (a subtype and a sibling, or a subtype and the root) is therefore a
  cycle, which the factory refuses, naming the declaring type and the target of the edge. Such a
  key is mapped as a plain member.
- The declaring type of an association is checked by `HierarchyRoots` alone, when the factory is
  created. `EntityModel` checks only that each field reads the target or child of its edge.
- One back-reference is refused only when one member type includes the other (root and subtype, or
  a subtype and its own subtype). Sibling subtype collections may share it: their discriminator
  values are disjoint. Sibling subtypes that each declare a collection may share it too, since no
  owner is both.
- The same refusal holds for entities mapped apart, not as a hierarchy, on one table, when one CLR
  type derives the other (`Document` and `SignedDocument : Document`): the collections are compared
  by the child's table, not by its entity type. Both would load the same rows, and with an owned key
  and `DeleteOrphans` removing a member from one would delete the row the other still holds. A
  factory with such a mapping was accepted before and is now refused. Mapped on tables of their own,
  the two share nothing and are accepted. Two limits remain, as before: unrelated CLR types mapped
  to one table are accepted, and table names are compared as mapped, so `documents` and
  `public.documents` count as two tables (the factory does not know the search path).
- That disjointness is checked: the session factory refuses two subclasses of one root,
  neither a subtype of the other, that share a value, and a subclass that misses a value of
  one of its own subclasses (`SubtypeDiscriminators`, run by `HierarchyRoots.Of`). Filters of one
  hierarchy that bind different provider or database types are refused too: there is one column.
- `ManyToOneEdge.KeyOnly` takes an optional declaring type (an overload beside the two-argument
  form). Only rows of that type write the column, so an inverse collection of a sibling is refused
  and a sibling's key-only reference does not stop a key-owning collection. Without it, or with the
  entity itself as the declaring type, the member is one every row of the entity has, so the factory
  refuses it, and a full reference of the entity alike, over a column after the discriminator, which
  only a subtype's rows hold. The generator passes it for every reference declared on a
  subtype.
- Known limit of hand-written catalogs: a subtype named as the declaring type of a column that only
  a sibling writes (`Truck` for a column of `Car`) is accepted. Generated code always passes the
  true declaring type.
- An option that would lift this limit and the conservative owner-key rule above, open for the
  owner and not built: a public `static virtual Type ConcreteTypeOf(byte typeTag)` on
  `IEntityPersistence`, which would tell the catalog which columns each subtype inserts and whether
  any concrete type lies outside a collection's child. It is new public API.
- The select of a `OneToMany<TSub>` binds the owner key, the discriminator values, then the tenant.
- Members outside `edge.Child`'s subtree are inserted by a statement without the owner key columns;
  nothing is bound as `NULL`, so the columns must be nullable or have a default.
- The field readers answer nothing for a sibling of the declaring type, which batch loads and
  eviction meet while walking the single identity map.
- An evicted or deleted entity is removed from the unloaded collections of each of its base types,
  matched by its runtime type rather than by the tracker that reports it.

- The tracker calls the generic members of `TPersistence` (`ReadId`, through `EntityReader`,
  `Hydrate`, `Refresh`, `RefreshVersion`, `MatchesRowVersion`, `VerifyTypeTag`) only from non-generic methods, one per column map
  (`EntityTracker.Rows.cs`), for flat entities too. Called from the materializing methods, which are
  generic virtual, a persistence that is itself a generic class resolved to a null code pointer
  under Native AOT and ended the process with a segmentation fault.

Over a stateless session (ADR-0033):

- A `Fetch` of a `OneToMany<TSub>` binds the owner key, the discriminator values, then the tenant,
  through the subtype's `SubtypeUntrackedEntities`.
- A `Fetch` of a reference to a subtype reads through the same adapter, so a key that names a
  sibling's row throws `WrongClassException`.
- A key-owning collection of one subtype refuses the insert of that subtree only, as each element
  is admitted and before any statement (`HierarchyStatelessWrites.AdmitType`,
  `OwnerKeyEdge.Owns`); a sibling is inserted without the owner key columns.

Built by the generator half of Slice 5:

- References, collections and element collections (ADR-0036) declared on the root or on a
  subclass, or pointing to either. `SubclassMapping<TSub>` has `Bag`, as `ClassMapping<T>` does.
- One numbering per hierarchy of each kind of association: the root's, then each subclass's in
  hierarchy order. It is the position in `EntityAssociations` and the index of the loader and of the
  `<SubStem>Associations` descriptor. A type with nothing concrete below it is not numbered.
- The hierarchy persistence attaches loaders, cascades and checks the tenant of references by type
  tag, and builds a concrete instance of a root or subtype for the probe of a reference to it.
  `FillTenant` stays on the root.
- A child's reference back may be declared on a type the child derives from, and may point to a type
  the owner derives from within its hierarchy.
- `TORP0037` also covers two inverse collections of one owner whose member types include one
  another. `TORP0159` covers key-owning collections. An element collection of a subclass is checked
  against the root's key, tenant and version (`TORP0026`, `TORP0112`, `TORP0195`, `TORP0198`,
  `TORP0199`, `TORP0200`).
- A subclass reserves the name `<SubStem>Associations` only when it gets that class, which is when
  it can have rows and declares or inherits an association a descriptor names. `TORP0012` for it is
  reported once the hierarchy is resolved; `<SubStem>Columns` is still checked as the mapping is read.
- A subclass no row can be of (`TORP0168`) is registered nowhere, so a reference to it is
  `TORP0028` and a collection of it `TORP0033`, at the association. A class above a subclass that
  was rejected for a diagnostic of its own is not judged so: the lost one may be what gives it
  rows, and the mappings that use it are rejected quietly.
- A session context reads what the collections of a hierarchy own: the child of one gets
  `TORP0075` as an aggregate, and no `Add` when the collection owns its key (ADR-0023, Decision 2).
  A subclass no row can be of has no edge at run time, so its collections take nothing away.
- A composite reference declared on a subclass shares no column with the root: its key cannot
  overlap the root's columns (`TORP0158`, as any column of a subclass). Declare it on the root to
  share one.
- The references of a class no row can be of close no cycle (`TORP0031`): the runtime has no edge
  for them.
- `TORP0063` looks at the references a row of the collection's member can hold (inherited, its own
  and those of types below it). A sibling's reference does not refuse a key-owning collection.

### 5. Polymorphic queries, criteria, and native SQL

> **Built in Slice 4:** the discriminator predicate of `Query<TSub>()` (and `Count`, `Skip`,
> `Take`, `OrderBy`, `SetLockMode`, `SetReadOnly`), `<SubStem>Columns` with
> `IdentifierCriteria.RootEq`, and the check of `AddEntity<TSub>()` rows. A session factory keeps
> the table and the filter of a mapped type in one object that every criteria of it refers to, so a
> flat query allocates what it did. A stateless subtype query applies the same predicate.
>
> **Built in Slice 5:** `<SubStem>Associations`, with the inherited descriptors and the subtype's own.

- **`Query<TRoot>()`:** emits `SELECT <all shape columns> FROM payments` with no discriminator
  predicate (plus tenant predicate if scoped). Uses `<RootStem>Columns`.
- **`Query<TSub>()`:** `SelectShape<TSub>` and `CountShape` apply a **parameterized**
  discriminator predicate from `SubclassModel.DiscriminatorFilter`:
  - Leaf subtype: `AND "payment_kind" = @p_disc`.
  - Non-leaf subtype (abstract intermediate or concrete base with descendants):
    `AND "payment_kind" IN (@p_disc_0, @p_disc_1, ...)` listing every concrete discriminator value
    in `TSub`'s subtree (including `TSub` itself when concrete).
  - **Parameter order and cache key:** `CriteriaCommandShape.Render`
    (`CriteriaCommandShape.cs:L21-L26`) and `CriteriaCommandBuilder.Fill`
    (`CriteriaCommandBuilder.cs:L119-L143`) coordinate `ref int parameter` strictly as:
    **predicate -> discriminator -> tenant -> limit/offset**. `CriteriaRenderContext`
    (`CriteriaRenderContext.cs`) carries the mapped type's `CriteriaSource` (the root shape and the
    filter, which holds no column) in `Equals` and `GetHashCode`, so `CriteriaCommandShape._cached`
    never collides across `TRoot` and different `TSub` queries on the shared `EntityShape`.
  - **Native enum binding:** `AsNativeEnum` discriminator parameters bind via
    `ParameterSink.AddWithDatabaseType` (`src/Torpor/Sql/Binding/ParameterSink.cs:L47-L48`,
    `src/Torpor/Sql/Binding/IParameterBinder.cs:L71`), matching ADR-0021.
  - `Count()` / `CountAsync()`, `Skip`, `Take`, `OrderBy`, `Fetch`, `LockMode`, and `SetReadOnly`
    apply unchanged.
- **`<SubStem>Columns`, `TextColumn`, `IdentifierCriteria.Eq`, and `<SubStem>Associations`:**
  - Because `Column<TEntity, TValue>` (`Column.cs:L13`) is an invariant class, `<SubStem>Columns`
    re-emits inherited root/ancestor columns typed as `Column<TSub, TValue>` — **preserving
    `TextColumn<TSub, TValue>`** for text columns — alongside `TSub`'s own columns, all sharing
    `<RootStem>Persistence.CriteriaShape`.
  - `ColumnsEmitter.WriteIdentifierEquality` emits a root-backed overload (e.g.
    `IdentifierCriteria.RootEq<TSub, TRoot, TId, TSnapshot, TPersistence>(id)` where
    `TSub : TRoot`) returning `Criterion<TSub>` validated against the root `EntityShape`, since
    `TSub` has no persistence or snapshot type of its own (`IdentifierCriteria.cs:L27-L32`).
  - Because `Association<TEntity>` (`Association.cs:L13`) is an invariant abstract class, the
    generator emits `<SubStem>Associations` mapping association indices to the root
    `EntityAssociations`, with runtime validation of declaring type (`is TOwner`).
- **Filtering `Query<TRoot>()` on subtype columns:** **not offered in v1.** Callers use
  `Query<TSub>()` with `<SubStem>Columns` when filtering on subtype-only columns (see Question 7).
- **`ISQLQuery.AddEntity<TRoot>()` and `AddEntity<TSub>()`:**
  - `AddEntity<TRoot>()` resolves the root `EntityShape` through `EntityColumnMapCache`, hydrates
    via the discriminator switch, and deduplicates in the root tracker (or returns untracked rows
    on `IStatelessSession`).
  - `AddEntity<TSub>()` requires the discriminator column in the result set, checks the
    discriminator **before** mutating tracker state, and throws `WrongClassException` if any
    returned row's discriminator is not in `TSub`'s concrete subtree (NHibernate 5.7.1 instead
    hydrates the requested subtype with `null` sibling columns when cold, and throws
    `WrongClassException` when warm with a different subtype tracked for both `force=false` and
    `force=true` — **pinned** in
    `InheritanceReference.AddEntityWrongSubtypeRowHydratesRequestedSubtypeWhenCold` and
    `AddEntityWrongSubtypeRowThrowsWrongClassWhenWarm`). It never silently drops rows.
  - `<RootStem>Columns.All()` / `All(alias)` and `<SubStem>Columns.All()` / `All(alias)` emit
    the full root shape column list in v1 (see Question 9).
- **Cost of the check on a tracked hit:** a subtype query or native subtype query that finds its
  row already tracked reads that row's discriminator before anything changes (§4.2). A `string`
  discriminator allocates one string per such row; root and flat queries read nothing extra. Without
  a lock mode, a hit that promotes a read-only entry leaves the check to the promotion, so a foreign
  tenant is refused before a wrong class. A locked hit checks the row's class before it promotes, as
  a locked `Get` does.
- **`IStatelessSession.Query<T>()` and `AddEntity<T>()`:** apply the exact same parameterized
  discriminator filter, subtype check, and hydration switch through `UntrackedRows`.

### 6. NHibernate comparison and deviations

| Area | NHibernate 5.7.1 mapping-by-code | Torpor ADR-0034 | Reason for deviation |
|---|---|---|---|
| Root discriminator | `Discriminator(x => { x.Column("..."); x.Type(...); })` (pinned, `PaymentMapping.cs`) | `Discriminator<TDisc>("col")` (+ ADR-0021 enum modifiers) | Matches Torpor's `Id<T>`, `Field<T>`, `Version<T>`, `TenantId<T>` DSL style and reuses ADR-0021 enum storage directly |
| Subclass mapping | `SubclassMapping<TSub>` + `DiscriminatorValue(...)` (pinned, `PaymentMapping.cs`) | `SubclassMapping<TSub>` + `DiscriminatorValue(...)` | Exact match (same class name, same single type parameter) |
| Cross-assembly subclasses | Supported at runtime via `AddAssembly` (documented) | Same mapping assembly as `ClassMapping<TRoot>` (`TORP0153`) | Zero reflection / Native AOT requires a closed compile-time discriminator `switch` |
| Virtual members & proxies | Required for lazy loading; `Load<T>` returns proxy (documented) | Not required; no proxies (`ADR-0022`) | Torpor accesses fields via `[UnsafeAccessor]` and models unloaded state explicitly via `Reference<T, TId>` |
| Discriminator mutability | Read-only by default (`update="false"`, documented) | Always persistence-only and immutable | Prevents in-place CLR type change and duplicate-state disagreement |
| Wrong-class exception | `WrongClassException : HibernateException` (documented) | `WrongClassException : InvalidOperationException` | Matches `ObjectNotFoundException`; Torpor has no `HibernateException` base class |
| `Get<TOtherSub>(id)` | Returns `null` in both cold (adds `AND payment_kind = 'wire'`) and warm (0 SQL) sessions for `force=false` and `force=true` (pinned, `InheritanceReference.GetOtherSubColdSessionReturnsNullWithDiscriminatorFilter`, `GetOtherSubWarmSessionReturnsNullWithoutSql`) | `WrongClassException` in cold/warm live sessions; `null` for `EntryState.Removed` | Loud mismatch and cold/warm parity (deliberate deviation; owner approved Question 1 default) |
| `Refresh` discriminator mismatch | Silently leaves the instance unchanged (0 rows from `AND payment_kind IN (...)`, `force=false` and `force=true`; pinned, `InheritanceReference.RefreshAfterExternalDiscriminatorChangeLeavesInstanceUnchanged`) | Throws `WrongClassException` | Discriminator is immutable; prevents leaving stale instance state silently |
| `AddEntity<TSub>()` wrong row | Cold query silently hydrates the requested subtype (`WirePayment` with `Iban = null`); warm query with `CardPayment` tracked throws `WrongClassException` for both `force=false` and `force=true` (pinned, `InheritanceReference.AddEntityWrongSubtypeRowHydratesRequestedSubtypeWhenCold`, `AddEntityWrongSubtypeRowThrowsWrongClassWhenWarm`) | Throws `WrongClassException` | Never silently hydrates wrong-subtype rows from user-authored SQL |
| Subtype column DB nullability | Nullable by default in `SchemaExport`; explicit `NotNullable(true)` emits `NOT NULL` (not suppressed; pinned, `InheritanceReference.SchemaExportSubclassColumnNullability`) | Validated DB-nullable by ADR-0029 in `CompiledCatalog.ExpectedTables()` | Catches broken sibling inserts at startup without falsely flagging non-nullable C# subtype members |
| Polymorphic `OneToMany<TSub>` | Default `force=false` omits discriminator filter and throws `WrongClassException` on warm sibling rows; `force=true` filters via `IN (...)` (pinned, `InheritanceReference.PolymorphicOneToManyRequiresForceTrueToFilterSubtypeBag`) | Always appends parameterized discriminator filter on `OneToMany<TSub>` | Avoids the `force=false` trap without extra mapping knobs |
| Bulk `UpdateMultiple<TRoot>` | Not available via `unnest` (documented) | Homogeneous `unnest` fast path; mixed subtypes bucketed per `TypeTag` in one transaction | Preserves ADR-0033 `#142` single-statement performance without overwriting sibling columns |
| Inherited criteria columns | N/A (HQL / LINQ / ICriteria strings, documented) | Re-emitted on `<SubStem>Columns` as `Column<TSub, TValue>` / `TextColumn<TSub, TValue>` | `Column<TEntity, TValue>` is a class and therefore invariant in `TEntity` |

### 7. Diagnostics (`TORP0150`–`TORP0169`)

Confirmed absent across the entire repository at `72d3fbb` (`TORP0136` is the highest code in
`MappingDiagnostics.cs`; `TORP0140`–`TORP0144` are reserved by ADR-0033). No code of the range
is spare.

| Code | Severity | Trigger | Fix |
|---|---|---|---|
| `TORP0150` | Error | `SubclassMapping<TSub>` has no mapped `ClassMapping<TRoot>` ancestor in this assembly | Map the base type with `ClassMapping<TRoot>` in the same assembly |
| `TORP0151` | Error | `SubclassMapping<TSub>` inherits from a `ClassMapping<TRoot>` that declares no `Discriminator` | Add `Discriminator<TDisc>("column")` to the root mapping |
| `TORP0152` | Error | `Discriminator<TDisc>` uses an unsupported or nullable type (anything other than non-nullable `string`, `int`, `char`, or enum; rejects `string?`, `int?`, `char?`, `TEnum?`) | Use non-nullable `string`, `int`, `char`, or an enum with ADR-0021 storage |
| `TORP0153` | Error | `SubclassMapping<TSub>` lives in a different assembly than its root `ClassMapping<TRoot>` | Move the subclass mapping into the root's mapping assembly |
| `TORP0154` | Error | Concrete root with `Discriminator` (even with zero subclasses) or concrete subclass omits `DiscriminatorValue` | Call `DiscriminatorValue(value)` in the constructor |
| `TORP0155` | Error | Abstract root or abstract intermediate subclass calls `DiscriminatorValue` | Remove `DiscriminatorValue`; only concrete types have rows |
| `TORP0156` | Error | Entity has both `ClassMapping<T>` and `SubclassMapping<T>`, or multiple `SubclassMapping<T>` | Keep exactly one mapping per entity type |
| `TORP0157` | Error | `SubclassMapping<TSub>` calls `Table`, `Schema`, `Id`, `ComponentAsId`, `Version`, `TenantId`, `Mutable`, or `Discriminator` | Declare table, identity, version, tenant, mutability, and discriminator on the root only |
| `TORP0158` | Error | Duplicate column name across discriminator, root, and subclass mappings (including sibling subclasses) | Rename the column, or lift a genuinely shared member to the common ancestor |
| `TORP0159` | Error | More than one key-owning `OneToMany` edge (ADR-0019) targets types in the same TPH hierarchy | Keep at most one key-owning collection per hierarchy |
| `TORP0160` | Error | `DiscriminatorValue` is not a compile-time constant assignable to `TDisc` (or is `null`), or a concrete root without `Discriminator` calls `DiscriminatorValue` | Pass a non-null constant matching the discriminator type (and declare `Discriminator` first) |
| `TORP0161` | Error | Two concrete types in the same hierarchy declare the same `DiscriminatorValue` | Assign a unique discriminator value per concrete type |
| `TORP0162` | Error | TPH hierarchy declares no concrete mapped type (abstract root only) | Map at least one concrete subclass with `SubclassMapping<TSub>` |
| `TORP0163` | Error | Hierarchy exceeds 255 concrete mapped types (`byte` `TypeTag` limit) | Split the model or raise the `TypeTag` width in a future ADR |
| `TORP0164` | Error | Root `ClassMapping<TRoot>` declares `Discriminator` or `DiscriminatorValue` more than once, or `SubclassMapping<TSub>` declares `DiscriminatorValue` more than once | Keep one `Discriminator` on the root and one `DiscriminatorValue` per concrete type |
| `TORP0165` | Error | Discriminator column uses enum storage that conflicts with ADR-0021 rules or combines `ConvertedBy` | Use `AsInteger()`, `AsString(...)`, or `AsNativeEnum(...)` alone |
| `TORP0166` | Error | **Removed** with ADR-0035 Slice 3, which takes a many-to-many in a hierarchy; the number is not reused. It refused one declared on a hierarchy root or targeting a hierarchy | Map the join table as an entity of its own |
| `TORP0167` | Error | An abstract subclass with no concrete type below it maps columns, and no concrete type of the hierarchy has a column below the root: the runtime refuses such a shape | Map a concrete subclass below the abstract one, or remove its columns |
| `TORP0168` | Warning | An abstract subclass has no concrete type below it: it is not registered by `TorporMappings.AddTo`, has no `<SubStem>Columns` and cannot be queried. A warning, because NHibernate accepts the mapping | Map a concrete subclass below it, or remove the mapping |
| `TORP0169` | Error | A `DiscriminatorValue` of an enum discriminator that the converter of its storage refuses: an undeclared value, or for a `[Flags]` enum bits it does not declare (the converter would throw in the static initialiser of the persistence) | Use a member of the enum, or for a `[Flags]` enum a combination of its members |

### 8. Implementation slices and verification gates

- **Slice 0 (reference baseline — complete):** Pinned NHibernate 5.7.1 behaviour in
  `tests/Torpor.Reference.NHibernate/Inheritance/InheritanceReference.cs` covering `Get<TOtherSub>`
  (cold and warm, `force=false`/`true`), identity sharing, `Refresh` discriminator mismatch,
  `AddEntity<TSub>()` wrong-subtype rows, `Query<TSub>` (leaf, concrete and abstract intermediate),
  polymorphic `OneToMany` (`force=false` vs `force=true`), and `SchemaExport` subclass column
  nullability.
- **Slice 1 (DSL, generator reading, diagnostics):** Add `Discriminator`, `DiscriminatorValue`,
  and `SubclassMapping<TSub>` to `Torpor.Mapping`. Update `MappingPipeline.IsMappingCandidate`
  and `MappedFields.Candidates`; wire `ReadMappings -> ResolveHierarchies -> ResolveReferences`
  with `rejectedRoots`, value-equal `SubclassMap`, per-chain `TORP0008`, `TORP0153` fallback
  lookup, and diagnostics `TORP0150`–`TORP0165`. Slice 1 gates TPH emission behind `IsTph: false`
  until Slices 2–3 land. Gate: generator tests including incremental
  caching tests proving sibling reads stay cached when one subclass changes.
- **Slice 2 (schema, ADR-0029, catalog, statements):** Add `RootColumnCount` and
  `DiscriminatorOrdinal` to `EntityShape`; reject `DiscriminatorOrdinal` in
  `EntityStatementSyntax.ValidateUpdatableOrdinal` and `EntityStatements.UpdatableColumnsOf`.
  Add `MappingCatalog.AddSubclass<TRoot, TSub>` (`_conversions.AddEntity<TSub>()`) and
  `SubclassModel` (reusing exact root `EntityShape`). Implement ADR-0029 nullability flipping in
  `CompiledCatalog.ExpectedTables()`, and per-`TypeTag` `InsertFor` / `FullUpdateFor` in
  `EntityStatements`. Gate: PostgreSQL schema-validation tests cover `ColumnRejectsNull` on
  `NOT NULL` subtype columns and green pass on nullable DB columns with non-nullable C# members.
- **Slice 3 (hydration, writes, root identity map):** Emit subtype-qualified snapshot fields and
  the type tag, discriminator-switched `Hydrate`, `Refresh`, `Capture`, `Changes`, `TypeTagOf`,
  `WriteAccessors` (`Instantiate` per concrete type), `WriteVerify` / `WriteProbes`, and
  `WrongClassException`. Implement `SubtypeTracker<TRoot, TSub, TId>` (excluded from
  `FlushOrder`, overriding `StagingTarget` to return root at `EntityRows.cs:L102`,
  `CollectionChildrenReader.cs:L247-L258`, and `ReferenceTargetsReader.cs:L86-L97`, with a
  `CallStagingTests` test opening root + `SubtypeTracker` together), pre-mutation subtype checks
  (`Hit`,
  `Promote`, `RefreshTracked`, `LockMode`, `LoadLocked`, `TryFindEntryOfRow`, `Removed`), and
  `TypeTagOf` guards in `Add`, `Delete` (`TrackUnseenRemoved`), and `SetReadOnly`. Gate:
  PostgreSQL tests prove `ReferenceEquals` identity, cold/warm `WrongClassException` parity, and
  `Refresh` mismatch refusal.
- **Slice 4 (criteria, native SQL, Native AOT):** Emit `<SubStem>Columns` (preserving
  `TextColumn<TSub, TValue>`) and `IdentifierCriteria.RootEq`; `<SubStem>Associations` waits for
  Slice 5. Add
  `DiscriminatorFilter` to `CriteriaRenderContext` (`Equals`/`GetHashCode`) with parameter order
  `predicate -> discriminator -> tenant -> limit/offset` and `AddWithDatabaseType` for native
  enum discriminators, plus `AddEntity<TSub>()` enforcement. Gate: Native AOT publish probe
  hydrates, queries, inserts, updates, and deletes a multi-level TPH hierarchy with zero
  reflection warnings.
- **Slice 5 (associations, guards, tenancy):** Emit `AttachLoaders` (`WriteAttachLoaders`,
  `WriteCollectionChecks`, `WriteCollectionAttachments`), `EnsureTenant`, and
  `CascadeCollections` switching on the type tag, and allow `Bag` element collections
  (ADR-0036) in a hierarchy. Many-to-many was refused with `TORP0166` until ADR-0035 Slice 3 and was not part of
  what this slice built (ADR-0035, limits of Slice 1). Apply all `RootSlot` redirections across
  `FlushRanks`, `CollectionEdges`, `CompiledCatalog`, `EntityModel`, `CollectionFetch.TryAddOwner`,
  and `Association.Validate`. Append `OwnerKeyColumns` only inside `edge.Child`'s subtree, and
  narrow the stateless `RefuseInsert` to that subtree. Gate:
  PostgreSQL tests cover `Reference<TRoot>` + `Reference<TSub>` (single and composite keys),
  `OneToMany<TRoot>` + `OneToMany<TSub>` with `BatchSize`/`Fetch`, ADR-0019 `TORP0159` and
  sibling inserts, ADR-0024 `OwnerGuards`, and ADR-0013 tenant isolation (`TenantMismatchException`
  before `WrongClassException`). A reference `_payer` (descriptor `PayerId`) against a field
  `_payerId` elsewhere in the chain is `TORP0040`: their accessors differ, so `TORP0008` does not
  catch the pair.
  **Built (see §4.2).**
- **Slice 6 (`IStatelessSession` and benchmarks):** Add `SubtypeStatelessWrites` and the
  stateless `Get` of a subtype (`SubtypeUntrackedEntities` was built here, in PR #169: `Get`,
  `Refresh`, `AddEntity`; Slice 4 adds the criteria predicate over it), `TypeTagOf` guards for all
  `WriteKind`s, per-`TypeTag`
  `RefuseUpdate` and `(DbDataSource, TypeTag)` array-disable keying, homogeneous `unnest`
  `UpdateMultiple`, mixed-subtype bucketed `unnest` (bucket size `1` single `FullUpdateFor`,
  `InTransaction` fallback to `BatchInTransaction` / `StatementsInTransaction`, `originalIndices`
  attribution), and mixed `InsertMultiple`. Gate: stale-row attribution tests and
  BenchmarkDotNet comparison vs flat entities in `docs/benchmarks/` covering `Get`, `Query`,
  `Flush`, and `UpdateMultiple` (recording zero regression on flat entities).
  **Runtime built (see §3.4). The benchmarks are built (`benchmarks/Torpor.Benchmarks/Hierarchy`,
  also `InsertMultiple`) and measured once at `2416c13`, before later changes on `main`, on a 4
  vCPU cloud VM ([benchmark 0023](../benchmarks/0023-table-per-hierarchy.md)). Against a flat
  entity, a mixed `UpdateMultiple` took 1.22× as long, as §3.4 implies: two `UPDATE` statements
  against one. A clean flush of 100 entities took 1.08×–1.11× as long (cause not investigated),
  allocating 0 B on both sides, and a stateless `Get` of a subtype 1.03×. Card-only inserts and
  stateless updates took 0.92×–0.96×. No difference in time was seen for `Query`, the other `Get`s,
  dirty flushes and mixed inserts.**
  **Flat entities were also compared before and after the hierarchy work, from `e783039d` to
  `dfb27dc9`
  ([benchmark 0023](../benchmarks/0023-table-per-hierarchy.md#flat-tables-before-and-after-the-hierarchy-work)).
  The gate of zero regression on flat entities was measured, and no regression was
  traced to this ADR's code, but a clean flush of flat entities is 24% slower because of #159 of
  [ADR-0036](0036-element-collections.md): 74.9 ns at #158, the commit before it, and 91.3 ns at
  #159. Every other row was within 3%; 16 of those 18 were slower, by 0.19% to 2.59%, which this
  measurement cannot tell from noise, so these differences are not settled. The cause of the clean
  flush was found and fixed ([#93](https://github.com/danfma/Torpor/issues/93),
  [benchmark 0024](../benchmarks/0024-clean-flush-write-kinds.md)): types without
  collections are back to about 1 ns of before, and a type that owns a collection keeps about 8%.
  A longer comparison of the read half, at `0ed9d8b1` against
  `e783039d` with a second build of the base as noise control, distinguished none of its 12 rows from
  noise, and the clean flush of an order, which owns a collection, was 8.9% slower in 2 rounds. The
  write half (`InsertMany`, `UpdateMany`, `LoadModifyFlush`) was compared the same way in 8 rounds,
  and none of its 5 rows was distinguished from noise; the control alone differed from the base by
  up to 12%, so this does not show that they are within 3%. That clean flush was 10.3% slower in 4
  rounds: 7.6 ns per flush, 0 B. The owner accepted that cost on 2026-12-24, which closes the gate:
  it is the price of ADR-0036 for a type that owns a collection, not of this ADR.**
- **Slice 7 (`SessionContext`):** Update `KnownEntity.Of` and `ContextEntity.Of` so a
  `SubclassMap` inherits root `Shape`, `IsVersioned`, root + ancestor + own `Columns`,
  `Collections`, and `Components`, while `ChildOwnership` is computed **per `edge.Child`
  subtree** (so a key-owning `OneToMany<CardPayment>` omits `Add` on `CardPayment` and its
  descendants only — never stripping `Add` from sibling `WirePayment` or leaving `Add` on
  `CardPayment`). Expose `[Aggregate]` and `[Sql]` for `TRoot` and `TSub` over the single root
  identity map. Gate: context generator tests and end-to-end repository tests green.

  **Built.** Where the text above is silent, or where this says it differs, this is what it does:

  - Unlike the text above, a subtype's context entity lists no `Components`: they are read to
    refuse a query parameter of a component's type, the root, which is always searched with its
    subtypes, lists those of every one of them, and a copy would make a subtype's entity change
    when a sibling mapping is edited. Its collections are kept with the type that owns them
    (`CollectionOwner`), not copied into the entity.

  - A subtype's repository, abstract or concrete, offers what a flat entity's does: `Get`,
    `GetAsync` (each also with one association), `Add`, `Delete` and `Query()`, plus its signature
    and `[Sql]` queries. No public API was added.
  - `ReadEntity.Of` reads a subclass mapping and the layout of its root apart, and
    `HierarchyEntities` joins them. A context entity of a subtype has the root's shape, identifier
    and version, the columns of its chain under `<SubStem>Columns`. An inherited collection stays with the type
    that declares it, which is the one `TORP0075` names.
  - A collection owns the rows of its child and of what derives from it, so `TORP0075` and the
    omission of `Add` apply to that subtree. With a key-owning `OneToMany<TRoot>`, no
    repository of the hierarchy has `Add`.
  - A hierarchy that was not laid out, for an error in one of its mappings, gives no repository,
    as a rejected flat mapping gives none.
  - A simple name that a flat entity and a type of a hierarchy share is ambiguous in a `[Sql]`
    text, as for two flat entities: write the namespace-qualified name.
  - An abstract subtype with no concrete type below it is registered nowhere, so listing it is
    `TORP0073` with a reason of its own, beside its `TORP0168`. A `[Sql]` or signature query that
    returns rows of it is `TORP0078` (the signature half decided by the implementation, not
    confirmed).
  - A `[Sql]` query gets no discriminator predicate, as `ISession.CreateSQLQuery` gets none (§5):
    one that returns `TSub` filters the rows itself, and a row of another type throws
    `WrongClassException`. `{TSub.*}` is every column of the root's shape, and a member of another
    type of the hierarchy is `TORP0085`.

## Consequences and not built

**Positive:**
- Zero runtime reflection, zero proxies, zero boxing in discriminator dispatch; full Native AOT.
- Single identity map per hierarchy root (with zero-duplication `SubtypeTracker` adapters)
  eliminates duplicate tracked instances across `Get`, `Query`, `AddEntity`, `Reference<T, TId>`,
  `OneToMany`, `OwnerGuards`, and `[Aggregate]`.
- Per-`TypeTag` `INSERT` / `FullUpdate` avoids wide `NULL`-filled SQL and preserves ADR-0033
  `#142` `unnest` throughput.
- Incremental Roslyn caching stays localized to edited subclasses (subject to canonical ordinal
  shifts in `<SubStem>Columns`).

**Negative / trade-offs:**
- Breaking pre-1.0 public/binary additions (`!`): `IEntityPersistence` (`static virtual` members
  with defaults for flat entities), `MappingCatalog.AddSubclass`, `IdentifierCriteria.RootEq`,
  and `EntityShape` (`RootColumnCount`, `DiscriminatorOrdinal`); user assemblies rebuild.
  (`EntityStatements` is `internal` and not part of the public contract.)
- Flat subtype-qualified snapshot struct carries slots for all subtype members on every tracked
  instance in the hierarchy (bounded, GC-safe, no overlapping layout).
- Wide hierarchies may hit `EntityStatements.MaxCachedUpdates = 64` faster, falling back to
  uncached `UPDATE` rendering (already safe).
- Filtering on subtype columns from `Query<TRoot>()` is unavailable in v1.

**Explicitly not built:**
- Table-per-subclass / joined inheritance (TPT, `JoinedSubclassMapping<T>`).
- Table-per-concrete-class inheritance (TPC, `UnionSubclassMapping<T>`).
- Mutable discriminators (changing an entity's CLR type in place).
- Formula-based discriminators or catch-all fallback discriminators for unknown values.
- Cross-assembly subclass mappings.
- Sharing a single back-reference foreign key across `OneToMany<TRoot>` and `OneToMany<TSub>`.
- Automatic DDL emission for non-enum discriminator `CHECK` constraints or conditional subtype
  `NOT NULL` `CHECK` constraints.
- Filtering directly on subtype columns from `Query<TRoot>()`.

## Open questions for the owner

> Owner approved all recommended defaults below on `2026-12-21` (kept as the decision record).

1. **`Get<TOtherSub>(id)` when the row belongs to a sibling subtype:** throw `WrongClassException`
   in cold and warm live sessions (and `null` for `EntryState.Removed`) (**recommended** — loud
   mismatch, cold/warm parity, reuses `SelectById`), or filter by discriminator and return `null`
   in both?
2. **Subclass DSL shape:** separate `SubclassMapping<TSub>` (**recommended** — NHibernate parity,
   best incremental generator caching), or inline `Subclass<TSub>(...)` inside
   `ClassMapping<TRoot>`?
3. **Duplicate column names across sibling subclasses:** reject with `TORP0158` (**recommended** —
   keeps `EntityShape` 1-to-1 and unambiguous), or allow when provider type and nullability match?
4. **Discriminator member visibility:** persistence-only shadow column (**recommended** — avoids
   duplicate truth beside the CLR type), or optional read-only CLR property/field mapping?
5. **Mixed subtypes in `IStatelessSession.UpdateMultiple<TRoot>`:** bucket by `TypeTag` and run
   one `unnest` per subtype inside one transaction (**recommended** — keeps bulk speed), or fall
   back directly to `BatchInTransaction` (or `StatementsInTransaction` when batching is disabled,
   per ADR-0033)?
6. **`[Aggregate(typeof(TSub))]` in `SessionContext`:** allow both `TRoot` and `TSub` repositories
   backed by the shared root identity map (**recommended**), or allow `[Aggregate(typeof(TRoot))]`
   only?
7. **Subtype predicates on `Query<TRoot>()`:** defer to a follow-up ADR such as `OfType<TSub>()`
   (**recommended**), or design a root subtype-filter API now?
8. **Non-enum discriminator `CHECK` constraint DDL helper:** defer (**recommended**), or extend
   ADR-0021's DDL helper to emit `CHECK (col IN (...))` for `string`/`int`/`char` discriminators?
9. **`<SubStem>Columns.All()` column list:** emit the full root shape column list in v1
   (**recommended** — reuses one `EntityColumnMapCache`), or emit only `root + disc + subtype`
   columns with optional-sibling column resolution?
10. **Conditional `CHECK ((disc <> 'card') OR (last_four IS NOT NULL))`:** leave to application
    migrations outside ADR-0029 (**recommended**), or validate it in `ValidateSchemaAsync`?
