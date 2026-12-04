# ADR-0006: Query runtime contract (native SQL and the neutral SQL AST)

- **Status:** Proposed (2026-12-04). The owner approves it, including every item of "Deviations
  from NHibernate (owner decision needed)", before Phase 2 of
  [`plans/query-apis-sql-and-ast.md`](../../plans/query-apis-sql-and-ast.md) starts.
- **Date:** 2026-12-04
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): Decision 1 (dialect
  methods), Decision 4 (`Hydrate` and fixed ordinals), Slice 3 ("`Commit` flushes first"), and
  the Slice 4 bullet on NULLs without a column context. **Closes** ADR-0004's "Not decided here:
  connection lifetime".
- **Risks addressed:** specification §7 risk 3 (interceptors per compilation), for projections.
- **Evidence:** the code on `main` at `0c45d96` (named below), NHibernate 5.7.1 observed by
  `tests/Torpor.Reference.NHibernate` (23 tests, all passing; see "Evidence"), and NHibernate's
  source at tag `5.7.1`.

## Context

What exists today:

- `ISqlDialect` (`src/Torpor/Sql/Dialects/ISqlDialect.cs`) has `QuoteIdentifier`, `SelectById`,
  `Insert` and `Update(EntityShape, ColumnSet, PlaceholderStyle)`. `PostgreSqlDialect` builds each
  string with a `StringBuilder` and writes placeholders through the internal `PlaceholderWriter`
  (`src/Torpor/Sql/PlaceholderWriter.cs`), an extension on `PlaceholderStyle`.
- The style comes from the driver: `IParameterBinder.Placeholders`. `NpgsqlParameterBinder` answers
  `PlaceholderStyle.Positional` (`$1`).
- `EntityStatements` (`src/Torpor/Sessions/EntityStatements.cs`) renders `SELECT` by key and
  `INSERT` when `CompiledCatalog.Compile` builds the factory, and caches each `UPDATE` per
  `ColumnSet`, up to 64 masks per entity.
- Generated `IEntityPersistence.Hydrate(DbDataReader)` reads fixed ordinals
  (`reader.GetGuid(0)`, `reader.GetString(1)`, ...), in `EntityShape` order.
- `EntityTracker.Load` hydrates first and then checks the identity map, so a row of a tracked
  entity allocates an entity that is thrown away.
- `SessionConnection` opens one connection on first use and keeps it until the session is
  disposed. Nothing guards a second command while a reader is open.
- `SessionTransaction.Commit` always calls `ITransactionOwner.FlushBeforeCommit`. A failed flush
  calls `MarkRollbackOnly` (`Session.FailFlush`).
- There is no query API beyond `Get`, no `FlushMode`, and no generated code outside the mapping
  assembly. No interceptor exists yet.

## Decision 1: the neutral SQL AST and the dialect (amends ADR-0004, Decision 1)

**Who builds the AST of the generated statements?**

| | A. Generator, at build time (spec §5.1) | B. Core, from `EntityShape`, when the factory is built (chosen) | C. No AST; keep one dialect method per statement |
|---|---|---|---|
| Code size | one AST per entity in every user assembly | one builder in the core | none |
| `UPDATE` per mask | still built at run time | built at run time, as today | as today |
| Contract | generated code depends on the node types | nodes stay a core detail of entity statements | every new statement adds a dialect method |
| Future query styles | needed for intercepted queries | they can still emit nodes at build time | each style needs its own dialect methods |

**Decision: B.**

- Namespace `Torpor.Sql.Syntax`: immutable, sealed node classes. Statements: `SelectStatement`
  (select list, from, where, order by, limit, offset), `InsertStatement`, `UpdateStatement`.
  Expressions: `ColumnReference`, `ParameterReference` (a zero-based index, no value),
  `Comparison` (equality only, for now) and `Conjunction` (`AND`). Arrays are copied at
  construction and exposed as `ReadOnlySpan<T>`, like `EntityShape`.
- `ISqlDialect` becomes `QuoteIdentifier` plus one method:
  `string Render(SqlStatement statement, PlaceholderStyle placeholders)`. It stays stateless and
  BCL-only; an unknown node throws `NotSupportedException`.
- The dialect writes each `ParameterReference` with the driver's `PlaceholderStyle`, through
  `PlaceholderWriter`. The driver declares the style (adapter); the core writes it from the enum.
  Npgsql keeps `$n`.
- `EntityStatementSyntax` (core, `Torpor.Sql.Syntax`) builds the select-by-key, insert and
  update-by-key nodes from `EntityShape`, in the parameter order ADR-0004 documents. It rejects an
  empty mask and a key ordinal. The dialect no longer checks identity immutability; the builder
  and `BindUpdate` still check it independently.
- **Cache:** `EntityStatements` keeps its role, key (`ColumnSet`) and bound (64 masks per entity),
  now as AST then `Render`. The rendered text must stay byte-identical to today's (Phase 3).
  Native SQL is never rendered, so it needs no text cache (Decision 2).

## Decision 2: native SQL does not go through the AST

- A literal-text node would only wrap a string the dialect cannot change. So native SQL bypasses
  the AST.
- The interpolated handler (Decision 3) writes the literal text as is and one placeholder per hole,
  numbered from 0 by the handler, with `PlaceholderWriter` and the binder's `Placeholders`.
- `ISqlDialect`'s column-context guarantee covers only what it renders. Native SQL has none, which
  is why Decision 4 types NULLs.
- Users must not write placeholders (`$1`) in the literal text. Torpor does not parse SQL to detect
  them.

## Decision 3: the interpolated handler and parameter transport

`ISession.Sql([InterpolatedStringHandlerArgument("")] ref TorporSqlInterpolatedHandler sql)`.
The handler is a public `ref struct` in `Torpor.Sessions`. It receives the session in its
constructor.

- **Literal vs parameter.** `AppendLiteral` is SQL text. Every hole is a parameter, always, whatever
  its type: `{name}` with a `string` is a parameter, never text. There is no `string` overload of
  `Sql`, and no `AppendFormatted` overload with a format or an alignment. So a plain string, a
  concatenated string or `{x:N2}` does not compile.
- **Generic, no boxing.** `AppendFormatted<T>(T value)` and `AppendFormatted<T>(T? value) where
  T : struct`, so a `Nullable<T>` unwraps to `T` before binding. That overload resolution picks the
  second for `int?` is *likely*; Phase 4 verifies it.
- **Transport: build the command at once (chosen) vs spec §5.2's columnar `ParamBuffer`.**
  - The handler asks the session for a `DbCommand` from a connection that is created but not
    opened (`SessionConnection` splits creating its connection from opening it; it is enlisted and
    opened at execution). Each hole goes straight into `command.Parameters` through `IParameterBinder.Add<T>`,
    which allocates the `NpgsqlParameter<T>` a write allocates anyway.
  - `Sql` turns the text into the `CommandText` string and returns the pooled character buffer.
    The `SqlQuery` it returns owns the command until a materializer executes and disposes it.
  - A `ParamBuffer` needs one typed column per primitive and a generic slot per value-object
    type, so it holds values twice and adds a copy. Binding at once keeps zero boxing with no
    buffer.
  - Execution is deferred. Nothing opens, flushes or runs before a materializer is called.
    A `SqlQuery` that is never executed leaves its command to the GC; documented.
- **Safe fragment composition (spec §5.3, "InterpolatedSql-style") is deferred** to a later plan.
  It needs parameter renumbering across fragments and a quoted-identifier fragment. No scenario of
  this plan needs it.

## Decision 4: typed NULLs without a column context

- The handler binds a NULL with `IParameterBinder.AddNull<TProvider>()`, unwrapped first
  (`int?` binds `AddNull<int>`, `OrderId?` binds `AddNull<Guid>` through Decision 5).
- `NpgsqlParameterBinder` already types it: a reference type through `NpgsqlParameter<T>` without
  a value, which Npgsql types from `T` (`string` → `text`, `byte[]` → `bytea`, verified in
  ADR-0004 Slice 4), and each value type of `NullParameterTypes` through its `NpgsqlDbType`. So
  `{(int?)null} IS NULL` is expected to work; a Phase 4 scenario verifies it.
- What stays untyped: `DateTime` (its PostgreSQL type depends on `Kind`) and value types outside
  the table. With no column context, PostgreSQL fails with `42P18`. The user writes a cast in the
  text (`{at}::timestamptz`). This is documented; Torpor does not guess a type.
- So ADR-0004's "query APIs must type it explicitly" becomes "the binder types every NULL it can;
  the rest needs an SQL cast". The binder port does not change.

## Decision 5: value objects as parameters and scalars, across projects

A `session.Sql` call in an application project cannot name the internal converters of the mapping
assembly (ADR-0003).

| | A. Interceptor in the calling compilation | B. Runtime registry keyed by a static slot (chosen) |
|---|---|---|
| Reach | lowered `AppendFormatted` calls have no syntax location, so only `Sql(...)` is interceptable, after the handler ran | any project |
| Converter access | needs the internal converter of another assembly | the mapping assembly registers its own converters |
| Cost per value | none | one array lookup and one virtual call per value-object hole |

**Decision: B.**

- Generated `TorporMappings.AddTo` also calls
  `catalog.AddConversion<TDomain, TProvider, TConverter>()` once per distinct (field type,
  converter) pair, for `TDomain` and, for structs, `TDomain?`. This is the generated
  `ISqlParamBinder<T>` of ADR-0004.
- The compiled catalog stores one internal `ValueConversion<T>` (bind a value or its NULL, read a
  column) per `ValueSlot<T>.Index`, an array like `EntitySlot`. No reflection, no hashing.
- The handler looks up `T`. Found: the conversion binds the provider value. Not found: `T` goes to
  the binder as is, and a type the driver cannot write fails at execution.
- Two converters for the same `T` register it as ambiguous. Using it as a parameter then throws,
  naming both converters. The mappings stay valid.
- A component (`Money`) registers as multi-column. Interpolating it throws
  `InvalidOperationException`, naming its columns. The user interpolates its members.
- `Scalar<OrderId>` reads through the same conversion, with the typed getter of ADR-0004
  Decision 2 where one exists. Value-object scalars are in this plan (Phase 4).

## Decision 6: API shape

NHibernate's `CreateSQLQuery`, `AddEntity`, `SetResultTransformer` and `UniqueResult` are the
reference.

```csharp
public interface ISession
{
    FlushMode FlushMode { get; set; }                     // Auto by default
    SqlQuery Sql([InterpolatedStringHandlerArgument("")] ref TorporSqlInterpolatedHandler sql);
}

public sealed class SqlQuery                              // Torpor.Sessions
{
    SqlResults<TEntity> Entities<TEntity>() where TEntity : class;   // AddEntity
    SqlResults<TResult> ProjectTo<TResult>();             // intercepted, Decision 7
    T? Scalar<T>();             ValueTask<T?> ScalarAsync<T>(CancellationToken cancellationToken = default);
    int ExecuteNonQuery();      ValueTask<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default);
}

public sealed class SqlResults<T>
{
    List<T> ToList();           ValueTask<List<T>> ToListAsync(CancellationToken cancellationToken = default);
    T Single();                 ValueTask<T> SingleAsync(...);
    T? SingleOrDefault();       ValueTask<T?> SingleOrDefaultAsync(...);   // NHibernate's UniqueResult
    T? FirstOrDefault();        ValueTask<T?> FirstOrDefaultAsync(...);
    IAsyncEnumerable<T> AsAsyncEnumerable(CancellationToken cancellationToken = default);
}
```

- `Scalar<T>` reads column 0 of exactly one row. 2+ rows throw `InvalidOperationException`.
  Zero rows count as SQL NULL.
  - SQL NULL with a non-nullable value type (`Scalar<int>`, `Scalar<OrderId>`) throws, naming
    `T`.
  - `Scalar<int?>` returns `null`.
  - A reference type returns `null`: `T?` on an unconstrained `T` makes the compiler see
    `Scalar<string>` as `string?`. The runtime cannot see reference nullability, so this keeps
    the annotation honest instead of guessing.
- `Single`: 0 or 2+ rows throw. `SingleOrDefault`: 0 rows give `default`, 2+ throw.
  `FirstOrDefault` reads one row and does not check for more.
- A synchronous stream is deferred. `ToList` covers the sync API, and a sync stream can be added
  over the same core without changing this contract.
- A per-query flush mode (NHibernate's `SetFlushMode`) and declared query spaces are deferred
  (Decision 9).

## Decision 7: projection discovery

| | A. Interceptor on `ProjectTo<T>()` (chosen) | B. Attribute on the DTO | C. Registration in the infrastructure |
|---|---|---|---|
| Dependency direction (spec §2, §6) | DTO references nothing | DTO assembly references `Torpor`: rejected for shared contracts | DTO references nothing |
| What the generator sees (ADR-0003 finding 2) | public members, the same | the same | the same |
| Open generic call sites | not rewritable | fine | fine |
| User work | none | one attribute | one line per DTO |

**Decision: A.**

- The generator already runs in every project that uses the API (ADR-0003). It finds each
  `ProjectTo<T>()` with a concrete `T`, emits a projection reader for `T` and an interceptor that
  passes it. This sets up the interceptor mechanism that intercepted queries (spec §5.3, style 1)
  need too.
- **Enabling.** The `Torpor` package adds `build/Torpor.props` and `buildTransitive/Torpor.props`
  with `<InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>`.
  SDK 11.0.100's `Microsoft.CSharp.Core.targets` passes that property to the compiler, and
  `CSharpExtensions.GetInterceptableLocation` exists in the pinned Roslyn 4.14.0 without an
  experimental flag (both checked). Projects in this repository that reference the generator as an
  analyzer set the property themselves.
- **Open generic call sites** (`ProjectTo<T>()` with `T` a type parameter) cannot be rewritten. The
  generator reports a new diagnostic there. The body of an un-intercepted `ProjectTo<T>` throws
  `NotSupportedException`, naming `T`.
- **Supported DTO shapes**, through public members only:
  - one public constructor, or a record's primary constructor, whose parameters are filled from
    columns;
  - public `set` or `init` properties not covered by the constructor;
  - members of the typed set and the other provider types of ADR-0004;
  - single-column value objects, read through Decision 5's registry.
  - Nullability follows NRT: a non-nullable member rejects SQL NULL with a clear error. An
    oblivious member is a diagnostic, like TORP0020.
  - A multi-column value object member is a diagnostic in this plan.
  - New TORP ids are defined in Phase 6 and recorded here.

## Decision 8: column matching and hydration (amends ADR-0004, Decision 4)

- **Contract break.** `Hydrate(DbDataReader reader)` becomes
  `Hydrate(DbDataReader reader, ColumnMap columns)`, plus
  `static abstract TId ReadId(DbDataReader reader, ColumnMap columns)`.
  - `ColumnMap` is a `readonly struct` in `Torpor.Sql` over an `int[]`: reader ordinal by shape
    ordinal.
  - Generated code reads `reader.GetGuid(columns[0])`.
  - Get-by-id passes a cached identity map, `ColumnMap.Ordered(count)`, built once per entity. The
    extra array read per column is measured in Phase 3.
- **Identity map.** `EntityTracker.Load` reads the identifier first. A tracked identifier returns
  the tracked instance and hydrates nothing, so its state is never overwritten (observed in
  NHibernate). This also removes the discarded allocation noted in Context.
- **Matching.** By name, ignoring case (PostgreSQL folds unquoted names to lower case).
  - Entities use the mapped column names of `EntityShape`.
  - DTO members accept the snake_case name of ADR-0002's convention (`PlacedAt` matches
    `placed_at`) or the member name.
  - A needed name found twice (a join) throws, naming it. The user aliases.
- **Missing or extra.** A missing needed column throws before the first row is hydrated, naming
  the missing and the returned columns. Entities need every mapped column, because a partial
  entity would break dirty checking. Extra columns are ignored.
- **Duplicate rows of one entity** (a join) give the same instance twice in a list, as in
  NHibernate without `DistinctRootEntity`.
- **Cache.** One cache per result type per factory, keyed by `CommandText`, bounded at 64 entries,
  like the `UPDATE` cache. Past the bound a map is resolved per execution and not cached.
  - Holes are always parameters, so a call site always produces the same text. Shapes grow with
    call sites, not with values. The bound protects against conditional or future composed text.
  - Each execution compares the reader's names with the cached ones. That is O(columns), with no
    allocation. On a mismatch, for example `SELECT *` after a schema change, the map is resolved
    again.

## Decision 9: `FlushMode`

`FlushMode` (`Torpor.Sessions`): `Auto` (default), `Commit`, `Manual`. It is a settable property
of `ISession`, so it can change mid-session, as in NHibernate (observed).

| Mode | Before a native query or command | At `ISessionTransaction.Commit` |
|---|---|---|
| `Auto` | flushes everything, inside or outside a transaction | flushes |
| `Commit` | does not flush | flushes |
| `Manual` | does not flush | does not flush; changes stay pending |

- **No query spaces.** Torpor does not parse native SQL. Under `Auto` every native statement sees
  every pending change. A clean flush costs a scan and 0 B (ADR-0004). This deviates from
  NHibernate (D1, D2).
- **`Commit` flushes first unless `Manual`** (amends ADR-0004 Slice 3, NHibernate parity:
  `SessionImpl.FlushBeforeTransactionCompletion`). Under `Manual` the changes stay pending after
  the commit, and a later `Flush` writes them.
- **`FlushMode.Always` is rejected.** NHibernate's `Always` differs from `Auto` only by ignoring
  query spaces. Torpor's `Auto` already ignores them, so `Always` would be a second name for the
  same thing (D3). It returns if declared query spaces are added.
- **The flush runs when a materializer executes**, not when `Sql(...)` builds the command.
- **`ExecuteNonQuery` under `Auto`, outside a transaction, is atomic with its flush.**
  - With no pending write, the command runs alone in autocommit: 1 round trip.
  - With pending writes, the session starts its `ImplicitTransaction` (`EnsureStarted`), flushes
    with the execution `WriteExecutionFactory.For(several, inTransaction: true)` picks (so even one
    write joins it instead of autocommitting), runs the command in it and commits.
  - On failure, `ImplicitTransaction`'s rules apply: rollback, the writes return to pending, and a
    failed rollback or commit discards the session.
  - So a failed call leaves no trace. One atomic `DbBatch` of the writes and the command would
    save two round trips; it is deferred to a benchmark.
- **A native query under `Auto` outside a transaction** flushes as `Flush()` does (all-or-nothing),
  then runs. A query that fails after that leaves the flushed writes committed. Wrapping reads in a
  transaction would hold it open across a stream.
- **`IFailureClassifier` is not involved.** A native command outside any transaction changes no
  tracked state, so whether it applied does not affect the session. The failure propagates and
  the session stays usable. Inside the implicit transaction, the rollback decides.
- **The identity map stays stale after a native command**, as in NHibernate (observed). Documented.

## Decision 10: a native statement that fails inside the user's transaction

- Any exception from the driver while executing or reading a native statement makes the user's
  transaction **rollback-only**, like a failed flush (ADR-0004): `Commit` throws
  `InvalidOperationException`.
- PostgreSQL has already aborted the transaction (later statements fail with `25P02`). NHibernate
  then lets `Commit` succeed, reports `WasCommitted`, and commits nothing (observed). Torpor
  refuses to report a rollback as a commit (D4).
- Torpor's own errors do not mark it: a missing column, a cardinality error, a usage error. They
  do not touch the database transaction.
- Savepoints, to continue after an error, are deferred.

## Decision 11: streaming and connection lifetime (closes ADR-0004's open item)

- The session keeps one connection from first use to dispose, as today. A stream holds its reader
  on that connection while it is enumerated.
- `SessionConnection` records the open reader. While it is open, anything that needs the
  connection throws `InvalidOperationException` ("a query result is still being read; finish or
  dispose it"): a `Get` miss, `Flush`, another `Sql` execution, `BeginTransaction`, `Commit` and
  `Rollback`. Npgsql has no MARS, so the driver would fail anyway, with a less clear error.
- Identity-map hits and `Add` need no connection, so they stay allowed.
- Disposing the session, or the transaction, closes the open reader first (best-effort), then
  proceeds as today. Dispose therefore always works. Enumerating after that throws
  `ObjectDisposedException`.
- Entities hydrated by a stream join the identity map as they are read.

## Decision 12: where query execution lives

Namespace `Torpor.Sessions.Queries` (internal), three composed axes, so they do not multiply into
one class per combination:

1. **Row source.** `QueryCommand` executes the prepared command on the session connection, sync
   or async. It enlists the transaction, applies the flush policy and records the open reader.
2. **Row reader per result shape.** `RowReader<T>`: `Prepare(DbDataReader)` resolves the column
   map once; `Read(DbDataReader)` reads one row. Implementations: entity (through the tracker),
   projection (generated) and scalar.
3. **Materializer per cardinality.** List, single, single-or-default, first-or-default and stream,
   each sync and async, written once over `RowReader<T>`.

- **Flush policy.** `FlushPolicy` singletons (`AutoFlush`, `CommitFlush`, `ManualFlush`), chosen by
  the `FlushMode` setter, following `WriteExecutionFactory`. `Session` and `SessionTransaction`
  call the policy and do not branch on the mode.
- **Cost.** `RowReader<T>.Read` is one virtual call per row, never per column. ADR-0004 rejected a
  virtual call per row for get-by-id and dirty checking. Here it buys one materializer instead of
  one per shape. Phase 5 benchmarks it against Dapper, and a struct reader can remove it if it
  shows.
- The public API is in `Torpor.Sessions`: `SqlQuery`, `SqlResults<T>`,
  `TorporSqlInterpolatedHandler` and `FlushMode`. Value conversions are in `Torpor.Conversion`;
  `ColumnMap` is in `Torpor.Sql`.

## Public contract breaks (pre-release, owner decision needed)

Each break ships as `refactor!:` or `feat!:`, as ADR-0004 did for the binder.

| Type | Before | After |
|---|---|---|
| `ISqlDialect` | `SelectById`, `Insert`, `Update(EntityShape, …)` | `Render(SqlStatement, PlaceholderStyle)` |
| `IEntityPersistence` | `Hydrate(DbDataReader)` | `Hydrate(DbDataReader, ColumnMap)` plus `ReadId(DbDataReader, ColumnMap)` |
| `ISession` | n/a | `FlushMode` and `Sql` (additive for callers; it breaks other implementations) |
| `ISessionTransaction.Commit` | always flushes first | flushes first unless `FlushMode.Manual` |
| `MappingCatalog` | n/a | `AddConversion<TDomain, TProvider, TConverter>()`, called by generated code (additive) |

Generated code changes with the generator, so user code is affected only where it implements
`ISqlDialect` or calls `IEntityPersistence` directly.

## Deviations from NHibernate (owner decision needed)

| # | NHibernate 5.7.1 (observed) | Torpor | Reason |
|---|---|---|---|
| D1 | Inside a transaction, `Auto` flushes before native SQL only when its query spaces (`AddSynchronizedQuerySpace`, `AddEntity`) intersect the pending changes; a plain `CreateSQLQuery` or `ExecuteUpdate` does not flush. | `Auto` flushes before every native statement. | Torpor does not parse native SQL, so it has no query spaces. NHibernate's rule then degenerates to "never flush" and returns stale results silently, which is the owner's stated expectation to avoid. A clean flush costs 0 B. |
| D2 | Outside a transaction, no mode auto-flushes, not even `Always` (`AutoFlushIfRequired`: "do not auto-flush while outside a transaction"). | `Auto` flushes outside a transaction too; a command and its flush run in one implicit transaction. | A Torpor flush outside a transaction is all-or-nothing (ADR-0004); NHibernate's would be a series of autocommitted statements. A result should not depend on whether a transaction is open. **Alternative:** NHibernate parity (no auto-flush outside a transaction). |
| D3 | `FlushMode.Always` exists. | Not offered. | It equals Torpor's `Auto` (D1). It returns with declared query spaces. |
| D4 | After a native statement fails inside a transaction, `Commit` succeeds, `WasCommitted` is `true`, and nothing is committed. | The transaction becomes rollback-only, and `Commit` throws. | A commit must not report success for a transaction PostgreSQL rolled back. This matches ADR-0004's failed-flush rule. |
| D5 | `UniqueResult<int?>` returns `null` on 0 rows, and `UniqueResult<int>` returns `0` for an SQL NULL. | `Scalar<T>` throws on 0 rows or NULL for a non-nullable value type; `SingleOrDefault` keeps NHibernate's 0-row behaviour. | A silent `0` for NULL hides data. `Scalar<int>` cannot represent "no value", so it says so. |

## Deferred (with reasons)

- Safe fragment composition and quoted identifiers (Decision 3): not needed by this plan's
  scenarios. It needs a renumbering design.
- Declared query spaces and per-query flush mode (Decision 9): only useful as an optimization of D1.
- One atomic batch for flush plus command (Decision 9): an optimization, to be decided by a
  benchmark.
- A sync stream (Decision 6): can be added without a contract change.
- Multi-column value objects in DTOs and as parameters (Decisions 5 and 7): need a column-expansion
  rule.
- Savepoints after a failed native statement (Decision 10).
- A factory-wide default `FlushMode`: the session property is enough for this plan.

## Consequences

- Spec §5.1 and §5.2 are updated (this ADR). §4.1 and the README are updated at the end of the
  plan.
- Phase 3 implements Decision 1 and the hydration change of Decision 8. The rendered statements
  must stay byte-identical.
- Phase 4 implements Decisions 3 to 5, 9, 10 and 12 for scalars and commands. Phase 5 covers
  entity results and Decision 11; Phase 6 covers projections (Decision 7).
- The zero-boxing guarantee extends to parameters on drivers with generic parameters (Npgsql), as
  for writes (spec §7 risk 6).

## Evidence

### NHibernate 5.7.1, observed

`tests/Torpor.Reference.NHibernate` (JIT only, net10.0, in `Torpor.slnx`, not an AOT suite) maps a
`Parcel` with an assigned `Guid` identifier, so a saved parcel is inserted only by a flush. It uses
`PostgreSQL83Dialect` and `NpgsqlDriver`, as the benchmark contender does, against a Testcontainers
`postgres:17-alpine`. A native statement that sees the parcel proves a flush happened before it.
Run on 2026-12-04 with `dotnet test --project tests/Torpor.Reference.NHibernate -c Release`:
23 passed, 0 failed.

| Test | Observed |
|---|---|
| `AutoFlushBeforeNativeSql.ASessionStartsInAutoMode` | default `FlushMode` is `Auto` |
| `…InsideATransactionAQueryWithNoQuerySpaceDoesNotFlush` | no flush (count 0) |
| `…InsideATransactionAQuerySynchronizedOnTheTableFlushes` | flush (count 1) |
| `…InsideATransactionAQuerySynchronizedOnAnotherTableDoesNotFlush` | no flush |
| `…InsideATransactionAnEntityQueryFlushesTheEntityTable` | `AddEntity` flushes; the row returns the saved instance |
| `…InsideATransactionAQuerySynchronizedOnTheTableFlushesADirtyEntity` | without spaces the old label; with them the changed label |
| `…InsideATransactionACommandWithNoQuerySpaceDoesNotFlush` | `ExecuteUpdate` changes 0 rows |
| `…InsideATransactionACommandSynchronizedOnTheTableFlushes` | `ExecuteUpdate` changes 1 row |
| `…OutsideATransactionAQuerySynchronizedOnTheTableDoesNotFlush` | no flush |
| `…OutsideATransactionAnEntityQueryDoesNotFlush` | no flush |
| `…OutsideATransactionACommandSynchronizedOnTheTableDoesNotFlush` | no flush |
| `FlushModesAtQueryAndCommit.AlwaysFlushesInsideATransactionBeforeAQueryWithNoQuerySpace` | flush |
| `…AlwaysDoesNotFlushOutsideATransaction` | no flush |
| `…CommitDoesNotFlushBeforeAQueryButFlushesAtCommit` | no flush before the query; committed at `Commit` |
| `…ManualDoesNotFlushBeforeAQueryNorAtCommit` | no flush; nothing committed |
| `…AutoFlushesAtCommit` | committed |
| `…TheModeCanChangeInTheMiddleOfASession` | `Manual` then `Auto` in one transaction: 0 then 1 |
| `NativeSqlAndTheSessionState.AnEntityQueryReturnsTheLoadedInstanceWithoutOverwritingIt` | same instance; its in-memory label is kept |
| `…ANativeCommandLeavesALoadedEntityStale` | 1 row changed; the loaded entity and `Get` keep the old label |
| `…AFailedStatementInsideATransactionLetsCommitRunAndCommitsNothing` | `Commit` throws nothing, `WasCommitted` is `true`, no row committed |
| `UniqueResultCardinality.NoRowGivesNull` | `UniqueResult<int?>` on 0 rows: `null` |
| `…TwoRowsThrow` | `NonUniqueResultException` |
| `…NullReadAsAValueTypeGivesItsDefault` | `UniqueResult<int>` on an SQL NULL: `0`, no error |

### NHibernate source (tag `5.7.1`, commit `4eed85bc`)

The observations agree with the source:

- [`SessionImpl.AutoFlushIfRequired`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L1048-L1065)
  returns early when `!ConnectionManager.IsInActiveTransaction` ("do not auto-flush while outside a
  transaction"), before any mode is checked.
- [`ListCustomQuery`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L1789-L1794)
  (native queries) and
  [`ExecuteNativeUpdate`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L2306-L2313)
  both call it with the query's spaces.
- [`DefaultAutoFlushEventListener`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Event/Default/DefaultAutoFlushEventListener.cs#L22-L75)
  flushes when `ActionQueue.AreTablesToBeUpdated(querySpaces)` is true or the mode is `Always`.
  It skips modes below `Auto`.
- [`ActionQueue.AreTablesToBeUpdated`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Engine/ActionQueue.cs#L319-L356)
  intersects each action's spaces with the query's, so an empty set never flushes.
- The query's spaces are only those added by `AddSynchronizedQuerySpace`/`AddSynchronizedEntity*`
  ([`SQLCustomQuery`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Loader/Custom/Sql/SQLCustomQuery.cs#L25-L40),
  [`SqlQueryImpl`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SqlQueryImpl.cs#L393-L417)),
  plus the persister spaces of `AddEntity` returns
  ([`CustomLoader`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Loader/Custom/CustomLoader.cs#L47-L58),
  line 105).
- [`FlushBeforeTransactionCompletion`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L2018-L2022)
  flushes at commit unless `FlushMode.Manual`.
- The [`FlushMode` setter](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/AbstractSessionImpl.cs#L343-L347)
  is a plain assignment, so the mode can change at any time.

### Torpor code checked for this ADR

`ISqlDialect`, `PostgreSqlDialect`, `PlaceholderStyle`, `PlaceholderWriter`, `IParameterBinder`,
`ParameterSink`, `EntityShape`, `EntityStatements`, `IEntityPersistence`, the generated
`OrderPersistence.Hydrate` (`samples/Ordering`, Release), `EntityTracker`, `Session`,
`SessionConnection`, `SessionTransaction`, `WriteExecutionFactory`, `SessionFactory`,
`CompiledCatalog`, `EntitySlot`, `NpgsqlParameterBinder` and `NullParameterTypes`, at `0c45d96`.
