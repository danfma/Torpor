# ADR-0026: A composite primary key is one value object

- **Status:** Built (2026-12-10) in the slices below. Open: Native AOT run of the PostgreSQL scenarios (the supervisor runs it), and the items under "Not built".
- **Date:** 2026-12-10
- **Amends:** ADR-0002 (identifiers), ADR-0008 (foreign keys), ADR-0009 and ADR-0019
  (collection keys), ADR-0011 (identifier criteria), ADR-0017 (key batches).

## Context

FluxoEscolar uses tenant-first primary keys, natural text keys and client-assigned UUID v7 ids.
Its tables carry `tenant_id` on every row and reference each other by composite foreign keys such
as `(tenant_id, class_group_id)`. Row-level security, not Torpor, filters by tenant.
The domain represents a composite identifier as one readonly record struct. It must stay one
typed value in the session, not an array of objects.

The survey used trail against main 41ee2d2. `ClassMapping.Id` maps one scalar field.
ADR-0002 already provides `ComponentMapping.Field` and `Property`, complete struct-field
validation and generated accessors. `PersistenceEmitter` read and bound the identity with
`Columns.Single()` and emitted only its first column into `EntityShape`.
`EntityEntryTable` already stores `TId`, uses its equality in a typed dictionary and retains
the original identifier in `IdAt`. `EntityTracker` uses that retained value for deletes and
locks and detects an altered identifier.

`EntityStatementSyntax.Condition` already joins key columns in key order and appends version
and tenant predicates. Updates exclude every key ordinal. Locked verification selects all
key columns in key order. ADR-0024's generated-version guard assigns the first key to itself.
However, `SelectByKeys` requires one key for its array predicate. `ManyToOneEdge` carries one
column. Collection selections, owner links and `GroupedEntityList` likewise carry one FK
column, and `KeyCollector` accepts exactly one value per key. `Restrictions` has conjunctions
but no whole-key comparison. These paths need deliberate multi-column support.

There is no `Load(id)` in Torpor and none is added. `Get` is the one by-key read.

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
delete and lock binding keep `TId`; no reflection, boxing or object-array fallback.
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

### 3. References and shared columns

`ManyToOne<TTarget, TKey>("_target").Columns("tenant_id", "class_group_id")` names the FK
columns in the target key's leaf order. `Column("x")` stays the one-column spelling. The
reader needs no target knowledge: it records the names. The resolver checks that the count
equals the target's key leaf count (TORP0104) and gives each column the type, converter and
getter of the leaf at its position. A reference reads its whole key without loading its target.
A nullable reference is absent when every owned FK column is NULL. Some NULL and some not is
refused at hydration with an `InvalidOperationException` that names the reference.

A FK column of a composite reference is very often a column the entity already maps, because
`tenant_id` is a leaf of the child's own key. NHibernate spells that `insert="false"
update="false"` on one of two members that name the same column. Torpor decides it once, by
rule, without a flag:

- A reference column is **shared** when another member of the same entity that is not a
  reference maps a column of that name: a key leaf, a plain field or the version.
  Names are compared ordinally; a name that differs only in case stays TORP0026.
- A shared column belongs to that other member. The reference reads it (hydration reads the
  physical ordinal of the owning member) but never binds it in an INSERT or an UPDATE, so the
  column is written once. The database's composite foreign key checks the value that member
  wrote against the target's key.
- The shared column's provider type must equal the target leaf's (TORP0106).
- A reference whose columns are all shared would never write its key; it is refused
  (TORP0107). Leave one column of its own.
- Two references that name one column, with no other member mapping it, are a duplicate
  column (TORP0006): sharing is with a non-reference member only.
- The reference holds the whole key in the snapshot, so a changed reference marks only its
  own (non-shared) columns dirty.

This relaxes ADR-0002's duplicate-column rule for references only. A key leaf and the tenant
member of ADR-0013's column isolation naming one column remain TORP0006. FluxoEscolar enforces
tenancy with row-level security, so its `tenant_id` is a key leaf and nothing else.

### 4. Collections keyed by a composite owner

Key-owning collections accept several columns: `.Key("tenant_id", "class_group_id")`, in
the owner's key leaf order; the count must equal the owner's key leaf count (TORP0104).
Inverse collections use the resolved reference's columns. The same sharing rule applies: a key
column that the child already maps as a non-reference member is shared. The child's INSERT
writes only the owner-key columns the child does not map; the owner's whole key still drives
every select and the owner link. This amends ADR-0019 Decision 1, which refused a key column
that is a column of the child (TORP0006/TORP0026): for a single-column key it is unchanged; for
a composite key it now refuses only when every key column is a column of the child, because
nothing would be left to write.

The INSERT writes the owned columns by calling the owner's generated `BindId` through a
filtering parameter binder that drops the shared positions. The filter exists only for a
composite owner key with a shared column; a single-column key binds exactly as before.

Collection selects are `WHERE k1 = $1 AND k2 = $2 [AND tenant]`, binding the owner's `BindId`.
`GroupedEntityList` stitches a batch row to its owner by reading every key column of the row.

### 5. Batch and fetch loading

`= ANY($1)` cannot take a composite value. Decision: unnest one array per leaf,

```sql
WHERE ("tenant_id", "id") IN (SELECT * FROM unnest($1, $2)) [AND tenant]
```

not a row-value list `IN (($1,$2),($3,$4))`. The statement text is the same for every batch
size, so the command text stays cacheable and the parameter count stays at one per leaf, far
below PostgreSQL's 65535 limit; no chunking of complete keys is needed. A disjunction
of key conjunctions is not used: it would grow the text with the batch. Separate `IN` lists
are never used: they cross tenants and ids.

`KeyCollector` keeps one typed column per position of the key (no `MakeGenericType`); the
first key fixes the count and the provider types, and a later key that differs fails.
`KeyBatch` binds one array per column and finds the slot of a row from its key columns by a
combined hash, then compares each column. The single-column path keeps `KeyBatch<T>` and its
`Dictionary<T, int>` untouched. `SelectByKeys` renders the unnest form when the shape has more
than one key ordinal and the `ANY` form otherwise. A new `InKeysPredicate` node carries the
operand columns and the array parameters so the dialect decides the form.

### 6. Criteria and diagnostics

A composite identifier adds a generated typed `IdEq(TKey)` to the entity's criteria class
(`<Stem>Columns`, the one `Restrictions` already uses). It binds all key leaves with the same
converters and order as `BindId` and renders their conjunction. It is not generated for a
single-column `Id`. Leaf descriptors retain ordinary comparisons. Whole-key ordering and `In`
over whole keys are not offered.

The survey's highest allocated id on main is TORP0101. These ids are reserved by this ADR and
may be renumbered at merge when another branch has taken the same ids:

| Id | Refusal |
|---|---|
| TORP0102 | Component identifier is not a readonly non-nullable equatable struct |
| TORP0103 | Component identifier has a nullable leaf |
| TORP0104 | FK or owner key column count differs from the key's leaf count |
| TORP0105 | A composite column list is unreadable (not constants) or repeats a column |
| TORP0106 | A shared FK column has another provider type than the target's key leaf |
| TORP0107 | Every column of a reference is shared, so it would write nothing |

Reuse TORP0004 for conflicting identity declarations, TORP0016 for unmapped fields and
TORP0006 for duplicate leaves/physical columns. Refused mappings emit no persistence;
other accepted mappings still generate compilable output. Half-typed code must not throw.

## Deviations from NHibernate

Only a single equatable value object is a composite identifier. There is no unnamed
`CompositeId`, object-array id, key-many-to-one identifier part, mutable key class or runtime
mapping execution. Mapping is statically extracted and keys are assigned by the client.
The existing Torpor component DSL uses `Property` and `Field`, not NHibernate's `Property`
mapper callbacks. Sharing a column between a reference and another member is by rule, not by
`insert="false" update="false"`. Composite fetches use unnested typed arrays, not dynamic types.

## Consequences

The identity map remains strongly typed. Generator work reuses component access and
conversions. Multi-column references and owner metadata are public contract changes and
must use breaking Conventional Commits. Composite batching costs one array parameter per leaf
and a semi-join; PostgreSQL plans it as a hash or index join. Sharing is a rule a reader
must know: a reference's `Columns` may name a column another member writes.

## Implementation slices with tests

1. **Generator identity mapping and binding.** Both `ComponentAsId` forms and refusals.
   Emit all key columns, whole-key reading, hydration, unrolled binding and exclusion of
   every key leaf from updates.
2. **Tracker and runtime statements.** Tests that pin whole-key equality, same local id in
   different tenants, original identifier, changed-key refusal, `Get`, delete, all lock
   modes and version-only updates.
3. **Criteria.** Generated `IdEq` (`IdentifierCriteria`, over the persistence's own `BindId`).
4. **Associations and collections.** `Columns`, shared columns, `KeyColumns` on the edges,
   whole-key reads and writes, `Key(params)`, complete-key selects, `InKeysPredicate` and the
   unnest array select, `CompositeKeyBatch`, the filtering `PartialOwnerKey`, TORP0104 to
   TORP0107. Built as one commit because the edge types are shared; the tests are the
   generator suite, the fake-database samples and the `Torpor.Tests` units.
5. **PostgreSQL scenarios.** `CompositeKeyScenarios` in the shared set, so the JIT and the
   AOT suites run them: tenant-first keys, client UUID v7 ids, a natural text leaf, the shared
   tenant column, a reference that owns both its columns (NULL in both, and half a key is
   refused), `xmin` stale writes, locks of one tenant's row, both collection forms, batched and
   fetched loads of two tenants that share a local id, the owner's `xmin` guard, and `IdEq`.
   The scenarios found one generator bug (an absent composite reference wrote the empty
   `Guid`); it is fixed with a fake-database regression test.

## Not built

- **Native AOT run.** The scenarios ran under JIT here; the pre-commit hook runs the AOT suite
  with them only when the supervisor's environment has the database.
- **A batch loader of many-to-one targets.** `SelectByKeys` renders the unnest form for a
  composite key and is unit tested, but no runtime path batches reference targets yet (ADR-0017
  planned it); the first one must use `KeyCollector` with the key's width.
- **Shared columns with `Tenant(...)`** (open question 1), and shared columns for a
  single-column reference.
- **Unit tests of `CollectionEdges` for composite edges.** The fake-database and PostgreSQL
  scenarios cover them through the generated edges.

## Open questions

1. **Shared tenant leaf under column isolation?** A key leaf and ADR-0013's `Tenant(...)`
   naming one column stays refused. A later ADR may let the tenant member read its value
   from the identity.
2. **Mutable or reference-type component ids?** Refused to protect hash-map stability.
3. **Generated composite ids?** The application assigns the whole key, including UUID v7
   leaves. No partial server-generated key.
