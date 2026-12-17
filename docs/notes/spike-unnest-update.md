# Spike Note: Single-Statement `UpdateMultiple` via `UPDATE ... FROM unnest(...)`

**Branch:** `spike/unnest-update` (measured spike, not for merge)  
**Scope:** Replace `N` per-entity `UPDATE` commands in one `NpgsqlBatch` with one PostgreSQL
`UPDATE ... FROM unnest(...) WITH ORDINALITY ... RETURNING v.ord` statement carrying typed
column arrays, while preserving optimistic concurrency attribution, Native AOT safety
(`NpgsqlSlimDataSourceBuilder().EnableArrays()`, zero reflection), and transaction/version rules.

---

## 1. Correctness of a Checked Write

The spike exercises optimistic concurrency attribution and atomicity in
`tests/Torpor.Npgsql.Scenarios/Spike/UnnestUpdateSpikeScenarios.cs` (both JIT via
`Torpor.Npgsql.IntegrationTests` and Native AOT via `Torpor.Npgsql.AotTests`) and in
`benchmarks/Torpor.Benchmarks/Contenders/UnnestOrderUpdate.cs`.

### Statement pattern and row-by-row attrition

```sql
UPDATE "orders" AS t
SET "number" = v."number", ..., "version" = v."next_version", ...
FROM unnest($1, $2, ..., $k) WITH ORDINALITY AS v(
    "id", ..., "next_version", ..., "expected_version", "ord"
)
WHERE t."id" = v."id" AND t."version" = v."expected_version"
RETURNING v."ord"[, t."xmin"]
```

A single `UPDATE ... FROM unnest(...)` statement yields one aggregate row count, which cannot name
which element failed on conflict. Adding `WITH ORDINALITY AS v(..., "ord")` and `RETURNING v."ord"`
lets the client record every matched 1-based input index into a rented bitmap
(`ArrayPool<byte>.Shared.Rent(count)`, cleared across `[0, count)`):

1. While reading the `RETURNING` stream, set `matched[checked((int)(reader.GetInt64(0) - 1))] = 1`
   and increment `matchedCount`. PostgreSQL may return updated rows in arbitrary order (tested
   explicitly with an `ORDER BY id DESC` wrapper CTE in
   `XminVersionedUnnestReturnsNewXminsAndHandlesOutOfOrderAttributionAndConverterFailure`), so
   indexing by `ord - 1` makes attribution order-independent.
2. If `matchedCount < count`, scan `matched` from `0` to `count - 1`, roll back the transaction, and
   throw `StaleObjectStateException(typeof(TEntity), id)` for the first `0` slot. Both
   `CounterVersionConflictAttributesFirstStaleEntityInInputOrderAndRollsBack` and
   `StatelessWriteVerification` confirm that the thrown exception matches `typeof(Order)` / row
   type and the first stale entity's identifier.
3. Passing duplicate keys in the same batch triggers PostgreSQL's single-target-row update rule, so
   only one match is returned, `matchedCount < count`, and the batch rolls back with
   `StaleObjectStateException` (`DuplicateKeyInSameBatchIsDetectedAsUnmatchedAndRolledBack`).
4. Tenant-scoped updates bind the session's tenant once as a scalar parameter (`WHERE t."tenant_id"
   = $last`) rather than replicating it into an array; including a foreign tenant's key fails the
   match, attributes to that input row, and rolls back without modifying foreign rows
   (`CompositeKeyAndTenantScalarPredicateWorkAndIsolateForeignTenant`).

### Explicit transaction requirement (autocommit pitfall)

PostgreSQL commits a standalone `UPDATE ... FROM unnest(...)` under autocommit as soon as the
statement finishes updating the matching subset of rows. If row `1` is stale in a 3-row autocommit
statement, rows `0` and `2` are already permanently committed before the client observes
`matchedCount == 2` (`AutocommitLeavesPartialUpdatesOnConflictWhereasTransactionRollsBack`).
Therefore, outside an explicit user transaction, checked `unnest` updates **must** run inside an
explicit transaction (`ImplicitTransaction`) that rolls back before rethrowing on conflict.

### Version advancement and `xmin` (`VersionGeneration.Always`)

- **Counter versions (`int`, nullable `long?`):** both `expected_version` and `next_version` arrays
  are prepared before executing. SQL `t."version" = v."expected_version"` naturally rejects a
  non-null stored row when `null` is supplied in `expected_version`. In-memory version fields on
  the instances are updated **only after** `CommitAsync()` succeeds
  (`CounterVersionedUnnestUpdatesAllRowsAndAdvancesVersionsOnlyAfterCommit`).
- **Database-generated `xmin`:** the statement joins on `t."xmin" = v."expected_version"` (`xid[]`
  or `NpgsqlParameter<uint[]>`) and returns `RETURNING v."ord", t."xmin"`. Each returned `uint` is
  checked through the version converter into a rented `uint[]` (`ArrayPool<uint>.Shared.Rent`)
  *before* `CommitAsync()`. If a converter throws, the `catch` block rolls back the transaction and
  all entity versions and database rows remain untouched; new `xmin` values are written onto the
  entities only after commit
  (`XminVersionedUnnestReturnsNewXminsAndHandlesOutOfOrderAttributionAndConverterFailure`).

---

## 2. Native AOT Type Matrix and Limitations

All type tests ran against PostgreSQL 18 (`postgres:18-alpine`) under both JIT and Native AOT
(`scripts/test-npgsql-aot.sh`, zero `IL*` warnings) using
`new NpgsqlSlimDataSourceBuilder(connectionString).EnableArrays().Build()` and typed
`NpgsqlParameter<T[]>` / `NpgsqlParameter<T?[]>` without reflection.

### Observed compatibility matrix (`SPIKE_PROBE` + round-trip assertions)

| Category / Column Type | Parameter / SQL Representation | Observed Result (`SPIKE_PROBE` / Test) |
| --- | --- | --- |
| Slim data source prerequisite | `NpgsqlSlimDataSourceBuilder().EnableArrays()` vs without | Without `EnableArrays()`: `ok=False`, `InvalidCastException` (`Writing values of type 'System.Int32[]' is not supported...`) |
| Scalars (`bool`, `short`, `int`, `long`, `float`, `double`, `decimal`, `string`, `Guid`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `byte[]` -> `bytea`) | `NpgsqlParameter<T[]>` / `NpgsqlParameter<T?[]>` (`byte[][]` / `byte[]?[]` for `bytea`) | Passed in non-null, mixed-null, and all-null batches (`ScalarNonNullMixedNullAndAllNullArraysRoundTrip`) |
| `DateTime` / `DateTime?` (`timestamptz`, `timestamp`) | `NpgsqlParameter<DateTime[]>` / `DateTime?[]` (bare & explicit `NpgsqlDbType.Array \| TimestampTz` / `Timestamp`) | Non-null passed; bare all-null `SPIKE_PROBE DateTime?[]_all_null_bare: ok=True` (explicit `NpgsqlDbType` recommended when distinguishing `timestamptz` vs `timestamp`) |
| `char` / `char?` | `char[]` / `char?[]` (text) and `string?[]` (`char(1)` & `text`) | `SPIKE_PROBE char[]->unnest: ok=True`, `char?[]->unnest: ok=True`; `string?[]` also verified on `char(1)` and `text` |
| `byte` / `sbyte` as `smallint` | Direct `NpgsqlParameter<byte[]>` vs widened `short[]` / `short?[]` | Direct `byte[]`: `ok=False`, `PostgresException 42883: function pg_catalog.unnest(bytea) does not exist`; widening to `short?[]` passed (mixed-null & all-null) |
| Typed IDs & value converters | Apply `ToProvider` per element into provider `TProvider[]` / `TProvider?[]` | Passed (`OrderId`, `OrderNumber`, nullable `CustomerId?`) |
| CLR enums (int/flags/string) | Underlying `int?[]` or `string?[]` | Passed (`SpikePriority`, `SpikePermissions`, text status) |
| Native PG enums (`mood`, quoted `"OrderStatus"`) without `MapEnum` | `string?[]` + SQL `v.col::schema.type` OR `DataTypeName = "{schema}.mood[]"` | SQL cast passed non-null/mixed-null/all-null; `SPIKE_PROBE string?[]_DataTypeName_enum[]: ok=True` |
| `jsonb` without `EnableDynamicJson` | `string?[]` + `NpgsqlDbType.Array \| Jsonb`, or `DataTypeName = "jsonb[]"`, or `v.doc::jsonb` | `SPIKE_PROBE jsonb_NpgsqlDbType: ok=True`; `SPIKE_PROBE jsonb_DataTypeName: ok=True`; `v.doc::jsonb` passed mixed-null & all-null |
| Tenant & version columns | Scalar `$last` for tenant; `int[]`/`long?[]` or `"xid[]"`/`uint[]` for version | Passed in counter, nullable counter, and `xmin` tests |
| Pooled slice binding | `NpgsqlParameter<ArraySegment<T>>` vs `ReadOnlyMemory<T>` over `ArrayPool<T>` | `SPIKE_PROBE ArraySegment<T>: ok=True`; `ReadOnlyMemory<T>`: `ok=False`, `InvalidCastException` (no `NpgsqlDbType`/`DataTypeName` inferred) |
| PG array column (`text[]`) | `NpgsqlParameter<string[,]>` (`UPDATE ... SET tags = v.tags FROM unnest(...)`) | `SPIKE_PROBE pg_array_column(string[,]): ok=False`, `PostgresException 42804: column "tags" is of type text[] but expression is of type text` |

### Column types that cannot go through `unnest`

1. **PostgreSQL array columns (`text[]`, `int[]`, etc.):** `unnest(anyarray)` recursively flattens
   multidimensional PostgreSQL arrays down to scalar elements rather than 1-D row elements, and
   PostgreSQL forbids jagged arrays. Updating a table that sets an array-typed column fails with
   SQLSTATE `42804`, so such entities/updates must remain on the multi-command `NpgsqlBatch` path.
2. **Columns bound as raw `byte[]` (`byte` / `sbyte` properties):** `NpgsqlParameter<byte[]>`
   maps to scalar `bytea`, which PostgreSQL cannot `unnest` (`42883`). Production support requires
   converting `byte` / `byte?` / `sbyte` / `sbyte?` elements into widened `short[]` / `short?[]`
   array parameters rather than binding `byte[]`.
3. **Non-array data sources or providers:** `NpgsqlSlimDataSourceBuilder` without `.EnableArrays()`
   cannot write typed arrays (`InvalidCastException`), and non-PostgreSQL providers do not
   support `UPDATE ... FROM unnest(...)` syntax.

---

## 3. Benchmark Setup and Cloud Dry Run

The spike adds `TorporStatelessUnnest` (`Torpor.Benchmarks.Contenders.UnnestOrderUpdate`) to both
`StatelessUpdateBenchmarks` (write-only, `N = 100, 1,000, 10,000`) and
`StatelessUpdateLoadedBenchmarks` (whole load, change, and update cycle, `N = 100, 1,000, 10,000`),
and registers `"Torpor stateless, unnest (spike)"` in `StatelessWriteVerification` (verifying `1
UPDATE` statement per batch, updating all 8 columns, version advance, 1-SELECT + 1-UPDATE
load-change-write, and `StaleObjectStateException` entity/identifier attribution).

Verified in cloud sandbox `torpor-spike-20261217-222926-33387-27779` (`large`, `HEAD 92e7c33`):

- `Torpor.slnx` Release (`torpor-test-20261217-222758-30540-5564`): `10,345` succeeded, `0` failed,
  `737` skipped (`11,082` total; `Torpor.Npgsql.IntegrationTests` `793/793`, all 11
  `ContainerUnnestUpdateSpikeScenarios` passing).
- Native AOT (`scripts/test-npgsql-aot.sh` + `Torpor.Spikes.AotAccess` + `Torpor.Samples.Tests`):
  `Torpor.Npgsql.AotTests` `745/745` (all 11 `EnvironmentUnnestUpdateSpikeScenarios` passing),
  `Ordering.App` walkthroughs passed, `Torpor.Spikes.AotAccess` `21/21`, `Torpor.Samples.Tests`
  `1,601/1,601`, zero `IL*` diagnostics.
- `scripts/run-benchmarks.sh --filter '*StatelessUpdate*' --list flat`: `StoreVerification`,
  `StatelessWriteVerification` (including `Torpor stateless, unnest (spike)`), and
  `LoadingVerification` all passed, and listed all 6 contender methods across both classes.
- `scripts/run-benchmarks.sh --filter '*StatelessUpdate*.TorporStatelessUnnest' --job dry`: executed
  all 6 `[Count = 100, 1000, 10000]` combinations cleanly (dry run only; real timing/allocation
  measurements remain to be run on the supervisor's benchmark sandbox).

---

## 4. Production Seam Sketch and `ISession.Flush` Feasibility

### Stateless seam (`EntityStatementSyntax`, `StatelessWriteSender`, `IEntityPersistence`)

1. **SQL generation (`EntityStatementSyntax` & `PostgreSqlDialect`):**
   `EntityStatementSyntax` currently builds single-row `Update(ColumnSet, VersionWrite)` ASTs via
   `UpdateStatement`. For PostgreSQL, `EntityStatementSyntax` (or a dialect-specific extension via
   `ISqlDialect` alongside `PostgreSqlDialect`) would generate a cached `UPDATE ... FROM unnest(...)
   WITH ORDINALITY ... WHERE ... RETURNING v."ord"[, ...]` statement parameterized by
   `(ColumnSet, VersionWrite)` — reusing the invariant `_updatable` `ColumnSet` already held by
   `StatelessWrites<TEntity, ...>`.
2. **Array parameter binding (`IEntityPersistence` + source generator):**
   Instead of allocating N `NpgsqlParameter`s per row, generated `IEntityPersistence` (or a
   Npgsql-specific array binder capability) would rent pooled `ArrayPool<TProvider>` arrays and bind
   `ArraySegment<TProvider>` parameters (verified `ok=True` under AOT `EnableArrays()`), widening
   `byte`/`sbyte` to `short`, tagging `jsonb[]` via `NpgsqlDbType`/`DataTypeName` or SQL cast, and
   exposing whether any column in `_updatable` is an unsupported PG array type.
3. **Dispatch (`StatelessWriteSender` & `WriteExecutionFactory`):**
   `StatelessWriteSender.Send` / `SendAsync` already routes `StatelessWrites` through
   `_writeExecutions.For<StatelessWriteCursor>(ProfileOf(source))` and handles
   `IWriteTarget.BeforeSend()`, `_implicitTransaction`, and `Accept(source)` /
   `Fail(source, applied, begun)`. A dedicated array-update execution (picked when
   `source.Kind == WriteKind.Update`, `source.Count` meets a break-even threshold, the provider
   supports `unnest` arrays and has `0` unsupported PG array columns in `_updatable`) can ensure
   `_implicitTransaction` is active outside user transactions, bind the column arrays in one
   `DbCommand`, read `v."ord"` (and `t."xmin"` when version-generated) into rented `ArrayPool`
   buffers, verify returned versions pre-commit, throw `StaleObjectStateException` on missing
   ordinals, commit `_implicitTransaction`, and run `source.Accept()`.

### Could `ISession.Flush` use it too?

Not through `BatchInTransaction<PendingWriteCursor>` as currently structured:

- In `Session.WriteAll` / `WriteAllAsync`, `PendingWriteCursor` walks `FlushOrder` (guards, then
  inserts, updates, and deletes across trackers), and each dirty entity in `EntityTracker<TEntity>`
  carries its *own* `ColumnSet` computed by `TPersistence.Changes(entity, snapshot)`. Two
  consecutive dirty entities of the same type frequently update different subsets of columns, so
  one fixed `unnest(...)` column list does not apply without padding unmodified columns with
  current values (which reintroduces lost-update races on untouched columns and loses Torpor's
  minimal dirty-column guarantee).
- Supporting `unnest` inside `ISession.Flush` would require buffering/partitioning homogeneous
  contiguous runs sharing `(EntityTracker<TEntity>, ColumnSet, VersionWrite)` above a threshold —
  added complexity that already-minimized 2-column tracked `NpgsqlBatch` updates benefit less from
  than snapshot-less stateless `UpdateMultiple` (which always sends every updatable column for every
  row).
