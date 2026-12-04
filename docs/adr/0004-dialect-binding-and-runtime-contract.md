# ADR-0004: Dialect, binding and the runtime contract of generated code

- **Status:** Accepted for Phase 3 prototyping (2026-12-03). The owner chose: adapters named by driver; `IValueConverter` moves to `Torpor.Conversion` with `notnull` constraints; `TorporMappings` stays internal behind a one-line public wrapper. If prototypes 2, 3 or 8 contradict a decision, this ADR is amended before Phase 3 merges.
- **Date:** 2026-12-03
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
  `[UnsafeAccessor]` declarations.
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
    void Add<T>(DbCommand command, T value) where T : notnull;
    void AddNull<T>(DbCommand command) where T : notnull;   // typed NULL
}

namespace Torpor.Sql.Providers;          // above Torpor.Sql, which stays the base vocabulary

public sealed record DatabaseProvider    // non-positional: ctor and init accessors reject null, so `with` cannot bypass it
{
    public DatabaseProvider(ISqlDialect dialect, IParameterBinder binder, DbDataSource dataSource);
    public ISqlDialect Dialect { get; init; }
    public IParameterBinder Binder { get; init; }
    public DbDataSource DataSource { get; init; }
}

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

`ParameterSink` is a `readonly struct` pairing the `DbCommand` and the `IParameterBinder`.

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
  ports enforce identity immutability independently.
- **Zero boxing in `Changes`.** Field comparison uses `EqualityComparer<T>.Default`; a struct field
  type that does not implement `IEquatable<T>` would box, so the generator rejects it (TORP0024).
  Enums, primitives and `Nullable<T>` of a qualifying `T` pass.
- **Parameter order** is the one `ISqlDialect` documents, checked by a sample test that renders
  `PostgreSqlDialect.Update` for the same mask and compares the binder's record: `BindUpdate`
  walks the `ColumnSet` enumerator (ascending) and binds the key last.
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
  in Phase 3, single-statement flush"); a clean flush opens neither a transaction nor a connection.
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
  command that is not an `NpgsqlCommand`. The `@name` path was not exercised: nothing uses it.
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
  database infers the type. The untyped fallback is an Npgsql choice, not a core rule: another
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
  autocommit. In every case the original exception propagates.
  - **Not sent, so not applied**: a failure before the statement was handed to the driver (the
    connection failed to open, for example because the database is down, or the command could not
    be prepared). `Session.ExecuteAlone` records this explicitly, with a flag set just before
    `ExecuteNonQuery`, not inferred from the connection state. The entry goes back to pending and
    the session stays usable, so a retry after the database recovers writes the change once.
  - **Sent and not applied** only when both hold: the connection is still open
    (`State == Open`), and the exception or its `InnerException` chain holds a `DbException` whose
    `SqlState` is not null. A
    SQLSTATE means the server reported an error for this statement, so it did not apply: a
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
    The planned fix is a failure-classification port on the provider (see the plan).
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

## Consequences

- Generated `<Stem>Persistence` changes from `static class` to `sealed class`. Tests that call
  `OrderPersistence.*` move to the interface or the session.
- `Table`/`Columns` become `EntityShape`, and `IsDirty` becomes `Changes`.
- The core gains `Torpor.Sql.Dialects` (PostgreSQL first) and `Torpor.Sql.Binding`. Adapters
  depend on the core only (§6 unchanged in direction).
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
