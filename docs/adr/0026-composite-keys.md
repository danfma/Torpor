# ADR-0026: A composite primary key is one value object

- **Status:** Built (2026-12-10) in the slices below; revised on 2026-12-11 after the first and second review rounds (issue #103) and the merges of ADR-0021, ADR-0022, ADR-0023 slice 2B, ADR-0027 and ADR-0028. Open: the items under "Not built".
- **Date:** 2026-12-10
- **Amends:** ADR-0002 (identifiers), ADR-0008 (foreign keys), ADR-0009 and ADR-0019
  (collection keys), ADR-0011 (identifier criteria), ADR-0017 (key batches). **Composes with**
  ADR-0022: full references to composite-key targets are supported (issue #96, 2026-12-21; see
  Decision 3).
- **Composed with** [ADR-0029](0029-schema-validation.md) (schema validation): generated
  `ColumnDefinitions` describe each key leaf and foreign key column, and a key-owning
  collection's `ForeignKey` columns pair with the owner's key columns by position in
  `CompiledCatalog`'s expected tables (ADR-0029, Decision 3).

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
columns in the target key's leaf order. `Column("x")` stays the one-column spelling; both on one
reference are refused (TORP0116). The reader needs no target knowledge: it records the names. The
resolver checks that the count equals the target's key leaf count (TORP0112) and gives each column
the type, converter and getter of the leaf at its position. A reference reads its whole key without
loading its target. A nullable reference is absent when every owned FK column is NULL. Some NULL
and some not is refused at hydration with an `InvalidOperationException` that names the reference.

**Reference model (ADR-0022).** A composite reference is generated on ADR-0022's model: a
key-only member (`.KeyOnly()`) is a field of the key struct itself (`ClassGroupKey` or
`ClassGroupKey?`), and a full reference keys its `Unloaded` state with the whole key.
`ManyToOneEdge` carries the columns as `KeyColumns` and is built only through its `Reference` and
`KeyOnly` factories (the one-string overloads stay: the coordinator's recommendation, pending the
owner). Issue #96 (2026-12-21) lifted ADR-0022's catalog refusal of a full reference to a
composite-key target: `Initialize`, `InitializeAsync`, `ICriteria.Fetch`, `Get(id, association)`,
`GetAsync(id, association)`, and `IStatelessSession.Query().Fetch` load one distinct key with
`SelectById` and two or more with `SelectByKeys` (`unnest`, casting any database-typed leaf such as
a native PostgreSQL enum).

A FK column of a composite reference is very often a column the entity already maps, because
`tenant_id` is a leaf of the child's own key. NHibernate spells that `insert="false"
update="false"` on one of two members that name the same column. Torpor decides it once, by
one rule, without a flag. The same rule serves a key-owning collection's composite key
(Decision 4):

- **The rule.** A column is shared only when it is a leaf of the entity's own key: only the key
  *lends its columns*. A key never changes while it is tracked, so no UPDATE can write the shared
  column without the key leaf that reads it. A plain field or a version (counter or generated) is
  refused (TORP0117): an UPDATE that changed it alone would repoint the row at another tenant's
  target, and a version changes on every write. This narrowing is the coordinator's decision
  (2026-12-11, review of #103); relaxing it later needs a check on the UPDATE side too (see "Not
  built"). The tenant of ADR-0013's column isolation and another reference's own column lend
  nothing either (TORP0006). Names are compared ordinally; a name that differs only in case stays
  TORP0026. The mapping reader decides it for a reference, once, and records the shared columns
  on it; the resolver and the emitter find the lending key leaf by its column name.
- A shared column belongs to the key leaf that lends it. The reference reads it (hydration reads
  the physical ordinal of that member) but never binds it in an INSERT or an UPDATE, so the column
  is written once.
- **The shared leaf is checked before the write.** The row holds the lending member's value in the
  shared column, so a key whose leaf there holds another value would point the row at the target
  of the same local key in another tenant, and the database's composite foreign key would accept
  it (a natural text key such as `"MAT"` exists in every tenant). The generated `WrittenKey`
  accessor compares each shared leaf with the lending key leaf's value, as provider values, and
  throws `InvalidOperationException` (kept: the coordinator's recommendation, pending the owner) while the INSERT or
  the UPDATE of the reference's columns is bound, before the statement is executed.
- The shared column's provider type and database type must equal the target leaf's (TORP0114).
- A reference whose columns are all shared would never write its key; it is refused
  (TORP0115). Leave one column of its own.
- Two references that name one column, with no key leaf mapping it, are a duplicate column
  (TORP0006); so are a reference column and the `Tenant(...)` column (decided, with a test: the
  tenant member is not a lender).
- The descriptors and accessors a composite reference's leaves get (`<Member><Leaf>`,
  `<Member><Leaf>Written`, `<Member>WrittenKey`) are named only by the resolution, which checks
  them by the reader's rules (TORP0040, TORP0008); `IdEq` is reserved on a composite key.
- The reference holds the whole key in the snapshot, so a changed reference marks only its
  own (non-shared) columns dirty.

This relaxes ADR-0002's duplicate-column rule for composite references only; a single-column
reference shares nothing. A key leaf and the tenant member of ADR-0013's column isolation naming
one column remain TORP0006. FluxoEscolar enforces tenancy with row-level security, so its
`tenant_id` is a key leaf and nothing else.

### 4. Collections keyed by a composite owner

Key-owning collections accept several columns: `.Key("tenant_id", "class_group_id")`, in
the owner's key leaf order; the count must equal the owner's key leaf count (TORP0112).
Inverse collections use the resolved reference's columns. Decision 3's rule decides which key
columns are shared: a key column that is a leaf of the child's key is shared, with the provider
type and database type of the owner's key leaf (TORP0114); a column of a plain field or version of the child is
TORP0117, and a column of the child's tenant or of a child reference is a duplicate (TORP0006).
The session's own check of the edges (`CollectionEdges`) applies the same rule: it shares only a
key ordinal of the child. The child's INSERT writes only the owner-key columns the child does not map;
the owner's whole key still drives every select and the owner link. This amends ADR-0019
Decision 1, which refused a key column that is a column of the child (TORP0006/TORP0026): for a
single-column key it is unchanged; for a composite key it refuses only what the rule does not
share, and a key with every column shared (TORP0115).

`CollectionEdges` records, on the child's `OwnerKeyEdge`, the child's column of each shared leaf,
and the edge computes once the INSERT parameter of each (`EntityStatementSyntax.InsertParameterOf`,
beside the INSERT's own layout). The INSERT binds the owner's generated `BindId` through `SharedOwnerKeyCheck`, a binder that
keeps the child's values of the shared columns while the child's columns are bound, compares
the owner key's shared leaves with them and drops those leaves. A child whose shared column holds
another value than its owner's key (a `StaffLink` of tenant B in a class group of tenant A) is
refused before the INSERT is executed, for the reason Decision 3 gives; the message is built only
on a mismatch. Only such a child pays for the check:
a single-column key, or a composite one that shares nothing, binds exactly as before.

Collection selects are `WHERE k1 = $1 AND k2 = $2 [AND tenant]`, binding the owner's `BindId`.
`GroupedEntityList` stitches a batch row to its owner by the key columns of the row.

### 5. Batch and fetch loading

`= ANY($1)` cannot take a composite value. Decision: unnest one array per leaf,

```sql
WHERE ("tenant_id", "id") IN (SELECT * FROM unnest($1, $2)) [AND tenant]
```

When any composite key leaf carries a `DatabaseTypeName` (such as a native PostgreSQL enum),
`PostgreSqlDialect` casts the unnested columns so plain text arrays match the column types:

```sql
WHERE ("status", "seq") IN (
    SELECT "v"."c0"::"schema"."OrderStatus", "v"."c1"
    FROM unnest($1, $2) AS "v"("c0", "c1")
) [AND tenant]
```

not a row-value list `IN (($1,$2),($3,$4))`. The statement text is the same for every batch
size, so the command text stays cacheable and the parameter count stays at one per leaf, far
below PostgreSQL's 65535 limit; no chunking of complete keys is needed. A disjunction
of key conjunctions is not used: it would grow the text with the batch. Separate `IN` lists
are never used: they cross tenants and ids.

`KeyBatch` is the strategy of a batch: it collects a key's values, closes the key, binds the
arrays, finds the reader ordinals of the key columns once per result and the slot of each row.
`KeyBatch<T>` is the single-column batch, typed by its first value, with its `Dictionary<T, int>`;
`CompositeKeyBatch` keeps one typed column per position of the key (no `MakeGenericType`), where
the key's width fixes the count, the first key fixes the provider types and a later key that differs
fails, and finds a row's slot by a combined hash, then by comparing each column. A key refused
while it is collected, by the batch or by the collector (a NULL, a null
database-typed value when enabled, or a database-typed value when the batch disallows them), is
dropped whole (`Abandon`), so the arrays stay aligned: a NULL or null database-typed leaf throws
`MissingValue`, while a database-typed leaf on a batch that disallows it throws `DatabaseTyped`.
`KeyCollector.AddWithDatabaseType` and `AddNullWithDatabaseType` call `Abandon` and throw
`ArgumentException` for null, empty, or whitespace `databaseType`. `KeyCollector` rejects
`width == 1` with `allowDatabaseTypes: true` and keeps no field for the flag (it lives on
`CompositeKeyBatch`, keeping single-column `KeyCollector` at 32 bytes). `KeyCollector` only creates
the batch and delegates to it (a single-column key's values go to its typed batch directly), and
`GroupedEntityList` takes no per-row decision; the allocation reports of the single-column path
are the same as before. `EntityStatements.SelectByKeys` calls
`EntityStatementSyntax.SelectByKeys(definitions)` and renders the unnest form when the shape has
more than one key ordinal and the `ANY` form otherwise. `EntityStatementSyntax.KeyValueTypes`
attaches per-leaf `DatabaseTypeName?[]?` through `KeyPredicate.In` and the internal
`InKeysPredicate.ValueTypes` property only when `definitions` is non-null, `keys.Length >= 2`, and
`definitions.Count == shape.ColumnCount` (so casts are disabled when no column definitions are
supplied, or when a caller passes a mismatched list). `InKeysPredicate` validates every element
against `default(DatabaseTypeName)`, and an unqualified `DatabaseTypeName` omits the schema prefix.
Single-column keys remain uncast in `SelectByKeys`. External `ISqlDialect`
implementations cannot inspect `InKeysPredicate.ValueTypes` because it is `internal` (preserving the
public AST contract). `EntityStatements.CollectionArraySelects` (via `SelectByColumnsIn`) passes
per-leaf `DatabaseTypeName?[]?` casts, and `CollectionBatchQuery` enables `allowDatabaseTypes`
(via `HasDatabaseTypedKeys` and `DatabaseTypedCollectionSupport`) when an owner's composite key
has database-typed leaves; `CompositeKeyBatch` stores them in a `DatabaseTypedKeyPart` that reads
through `DbDataReader.GetString` instead of `GetFieldValue<string>` (ADR-0021, Decision 2). A new
`InKeysPredicate` node carries the operand columns and the array parameters so the dialect decides
the form. `KeyPredicate`, in `Torpor.Sql.Syntax`, builds
the equality and the membership of a key's columns for the selects by a key or an owner key and for
`IdEq`; the row conditions (update, delete, lock, select by id) keep their flat conjunction of the
key, version and tenant (`EntityStatementSyntax.Condition`); `KeyColumns` lives in `Torpor.Sql`
beside `EntityShape`, so the syntax layer needs nothing of the sessions.

### 6. Criteria and diagnostics

A composite identifier adds a generated typed `IdEq(TKey)` to the entity's criteria class
(`<Stem>Columns`, the one `Restrictions` already uses). It binds all key leaves with the same
converters and order as `BindId` and renders their conjunction. It is not generated for a
single-column `Id`. Leaf descriptors retain ordinary comparisons. Whole-key ordering and `In`
over whole keys are not offered.

The survey's highest allocated id on main was TORP0101. This ADR first reserved TORP0102 to
TORP0107; ADR-0021's enum mappings took those ids on main first, so the merge renumbered them
(TORP0117 came with the review):

| Id | Refusal |
|---|---|
| TORP0110 | Component identifier is not a readonly non-nullable equatable struct |
| TORP0111 | Component identifier has a nullable leaf |
| TORP0112 | FK or owner key column count differs from the key's leaf count |
| TORP0113 | A composite column list is unreadable (not constants) or repeats a column |
| TORP0114 | A shared column, of a reference or of a collection key, has another provider or database type than the key's leaf |
| TORP0115 | Every column of a reference or of a collection key is shared, so it would write nothing |
| TORP0116 | A reference names its columns with both `Column` and `Columns` |
| TORP0117 | A composite reference or collection key names a column of a member that is not a key leaf (a plain field, a component, a jsonb member or a version), which does not lend it |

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
conversions. Composite batching costs one array parameter per leaf and a semi-join; PostgreSQL
plans it as a hash or index join. Sharing is a rule a reader must know: a reference's `Columns`
may name a column another member writes, and a write whose key disagrees with that member is
refused.

Public contract changes, which must use breaking Conventional Commits:

- `ISqlDialect` has a new member, `Write(InKeysPredicate, SqlTextWriter)`: a dialect written
  outside Torpor must implement it. `InKeysPredicate` is a new public syntax node.
- `ManyToOneEdge.Columns` (a `KeyColumns`) replaces ADR-0022's `ManyToOneEdge.Column` (a
  string); its `Reference` and `KeyOnly` factories take `KeyColumns`, and keep a one-column form.
- `OneToManyEdge.ForeignKey` (a `KeyColumns`) replaces `OneToManyEdge.ForeignKeyColumn`; a
  constructor with the one-column string stays.
- `OneToManyMapping.Key(params string[] columns)` replaces `Key(string column)`: source that
  calls it with one string still compiles, a call through a method group or with named
  arguments does not.
- `KeyColumns` is a new public type in `Torpor.Sql`; `ReferenceMapping.Columns(params string[])`
  and `ClassMapping.ComponentAsId` are new mapping members, and `IdentifierCriteria` is public for
  generated code.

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
   unnest array select, `CompositeKeyBatch`, an owner key that drops its shared leaves, TORP0112
   to TORP0115. Built as one commit because the edge types are shared; the tests are the
   generator suite, the fake-database samples and the `Torpor.Tests` units.
5. **PostgreSQL scenarios.** `CompositeKeyScenarios` in the shared set, so the JIT and the
   AOT suites run them: tenant-first keys, client UUID v7 ids, a natural text leaf, the shared
   tenant column, a reference that owns both its columns (NULL in both, and half a key is
   refused), `xmin` stale writes, locks of one tenant's row, both collection forms, batched and
   fetched loads of two tenants that share a local id, the owner's `xmin` guard, and `IdEq`.
   The scenarios found one generator bug (an absent composite reference wrote the empty
   `Guid`); it is fixed with a fake-database regression test.
6. **Review revision (issue #103).** The merge onto ADR-0022's reference model; the check of a
   shared leaf before the write, for references (`WrittenKey`) and key-owning children
   (`SharedOwnerKeyCheck`), with fake-database tests and a PostgreSQL scenario of two tenants
   that share a natural key and a local id; `KeyColumns` in `Torpor.Sql` and one `KeyPredicate`;
   `KeyBatch` as the strategy, with a test of colliding hashes and of the state after a refused
   key, and the single-column allocation reports compared with `main`'s; the one sharing rule for
   collections too, at build time and in `CollectionEdges`, with the `Tenant(...)` case decided;
   TORP0116; the diagnostics renumbered to TORP0110-TORP0116.
7. **Second review round.** Only a key leaf lends a shared column (TORP0117), tested in the
   generator for a plain field, a nullable one, a counter version and `xmin`, and in
   `CollectionEdges` for a plain column, a counter version and a generated version; one
   `InsertParameterOf`, tested against the INSERT's own columns with and without a generated
   version; the
   composite leaves' descriptor and accessor names checked after the resolution (TORP0040,
   TORP0008) and `IdEq` reserved; TORP0029 naming the key type; `PrepareSelectByKeys` by the key's
   width; `KeyBatch.Abandon`; public contract tests of `KeyColumns`, the edges and
   `IdentifierCriteria.Eq`; a criterion on a composite reference's own leaf.

## Not built

- **Shared columns for a single-column reference.**
- **A shared column lent by a plain field or a version.** Refused (TORP0117) by the coordinator's
  decision. Lending it again needs the UPDATE of the lending member to check, or rewrite, every
  reference and collection key that shares the column, as the INSERT does.
- **One `WrittenKey` call per bound reference.** Each own leaf's reader calls it, so a reference
  with two own columns checks its shared leaves twice; the binding emits one expression per
  column, and a shared local would need a binding hook. The cost is a few comparisons, on composite
  references with shared leaves only.

## Open questions

1. **Shared tenant leaf under column isolation?** Decided (2026-12-11): the `Tenant(...)` member
   lends no column, so a key leaf, a reference column or a collection key column naming its column
   is TORP0006. A later ADR may let the tenant member read its value from the identity.
2. **Mutable or reference-type component ids?** Refused to protect hash-map stability.
3. **Generated composite ids?** The application assigns the whole key, including UUID v7
   leaves. No partial server-generated key.

## Owner questions: the coordinator's recommendation, pending the owner (2026-12-11)

The coordinator's recommendation, kept as implemented: `ManyToOneEdge` keeps its one-string
factory overloads; the rule of what a child lends stays internal (no shared-column information on
the public edges); a key mismatch throws `InvalidOperationException`.
