# ADR-0004: Dialect, binding and the runtime contract of generated code

- **Status:** Accepted for Phase 3 prototyping (2026-12-03). The owner chose: adapters named by driver; `IValueConverter` moves to `Torpor.Conversion` with `notnull` constraints; `TorporMappings` stays internal behind a one-line public wrapper. If prototypes 2, 3 or 8 contradict a decision, this ADR is amended before Phase 3 merges.
- **Date:** 2026-12-03
- **Amended (2026-12-23, owner's decision):** `IParameterBinder` and `ParameterSink` gain
  `AddArrayWithDatabaseType` ("Amendment: arrays of a named database type").
- **Amended by ADR-0006, Decision 1 (2026-12-04):** `ISqlDialect` moved to `Torpor.Sql.Syntax`
  and replaced `SelectById`, `Insert` and `Update` with one `Write` per SQL syntax node. The
  internal `EntityStatementSyntax` now builds the entity statements, owns their parameter order and
  rejects a key ordinal in an update. The text below describes the design as decided on
  2026-12-03; where it names those dialect methods, read `EntityStatementSyntax`.
- **Amended by ADR-0006, Decision 8 (2026-12-05):** `IEntityPersistence.Hydrate(DbDataReader)`
  was replaced by `ReadId<TColumns>(reader, columns)` and `Hydrate<TColumns>(reader, columns, id)`, with `TColumns : struct, IColumnMap`. The key is read once; `Hydrate` receives it and never reads the
  key column. Where the text below shows `Hydrate(DbDataReader)`, read that pair.
- **Amended by [ADR-0016](0016-database-generated-version.md), Decisions 3-4 (2026-12-08):**
  `IEntityPersistence` gains `AcceptGeneratedVersion`; a write of a database-generated version
  returns it through `RETURNING`, so a write execution may read a result (`ExecuteReader`) instead
  of only counting rows; `FlushProfile` gains `ReadsVersions`, and a missing returned version after
  an autocommit write discards the session.
- **Amended by [ADR-0030](0030-converted-versions.md), Decision 2 (2026-12-11):** the Npgsql
  binder types a `uint` as `xid` (its NULL too) and a `uint[]` or `List<uint>` as `xid[]`.
- **Amended by ADR-0010, Decisions 2-4 (2026-12-07):** `IEntityPersistence` gains `BindVersion`
  and `AdvanceVersion`; a versioned `UPDATE` and `DELETE` carry the version; a write execution
  checks the rows a versioned write affected, and a stale write (0 rows, a known outcome) is not
  the unknown outcome below; a multi-write flush with a versioned update or delete runs in the
  implicit transaction, not an atomic batch. A provider must report the affected rows of such a
  write; a missing count (-1) is a contract violation and throws `InvalidOperationException`.
- **Amended by [ADR-0020](0020-pessimistic-locking.md), Amendment 3 (2026-12-08):**
  `IEntityPersistence` gains `MatchesRowVersion<TColumns>(entity, reader, columns)`, which tells
  whether a returned row carries the version the entity is tracked with (an unversioned entity
  answers `true`); a hand-written persistence must add it *(renamed from `HasRowVersion` on 2026-12-10)*.
- **Amended by [ADR-0029](0029-schema-validation.md), Decisions 3-4 (2026-12-11):**
  `IEntityPersistence` gains `ColumnDefinitions`, a `static virtual` with an empty default (a
  hand-written persistence need not add it), and the provider record gains an optional
  `SchemaReader` (`ISchemaReader`, null by default; `NpgsqlProvider.Create` sets
  `PostgreSqlSchemaReader`), beside `WriteBatching` and `FailureClassifier`.
- **Amended by [ADR-0033](0033-stateless-session.md), Decision 4 (`#142`, 2026-12-21):**
  adds optional `IColumnArrayUpdateDialect` (`Torpor.Sql.Syntax`), `ColumnArrayUpdateColumn`
  (`Of` throws `ArgumentNullException` for null columns and `ArgumentException` for default
  `DatabaseTypeName`), `ColumnArrayUpdateStatement` (`Accept` throws `ArgumentNullException` for a
  null writer and `NotSupportedException` when the dialect does not implement
  `IColumnArrayUpdateDialect`; `Of` throws `ArgumentException` for default tables, empty keys,
  default/duplicate/conflicting columns, default `DatabaseTypeName` casts, any pairwise overlap
  (by `StringComparison.Ordinal`, matching `SyntaxList`) among `assignments`, `keys`,
  `versionColumn`, and `tenantColumn`, `nextVersionColumn` not matching `versionColumn` (by
  `StringComparison.Ordinal`), `nextVersionColumn` combined with `returnsVersion`,
  `touchedKeyColumn` combined with `assignments` or `nextVersionColumn`, without `versionColumn`,
  or absent from `keys`, `returnsVersion` without `versionColumn`, or no `SET` target),
  `IColumnArrayBinder`,
  `ColumnSliceLease`, and `ColumnSliceRentals` (`Torpor.Sql.Binding`; `ColumnSliceLease` and
  `ColumnSliceRentals` carry `[EditorBrowsable(EditorBrowsableState.Never)]` and are regular structs
  whose single-owner, non-copyable contract is enforced by caller discipline; `ColumnSliceLease`
  returns every remaining slice and the `slots` array even when a returner throws, rethrowing a
  single failure via `ExceptionDispatchInfo` or multiple via `AggregateException`;
  `ColumnSliceRentals`
  throws `ArgumentOutOfRangeException` / `InvalidOperationException` on bad counts or exhausted
  slots), and `static virtual` `SupportsUpdateSlices` / `BindUpdateSlices` on `IEntityPersistence`
  (defaults return `false` / throw `NotSupportedException`; the generator tracks eligibility via
  internal `SupportsColumnSlice`). `NpgsqlParameterBinder` throws `ArgumentNullException` for null
  parameters or backing arrays, `ArgumentException` for non-Npgsql collections or `Nullable<T>` in
  `AddSlice`, and `NotSupportedException` for `byte`/`sbyte` in `AddSlice`/`AddNullableValueSlice`.
  `ISqlDialect` and `IParameterBinder` stay unchanged so existing dialects, binders, and custom
  persistences continue to compile.
- **Risks addressed:** specification §7 risks 11 and 12; risk 13 only as a constraint (no lazy
  loading here)
- **Closes ADR-0002 open items:** the provisional read path, NULL and converters, the
  `IValueConverter` namespace, and how the session finds `<Stem>Persistence`
- **Evidence so far:** the generated code of `samples/Ordering` (Release build, read on
  2026-12-03), plus one scratch probe (below). The Npgsql claims were unverified when this ADR was
  written; Phase 3, Slice 4 verified them against Npgsql 11.0.0 (see "Implementation details decided
  in Phase 3, Slice 4").

## Context

What Phase 2 generates today, per mapping (`OrderMapping` → `OrderPersistence`):

- `internal readonly struct OrderSnapshot` and `internal static class OrderPersistence` with
  `Table`, `Columns`, `Hydrate(DbDataReader)`, `Capture`, `IsDirty`, `Verify` and private
  `[UnsafeAccessor]` declarations. *(Since ADR-0006, 2026-12-05: `ReadId<TColumns>(reader, columns)` and `Hydrate<TColumns>(reader, columns, id)`, with `TColumns : struct, IColumnMap`, Decision 8.)*
- `Hydrate` reads every column with `reader.GetFieldValue<T>(ordinal)`, then applies
  `TConverter.FromProvider` through a static-abstract helper. NULL is short-circuited before the
  converter (`IsDBNull ? default(T?) : …`), so **a converter never sees NULL**.
- One `internal static class <Assembly>.TorporMappings` with only `VerifyAll()`.
- Nothing writes: there is no `ToProvider` call, no parameter and no SQL.

Two facts constrain the design:

1. **A `static class` cannot implement an interface or be a type argument.** The `Torpor` runtime
   cannot name the user's `internal` generated types either. Today the runtime has no way to reach
   `OrderPersistence` at all.
2. **`DbDataReader.GetFieldValue<T>` boxes unless the provider overrides it.** *Verified* with a
   scratch `DbDataReader` subclass on .NET 10: the base implementation called `GetValue` on every
   read and allocated 24 B per `GetFieldValue<int>` call. `GetInt32` allocated 0 B. Npgsql
   overrides `GetFieldValue<T>`. Whether its override is allocation-free for every type we use
   is **unverified**.

## Decision 1: SQL dialect and typed parameter binding (risk 11)

The dialect turns metadata into SQL **text**: quoting, statement shape, `RETURNING`/`OUTPUT`. The
binder turns typed values into **driver parameters**; zero boxing lives here. The placeholder
style is a property of the driver, not of the database. Npgsql accepts both `@name` (rewritten by
its own parser) and positional `$1` (sent as is). Both claims are unverified for the version we
will pin.

**Option A: one port per database.**

```csharp
public interface IDatabaseProvider
{
    string QuoteIdentifier(string name);
    string RenderInsert(EntityShape shape);
    void AddParameter<T>(DbCommand command, T value);
}
```

**Option B: two ports, paired by a provider record (recommended).**

```csharp
namespace Torpor.Sql.Dialects;            // BCL only, lives in the core

public interface ISqlDialect
{
    string QuoteIdentifier(string identifier);
    string SelectById(EntityShape shape, PlaceholderStyle placeholders);
    string Insert(EntityShape shape, PlaceholderStyle placeholders);
    string Update(EntityShape shape, ColumnSet changed, PlaceholderStyle placeholders);
}

namespace Torpor.Sql.Binding;

public interface IParameterBinder
{
    PlaceholderStyle Placeholders { get; }          // "$1" or "@p0"
    void Add<T>(DbParameterCollection parameters, T value) where T : notnull;
    void AddNull<T>(DbParameterCollection parameters) where T : notnull;   // typed NULL
}
// Took a DbCommand until the DbBatch flush, which made it bind a DbBatchCommand too (see
// "Implementation details decided in Phase 3, DbBatch flush").

namespace Torpor.Sql.Providers;          // above Torpor.Sql, which stays the base vocabulary

public sealed record DatabaseProvider    // non-positional: ctor and init accessors reject null, so `with` cannot bypass it
{
    public DatabaseProvider(ISqlDialect dialect, IParameterBinder binder, DbDataSource dataSource);
    public ISqlDialect Dialect { get; init; }
    public IParameterBinder Binder { get; init; }
    public DbDataSource DataSource { get; init; }
    public WriteBatching WriteBatching { get; init; }            // optional, default InTransaction
    public IFailureClassifier FailureClassifier { get; init; }   // optional, default SqlStateFailureClassifier.Instance
}
// WriteBatching and FailureClassifier were added by the DbBatch flush (see "Implementation details
// decided in Phase 3, DbBatch flush"); NpgsqlProvider.Create sets Atomic and PostgreSqlFailureClassifier.

// Torpor.Npgsql
var provider = NpgsqlProvider.Create(dataSource);   // PostgreSqlDialect + NpgsqlParameterBinder
```

**Option C: a dialect fixed at compile time.** The generator emits PostgreSQL SQL directly. This
contradicts §4 ("the dialect is injected into the `ISessionFactory` configuration" (then
`ISessionFactory`; now `SessionFactory`)). Rejected.

| | A | B | C |
|---|---|---|---|
| AOT / trimming | fine | fine; dialects nobody references are trimmed (*likely*; check the binary size) | fine |
| Performance | equal: SQL is rendered once per factory (per mask for `UPDATE`) and cached | equal | marginally better (no cache) |
| A second driver for the same database | duplicates the dialect | reuses the core dialect | n/a |
| Testability | needs the driver | dialect golden tests run with no driver and no Docker | n/a |

**Recommendation: B.**

- Dialects are pure text and BCL-only, so they live in the core (`Torpor.Sql.Dialects`). Adapter
  packages then contain only a binder and data-source setup. That gives a second driver a clean
  home.
- The dialect always quotes identifiers. Column names come from the generator's snake_case
  convention, a schema contract (ADR-0002), so quoting can never change their meaning.
- `EntityShape` is the database-agnostic metadata §4 asks for: the table, columns in `Hydrate`
  ordinal order, and key columns. It replaces today's `Table`/`Columns` pair.
- The package naming rule is an owner choice (open question 1).

## Decision 2: read path for values (risk 12)

**Option A: `GetFieldValue<TProvider>` + `IValueConverter` (current).** It is provider-agnostic, but
it boxes on any provider that does not override `GetFieldValue<T>` (verified for the base class).

**Option B: typed getters where `DbDataReader` has one, `GetFieldValue<T>` elsewhere, converter on
top (recommended).**

```csharp
// generated
Accessors.Version(entity) = reader.GetInt32(5);
Accessors.Id(entity) = FromProvider<OrderIdConverter, OrderId, Guid>(reader.GetGuid(0));
Accessors.PlacedAt(entity) = reader.IsDBNull(4) ? default(DateTimeOffset?)
                                                : reader.GetFieldValue<DateTimeOffset>(4); // no typed getter
```

The typed set is `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `char`,
`string`, `Guid` and `DateTime`. These are the abstract getters of `DbDataReader`, so every
provider implements them.

**Option C: a provider read port or a generated `ISqlParamBinder<T>` per value object.**

```csharp
public interface IColumnReader { T Read<T>(DbDataReader reader, int ordinal); }
```

| | A | B | C |
|---|---|---|---|
| Boxing | provider-dependent (verified for the base class) | none for the typed set; `GetFieldValue<T>` only for types without a getter | depends on the adapter |
| AOT | fine | fine | a generic virtual call per column (cost unverified under AOT) |
| Extra port | none | none (a generator change only) | yes, and it overlaps with converters |

**Recommendation: B.**

- `IValueConverter` stays the **only** user-written conversion hook. It is single-column.
  Multi-column values are components, as they are today.
- The `ISqlParamBinder<T>` of §5.2 becomes a **generated** artifact, derived from the mapping's
  columns and converters when queries arrive. Users never implement it, so converters and binders
  have no precedence conflict.
- **NULL: converters never receive NULL.** NULL is decided by the field type (Decision 5). A
  sentinel mapping (NULL ↔ `Money.Zero`) would hide data semantics behind a converter.
- *Prototype in Phase 3:* lifting. Today `Field<OrderId?>` cannot use `OrderIdConverter`, because
  the constraint requires `IValueConverter<OrderId?, Guid>`. The DSL addition below needs a
  compile check: an extension with a different type-parameter count, so it does not clash with
  `ConvertedBy<TConverter, TProvider>`. The generator emits
  `IsDBNull ? null : FromProvider(...)`.

  ```csharp
  public static ColumnMapping<TDomain?> ConvertedBy<TConverter, TDomain, TProvider>(
      this ColumnMapping<TDomain?> column)
      where TDomain : struct
      where TConverter : IValueConverter<TDomain, TProvider>;
  // Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, OrderId, Guid>();
  ```

  A nullable reference-type value object needs the same, constrained to `class`. This is
  unverified, and so is overload resolution between the two extensions.
- An opt-in "NULL-aware converter" can still be added later without breaking anything.
- **Namespace:** queries (§5.2/§5.4) will use converters without any mapping. Recommend moving
  `IValueConverter` to `Torpor.Conversion`, with `where TDomain : notnull where TProvider :
  notnull`. This changes a decision the owner confirmed in the plan (open question 2).

## Decision 3: write path

Generated code binds each column from the accessor `ref`, through `ToProvider`, into
`IParameterBinder.Add<TProvider>`. Generic all the way down, so nothing boxes before the adapter.
`Torpor.Npgsql` uses `NpgsqlParameter<T>.TypedValue`. Adapters without generic parameters box in
`DbParameter.Value`, isolated and documented per adapter (risk 6).

```csharp
// generated, inside OrderPersistence
static void BindInsert(Order entity, ParameterSink sink)
{
    sink.Add(OrderIdConverter.ToProvider(Accessors.Id(entity)));     // Add<Guid>
    if (Accessors.Notes(entity) is { } notes) sink.Add(notes); else sink.AddNull<string>();
    // ...
}
```

`ParameterSink` is a `readonly struct` pairing the parameter collection of the command or batch
command (`DbParameterCollection`) and the `IParameterBinder`. It paired the `DbCommand` until the
DbBatch flush (see "Implementation details decided in Phase 3, DbBatch flush").

**Dirty tracking for `UPDATE`:**

| Option | Sketch | Consequence |
|---|---|---|
| A. `IsDirty` + full `UPDATE` | `bool IsDirty(entity, in snapshot)` (today) | One SQL string. It rewrites unchanged columns and fires column triggers. |
| B. Column mask (recommended) | `ColumnSet Changes(entity, in snapshot)` | `UPDATE` sets only changed columns. SQL is cached per mask, so steady state allocates 0 B for the SQL. |
| C. Per-column comparison at flush, no snapshot struct | n/a | Gives up the contiguous snapshots of §4. Rejected. |

**Recommendation: B.**

- Granularity is the **member**. A changed component sets all its columns, consistent with
  ADR-0002, where components compare whole.
- `ColumnSet` is a `readonly struct`: one `ulong` inline, plus an overflow array only above 64
  columns.
- `IsDirty` becomes `!Changes(...).IsEmpty`.
- The per-entity mask→SQL cache needs a bound. Above it, fall back to a full `UPDATE`. The bound
  is to be tuned with the benchmark.
- Optimistic concurrency (`Version`) stays in §8.2. The mask does not preclude it.

## Decision 4: runtime contract of generated code

**Option A: static abstract interface only.** The session needs `TPersistence` as a type argument:
`session.Get<OrderPersistence, Order, OrderId>(id)`. That makes users name an internal generated
type, or it needs interceptors (not built; per compilation, ADR-0003). Poor DX now.

**Option B: generated registry of instance persisters.** `catalog.Add(new OrderPersister())`, an
abstract class with virtual `Hydrate`/`Capture`. Simple, but every row and every compared entity
pays a virtual call. The session also cannot be generic over `TSnapshot`, so
`EntityEntryTable<TEntity, TId, TSnapshot>` must be built behind the persister anyway.

**Option C: both (recommended).** Generated types implement a static abstract interface. The
registry closes the generics **once**, so the inner loops are monomorphic. The session dispatches
virtually once per operation or per entity type, never per column.

```csharp
namespace Torpor.Sessions;

public interface IEntityPersistence<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    static abstract EntityShape Shape { get; }
    static abstract TEntity Hydrate(DbDataReader reader);
    // Since ADR-0006, 2026-12-05 (Decision 8): replaced by
    //   static abstract TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
    //   static abstract TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
    // where TColumns : struct, IColumnMap.
    static abstract TSnapshot Capture(TEntity entity);
    static abstract TId IdOf(TEntity entity);
    static abstract ColumnSet Changes(TEntity entity, in TSnapshot snapshot);
    static abstract void BindId(TId id, ParameterSink sink);
    static abstract void BindInsert(TEntity entity, ParameterSink sink);
    static abstract void BindUpdate(TEntity entity, ColumnSet changes, ParameterSink sink);
    static abstract void Verify();
}

// generated: a sealed class with a private constructor instead of a static class
internal sealed class OrderPersistence : IEntityPersistence<Order, OrderId, OrderSnapshot> { … }

internal static class TorporMappings            // generated registry, grows AddTo
{
    public static void AddTo(MappingCatalog catalog) =>
        catalog.Add<OrderPersistence, Order, OrderId, OrderSnapshot>();
    public static void VerifyAll() { … }        // unchanged
}

// user (infrastructure)
var factory = SessionFactory.Create(provider, TorporMappings.AddTo);
```

How the pieces bind:

- `MappingCatalog.Add<TPersistence, …>()` creates an
  `EntityModel<TEntity, TId, TSnapshot, TPersistence>` and stores it as its base
  `EntityModel<TEntity, TId>`, keyed per entity. Duplicate registration of an entity is a factory
  build error. The factory calls `Verify()` for each model and renders the SQL for each one.
- `session.Get<TEntity, TId>(id)` resolves the model once per session. The lookup key is a static
  generic slot (`EntitySlot<TEntity>.Index`, an `int`) into an array, so there is no hashing.
  Slot indices are process-global, so a catalog's array is sized to the highest index it holds.
  Benchmarking this lookup under Native AOT is **required** (prototype 8), against a
  `FrozenDictionary<Type, …>`.
  - An unregistered entity throws, naming the mapping it expected.
  - A wrong `TId` (`Get<Order, Guid>`) throws, naming `OrderId`. It is a runtime check until
    interceptors can make it a build error.
- The model creates the per-session tracker, `EntityEntryTable<TEntity, TId, TSnapshot>`: a
  `Dictionary<TId, int>` index (the identity map) plus contiguous `TEntity[]`/`TSnapshot[]`. It
  calls `TPersistence.Changes` directly in the flush loop, which is monomorphic and can be inlined
  (*likely*; prove it in the benchmark).

| | A | B | C |
|---|---|---|---|
| AOT / trimming | fine, if interceptors exist | fine | fine. Static-abstract dispatch under AOT is already proven by the converter helper (ADR-0002 AOT suite). No reflection: the registry is ordinary generated code. |
| Per-row cost | none | a virtual call per row and per entity compared | none in loops; one virtual call per operation |
| DX | names generated types | `Get<Order, OrderId>` | `Get<Order, OrderId>` plus one registration line |

**Recommendation: C, with explicit registration.** Do not use a `[ModuleInitializer]`. It hides
global state and makes two factories with different mapping sets awkward.

- `TorporMappings` stays `internal`. An application in another project calls a one-line public
  wrapper the infrastructure writes, so the generator adds no public API to user assemblies.
- The static abstract members may be implemented explicitly, to keep them off the generated
  type's own surface. Tests then go through the interface.
- ~~Open, Phase 3: `ISession.Get<TEntity, TId>` on an interface is a generic virtual method; measure
  it against a sealed `Session`.~~ **Closed in Slice 3:** about 5 ns more per call under Native AOT
  (prototype 8 below). The owner keeps `ISession` as the public interface.

## Decision 5: nullable reference types are part of the contract

This is an owner requirement. The only choice is how it is enforced.

- **A. Annotations only.**
- **B. Annotations + constraints + diagnostics (recommended):**
  - every public API is annotated;
  - `<Nullable>enable</Nullable>` and warnings as errors stay on in `src/` (they already are);
  - `notnull` goes on identifiers and converter type parameters;
  - oblivious mapping types are reported (TORP0020, being added in parallel; this ADR depends on
    it but does not define it).

```csharp
TEntity? Get<TEntity, TId>(TId id) where TEntity : class where TId : notnull, IEquatable<TId>;
ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, CancellationToken cancellationToken = default) …;
```

**Recommendation: B.** The mapping's `T` stays the nullability contract for private fields,
because `Verify()` cannot see reference nullability (ADR-0002). Generated code keeps
`#nullable enable` and must compile warning-free in a consumer with warnings as errors (already
tested for Phase 2 output).

## Decision 6: sync and async

- **A. Sync only now, async later.** This risks a sync-shaped core.
- **B. Both, sharing one CPU-only core (recommended).**
- **C. Async only.** Npgsql has real sync I/O (spec §7 risk 13), and console or AOT tools would
  pay for state machines they do not need.

```csharp
public interface ISession : IDisposable, IAsyncDisposable
{
    TEntity? Get<TEntity, TId>(TId id) …;
    ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, CancellationToken cancellationToken = default) …;
    void Add<TEntity>(TEntity entity) where TEntity : class;      // no I/O
    void Flush();            ValueTask FlushAsync(CancellationToken cancellationToken = default);
    ISessionTransaction BeginTransaction();
    ValueTask<ISessionTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
```

**Recommendation: B.**

- `GetAsync` returns `ValueTask`, so an identity-map hit completes synchronously without
  allocating.
- Every generated member (`Hydrate`, `Capture`, `Changes`, `Bind*`) is **I/O-free**. Only the
  session's command executor does I/O, in a sync and an async flavour.
- That is the guarantee risk 13 needs: lazy references can later receive an async loader
  (`Func<TId, CancellationToken, ValueTask<T>>`) without changing this contract, because nothing
  here performs or assumes a load.
- There is no sync-over-async anywhere.

## Phase 3: what to prototype and how to prove it

| # | Prototype | Tests | Benchmark (plan items) |
|---|---|---|---|
| 1 | `IEntityPersistence` + `MappingCatalog` + generated `AddTo` | AOT suite: `Get` through the registry. 0 IL warnings. Unregistered entity, wrong `TId` and duplicate registration each fail with a clear message. | time to first query (startup script) |
| 2 | Typed-getter read path | A counting `DbDataReader` asserts `GetValue` is never called for typed-set columns. Hydrate allocates only the entity and its strings. | hydration microbenchmark: `GetFieldValue<T>` vs typed getters, in-memory and Npgsql |
| 3 | `IParameterBinder` + `NpgsqlParameterBinder` | Integration test: parameters are `NpgsqlParameter<T>`. Positional `$n` works with the pinned Npgsql. `NpgsqlSlimDataSourceBuilder` (or equivalent) publishes under AOT. | load-modify-flush allocations; `binder.Add<T>` via interface vs direct (**required**, under Native AOT) |
| 4 | `ColumnSet` mask + cached `UPDATE` | No `UPDATE` when clean (plan). `UPDATE` sets only changed columns, read from a test command log. A changed component writes all its columns. | flush of an unchanged entity; load-modify-flush |
| 5 | NULL and lifting | Round-trips for `string?`, `DateTimeOffset?` and lifted `OrderId?`. A counting converter proves it is never called for NULL. | n/a |
| 6 | Async surface | Integration scenarios repeated through the async API; cancellation honoured. | get-by-id on an identity-map hit: 0 B |
| 7 | `PostgreSqlDialect` | Golden SQL tests with no driver: quoting, an embedded `"` escaped, placeholder styles. | n/a |
| 8 | `ISession` as interface vs sealed class | n/a | **Required:** get-by-id dispatch under Native AOT, both shapes, including the catalog lookup (`EntitySlot` array vs `FrozenDictionary`) and the generic virtual `IParameterBinder.Add<T>`/`AddNull<T>` with value-type `T` |

If 2, 3 or 8 contradict this ADR, it is amended before Phase 3 merges.

## Implementation details decided in Phase 3, Slice 2b (generator)

Prototypes 1 (generated side), 2 and 5 are in the generator. These details were left open above
and are now fixed; ADR-0002 "Generated code" shows the resulting shape.

- **Explicit implementation, always.** Every static abstract member is implemented explicitly, and
  `<Stem>Persistence` has a private constructor. `Shape` returns a `private static readonly`
  field, so it is built once per type.
- **`TId` is the field type of `Id<T>`.** The generator rejects an identifier type that is
  nullable or does not implement `IEquatable<T>` (TORP0022), instead of emitting code that fails
  the `TId : notnull, IEquatable<TId>` constraint. An oblivious reference identifier (TORP0020) is
  read as non-nullable. One key column only.
- **Identity is immutable.** `Changes` never includes the key ordinal (the identifier is not
  compared, as `IsDirty` did not compare it), and `BindUpdate` throws `ArgumentOutOfRangeException`
  if the mask contains it, so `UPDATE … SET "id" = …` cannot be bound. A changed identifier is
  invisible to the flush: the session keys its identity map on `IdOf` at load or add time and
  never re-reads it as a change.
- **Update preconditions.** `BindUpdate` throws `ArgumentException` on an empty `ColumnSet`
  (the session skips clean entities instead of issuing an `UPDATE` with no `SET`), and
  `ISqlDialect.Update` rejects a mask that contains a key ordinal with `ArgumentException`, so both
  ports enforce identity immutability independently. *(Since ADR-0006, 2026-12-04:
  `EntityStatementSyntax.Update` rejects it.)*
- **Zero boxing in `Changes`.** Field comparison uses `EqualityComparer<T>.Default`; a struct field
  type that does not implement `IEquatable<T>` would box, so the generator rejects it (TORP0024).
  Enums, primitives and `Nullable<T>` of a qualifying `T` pass.
- **Parameter order** is the one `ISqlDialect` documents, checked by a sample test that renders
  `PostgreSqlDialect.Update` for the same mask and compares the binder's record: `BindUpdate`
  walks the `ColumnSet` enumerator (ascending) and binds the key last. *(Since ADR-0006,
  2026-12-04: `EntityStatementSyntax` documents the order, and the sample test checks the
  `UPDATE` and parameters the session sends.)*
- **Converters on writes** are called through a private `ToProvider<TConverter, TDomain,
  TProvider>` helper, mirroring `FromProvider`, because a converter may implement its static
  members explicitly (the Decision 3 sketch calls `OrderIdConverter.ToProvider` by name).
- **NULL on writes** is decided by the field type, like reads: a nullable field is unwrapped with
  `is { } value` and binds `AddNull<TProvider>()` otherwise, so converters never see NULL. A
  non-nullable reference field holding null throws `InvalidOperationException` naming the column,
  rather than handing null to the converter or the driver.
- **Registry.** `TorporMappings.AddTo` checks its argument and calls `catalog.Add<…>()` per mapping, sorted
  ordinally by persistence type name. `VerifyAll` reaches each explicit `Verify()` through
  a private generic helper constrained to the contract (no delegate per mapping).
- **One mapping per entity per assembly** (TORP0023, an error reported on each duplicate
  mapping). `AddTo` registers every mapping and `MappingCatalog` rejects a duplicate entity, so
  instead of an `AddTo` that throws at run time the registry leaves `AddTo` out while a duplicate
  exists; per-mapping code and `VerifyAll()` still generate. The check runs on the collected
  registry entries (type-name strings only), so it does not weaken the registry's caching.

## Implementation details decided in Phase 3, Slice 3 (sessions)

Prototypes 1 (runtime side), 4 (session side), 6 and 8. These details were left open above.

- **`ISession` stays the public interface** (owner decision, after prototype 8). `Session` is an
  internal sealed class.
- **Frozen catalog.** `MappingCatalog` stays the public builder. `SessionFactory.Create` registers
  into a fresh one and compiles it into an internal `CompiledCatalog`: one `CompiledEntity` (model
  plus its `EntityStatements`) per slot, in its own array, so later `Add` calls on the builder do
  not reach the factory. Every model is verified first, mismatches aggregated into one
  `AggregateException` like `VerifyAll`. `SELECT` by key and `INSERT` are rendered at build time,
  so a dialect error fails the build.
- **`UPDATE` cache bound: 64 masks per entity.** Each `UPDATE` is rendered on first use of its mask
  and cached in a `ConcurrentDictionary`. Past 64 masks, a new mask is rendered on every use
  without caching. An `UPDATE` always sets only the changed columns; nothing is widened. The count
  is approximate under concurrent first use. To be tuned in Slice 6.
- **Where the closed operations live.** `EntityModel<TEntity, TId>` exposes one abstract operation,
  `CreateTracker`. The tracker it returns, `EntityTracker<TEntity, TId, TSnapshot, TPersistence>`,
  owns the `EntityEntryTable` and calls `TPersistence` statically (hydrate, capture, `Changes`,
  bind); it needs only the entity's `EntityStatements`, not the model. The session sees it as `EntityTracker<TEntity, TId>` (`Get`), `EntityTracker<TEntity>` (`Add`,
  which has no `TId`) or `EntityTracker` (flush). The only casts are at tracker creation, once per
  entity type per session, plus a type test of the cached tracker on each `Get` and `Add`. Inside
  an operation there is one virtual call, and the clean-entity scan of a flush is a monomorphic
  loop. `NextWrite` returns a `PendingWrite` (index, kind, changes; `default` means no write);
  `PrepareWrite` carries it out and does not decide again.
- **Namespaces.** The public API (`ISession`, `ISessionTransaction`, `SessionFactory`,
  `MappingCatalog`, `IEntityPersistence`) stays in `Torpor.Sessions`. Internal types are grouped by
  concern, with folders to match: `Torpor.Sessions.Tracking` (the `EntityTracker` levels,
  `EntityEntryTable`, `EntryState`, `PendingWrite`, `WriteKind`) and `Torpor.Sessions.Transactions`
  (`SessionTransaction`, `ImplicitTransaction`, `ITransactionOwner`). The root keeps the session's
  composition: `Session`, the compiled catalog (`CompiledCatalog`, `CompiledEntity`, `EntityModel`,
  `EntitySlot`), the rendered SQL (`EntityStatements`) and `SessionConnection`. A namespace is grouping, not
  coupling: the type references are the same either way.
- **Session lookup.** Each session holds an `EntityTracker?[]` indexed by `EntitySlot<TEntity>.Index`,
  created lazily on first use of the entity. A cached tracker with another `TId` throws the
  wrong-identifier error at once, built by the compiled catalog from the model in that slot; on first
  use the catalog throws the same error.
- **Flush order.** Entity types flush in the order their trackers were created in the session;
  entities flush in add/load order. The order across entity types is **unspecified** until
  foreign-key ordering (spec §8.1) defines it.
- **Flush outside an explicit transaction is all-or-nothing** (Hibernate/EF semantics). A flush
  that has two or more writes opens an implicit transaction and commits it at the end; a flush with
  a single write runs it in autocommit instead (amended later: see "Implementation details decided
  in Phase 3, single-statement flush"), and several writes may go in one batch (amended later: see
  "Implementation details decided in Phase 3, DbBatch flush"); a clean flush opens neither a
  transaction nor a connection.
  Entries being written are marked `Inserting` or `Updating`, and their snapshots are re-captured
  only after the commit (or after the single autocommit statement succeeds).
  - A failed **command** rolls the implicit transaction back and reverts every mark to pending, so
    a retry writes the same changes once.
  - A failed **rollback** is swallowed so the command's exception propagates, and the session is
    discarded, because the database state is unknown.
  - A failed **commit** has an unknown outcome: its exception propagates and the session is
    discarded, so no retry can insert the same rows twice.
  - Disposing the implicit transaction is best-effort once commit or rollback has decided the
    outcome: a throwing `Dispose` neither masks that outcome's exception nor skips accepting the
    writes of a successful commit (otherwise a retry would insert committed rows again).
  - The lifecycle (begin before the first write, commit, best-effort rollback, end) lives in
    `ImplicitTransaction`, one instance per session, which calls back into the session to discard
    it.
- **Flush inside an explicit transaction** issues the same commands in the user's transaction and
  re-captures the snapshots at the end of the flush, before the transaction commits.
- **Explicit transactions.** One active transaction per session. Commands join it until it ends.
  `SessionConnection` only holds the driver transaction its commands join; whoever begins a
  transaction owns it, and a transaction still attached when the connection is disposed is disposed
  with it as a safeguard. `Session` creates the `SessionTransaction` and owns it until it ends; the caller's handle disposes the driver transaction, best-effort once the outcome is decided. Session dispose
  always releases the connection, even when disposing a transaction throws.
  - `Commit`/`CommitAsync` **flush first** (owner decision). `SessionTransaction` reaches the
    session only through the internal `ITransactionOwner` port (flush before commit; report how it
    ended).
  - A flush that fails inside it reverts the marks and makes it **rollback-only**: `Commit` throws
    `InvalidOperationException`, and only `Rollback` or dispose is allowed.
  - A `Commit` that throws after a successful flush has an unknown outcome: it ends like a rollback
    (the session is discarded) and the exception propagates.
  - `RollbackAsync` ignores its token for the rollback itself: a cancelled rollback would leave the
    transaction open with an unknown outcome.
  - A rollback that throws inside `Dispose` escapes it, replacing any exception in flight, as usual
    in .NET. Disposing the driver transaction after that failed rollback is best-effort, so it
    cannot replace the rollback exception.
  - Dispose without commit calls `Rollback` explicitly instead of relying on the driver.
  - Any rollback (explicit, or dispose without commit, even after a successful flush) **discards
    the session**, as does any commit or rollback that fails. Every later member except dispose throws `InvalidOperationException`, because
    `Loaded` snapshots may describe writes the database undid.
- **Async surface.** `ISessionTransaction` uses `ValueTask`, like `ISession`. Every async member
  checks the token before any I/O, except `RollbackAsync` and the implicit rollback of a failed
  flush, which must not be skipped. `GetAsync` throws usage errors (disposed or discarded session,
  unregistered entity, wrong `TId`) synchronously, so the hit path needs no state machine. It
  honours a cancelled token even on a hit by returning a cancelled `ValueTask`; otherwise a hit
  completes synchronously with 0 B. Tests assert 0 B for the sync and async hits, also under AOT.
- **Identity map semantics.** Adding the tracked instance again is a no-op; another instance with a
  tracked identifier throws. A row loaded for an identifier that is already tracked yields the
  tracked instance.
- **Not decided here:** the rows-affected check of `UPDATE` (a vanished row is silently ignored
  today; it belongs with optimistic concurrency, §8.2), and connection lifetime beyond "open on
  first use, release on dispose".
- **Prototype 8 results.** Native AOT, osx-arm64, .NET 10, best of 5 × 20M calls. A second
  implementation of each interface was present, so whole-program analysis could not devirtualize.
  The spike needed `InternalsVisibleTo` to reach the sealed `Session`, so it was removed after the
  measurement. Slice 6 re-measured (a) and (d) against the real session and binder, and (c) only
  indirectly, through an identity-map hit:
  [`docs/benchmarks/0001-walking-skeleton.md`](../benchmarks/0001-walking-skeleton.md).

  | Case | ns/op | B/op |
  |---|---|---|
  | (a) `ISession.Get<Widget, int>` identity-map hit | ~16.9 | 0 |
  | (b) sealed `Session.Get<Widget, int>` hit | ~11.4–12.0 | 0 |
  | (c) `EntitySlot` array lookup (`MappingCatalog.TryGet`) | ~4.4–4.6 | 0 |
  | (c) `FrozenDictionary<Type, EntityModel>` lookup | ~5.1 | 0 |
  | (d) `IParameterBinder.Add<int>` through the interface | ~2.7 | 0 |
  | (d) sealed binder `Add<int>` (not inlined) | ~2.1 | 0 |

  The generic virtual `ISession.Get` costs about 5 ns (~45%) more than the sealed call: small next
  to any database round trip, large relative to a hit. The owner accepted it and kept `ISession`.
  The slot lookup beats `FrozenDictionary` by less than 1 ns.

## Implementation details decided in Phase 3, Slice 4 (Npgsql)

Prototypes 3, 5 and 6 against a real PostgreSQL 17 (`tests/Torpor.Npgsql.Scenarios`, run under JIT by
`tests/Torpor.Npgsql.IntegrationTests` and as Native AOT by `tests/Torpor.Npgsql.AotTests`). The
Npgsql claims above are now verified for the pinned version; no decision had to change.

- **Npgsql 11.0.0**, the latest stable on nuget.org (checked 2026-12-03). Its only target is
  `net10.0`, so the `net11.0` build of `Torpor.Npgsql` uses that asset too. It brings
  `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.DependencyInjection.Abstractions`
  11.0.0. Testcontainers.PostgreSql 4.17.0 (JIT suite only); image `postgres:17-alpine` in the
  container and in the CI service.
- **Package shape.** `Torpor.Npgsql` holds `NpgsqlProvider.Create(NpgsqlDataSource)` (namespace
  `Torpor.Npgsql`, the entry point) and `NpgsqlParameterBinder` (`Torpor.Npgsql.Binding`, mirroring
  `Torpor.Sql.Binding`), a stateless singleton (`Instance`, private constructor) like
  `PostgreSqlDialect`. The data source stays the caller's: the provider does not dispose it.
- **Positional `$n` works as ADR-0004 assumed.** `Add<T>` appends an unnamed `NpgsqlParameter<T>`
  with `TypedValue` (no boxing), and Npgsql sends the dialect's `$1…$n` as written. Every scenario
  binds this way, and `ParametersAreGenericNpgsqlParameters` asserts the parameter types and empty
  names through the session. `Add<T>` rejects a null value (a null check that does not box) and a
  parameter collection that is not an `NpgsqlParameterCollection` (a command that is not an
  `NpgsqlCommand` until the DbBatch flush changed the binding port). The `@name` path was not exercised: nothing uses it.
- **A typed NULL has the PostgreSQL type of a non-null value of the same `T`**, so a column never sees
  a different type depending on whether the value is NULL. `NpgsqlParameter<T>` cannot hold NULL
  for a value type: its `Value` setter casts (`(T)value`), so `DBNull` throws
  `InvalidCastException` (verified).
  - A reference type binds `NpgsqlParameter<T>` without a value; Npgsql types it from `T`
    (`string` → `text`, `byte[]` → `bytea`).
  - A value type binds a non-generic `NpgsqlParameter` holding `DBNull` with the `NpgsqlDbType` of a
    fixed table, resolved once per `T` (`NullParameterType<T>`): `bool`, `byte`/`sbyte`/`short`
    (`smallint`), `int`, `long`, `float`, `double`, `decimal`, `char` (`text`), `Guid`,
    `DateTimeOffset` (`timestamptz`), `DateOnly`, `TimeOnly`, `TimeSpan`.
    `ATypedNullHasTheTypeOfANonNullValue` compares `pg_typeof` of a value and of a NULL for every
    entry, so a change in Npgsql's defaults fails the suite.
  - `DateTime` (its type depends on `Kind`) and value types outside the table bind an untyped NULL,
    and PostgreSQL takes the type of the column it is assigned or compared to. That holds for every
    statement the dialect renders; an untyped NULL with no context fails with `42P18` (verified), which
    matters only for future query APIs.
- **AOT-safe data source: `NpgsqlSlimDataSourceBuilder`.** Its defaults (`AdoTypeInfoResolverFactory`)
  write every provider type above plus `string`, `byte[]` and `DateTime`; the scenarios read `uuid`,
  `text`, `integer`, `numeric` and `timestamptz` through the typed getters and
  `GetFieldValue<DateTimeOffset>`. Users enable `EnableTransportSecurity()` for TLS,
  `EnableIntegratedSecurity()` for GSS/SSPI, and an opt-in such as `EnableArrays()` only when a
  converter's provider type needs it (documented on `NpgsqlProvider`). The Native AOT suite publishes
  with 0 IL warnings. Npgsql writes a `DateTimeOffset` to `timestamptz` only with offset zero; that is
  a driver rule, documented, not enforced by Torpor.
- **Generator and `-p:PublishAot=true`.** A global `PublishAot` flowed into the netstandard2.0
  generator project and failed the publish (`NETSDK1207`). The generator project now declares
  `TreatAsLocalProperty="PublishAot"` with `PublishAot=false`.
- **How the scenarios observe the driver.** Each scenario builds its own slim data source with a
  logger factory that records Npgsql's `ExecutingCommand` events (event 2000), so the command log is
  what the driver executed and parallel scenarios never share it. The changed-columns `UPDATE` is
  also verified in the database: another connection changes `total_amount` after the load, and the
  row must keep it after the session updates `notes`. A recording binder decorates
  `NpgsqlParameterBinder` to inspect the parameters.
- **Cancellation (prototype 6).** A cancelled token sends nothing (`GetAsync`, `FlushAsync`) and the
  add stays pending. A flush blocked on a row lock held by another transaction is cancelled on the
  server by the token; the session rolls the implicit transaction back and a later flush writes the
  same change. Since the single-statement flush, that lone `UPDATE` runs in autocommit: the server
  cancels the statement (SQLSTATE 57014), the connection stays open, and the change stays pending
  the same way. Cancellation is async-only, so those two scenarios have no sync flavour.
- **Consequence for the ports: each binder owns its NULL strategy.** `IParameterBinder.AddNull<T>`
  types the NULL when the driver can; otherwise the NULL may stay untyped, and `ISqlDialect`
  guarantees that every placeholder it renders is assigned to or compared with a column, so the
  database infers the type. *(Since ADR-0006, 2026-12-04: `EntityStatementSyntax` gives that
  guarantee; a dialect does not.)* The untyped fallback is an Npgsql choice, not a core rule: another
  driver may infer differently (SqlClient types an untyped `DBNull` as `nvarchar`), so its binder
  must type its NULLs itself. Future query APIs that render a NULL placeholder without a column
  context (`SELECT $1`, `$1 IS NULL`, function arguments) must type it explicitly.
- **Not done here:** the prototype 3 benchmark (`binder.Add<T>` through the interface vs direct, and
  load-modify-flush allocations under Native AOT) and the allocation behaviour of Npgsql's
  `GetFieldValue<T>` move to Slice 6.

## Implementation details decided in Phase 3, single-statement flush

A follow-up of Slice 6, approved by the owner. It amends one case of "Flush outside an explicit
transaction is all-or-nothing" (Slice 3) and leaves the rest of that bullet as it was.

- **Rule.** With no explicit transaction, a flush with exactly one pending write runs it in
  autocommit: no `BEGIN`, no `COMMIT`, one round trip. A flush with two or more writes keeps the
  implicit transaction, unchanged, and a clean flush issues nothing, unchanged. Inside an explicit
  transaction nothing changes: the commands join it, and `Commit` flushes first. All-or-nothing
  still holds, because a single statement is atomic in autocommit: the transaction added a round
  trip and no guarantee. EF Core does the same since version 7 ("Unneeded transactions are
  eliminated" in [What's new in EF Core 7.0](https://learn.microsoft.com/ef/core/what-is-new/ef-core-7.0/whatsnew),
  checked 2026-12-03), and benchmark 0001's `log_statement=all` run shows EF Core 10.0.15 sending
  `SELECT`; `UPDATE` with no transaction. Batching several statements (`DbBatch`) is a later slice.
- **The choice is made before anything executes.** `PendingWriteCursor` (`Torpor.Sessions.Tracking`)
  is a struct local that walks the trackers in flush order; it is the CPU-only core the sync and
  async flushes share. `Next` finds a write through `NextWrite`, which marks it. After the first
  write, `HasNext` asks each remaining tracker `EntityTracker.HasWrite(start)`, which looks for one
  more write without marking it. The flush then executes the first write alone, or begins the
  implicit transaction and executes it with the others.
  - Each tracker visited costs one virtual call, like `NextWrite`, so the
    one-virtual-call-per-operation rule holds.
  - A flush with one write scans its entries once.
  - With two or more writes, the entries between the first write and the second are scanned
    twice, and the second write's `Changes` is computed twice. That costs CPU only, except for an
    entity with more than 64 columns whose change touches a column past the 64th: its `ColumnSet`
    overflow array is allocated twice.
  - A lookahead that marks the second write was rejected: it keeps two `PendingWrite` values
    (24 B each) live across the `BEGIN` await, so the async state machine of every flush with
    several writes would grow.
- **Allocations.** Hits and a clean flush stay at 0 B (`AFlushOfCleanEntitiesDoesNotAllocate`
  asserts the sync clean flush). The fake ADO.NET classes, Release build, in bytes per flush against
  `main` (sync and async are equal, because the fakes complete synchronously):

  | Writes | Before | After |
  |---:|---:|---:|
  | 1 | 504.8 | 436.6 |
  | 2 | 940.6 | 940.6 |
  | 3 | 1,422.8 | 1,422.8 |

  When the driver suspends, the async state machine holds the cursor (16 B) instead of the list
  enumerator and the tracker (32 B). That comes from counting the fields; it was not measured.
- **Failure of the single statement.** `ImplicitTransaction.SettleFailedStatement` settles it in
  autocommit (moved since to `AutocommitOutcome`, with the server-error test behind the provider's
  `IFailureClassifier`; see "Implementation details decided in Phase 3, DbBatch flush"). In every
  case the original exception propagates.
  - **Not sent, so not applied**: a failure before the statement was handed to the driver (the
    connection failed to open, for example because the database is down, or the command could not
    be prepared). `Session.ExecuteAlone` recorded this explicitly, with a flag set just before
    `ExecuteNonQuery`, not inferred from the connection state; since the DbBatch flush,
    `AutocommitStatement` and `AtomicBatch` do, after a last cancellation check. The entry goes back to pending and
    the session stays usable, so a retry after the database recovers writes the change once.
  - **Sent and not applied** only when both hold: the connection is still open
    (`State == Open`), and the exception or its `InnerException` chain holds a `DbException` whose
    `SqlState` is not null (narrowed in the DbBatch flush: not a blank state, class `08` or
    `40003`). A SQLSTATE means the server reported an error for this statement, so it did not apply: a
    constraint violation, or a server-side cancellation (Npgsql wraps SQLSTATE 57014 in an
    `OperationCanceledException`). The entry goes back to pending, the session stays usable, and a
    retry writes the change once. `SqlState` is virtual on `DbException`, so the core stays
    driver-independent.
  - **Unknown outcome** in every other case of a sent statement: a connection that is no longer
    open, a `DbException` without a SQLSTATE (Npgsql's I/O and timeout errors), an
    `OperationCanceledException` with no server error inside, or any other exception. The server
    may have committed the statement before the client lost track of it, so the session is
    **discarded**, consistent with the failed-commit rule, and a retry cannot insert the same row
    twice. The open connection alone was not enough: a client-side failure can leave it open after
    the statement committed.
  - **Only the `InnerException` chain is walked**, at most 32 steps (a guard against a cyclic
    chain). An `AggregateException` exposes only its first inner exception there, so a server error
    among its later ones is not seen and the session is discarded: the conservative side.
  - **Inside an explicit transaction**, a failed single statement follows that transaction's
    rules (rollback-only), whatever the exception.
  - **Each new provider must validate the `SqlState` premise** before relying on it. Npgsql's
    `PostgresException` overrides `SqlState`; its other exceptions (I/O, timeout) do not. SqlClient
    and Microsoft.Data.Sqlite probably do not override it (not verified), so there a constraint
    violation on a single statement would discard the session: safe, but asymmetric with Npgsql.
    The planned fix is a failure-classification port on the provider (see the plan); done in the
    DbBatch flush.
- **Evidence.** The control in
  [`docs/benchmarks/0001-walking-skeleton.md`](../benchmarks/0001-walking-skeleton.md) ran Dapper
  with Torpor's statements in one invocation: plain Dapper took 774.6 µs, Dapper with the `UPDATE`
  in a transaction took 1,063.0 µs, and Torpor took 1,062.1 µs. The implicit transaction's
  `COMMIT` round trip explained the whole load-modify-flush gap. The re-run, one invocation with
  `--launchCount 3` (the same report's section "After: single-statement flush"), ran on a busy
  host, so its absolute times are noisy (Dapper took 956.8 µs, against 774.6 µs before). Within
  it, Torpor's load-modify-flush (871.0 µs) is on par with EF Core compiled (857.7 µs) and
  Dapper; the command log and the tests show the `COMMIT` round trip is gone. It does not show Torpor beating Dapper. Torpor's allocation fell
  from 5.97 to 5.47 KB.
- **How the tests observe it.** The fakes record `begin`/`commit` events, and a failure can break
  the fake connection (`FailsCommand(breaksConnection: true)`). The Npgsql `CommandLog` now also
  records Npgsql's `StartedTransaction`, `CommittedTransaction` and `RolledBackTransaction` events
  as `BEGIN`, `COMMIT` and `ROLLBACK` lines, so the scenarios assert what the driver did: one
  entity flushes with no transaction, two entities flush inside one. Against PostgreSQL, a
  duplicate key on a single `INSERT` (23505) leaves it pending and the session usable, and a flush
  cancelled on the server by the token (57014) keeps the change pending.

## Implementation details decided in Phase 3, DbBatch flush

A follow-up of the single-statement flush, approved by the owner, with design items (a) and (b) of
that flush's architecture review. It amends "Flush outside an explicit transaction is
all-or-nothing" (Slice 3) for flushes with two or more writes; one write and no write behave as
before.

- **Rule.** A flush of N ≥ 2 writes sends them as one ADO.NET `DbBatch` when the provider batches
  and its connection reports `CanCreateBatch`. All-or-nothing still holds, in the database and in
  memory.

  | Writes | User transaction | `WriteBatching` | Execution | Round trips |
  |---|---|---|---|---|
  | 0 | any | any | nothing | 0 |
  | 1 | none | any | `AutocommitStatement` | 1 |
  | 1 | active | any | `StatementsInTransaction` (joins it) | 1 |
  | ≥ 2 | none | `Atomic` (Npgsql) | `AtomicBatch` | 1 |
  | ≥ 2 | none | `InTransaction` (default) | `BatchInTransaction` | 3 (`BEGIN`, batch, `COMMIT`) |
  | ≥ 2 | none | `None`, or no `CanCreateBatch` | `StatementsInTransaction` | N + 2 |
  | ≥ 2 | active | `Atomic` or `InTransaction` | `BatchInTransaction` (joins it) | 1 |
  | ≥ 2 | active | `None`, or no `CanCreateBatch` | `StatementsInTransaction` (joins it) | N |

- **Execution strategy (design item (a)).** The 0/1/N `if` that `WriteAll` and `WriteAllAsync`
  duplicated is gone. Namespace `Torpor.Sessions.Writes`:
  - `WriteExecution`: abstract, with a sync and an async `Execute`. Its four subclasses are
    stateless singletons: `AutocommitStatement`, `StatementsInTransaction`, `BatchInTransaction`
    and `AtomicBatch`.
  - `WriteExecutionFactory` picks one from (several writes?, user transaction?) and the effective
    batching. `SessionFactory.Create` builds it once. It asks `DbConnection.CanCreateBatch` there,
    once: it calls `DataSource.CreateConnection()`, reads the property and disposes the connection
    without opening it, so a flush decides with no I/O and building a factory sends nothing.
    `WriteBatching.None` skips the probe. Npgsql answers `true` on such a connection (the scenarios
    batch through it) and the base class `false`. That other drivers also answer from their type,
    without a server, is an assumption, and the claim that SqlClient answers `true` is **not
    verified**. Without batch support every provider behaves as `None`.
  - `IWriteTarget` is what an execution needs from the session (connection, binder, implicit
    transaction, `AutocommitOutcome`). `Session` implements it explicitly, as it does
    `ITransactionOwner`, so a session allocates nothing more than before: the executions are
    singletons, and `AutocommitOutcome` is a struct field that shares the session's one discard
    delegate with `ImplicitTransaction`.
  - `Session.WriteAll` keeps what is the session's: the cursor and its lookahead, the pick (one
    virtual call per flush), and on failure the revert to pending, the rollback-only mark of the
    user's transaction and the best-effort rollback of the implicit one. `Flush` then commits the
    implicit transaction, if one began, and accepts the writes.
  - An execution owns only what it alone knows: whether a write outside any transaction was sent.
  - The batch is filled by a CPU-only `Fill`, shared by the sync and async executions: one
    `DbBatchCommand` per write, in flush order.
- **Provider capability.** `DatabaseProvider.WriteBatching`, a public enum: `None`,
  `InTransaction` or `Atomic`. It is an optional `init` property, validated like the others
  (`Enum.IsDefined`, also on `with`).
  - The default is `InTransaction`: `BEGIN`, batch, `COMMIT` has the semantics of `BEGIN`, one
    command per write, `COMMIT`, so it is safe for any driver whose `CanCreateBatch` is true, and
    it saves N − 1 round trips.
  - `NpgsqlProvider.Create` sets `Atomic`, after the premise below was verified.
  - `with { WriteBatching = WriteBatching.None }` restores one command per write. The benchmark
    uses it as its control.
- **Atomicity evidence for `Atomic` (Npgsql 11.0.0, PostgreSQL 17).**
  - PostgreSQL, [protocol flow §53.2.3 and §53.2.4](https://www.postgresql.org/docs/17/protocol-flow.html)
    (checked 2026-12-04): Sync "causes the backend to close the current transaction if it's not
    inside a `BEGIN`/`COMMIT` transaction block ('close' meaning to commit if no error, or roll
    back if error)". After an error the backend "reads and discards messages until a Sync is
    reached". And "if the client has not issued an explicit `BEGIN`, then each Sync ordinarily
    causes an implicit `COMMIT` if the preceding step(s) succeeded, or an implicit `ROLLBACK` if
    they failed". The exception, DDL such as `CREATE DATABASE`, never occurs in a flush.
  - Npgsql, [basic usage](https://www.npgsql.org/doc/basic-usage.html) and the
    [`NpgsqlBatch` API](https://www.npgsql.org/doc/api/Npgsql.NpgsqlBatch.html) (checked
    2026-12-04): without an explicit transaction "a batch is automatically wrapped in an implicit
    transaction", and "if a statement within the batch fails, all later statements are skipped and
    the entire batch is rolled back".
    - `EnableErrorBarriers` (default `false`) "corresponds to inserting a Sync message between each
      command", so errors "do not affect other commands in the batch". `NpgsqlBatchCommand.AppendErrorBarrier`
      does the same per command.
    - Atomicity therefore depends on neither being set. Torpor creates its batches with
      `DbConnection.CreateBatch()` and never sets them.
    - Inside an explicit transaction, the first error puts the transaction in a failed state, which
      is why a failure there makes the user's transaction rollback-only.
  - Verified against the driver, not assumed. `ABatchOutsideATransactionIsAllOrNothingUnlessErrorBarriersSplitIt`
    runs a raw `NpgsqlBatch` of three `INSERT`s whose second violates the primary key:
    - without error barriers it throws 23505, the connection stays `Open`, and neither the first
      nor the third row exists;
    - with error barriers both exist.

    It runs in the JIT suite (Testcontainers) and in the Native AOT suite, so a change in Npgsql's
    behaviour fails both.
  - Through the session, `ABatchWhoseSecondStatementFailsAppliesNothingAndKeepsEveryWritePending`
    asserts the same three `INSERT`s: one `BATCH` line, no `BEGIN`, no row, the session usable, and
    after the conflicting row is removed a retry writes all three once.
  - `CancellingABlockedBatchAppliesNothingAndKeepsEveryChangePending`: the first `UPDATE` of a
    batch applies, the second waits on a row lock until the token cancels it on the server (57014),
    and the first is rolled back with it.
- **Failure semantics of a batch.**
  - **Atomic batch, no user transaction.** `AtomicBatch` settles a failure exactly like a single
    statement in autocommit, through `AutocommitOutcome.Settle(failure, sent)`. The rule is
    unchanged:
    - every write stays pending only if the batch was never sent (`sent` is set just before
      `ExecuteNonQuery`, after a last `ThrowIfCancellationRequested` in the async path, so a token
      cancelled while the connection opened sends nothing), or the connection is still open and
      the provider's `IFailureClassifier` recognizes a server error (the implicit transaction then
      rolled every statement back: a constraint violation, a server-side cancellation);
    - in every other case the outcome is unknown and the session is **discarded**: a lost or broken
      connection, an I/O error, a client-side timeout or cancellation, a classifier that does not
      recognize the failure, or one that throws anything but `OutOfMemoryException`
      (`AutocommitOutcome` fails closed; the write's
      exception still propagates, not the classifier's).
    - The command or batch is created before the classified `try`, so a failure to open the
      connection or to create it is simply not sent. It is disposed in a `finally`, best-effort, as
      the driver transaction already was: once the outcome is decided, a dispose that throws must
      neither fail a write that applied (a retry would duplicate it) nor replace the server's
      exception. `SessionConnection` disposes a command or batch whose `Transaction` setter throws,
      before rethrowing.

    The race of a cancellation or connection loss against the Sync's implicit `COMMIT` falls in the
    unknown case, so a retry can never insert the same rows twice. Snapshots are accepted only after
    `ExecuteNonQuery` returns for the whole batch, so no partial success is ever accepted.
  - **Batch in a transaction.** In the implicit one (`InTransaction`), a failure rolls it back and
    every write stays pending, exactly as for one command per write. In the user's transaction, the
    flush makes it rollback-only, whatever the exception.
- **Failure-classification port (design item (b)).** `IFailureClassifier.IsServerError(Exception)`
  (public, `Torpor.Sql.Failures`). `DatabaseProvider.FailureClassifier` is an optional, validated
  `init` property.
  - The default, the public `SqlStateFailureClassifier.Instance`, finds the first `DbException`
    with a non-null `SqlState` in the `InnerException` chain (at most 32 steps; an
    `AggregateException` is seen only through its first inner exception) and calls it a server
    error unless that state reports an unknown outcome: empty or blank, the SQL-standard class
    `08` (connection exception, which includes `08007`, transaction resolution unknown), or
    `40003` (statement completion unknown). The single-statement flush accepted any non-null
    `SqlState`; review round 1 of this slice narrowed it.
  - `PostgreSqlFailureClassifier` (core, `Torpor.Sql.Failures`, beside `PostgreSqlDialect`)
    applies the same SQLSTATE rule and also treats `57P01` (admin shutdown), `57P02` (crash
    shutdown) and `57P03` (cannot connect now) as an unknown outcome; `57014` (query canceled)
    stays a server rejection. These are PostgreSQL server states, not Npgsql types, so by the
    dialect/driver split they are database knowledge and live in the core; `NpgsqlProvider.Create`
    only wires it. It is a concrete classifier on the SQLSTATE rule, not a decorator of an
    arbitrary `IFailureClassifier`, so its extra rule never reads a state the wrapped classifier
    ignored. `SqlStateFailureClassifier.FindSqlState` is public for other databases' classifiers.
  - Its contract is to answer `false` whenever unsure, because a wrong `true` invites a duplicate
    write.
  - The connection-still-open condition stays in the core (`AutocommitOutcome`), so a classifier
    only reads the exception.
  - A SqlClient adapter can map `Number`/`Class` here instead of relying on `SqlState`.
  - The autocommit settlement left `ImplicitTransaction`, which now only begins, commits and rolls
    back. It lives in `AutocommitOutcome` (`Torpor.Sessions.Writes`), shared by
    `AutocommitStatement` and `AtomicBatch`.
- **Binding port change: a deliberate prerelease break** (owner decision, 2026-12-04).
  - `IParameterBinder.Add<T>`/`AddNull<T>` and the `ParameterSink` constructor take a
    `DbParameterCollection` instead of a `DbCommand`. `DbCommand.Parameters` and
    `DbBatchCommand.Parameters` share that type, so one path binds both: no branch, no second
    member per method, and no extra allocation, since the collection is the one the command
    already has.
  - Overloads for `DbBatchCommand` were rejected: four binder methods instead of two in every
    adapter, and a two-field `ParameterSink` that branches on every value.
  - Generated code is unaffected: it only calls the sink.
  - `EntityTracker.PrepareWrite` binds into the collection and returns the statement text, which
    the execution sets on its command or batch command.
  - `NpgsqlParameterBinder` casts to `NpgsqlParameterCollection` and still adds typed, unnamed
    `NpgsqlParameter<T>`s. Each `NpgsqlBatchCommand` numbers its own positional placeholders from
    `$1`, which is what the dialect renders per statement.
- **How the tests observe it.**
  - **`CommandLog`.** Npgsql 11.0.0 logs a batch with the same event as a command
    (`ExecutingCommand`), its statements in a `BatchCommands` field. That is a `string[]` without
    parameter logging, which the scenarios do not enable. The log records it as one line,
    `BATCH s1; s2`: one round trip. The scenarios assert those lines, so a different field shape
    in the pinned Npgsql would fail them.
  - **The fakes.** `FakeConnection` reports `CanCreateBatch` only when the scenario asks for
    batching. By default it does not, so the existing `SessionTests` keep covering the
    one-command-per-write fallback, and `BatchedFlushTests` cover the batched executions and the
    custom classifier.
    - A fake batch outside a transaction is all-or-nothing, as PostgreSQL's is.
    - `FakeDatabase.Batches` counts round trips, and `ExecutedCommand.InBatch` marks batch
      commands.
    - The binder records into a `FakeParameters` collection.
    - `FailsStatementDispose`, `FailsEnlist` and `CancelsOnOpen` inject the failures around the
      write, and `StatementsDisposed` counts disposals; `AutocommitFailureTests` uses them, for one
      statement and for an atomic batch, sync and async.
    - `SqlStateFailureClassifierTests` cover each state class, and
      `PostgreSqlFailureClassifierTests` the 57P0x states; `NpgsqlProviderTests` (JIT suite) the
      provider wiring and that a `PostgresException` exposes the state the classifier reads.
  - **Mutation checks.** Each was applied, built (the build is asserted to succeed first) and
    reverted. Unit-test counts cover both target frameworks.
    - A `BatchInTransaction` without the transaction wrapper fails 4 fake tests and 2 PostgreSQL
      scenarios (before review round 1, code unchanged since).
    - An `AtomicBatch` that sends one autocommit command per write (atomicity broken) fails 11 and
      5.
    - A classifier that calls every failure a server error fails 26 unit tests and 10 fake tests.
    - A classifier that accepts class `08` fails 14 unit tests; one that accepts `40003` fails 4;
      one that accepts a blank state fails 8.
    - A `PostgreSqlFailureClassifier` that ignores the 57P0x states fails 6 unit tests and the
      `PostgresException` test; an `NpgsqlProvider.Create` that does not wire it fails the wiring
      test.
    - A `Settle` that lets a throwing classifier escape fails 4 fake tests.
    - A dispose that is not best-effort fails 8 fake tests.
    - Removing the cancellation check before `sent` fails 1 fake test for one statement and 1 for
      an atomic batch.
    - An `Enlist` that does not dispose on failure fails 4 fake tests.
    - A factory that never batches fails 20 fake tests and 8 PostgreSQL scenarios.
- **Evidence.** [`docs/benchmarks/0001-walking-skeleton.md`](../benchmarks/0001-walking-skeleton.md),
  "After: DbBatch flush", ran on a busy host, with Docker Desktop restarting between two
  invocations, so only within-invocation ratios count.
  - Against Torpor's previous per-command flush in the same invocation, inserting 10 and 100 new
    orders is 4.9 and 10.7 times faster. Loading and updating 10 and 100 orders is 1.5 and 1.8
    times faster; there the N loads, unchanged, dominate.
  - The batched flush allocates 8 to 11% less than the per-command one.
  - Against EF Core compiled: inserts 1.6 to 1.8 times faster; updates on par at N = 10 and about
    6% faster at N = 100.
  - The single-statement load-modify-flush shows no stable allocation change against `main`:
    four runs of each on the same machine and day measured 5.51 to 5.54 KB on `main` and 5.38 to
    5.53 KB on this branch (measured; see the report). The earlier 5.54 against 5.47 KB compared
    runs from different days.

- **Not decided here.**
  - **A cap on the batch size.** Today one batch carries every write of a flush, whatever N.
    PostgreSQL's 65,535-parameter limit applies per statement, not per batch, but a very large
    flush builds one large message. A cap changes the atomicity rule: a flush split into several
    batches outside a transaction is no longer all-or-nothing, since each batch commits on its own
    Sync. So the choice belongs in `WriteExecutionFactory` (for instance, more than one batch's
    worth of writes outside a transaction picks `BatchInTransaction` or a multi-batch execution in
    a transaction), not as an `if` inside `AtomicBatch` or the other executions.
  - **An ambient `System.Transactions.TransactionScope`.** No policy is implemented. With Npgsql's
    default `Enlist=true`, a connection opened inside a scope joins the ambient transaction, but
    Torpor sees no `DbTransaction` of its own (`InTransaction` is false), so a single write or an
    atomic batch runs as "autocommit":
    - on success the snapshots are accepted at once, although the scope may still roll back, so
      the session then holds snapshots of rows that are not in the database, and the next flush
      writes nothing for them;
    - on a server error the writes stay pending and the session usable, while PostgreSQL has
      aborted the ambient transaction, so a retry in the same scope fails;
    - before the batched flush, a flush of two or more writes called `BeginTransaction` on the
      enlisted connection, which Npgsql is expected to reject (not verified here), so it likely
      failed loudly; with `Atomic` it now joins the scope silently.

    Spec §7 lists it as risk 14.

    Detecting the scope (`Transaction.Current`), refusing it, or deferring acceptance to its
    completion is a decision for a later slice.
  - Also open: the rows-affected check of `UPDATE` (§8.2) and foreign-key ordering (§8.1), which
    will reorder the commands inside the batch, not change how it is sent.

## Consequences

- Generated `<Stem>Persistence` changes from `static class` to `sealed class`. Tests that call
  `OrderPersistence.*` move to the interface or the session.
- `Table`/`Columns` become `EntityShape`, and `IsDirty` becomes `Changes`.
- The core gains `Torpor.Sql.Dialects` (PostgreSQL first) and `Torpor.Sql.Binding`, and with the
  DbBatch flush `Torpor.Sql.Failures` (failure classification, PostgreSQL first) and
  `Torpor.Sessions.Writes` (the flush's write executions). Adapters depend on the core only (§6
  unchanged in direction).
- Spec updates on acceptance:
  - §3: converter namespace, no NULL;
  - §4: two ports, mask, read path;
  - §5.2: `ISqlParamBinder<T>` is generated, not user-written;
  - §6: package names;
  - §7: risks 11 and 12 resolved.
- The zero-boxing guarantee holds for writes only where the adapter has generic parameters (risk
  6). For reads, it holds for the typed set on any provider, and for other types only where the
  provider's `GetFieldValue<T>` does not box (to be measured per provider).

## Owner decisions (2026-12-03)

1. **Package naming: by driver.** `Torpor.Npgsql`, `Torpor.SqlClient`, `Torpor.Sqlite` (Microsoft.Data.Sqlite). Dialects live in the core.
2. **`IValueConverter` moves to `Torpor.Conversion`**, with `where TDomain : notnull where TProvider : notnull`. It is a prerelease break, shipped as `refactor!:`.
3. **Registration: `TorporMappings` stays internal.** The infrastructure exposes a one-line public wrapper, so the generator adds no public API to user assemblies.

## Amendment: arrays of a named database type (2026-12-23, owner's decision)

A hole holding an array or a list of a native database enum (ADR-0021) needs a parameter typed as
the database's enum array, and `AddWithDatabaseType` takes one text. The owner accepted two public
members on 2026-12-23, built the same day:

```csharp
// IParameterBinder
void AddArrayWithDatabaseType(DbParameterCollection parameters, string?[] values, string databaseType);

// ParameterSink
public void AddArrayWithDatabaseType(string?[] values, string databaseType);
```

- `databaseType` names the type of an **element**, as in `AddWithDatabaseType`. The binder derives
  the array type: the Npgsql binder appends `[]`.
- A NULL element is a null entry. An empty array binds an empty array.
- A null collection is bound through `AddNullWithDatabaseType` with the element's name followed by
  `[]`. The Npgsql binder types that one as a `string[]` parameter, because Npgsql refuses a
  `string` parameter typed as an array.

**Breaking, for a binder of your own.** `IParameterBinder` has a new member, so the binder does not
compile until it implements it:

- add `AddArrayWithDatabaseType`: append one parameter holding the text array, typed as the array of
  `databaseType` in the driver's way. A binder that wraps another forwards the call. A binder for a
  database without array types throws `NotSupportedException`;
- make `AddNullWithDatabaseType` accept a type name ending in `[]` as the NULL of that array.
