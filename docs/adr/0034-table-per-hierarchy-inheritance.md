# ADR-0034: Table-per-hierarchy inheritance

- **Status:** Proposed
- **Date:** 2026-12-21
- **Issue:** [#93](https://github.com/danfma/torpor/issues/93) (milestone `Mapping breadth`)
- **Diagnostics:** `TORP0150` to `TORP0169` (reserved; `TORP0150`–`TORP0165` assigned in this ADR,
  `TORP0166`–`TORP0169` held spare; none exists in the repository at `72d3fbb`)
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
  NHibernate behaviour mentioned below is **documented** from NHibernate mapping-by-code unless
  explicitly marked **to be pinned** by Slice 0 reference tests in
  `tests/Torpor.Reference.NHibernate/Inheritance/`.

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
   (`src/Torpor.Generators/Mapping/MappingPipeline.cs:L49-L163`) reads only
   `ClassMapping<TEntity>` candidates, requires `Table` and `Id` on every mapping
   (`src/Torpor.Generators/Mapping/Reading/MappingReader.cs:L122-L137`), stores a flat
   value-equal `EntityMap` (`src/Torpor.Generators/Mapping/EntityMap.cs:L22-L38`), and emits one
   `<Stem>Snapshot` / `<Stem>Persistence` pair
   (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:L16-L119`), one
   `<Stem>Columns` class (`src/Torpor.Generators/Mapping/Emission/ColumnsEmitter.cs:L8-L63`), and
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
   `CompiledCatalog` (`src/Torpor/Sessions/CompiledCatalog.cs:L23-L48`, `L316-L324`) assumes one
   `CompiledEntity` per slot. `EntityShape` (`src/Torpor/Sql/EntityShape.cs:L18-L45`,
   `L95-L100`) describes one table, one ordered column array, one key, one optional version, one
   optional tenant and at most one `OwnerKeyColumns`.
3. **Statements and updates.** `EntityStatements`
   (`src/Torpor/Sessions/EntityStatements.cs:L27-L145`) renders exactly one `SelectById`, one
   `Insert`, one `Delete`, one `FullUpdate` (excluding key, version and tenant) and a bounded
   cache of `MaxCachedUpdates = 64` partial `UPDATE` texts.
4. **Identity map and tracker.** `EntityTrackers`
   (`src/Torpor/Sessions/Tracking/EntityTrackers.cs:L17-L78`) indexes `_bySlot` directly by
   `EntitySlot<TEntity>.Index`, creating an independent `EntityTracker` and
   `EntityEntryTable<TEntity, TId, TSnapshot>`
   (`src/Torpor/Sessions/Tracking/EntityEntryTable.cs:L21-L65`) per CLR type. If `Payment` and
   `CardPayment` got separate trackers, loading the same row through both would create two
   tracked instances for one row and break unit-of-work identity.
5. **Session entry points.** `Session.Get`, `Session.Add`, `Session.Delete`, `Session.Contains`,
   `Session.Evict`, `Session.Clear`, `Session.IsReadOnly`, `Session.SetReadOnly` and
   `Session.Query` (`src/Torpor/Sessions/Session.cs:L195-L215`, `L230-L265`, `L494-L556`,
   `L758-L767`) all call `_trackers.For<TEntity>()` or `_trackers.ExistingFor<TEntity>()`.
   `EntityTracker.ReadOnly.cs` (`src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs:L84-L100`)
   and `EntityTracker.Evict` (`src/Torpor/Sessions/Tracking/EntityTracker.cs:L1175-L1201`) operate
   on one tracker's entry table.
6. **Stateless session and `unnest` updates.** `StatelessSession`
   (`src/Torpor/Sessions/Stateless/StatelessSession.cs:L175-L268`) writes directly via
   `StatelessWrites<TEntity, ...>`
   (`src/Torpor/Sessions/Stateless/StatelessWritesOfEntity.cs:L21-L100`). Slice 8 (`#142`) of
   ADR-0033 added `IEntityPersistence.SupportsUpdateSlices` and `BindUpdateSlices`
   (`src/Torpor/Sessions/IEntityPersistence.cs:L183-L207`), emitted once per mapping
   (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:L1211-L1242`) and executed via
   `ColumnArrayUpdateStatement` (`src/Torpor/Sql/Syntax/ColumnArrayUpdateStatement.cs:L19-L65`)
   and `ColumnArrayUpdateExecution`
   (`src/Torpor/Sessions/Stateless/ColumnArrayUpdateExecution.cs:L35-L100`). A single
   `ColumnArrayFullUpdate` SQL cannot update mixed concrete subtypes without overwriting sibling
   columns or mismatching slice layouts.
7. **Criteria and native SQL.** `CriteriaDefinition<TEntity>`
   (`src/Torpor/Sessions/Queries/Criteria/CriteriaDefinition.cs:L11-L55`) and
   `SelectShape<TEntity>` (`src/Torpor/Sessions/Queries/Criteria/SelectShape.cs:L11-L40`) select
   every column of `EntityShape` with no discriminator predicate. `Column<TEntity, TValue>`
   (`src/Torpor/Sessions/Queries/Criteria/Column.cs:L13-L35`) is a class, so `TEntity` is
   invariant. `SqlQuery.AddEntity<TEntity>` (`src/Torpor/Sessions/Queries/SqlQuery.cs:L110-L139`)
   and `SqlEntityQuery<TEntity, TRows>`
   (`src/Torpor/Sessions/Queries/SqlEntityQuery.cs:L28-L55`) bind rows directly through one
   entity's tracker or untracked row reader.
8. **Associations and guards.** `FlushRanks`
   (`src/Torpor/Sessions/Tracking/FlushRanks.cs:L17-L78`) and `CollectionEdges`
   (`src/Torpor/Sessions/Associations/CollectionEdges.cs:L25-L60`) key lookup dictionaries by
   exact `EntityModel.EntityType`. `ReferenceFetch`
   (`src/Torpor/Sessions/Loading/ReferenceFetch.cs:L21-L55`) reads targets through
   `_scope.Targets.Read<TTarget, TId>`. `SessionCollectionLoader`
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
    `ContextBinder.BindRepository`
    (`src/Torpor.Generators/Contexts/Binding/ContextBinder.cs:L123-L148`) and `BoundRepository`
    (`src/Torpor.Generators/Contexts/Binding/BoundRepository.cs:L14-L41`) match `[Aggregate]`
    entities strictly against mapped `ClassMapping` entries.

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
        // If Payment is concrete (not abstract), DiscriminatorValue is required:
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
  - An entity has both `ClassMapping<T>` and `SubclassMapping<T>`: `TORP0156`.
  - A `SubclassMapping<TSub>` calls `Table`, `Schema`, `Id`, `ComponentAsId`, `Version`,
    `TenantId`, `Mutable` or `Discriminator`: `TORP0157`. Those belong solely to the root.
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
  - **Concrete root** (`class Payment`): **must** call `DiscriminatorValue` (`TORP0154`); may be
    unsealed and inserted directly.
  - **Abstract intermediate** (`abstract class ElectronicPayment : Payment`): mapped with
    `SubclassMapping<ElectronicPayment>`, must **not** call `DiscriminatorValue` (`TORP0155`).
    Shared mapped columns/associations live here; `Query<ElectronicPayment>()` filters
    `WHERE disc IN (<concrete descendant values>)`.
  - **Concrete intermediate** (`class CardPayment : Payment` with `CreditCardPayment` deriving
    from it): unsealed, **must** call `DiscriminatorValue` (`TORP0154`). May be inserted directly;
    `Query<CardPayment>()` filters `WHERE disc IN ('card', 'credit_card')`.
  - **Sealed leaf** (`sealed class WirePayment : Payment`): **must** call `DiscriminatorValue`
    (`TORP0154`). `Query<WirePayment>()` filters `WHERE disc = 'wire'`.
  - **Hierarchy with no concrete mapped type** (only abstract root, zero concrete subclasses):
    rejected (`TORP0162`).
  - **Unmapped CLR subclasses:** allowed in C#, but passing an unmapped CLR subtype to `Add`,
    `Insert`, `Update`, or `Delete` throws `InvalidOperationException` rather than silently
    slicing it to its base class.
  - **Non-TPH unsealed entities:** unchanged. Existing flat `ClassMapping<T>` with no
    `Discriminator` keeps working with `DeclaredOn<TBase>()`.
- **Naming and incremental cache:** `SubclassMapping<TSub>` enforces the same `Mapping` suffix
  (`TORP0011`), non-generic non-partial non-nested class rules, and parameterless constructor
  rules as `ClassMapping<T>`. It emits `<SubStem>Columns.g.cs` (no separate persistence or
  snapshot file) and contributes an equatable `SubclassMap` record to `ResolveHierarchies`.
  Editing `WirePaymentMapping` re-reads only `WirePaymentMapping`, then re-emits the root
  persistence and `WirePaymentColumns` without re-reading sibling mappings.
- **Mapping `Mutable(false)`:** declared on the root only (`ADR-0032`); applies to the entire
  hierarchy (every subtype is immutable, keeps an empty snapshot, and refuses `SetReadOnly(false)`).
- **Discriminator column naming:** `Discriminator<TDisc>("payment_kind")` uses the given column
  name directly (or defaults to `"discriminator"` if a parameterless overload is added; this ADR
  requires the explicit column name to keep SQL visible, matching `Column("...")`). It may not
  collide with any mapped column (`TORP0158`).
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

**Explicit ADR-0029 rule (`CompiledCatalog.cs:L118-L202`, `SchemaComparer.cs:L278-L299`):**

- `CompiledCatalog.ExpectedTables()` registers **one** `ExpectedTable` for the root table
  holding the union of root columns, the discriminator column, and all subtype columns.
- Root columns keep their `ColumnDefinition` as declared (`ComparesNullability: true`).
- The discriminator column emits `ColumnDefinition(name, discProviderType, isNullable: false,
  databaseType)` with `ComparesNullability: true`.
- Every subtype column emits `definition.For(name, isNullable: true)` (`ColumnDefinition.cs:L90`)
  with `ComparesNullability: true`. Thus:
  - A `NOT NULL` subtype column in PostgreSQL triggers `ColumnRejectsNull` (correct: sibling
    inserts fail).
  - A nullable subtype column in PostgreSQL passes cleanly — **never** flagged as
    `ColumnAllowsNull`, even when the C# member on `TSub` is non-nullable.
- If a row whose discriminator matches `CardPayment` nevertheless contains SQL `NULL` in a
  non-nullable `CardPayment` member, hydration throws `InvalidOperationException` immediately
  (same runtime contract as any corrupt `NULL` in a non-nullable column today).
- `UnmappedRequiredColumn` (`SchemaComparer.cs:L231-L241`) works automatically because the single
  `ExpectedTable` contains every column mapped by the root or any subclass.
- Enum discriminators reuse `MappingCatalog.EnumColumns` and ADR-0021's `MissingEnumType`,
  `EnumTypeLabels`, `MissingEnumConstraint` and `EnumConstraintValues` checks unchanged,
  attached to the root table.
- Optional PostgreSQL conditional constraints such as
  `CHECK ((payment_kind <> 'card') OR (last_four IS NOT NULL))` are left to application
  migrations and are not required or parsed by `ValidateSchemaAsync`.

### 3. Hydration, writes, and Native AOT (zero reflection)

The generator emits **one** `<RootStem>Persistence` implementing
`IEntityPersistence<TRoot, TId, <RootStem>Snapshot>` (with zero reflection, zero `Activator`,
zero expression compilation, and `[UnsafeAccessor]` field access per ADR-0001).

#### 3.1 Shape, type tags, and snapshot

- **Shape column order:**
  1. Root columns (identifier, tenant, version, root fields/components/references): `0 .. R-1`.
  2. Discriminator column: `D = R`.
  3. Subtype columns grouped by subtype in canonical metadata-name order (so file reordering
     never invalidates the shape or SQL cache): `D+1 .. N-1`.
- **Type tags:** the generator assigns a `byte` constant `TypeTag` to each concrete mapped type
  (`0` for concrete root or first concrete subclass, `1..K-1` for the rest; max 255 concrete
  types per hierarchy, refused above that with `TORP0163`). A `static virtual` member
  `TypeTagOf(TRoot entity)` switches on runtime type **most-derived first** (e.g.
  `CreditCardPayment` before `CardPayment` before `Payment`), throwing
  `InvalidOperationException` for an unmapped CLR subtype.
- **Snapshot (`<RootStem>Snapshot`):**
  - If `Mutable(false)` on root: empty struct (same as `PersistenceEmitter.cs:L97-L102`).
  - Otherwise: a `readonly struct` containing `byte TypeTag`, root member fields, and flattened
    fields for every subtype member.
  - **Do not use `[StructLayout(LayoutKind.Explicit)]`** to overlap subtype fields: the CLR and
    Native AOT reject overlapping object references with value types or mismatched offsets. Flat
    fields are GC-safe, zero-allocation, and trivial to compare.

#### 3.2 `Hydrate`, `WrongClassException`, and `Refresh`

- **`WrongClassException`** (`Torpor.Sessions.WrongClassException : InvalidOperationException`):
  new public sealed exception (named after NHibernate's `WrongClassException`, inheriting
  `InvalidOperationException` just like `ObjectNotFoundException` at
  `src/Torpor/Sessions/ObjectNotFoundException.cs:L10` because Torpor has no
  `HibernateException` base class). Properties:
  - `Type RootType`
  - `Type? ExpectedType`
  - `object Identifier`
  - `object? DiscriminatorValue`
- **`ReadId(reader, columns)`:** reads only the root's key columns (unchanged).
- **`Hydrate(reader, columns, id)`:** reads the discriminator at `columns[D]` using the typed
  getter (or ADR-0021 `EnumConversion.ReadCall` for enum discriminators; throws
  `WrongClassException` on `NULL` or unknown value), switches on compile-time constants, creates
  the concrete instance with `new`, fills root members then **only** that concrete type's own and
  inherited members, and returns it as `TRoot`. Sibling columns are never read.
- **`Refresh(entity, reader, columns)`:** reads the discriminator and verifies it equals the
  constant for `TypeTagOf(entity)`. A mismatch throws `WrongClassException` (an external writer
  mutated the immutable discriminator). Otherwise refreshes root members plus that concrete type's
  chain only.
- **`Capture(entity)` and `Changes(entity, in snapshot)`:** switch on runtime type
  **most-derived first**, capturing/comparing only root members plus that subtype's chain.
  `Changes` returns a `ColumnSet` containing only those ordinals — never the discriminator
  ordinal. If `snapshot.TypeTag != TypeTagOf(entity)`, throws `InvalidOperationException`.

#### 3.3 `INSERT`, `UPDATE`, `DELETE`, and `EntityStatements`

To avoid wide SQL statements full of sibling `NULL`s and unnecessary typed-null bindings for
unrelated `jsonb`/enum columns, `EntityStatements` adds per-type-tag statement slots when a
hierarchy is registered (flat entities keep their single slot unchanged with zero overhead):

- **`InsertFor(byte typeTag)`:** pre-rendered `INSERT` listing only `root columns + discriminator
  + concrete subtype chain columns`. The discriminator is bound as a parameter carrying the
  subtype's compile-time constant (reusing the exact same binder path for `string`, `int`, `char`,
  and ADR-0021 native enums). For a key-owning child (ADR-0019), the owner key columns append to
  each concrete subtype's `INSERT`.
- **`Update(ColumnSet changes, VersionWrite version)`:** already keyed by `ColumnSet`
  (`EntityStatements.cs:L35-L36`). The discriminator ordinal is excluded from `UpdatableColumns`
  just like key, version, and tenant (`EntityStatements.cs:L122-L128`), so no generated or
  stateless `UPDATE` ever mutates the discriminator.
- **`FullUpdateFor(byte typeTag)`:** rendered on first use per concrete `typeTag` (outside the
  `MaxCachedUpdates = 64` cache). Sets only that concrete type's updatable columns (never
  sibling columns, never the discriminator).
- **`Delete` / `SelectById` / `SelectByKeys` / `LockedSelect`:** single root statement shared by
  every subtype because key, version, and tenant live on `TRoot`.
- **`IEntityPersistence` contract additions (breaking, pre-1.0 `!`):** optional `static virtual`
  members with flat-entity defaults (so non-TPH generated persistences emit nothing extra):
  - `static virtual int ConcreteTypeCount => 1;`
  - `static virtual byte TypeTagOf(TEntity entity) => 0;`
  - `static virtual ColumnSet UpdatableColumnsFor(byte typeTag) => ...;`
  - `static virtual void BindInsertFor(byte typeTag, TEntity entity, ParameterSink sink)`
  - `static virtual bool IsInstanceOfTag(TEntity entity, byte expectedTag) => true;`
  - `static virtual bool SupportsUpdateSlicesFor(byte typeTag) => SupportsUpdateSlices;`
  - `static virtual ColumnSliceLease BindUpdateSlicesFor(byte typeTag, ...)`
  - `static virtual DiscriminatorFilter DiscriminatorFilterFor(Type subtype)` (or carried on
    `EntityModel` / `SubclassModel`).

#### 3.4 `IStatelessSession.UpdateMultiple` and PostgreSQL `unnest` (ADR-0033 `#142`)

- **Homogeneous batch** (every element has the same concrete `TypeTag`, which includes any call to
  `UpdateMultiple<TLeaf>(leaves)`): runs **one** PostgreSQL `unnest` `ColumnArrayUpdateStatement`
  rendered for that `TypeTag` (`ColumnArrayFullUpdateFor(typeTag)`), bound by
  `BindUpdateSlicesFor(typeTag, ...)`. Zero overhead compared to a flat entity.
- **Mixed concrete subtypes** in `UpdateMultiple<TRoot>(entities)`:
  - All elements are validated and tenant-filled first, identically to
    `StatelessWritesOfEntity.cs:L155-L175`.
  - Elements are partitioned into per-`TypeTag` buckets storing original input indices alongside
    the entities.
  - Inside **one transaction** (the caller's transaction, or one implicit transaction started
    before the first bucket executes), each non-empty bucket runs **one** `unnest`
    `ColumnArrayUpdate` (falling back to existing per-row `WriteBatching` only for a bucket where
    `SupportsUpdateSlicesFor(typeTag)` is `false` or the driver rejects arrays).
  - Returned generated versions (`xmin`) and `StaleAt(originalIndex)` are mapped back through the
    bucket's index array so `StaleObjectStateException` and version acceptance always identify the
    exact input element.
  - If a hierarchy contains 3 concrete subtypes and a batch updates 10,000 mixed rows, the session
    sends 3 `unnest` statements in one transaction rather than 10,000 individual `UPDATE`s.

### 4. Session identity map and associations

#### 4.1 Single identity map per hierarchy root

`EntitySlot<TSub>` stays a process-global index for O(1) lookup, **but a subclass owns no
`EntityEntryTable` and no `EntityTracker`**. `MappingCatalog` registers a `SubclassModel` at
`EntitySlot<TSub>.Index` pointing to `RootSlot = EntitySlot<TRoot>.Index` (plus the subtype's
`DiscriminatorFilter` and `EntityShape` view).

`EntityTrackers._bySlot[EntitySlot<TRoot>.Index]` holds the **one**
`EntityTracker<TRoot, TId, <RootStem>Snapshot, <RootStem>Persistence, TOwnership>`. Every
session call typed as `TSub` resolves to the root tracker via `ForRootOf<TSub>()` (zero
dictionary lookup — one array read to get `RootSlot`, one array read to get the root tracker).

#### 4.2 Step-by-step identity and composition proof

| Operation | Execution path | Identity guarantee |
|---|---|---|
| `Get<TRoot>(id)` then `Get<TSub>(id)` | First call loads row with `SelectById`, switches on disc, stores `CardPayment` in root `_entries[id]`. Second call forwards to root tracker, hits `_entries[id]`, checks `entity is CardPayment` (`true`). | Exact same reference (`ReferenceEquals`); 1 SQL total. |
| `Get<TSub>(id)` then `Get<TRoot>(id)` | First call loads row with `SelectById`, sees `'card'`, stores `CardPayment` in root `_entries[id]`, returns as `CardPayment`. Second call hits root `_entries[id]`. | Exact same reference; 1 SQL total. |
| `Get<TOtherSub>(id)` (cold session) | Queries `SelectById` (no disc filter), sees `'card'`, sees `!(CardPayment is WirePayment)`, throws `WrongClassException` **before** inserting into `_entries`. | Session stays clean; cold and warm sessions agree. |
| `Get<TOtherSub>(id)` (warm session) | Hits root `_entries[id]` holding `CardPayment`, checks `entity is WirePayment` (`false`), throws `WrongClassException`. | Exact same exception as cold session; no duplicate row. |
| `Add<TSub>(e)` / `Delete<TSub>(e)` | Forwards directly to root tracker. `Add<CardPayment>(c)` is immediately visible to `Get<Payment>(c.Id)`. `Delete<Payment>(c)` hides `c` from both `Get<Payment>` and `Get<CardPayment>`. | One entry, one `EntryState`, one flush rank. |
| `Contains<T>(e)` | Forwards to root tracker; returns `true` only if tracked (not `Removed`) **and** `e is T`. | `Contains<Payment>(c) == true`; `Contains<CardPayment>(c) == true`. |
| `Evict<T>(e)` | Forwards to root tracker; forgets single entry, detaches all collections (root + subtype), removes from unloaded queues, cascades eviction through concrete subtype's collections. | No ghost entry under another CLR type. |
| `IsReadOnly<T>(e)` / `SetReadOnly<T>(e, flag)` | Forwards to root tracker; flips `EntryFlags` / snapshot on the single entry. | `SetReadOnly<Payment>(c, true)` makes `IsReadOnly<CardPayment>(c) == true`. |
| `Reference<TRoot, TId>` & `Reference<TSub, TId>` (ADR-0022, `#96`) | Both resolve target slot to `RootSlot`. `Targets.Read<TSub, TId>` probes root `_entries` and root `StagedEntities<TRoot, TId, TSnapshot>`. Initializing `order1.Payment` then `order2.CardPayment` hits the single tracked `CardPayment` with zero SQL. A dangling key throws `ObjectNotFoundException`; a wrong-subtype row throws `WrongClassException`. | Works identically for single and composite keys (`#96`). |
| `FlushRanks` (`FlushRanks.cs:L17-L78`) | Every reference edge targeting `TRoot` or `TSub` resolves to `RootSlot`. Cycles through a subtype (e.g. `Order -> Payment`, `CardPayment -> Order`) are rejected by `TORP0031` and `FlushRanks`. | One canonical flush rank per hierarchy. |
| `OneToMany<TRoot>` (`BatchSize` / `Fetch`, ADR-0017) | `CollectionSelects` / `CollectionArraySelects` query `payments` with no disc filter; each row hydrates via disc switch and probes root `_entries`. | Sibling subtypes coexist in one `PersistentBag<Payment>`. |
| `OneToMany<TSub>` (`BatchSize` / `Fetch`, ADR-0017) | `CollectionSelects` / `CollectionArraySelects` append `AND disc = @p` (or `IN (...)` for non-leaf). Rows probe root `_entries` (reusing already-tracked instances). | Single identity map; batched loads still work. |
| Unidirectional key-owning `OneToMany` (ADR-0019) | `CollectionEdges` maps child types to `RootSlot`. Owner key columns live on the root table. A hierarchy accepts **at most one** key-owning parent edge (`TORP0159`), preserving `EntityShape.OwnerKeyColumns` (`EntityShape.cs:L98`). | No conflicting owner keys in one table. |
| Subclass-declared `OneToMany` | `TPersistence.CascadeCollections` switches on concrete runtime type (most-derived first) and visits collections declared on that subtype chain. | Lazy load, cascade, eviction and orphan delete all work. |
| `OwnerGuards` (ADR-0024) | `OwnerGuards<TRoot, TId, TSnapshot>` lives on the single root tracker. A collection change on either a root or subclass collection sets `VersionDue.Due` on that entry, sending one version-only `UPDATE` first and alone, then switching the column update to `VersionWrite.AlreadyWritten`. | Single guard, single row version. |
| `MultiTenancy` (ADR-0013) | `TenantId` lives only on `TRoot` (`TORP0157` on subclasses). `ColumnOwnership` runs `VerifyRow` **before** `ReadId` and **before** discriminator switching, so a foreign tenant row throws `TenantMismatchException` without leaking its subtype via `WrongClassException`. `EnsureTenant` switches most-derived first to verify references declared on `TSub`. | No cross-tenant subtype oracle; single route per root table. |
| `SessionContext` `[Aggregate]` / `[Sql]` (ADR-0023) | `ContextPipeline` receives both root and subclass entries. `[Aggregate(typeof(Payment))]` and `[Aggregate(typeof(CardPayment))]` may both appear on one context as distinct repositories (`SameEntity` distinguishes CLR types); both delegate to the same session's root tracker. `[Sql]` methods returning `TRoot` or `TSub` call `AddEntity<TRoot>()` / `AddEntity<TSub>()`. | Zero duplicate instances across repositories in one context. |

### 5. Polymorphic queries, criteria, and native SQL

- **`Query<TRoot>()`:** emits `SELECT <all shape columns> FROM payments` with no discriminator
  predicate (plus tenant predicate if scoped). Hydrates every row via discriminator switch into
  the root identity map. Uses `<RootStem>Columns`.
- **`Query<TSub>()`:** `SelectShape<TSub>` and `CountShape` append a discriminator predicate from
  `SubclassModel.DiscriminatorFilter`:
  - Leaf subtype: `AND "payment_kind" = @p0`.
  - Non-leaf subtype (abstract intermediate or concrete base with descendants):
    `AND "payment_kind" IN (@p0, @p1, ...)` listing every concrete discriminator value in `TSub`'s
    subtree (including `TSub` itself when concrete).
  - `Count()` / `CountAsync()` apply the exact same discriminator predicate.
  - `Skip`, `Take`, `OrderBy`, `Fetch`, `LockMode` and `SetReadOnly` apply unchanged.
- **`<SubStem>Columns` and variance:** because `Column<TEntity, TValue>`
  (`src/Torpor/Sessions/Queries/Criteria/Column.cs:L13`) is a **class** (C# permits `in`/`out`
  variance only on interfaces and delegates), `PaymentColumns.Amount` (`Column<Payment, Money>`)
  cannot be passed directly to `ICriteria<CardPayment>.Where(...)`. Each `<SubStem>Columns`
  therefore re-emits inherited root/ancestor columns typed as `Column<TSub, TValue>` alongside
  `TSub`'s own columns, all referencing `<RootStem>Persistence.CriteriaShape`. Zero runtime
  allocation and zero breaking change to `Column<TEntity, TValue>`.
- **Filtering `Query<TRoot>()` on subtype columns:** **not offered in v1.** Callers use
  `Query<TSub>()` with `<SubStem>Columns` when filtering on subtype-only columns, avoiding
  confusing SQL `NULL` semantics on sibling rows and keeping `<RootStem>Columns` strictly scoped
  to `TRoot`. A future additive `OfType<TSub>()` / `As<TSub>(...)` API is left open (Question 7).
- **`ISQLQuery.AddEntity<TRoot>()` and `AddEntity<TSub>()`:**
  - `AddEntity<TRoot>()` resolves the root `EntityShape` through `EntityColumnMapCache`, hydrates
    via the discriminator switch, and deduplicates in the root tracker (or returns untracked rows
    on `IStatelessSession`).
  - `AddEntity<TSub>()` requires the discriminator column in the result set, hydrates through the
    root tracker, and throws `WrongClassException` if any returned row's discriminator is not in
    `TSub`'s concrete subtree. It never silently drops rows.
  - `<RootStem>Columns.All()` / `All(alias)` emits the full root shape column list (root +
    discriminator + all subtype columns) so `SELECT {PaymentColumns.All()} FROM
    {PaymentColumns.Table}` feeds `AddEntity<Payment>()` directly. `<SubStem>Columns.All()` emits
    the same full shape list in v1 (see Question 9).
- **`IStatelessSession.Query<T>()` and `AddEntity<T>()`:** apply the exact same discriminator
  filter, subtype check, and hydration switch through `UntrackedRows`.

### 6. NHibernate comparison and deviations

| Area | NHibernate mapping-by-code | Torpor ADR-0034 | Reason for deviation |
|---|---|---|---|
| Root discriminator | `Discriminator(x => { x.Column("..."); x.Type(...); })` | `Discriminator<TDisc>("col")` (+ ADR-0021 enum modifiers) | Matches Torpor's `Id<T>`, `Field<T>`, `Version<T>`, `TenantId<T>` DSL style and reuses ADR-0021 enum storage directly |
| Subclass mapping | `SubclassMapping<TSub>` + `DiscriminatorValue(...)` | `SubclassMapping<TSub>` + `DiscriminatorValue(...)` | Exact match (same class name, same single type parameter) |
| Cross-assembly subclasses | Supported at runtime via `AddAssembly` | Same mapping assembly as `ClassMapping<TRoot>` (`TORP0153`) | Zero reflection / Native AOT requires a closed compile-time discriminator `switch` |
| Virtual members & proxies | Required for lazy loading; `Load<T>` returns proxy | Not required; no proxies (`ADR-0022`) | Torpor accesses fields via `[UnsafeAccessor]` and models unloaded state explicitly via `Reference<T, TId>` |
| Discriminator mutability | Read-only by default (`update="false"`) | Always persistence-only and immutable | Prevents in-place CLR type change and duplicate-state disagreement |
| Wrong-class exception | `WrongClassException : HibernateException` | `WrongClassException : InvalidOperationException` | Matches `ObjectNotFoundException`; Torpor has no `HibernateException` base class |
| `Get<TOtherSub>(id)` | To be pinned in Slice 0 (NHibernate classically throws `WrongClassException` for PK-load mismatch) | `WrongClassException` in both cold and warm sessions | Loud mismatch and identical cold/warm behaviour; owner may choose `null` (Question 1) |
| Subtype column DB nullability | Implicitly nullable in `SchemaExport` | Explicitly validated DB-nullable by ADR-0029 (`ColumnRejectsNull` if `NOT NULL`) | Catches broken sibling inserts at startup without falsely flagging non-nullable C# subtype members |
| Bulk `UpdateMultiple<TRoot>` | Not available via `unnest` | Homogeneous `unnest` fast path; mixed subtypes grouped per `TypeTag` into one transaction | Preserves ADR-0033 `#142` single-statement performance without overwriting sibling columns |
| Inherited criteria columns | N/A (HQL / LINQ / ICriteria strings) | Re-emitted on `<SubStem>Columns` as `Column<TSub, TValue>` | `Column<TEntity, TValue>` is a class and therefore invariant in `TEntity` |

### 7. Diagnostics (`TORP0150`–`TORP0169`)

Confirmed absent across the entire repository at `72d3fbb` (`TORP0136` is the highest code in
`MappingDiagnostics.cs`; `TORP0140`–`TORP0144` are reserved by ADR-0033). Codes
`TORP0166`–`TORP0169` stay spare for follow-up slices.

| Code | Severity | Trigger | Fix |
|---|---|---|---|
| `TORP0150` | Error | `SubclassMapping<TSub>` has no mapped `ClassMapping<TRoot>` ancestor in the compilation | Map the base type with `ClassMapping<TRoot>` in the same assembly |
| `TORP0151` | Error | `SubclassMapping<TSub>` inherits from a `ClassMapping<TRoot>` that declares no `Discriminator` | Add `Discriminator<TDisc>("column")` to the root mapping |
| `TORP0152` | Error | `Discriminator<TDisc>` uses an unsupported type (not `string`, `int`, `char`, or enum) | Use `string`, `int`, `char`, or an enum with ADR-0021 storage |
| `TORP0153` | Error | `SubclassMapping<TSub>` lives in a different assembly than its root `ClassMapping<TRoot>` | Move the subclass mapping into the root's mapping assembly |
| `TORP0154` | Error | Concrete root (with subclasses) or concrete subclass omits `DiscriminatorValue` | Call `DiscriminatorValue(value)` in the constructor |
| `TORP0155` | Error | Abstract root or abstract intermediate subclass calls `DiscriminatorValue` | Remove `DiscriminatorValue`; only concrete types have rows |
| `TORP0156` | Error | Entity has both `ClassMapping<T>` and `SubclassMapping<T>`, or multiple `SubclassMapping<T>` | Keep exactly one mapping per entity type |
| `TORP0157` | Error | `SubclassMapping<TSub>` calls `Table`, `Schema`, `Id`, `ComponentAsId`, `Version`, `TenantId`, `Mutable`, or `Discriminator` | Declare table, identity, version, tenant, mutability, and discriminator on the root only |
| `TORP0158` | Error | Duplicate column name across discriminator, root, and subclass mappings (including sibling subclasses) | Rename the column, or lift a genuinely shared member to the common ancestor |
| `TORP0159` | Error | More than one key-owning `OneToMany` edge (ADR-0019) targets types in the same TPH hierarchy | Keep at most one key-owning collection per hierarchy |
| `TORP0160` | Error | `DiscriminatorValue` is not a compile-time constant assignable to `TDisc` (or is `null`) | Pass a non-null constant matching the discriminator type |
| `TORP0161` | Error | Two concrete types in the same hierarchy declare the same `DiscriminatorValue` | Assign a unique discriminator value per concrete type |
| `TORP0162` | Error | TPH hierarchy declares no concrete mapped type (abstract root only) | Map at least one concrete subclass with `SubclassMapping<TSub>` |
| `TORP0163` | Error | Hierarchy exceeds 255 concrete mapped types (`byte` `TypeTag` limit) | Split the model or raise the `TypeTag` width in a future ADR |
| `TORP0164` | Error | Root `ClassMapping<TRoot>` declares `Discriminator` more than once, or `DiscriminatorValue` more than once | Keep one `Discriminator` on the root and one `DiscriminatorValue` per concrete type |
| `TORP0165` | Error | Discriminator column uses enum storage that conflicts with ADR-0021 rules or combines `ConvertedBy` | Use `AsInteger()`, `AsString(...)`, or `AsNativeEnum(...)` alone |

### 8. Implementation slices and verification gates

- **Slice 0 (reference baseline):** Pin NHibernate 5.7.1 behaviour in
  `tests/Torpor.Reference.NHibernate/Inheritance/` covering `Get<TOtherSub>`, `WrongClassException`,
  `Query<TSub>` (leaf and intermediate), polymorphic `OneToMany`, and DB-nullable subclass columns.
- **Slice 1 (DSL, generator reading, diagnostics):** Add `Discriminator`, `DiscriminatorValue`,
  and `SubclassMapping<TSub>` to `Torpor.Mapping`. Add `ResolveHierarchies` to `MappingPipeline`,
  diagnostics `TORP0150`–`TORP0165`, and Roslyn incremental-caching tests proving editing one
  subclass does not re-read sibling mappings. Gate: `dotnet test` generator tests green.
- **Slice 2 (schema, ADR-0029, catalog, statements):** Extend `EntityModel` / `MappingCatalog` /
  `CompiledCatalog` with `SubclassModel` redirecting `RootSlot`. Implement the ADR-0029
  DB-nullability rule for subtype columns and `NOT NULL` discriminator. Emit per-`TypeTag`
  `InsertFor` and `FullUpdateFor` in `EntityStatements`. Gate: PostgreSQL schema-validation tests
  cover `ColumnRejectsNull` on `NOT NULL` subtype columns and green pass on nullable subtype
  columns with non-nullable C# properties.
- **Slice 3 (hydration, writes, root identity map):** Emit discriminator-switched `Hydrate`,
  `Refresh`, `Capture`, `Changes`, `TypeTagOf`, and `WrongClassException`. Route all `Session`
  entry points (`Get`, `Add`, `Delete`, `Contains`, `Evict`, `Clear`, `IsReadOnly`, `SetReadOnly`,
  `Flush`) through the root tracker. Gate: end-to-end PostgreSQL tests prove `ReferenceEquals`
  identity across root/subtype loads, cold/warm `WrongClassException` parity, and `Refresh`
  discriminator mismatch refusal.
- **Slice 4 (criteria, native SQL, Native AOT):** Emit `<SubStem>Columns` with re-emitted
  inherited columns, `DiscriminatorFilter` on `SelectShape`/`CountShape`, and `AddEntity<TSub>()`
  subtype enforcement. Gate: Native AOT publish probe hydrates, queries, inserts, updates, and
  deletes a multi-level TPH hierarchy with zero reflection warnings.
- **Slice 5 (associations, guards, tenancy):** Update `FlushRanks`, `CollectionEdges`,
  `ReferenceFetch`, `SessionCollectionLoader`, `CascadeCollections`, and `EnsureTenant` to route
  via `RootSlot` and switch most-derived first. Gate: PostgreSQL tests cover `Reference<TRoot>` +
  `Reference<TSub>` (single and composite keys), `OneToMany<TRoot>` + `OneToMany<TSub>` with
  `BatchSize`/`Fetch`, ADR-0019 `TORP0159`, ADR-0024 `OwnerGuards`, and ADR-0013 tenant isolation
  (proving foreign-tenant rows throw `TenantMismatchException` before `WrongClassException`).
- **Slice 6 (`IStatelessSession` and benchmarks):** Wire `StatelessSession` reads, writes,
  criteria, `AddEntity`, homogeneous `unnest` `UpdateMultiple`, and mixed-subtype bucketed
  `unnest` inside one transaction (plus per-row fallback). Gate: stale-row attribution tests on
  mixed batches and BenchmarkDotNet comparison vs flat entities in `docs/benchmarks/` covering
  `Get`, `Query`, `Flush`, and `UpdateMultiple` (recording zero regression on flat entities).
- **Slice 7 (`SessionContext`):** Expose subclass mappings to `ContextPipeline` so `[Aggregate]`
  repositories and `[Sql]` methods work for `TRoot` and `TSub` over the single root identity map.
  Gate: context generator tests and end-to-end repository tests green.

## Consequences and not built

**Positive:**
- Zero runtime reflection, zero proxies, zero boxing in discriminator dispatch; full Native AOT.
- Single identity map per hierarchy root eliminates duplicate tracked instances across `Get`,
  `Query`, `AddEntity`, `Reference<T, TId>`, `OneToMany`, `OwnerGuards`, and `[Aggregate]`.
- Per-`TypeTag` `INSERT` / `FullUpdate` avoids wide `NULL`-filled SQL and preserves ADR-0033
  `#142` `unnest` throughput.
- Incremental Roslyn caching stays localized to edited subclasses.

**Negative / trade-offs:**
- Breaking pre-1.0 additions to `IEntityPersistence` (`!`), `MappingCatalog`, and
  `EntityStatements`; user assemblies rebuild.
- Flat snapshot struct carries slots for all subtype members on every tracked instance in the
  hierarchy (bounded, GC-safe, no overlapping layout).
- Wide hierarchies may hit `EntityStatements.MaxCachedUpdates = 64` faster, falling back to
  uncached `UPDATE` rendering (already safe).
- Discriminator-column queries on `Query<TRoot>()` are unavailable in v1.

**Explicitly not built:**
- Table-per-subclass / joined inheritance (TPT, `JoinedSubclassMapping<T>`).
- Table-per-concrete-class inheritance (TPC, `UnionSubclassMapping<T>`).
- Mutable discriminators (changing an entity's CLR type in place).
- Formula-based discriminators or catch-all fallback discriminators for unknown values.
- Cross-assembly subclass mappings.
- Automatic DDL emission for non-enum discriminator `CHECK` constraints or conditional subtype
  `NOT NULL` `CHECK` constraints.
- Filtering directly on subtype columns from `Query<TRoot>()`.

## Open questions for the owner

1. **`Get<TOtherSub>(id)` when the row belongs to a sibling subtype:** throw `WrongClassException`
   in both cold and warm sessions (**recommended** — loud mismatch, cold/warm parity, reuses
   `SelectById`), or filter by discriminator and return `null` in both?
2. **Subclass DSL shape:** separate `SubclassMapping<TSub>` (**recommended** — NHibernate parity,
   best incremental generator caching), or inline `Subclass<TSub>(...)` inside
   `ClassMapping<TRoot>`?
3. **Duplicate column names across sibling subclasses:** reject with `TORP0158` (**recommended** —
   keeps `EntityShape` 1-to-1 and unambiguous), or allow when provider type and nullability match?
4. **Discriminator member visibility:** persistence-only shadow column (**recommended** — avoids
   duplicate truth beside the CLR type), or optional read-only CLR property/field mapping?
5. **Mixed subtypes in `IStatelessSession.UpdateMultiple<TRoot>`:** bucket by `TypeTag` and run
   one `unnest` per subtype inside one transaction (**recommended** — keeps bulk speed), or fall
   back directly to per-row `AtomicBatch`?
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
