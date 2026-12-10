# ADR-0026: A composite primary key is one value object

- **Status:** Decided for implementation; slices below are ordered checkpoints.
- **Date:** 2026-12-10
- **Amends:** ADR-0002 (identifiers), ADR-0008 (foreign keys), ADR-0009 and ADR-0019
  (collection keys), ADR-0011 (identifier criteria), ADR-0017 (key batches).

## Context

FluxoEscolar uses tenant-first primary keys, natural text keys and client-assigned UUID v7 ids.
The domain represents a composite identifier as one readonly record struct. It must stay one
typed value in the session, not an array of objects.

The survey used trail against main 41ee2d2. `ClassMapping.Id` maps one scalar field.
ADR-0002 already provides `ComponentMapping.Field` and `Property`, complete struct-field
validation and generated accessors. `PersistenceEmitter` reads and binds the identity with
`Columns.Single()` and emits only its first column into `EntityShape`.
`EntityEntryTable` already stores `TId`, uses its equality in a typed dictionary and retains
the original identifier in `IdAt`. `EntityTracker` uses that retained value for deletes and
locks and detects an altered identifier.

`EntityStatementSyntax.Condition` already joins key columns in key order and appends version
and tenant predicates. Updates exclude every key ordinal. Locked verification selects all
key columns in key order. ADR-0024's generated-version guard assigns the first key to itself.
However, `SelectByKeys` requires one key for its array predicate. `ManyToOneEdge` carries one
column. Collection selections and owner links likewise carry one FK column. `Restrictions`
has conjunctions but no `IdEq` today. These latter paths need deliberate multi-column support.

## Decisions

### 1. Mapping and value semantics

Use NHibernate's `ComponentAsId` name and reuse the existing component DSL:

```csharp
ComponentAsId(x => x.Id, key =>
{
    key.Property(k => k.TenantId).Column("tenant_id");
    key.Property(k => k.Id).Column("id");
});
```

Also accept `ComponentAsId<ClassGroupKey>("_id", key => { ... })` for private fields.
`Property` replaces the suggested `Map` because it already exists. Conversion remains
per leaf with `ConvertedBy`. Exactly one of `Id` and `ComponentAsId` is required. A
component identifier is a readonly, non-nullable struct implementing `IEquatable<T>`.
Every instance field is mapped exactly once. Each leaf is non-nullable. Existing component
visibility, field, selector, duplicate-column and static-extraction diagnostics still apply.
There is no generated identifier strategy: the application assigns the whole key.

Equality and hashing are the struct's own. Snapshots retain the whole key. Hydration reads
all its columns once and constructs it through the existing component accessors. `Get`,
`Load`, delete and lock binding keep `TId`; no reflection, boxing or object-array fallback.
An identifier cannot change while tracked, including a change of just its tenant part.

### 2. Column order and statements

Key leaf declaration order is authoritative, independent of other entity members. Inserts
keep physical mapping order. Reads use each physical ordinal through `IColumnMap`. Key
predicates and bindings use key order. Update parameters are changed columns, next counter
version when applicable, all key leaves, current version when applicable, then tenant.
Deletes and locks use all key leaves before version and tenant. Generated-version guards
continue assigning only the first key column to itself.

Single-column `Id` emits the same direct read and bind calls as before. No runtime loop or
allocation is added to that path. Component binding is unrolled at generation time.

### 3. References, collections and batching

`ManyToOne<TTarget, TKey>("_target").Columns("tenant_id", "class_group_id")` names the FK
leaves in target key order. `Column` stays the one-column spelling. Metadata carries the
ordered FK columns, and startup validates the count and each column. A reference reads its
whole key without loading its target. Missing optional references require all FK leaves
NULL; a partial NULL key is refused. Flush rank and cascade semantics do not change.

Key-owning collections gain `.Key("tenant_id", "class_group_id")`; inverse collections use
the resolved reference's columns. Every owner leaf is included in the child's INSERT.
Batch and fetch loading uses a disjunction of complete key conjunctions with flattened,
typed parameters for composite keys. It never uses separate IN lists, which would cross
tenant and id combinations. Single keys retain their existing `ANY` array path.

Overlapping physical columns are not silently written twice. Until a separate shared-column
mapping contract is designed, two mapped members cannot claim one column, including a
tenant leaf shared by an identity and a reference. A tenant-first composite identifier can
be used under database/schema isolation or application row-level security without a separate
`TenantId` mapping. Column isolation sharing the identity's tenant leaf needs that future
contract; adding a second independent tenant column remains supported.

### 4. Criteria and diagnostics

Add a generated typed `IdEq(TKey)` factory to the entity's criteria container. It binds all
key leaves with the same converters and order as `BindId` and renders their conjunction.
Leaf descriptors retain ordinary comparisons. Whole-key ordering is not offered.

The survey's highest allocated id is TORP0101. Reserve:

| Id | Refusal |
|---|---|
| TORP0102 | Component identifier is not a readonly non-nullable equatable struct |
| TORP0103 | Component identifier has a nullable leaf |
| TORP0104 | FK column count differs from target key count |
| TORP0105 | Composite FK column declaration is unreadable or repeated |

Reuse TORP0004 for conflicting identity declarations, TORP0016 for unmapped fields and
TORP0006 for duplicate leaves/physical columns. Refused mappings emit no persistence;
other accepted mappings still generate compilable output. Half-typed code must not throw.

## Deviations from NHibernate

Only a single equatable value object is a composite identifier. There is no unnamed
`CompositeId`, object-array id, key-many-to-one identifier part, mutable key class or runtime
mapping execution. Mapping is statically extracted and keys are assigned by the client.
The existing Torpor component DSL uses `Property` and `Field`, not NHibernate's `Property`
mapper callbacks. Composite fetches use typed scalar parameters, not dynamic types.

## Consequences

The identity map remains strongly typed. Generator work reuses component access and
conversions. Multi-column references and owner metadata are public contract changes and
must use breaking Conventional Commits. Composite batching has larger SQL and parameter
counts than the single-key array path. Shared tenant/FK columns are an explicit limitation,
not an implicit second write of a column.

## Implementation slices with tests

1. **Generator identity mapping and binding.** Add both `ComponentAsId` forms and refusals.
   Emit all key columns, whole-key reading, hydration, unrolled binding and exclusion of
   every key leaf from updates. Tests first: converted/text leaves, reversed result ordinals,
   schema-qualified shapes, counter/xmin binding, duplicate/missing/nullable fields,
   conflicting identities and half-typed selectors. Accepted output compiles; refused input
   does not crash the generator or break unrelated generated output.
2. **Tracker and runtime statements.** Pin whole-key equality, same local id in different
   tenants, original `IdAt`, changed-key refusal, Get/Load/delete, all lock modes and
   version-only updates. Reuse existing composite SQL support. Test sync and async, key
   order differing from physical order, versions and schema qualification.
3. **Associations.** Add ordered `Columns` and metadata; composite lazy/eager key reads,
   NULL policy, count/startup validation, typed bindings and cascade ordering. Test invalid
   and half-typed DSL, converters, reference fetch and single-column regression.
4. **Collections and key batches.** Multi-column owner links and key-owning INSERTs;
   inverse/key-owning lazy and fetch loading use complete-key disjunctions. Test same local
   id in different tenants, orphan deletes, batching and owner-version guards.
5. **Criteria and PostgreSQL scenarios.** Generated `IdEq`, leaves and conversions. Shared
   JIT/AOT scenarios exercise tenant-first keys, natural text leaves, client UUID v7,
   identity reuse, stale counter/xmin writes, locks, references and both collection forms.
   Run the AOT project under JIT here; Native AOT is run by the supervisor.

Each completed slice is committed separately. If a later slice exceeds this estimate,
retain completed slices and report the exact remaining paths and coverage.

## Open questions

1. **Shared tenant columns?** Recommend a later ADR for shared-column ownership rather than
   weakening duplicate detection. Default: refuse duplicate physical columns.
2. **Mutable or reference-type component ids?** Recommend refusing them to protect hash-map
   stability. Default: readonly equatable structs only.
3. **PostgreSQL parameter limits for large fetches?** Recommend chunking complete composite
   keys before the driver limit. Default: preserve configured batch limits and add bounded
   composite chunks in slice 4.
4. **Generated composite ids?** Recommend application assignment, including UUID v7 leaves.
   Default: no partial server-generated key.
