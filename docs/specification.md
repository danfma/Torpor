# Torpor ORM — Architectural Specification

- **Version:** 1.0 (draft)
- **Status:** Pre-alpha, design phase
- **Origin:** Consolidated from an exploratory design discussion (working title "NHibernate Next"),
  renamed to **Torpor**. This document is now the source of truth.

---

## 1. Vision and premises

**Goal.** Recreate the developer experience and enterprise features of NHibernate on an
architecture that is 100% compatible with .NET Native AOT, with a focus on **zero boxing** and
**strict domain isolation** (DDD / persistence ignorance).

| Premise | Decision |
|---|---|
| Legacy compatibility | None: no binary or source compatibility with classic NHibernate. The API is deliberately familiar instead: NHibernate's names and shapes where they fit, with every difference recorded ([ADR-0006](adr/0006-query-runtime-contract.md), "Deviations from NHibernate"). |
| Runtime | `net10.0` minimum (generic `[UnsafeAccessor]` and `[UnsafeAccessorType]` require .NET 10); also targets `net11.0`. |
| License | MIT — permits static linking into a single native executable without LGPL constraints. |
| Build pipeline | Roslyn **incremental source generators** and **C# interceptors** only. Analysis uses the syntax tree and semantic model at compile time; the user's binary is **never executed** during the build (unlike EF Core's compiled-model `optimize` step). |
| Reflection | Not used at runtime. Everything the runtime needs is emitted at build time. |

---

## 2. Domain model and isolation (persistence ignorance)

The domain project (e.g. `App.Domain`) stays fully database-agnostic: no infrastructure packages,
no Torpor runtime DLL and no Torpor interfaces. The only Torpor-shaped public types allowed in the
domain are none: a many-to-one reference is a type the domain declares itself, in its own kernel
(§2.3, [ADR-0022](adr/0022-explicit-reference-state.md)); the infrastructure assembly names it and
Torpor recognizes it by shape.

### 2.1 Clean classes

- Entities may be `sealed`.
- Properties do **not** need to be `virtual` (no runtime proxies).

### 2.2 Mutation vs. hydration

- **Mutation (domain):** business code uses normal properties, with full freedom for validation and
  rules inside `get`/`set`.
- **Hydration (database → memory):** generated infrastructure code reaches private constructors and
  backing fields directly through `[UnsafeAccessor]`, **bypassing setters** so business rules do not
  fire when loading already-persisted state.

### 2.3 Three property patterns

1. **Scalars and immediate value objects** — plain private fields (`private decimal _price;`) or
   auto-properties.
2. **Collections (1:N, N:N)** — declared with standard interfaces on a private field
   (`private IList<Item> _items = new List<Item>();`) and exposed as `IReadOnlyCollection<T>` or
   `IList<T>`. On hydration/attach, Torpor replaces the instance with a pre-compiled persistent
   collection (`PersistentBag<T>`, or `PersistentElementBag<T>` for a collection of values) through
   `[UnsafeAccessor]`.
3. **Many-to-one references (N:1)** — a private field of the domain's own `Reference<T, TId>`, a
   struct whose load state the domain can see ([ADR-0022](adr/0022-explicit-reference-state.md)):
   no target (`default`), the key only (`Unloaded<TId>`), or the target (`Loaded<T>`). The type is
   about 60 lines of source the domain keeps in its kernel (published in
   [references.md](references.md)); the infrastructure assembly names it once with
   `[assembly: ReferenceType(typeof(Reference<,>))]` and Torpor recognizes it **by shape**, so the
   domain references nothing of Torpor, analyzers included. Reading a reference never loads: `Target`
   throws when only the key is held, `Key`, `HasValue` and `IsLoaded` never do I/O, and a `switch`
   over the states is checked by the compiler where the domain needs it. A load is a session call
   (`session.InitializeAsync(order, OrderAssociations.Customer)`, many owners in one statement) or a
   query's `Fetch`; a key with no row throws `ObjectNotFoundException`. A member may also hold the key
   alone (`.KeyOnly()`): a `TId` field, with no reference type and nothing to load.
   Collections and large scalars are not references: collections are item 2, and a lazy large
   scalar is not built.

---

## 3. Type system and first-class value objects

Value objects (preferably `readonly record struct`) are supported natively anywhere in the model,
without an `object`-based `IUserType`.

- **Strongly typed IDs.** Primary and foreign keys accept structs natively, e.g.
  `readonly record struct OrderId(Guid Value)`.
- **Mapping modes:**
  - **Flattened (default):** the value object's fields become columns on the owner's table
    (`Money total` → `total_amount`, `total_currency`).
  - **Composite / structured (opt-in):** preserves the logical grouping to map native composite
    types (PostgreSQL `CREATE TYPE`) or reusable composite foreign keys. A JSON document is its
    own mode, below (§3.1).
  - **JSON document (opt-in):** a value object, a collection of value objects or a polymorphic
    graph stored in one `jsonb` column with `AsJsonb` (§3.1, roadmap item 4). Unlike NHibernate,
    which needs a custom `IUserType`, this is a first-class mapping mode, with typed criteria
    inside the document ([ADR-0037](adr/0037-jsonb-criteria-queries.md)).
  - **Element collection (opt-in):** a bag of scalars, enums or value objects with one row per value
    in a child table the entity owns, mapped with `Bag<T>`
    ([ADR-0036](adr/0036-element-collections.md)).
- **Static converters.** Static abstract interface members
  (`Torpor.Conversion.IValueConverter<TDomain, TProvider>`) allow full inlining by the
  AOT compiler with no allocations.

```csharp
public interface IValueConverter<TDomain, TProvider>
    where TDomain : notnull
    where TProvider : notnull
{
    static abstract TProvider ToProvider(TDomain value);

    static abstract TDomain FromProvider(TProvider value);
}
```

Converters never receive NULL: the field's declared nullability decides it, so a `string?` field
uses `IValueConverter<string, …>` (ADR-0004, Decision 2). In the mapping DSL, a nullable field must name it through the lifted `ConvertedBy<TConverter, TDomain, TProvider>()`; the instance form on one is rejected as TORP0021 (ADR-0002).

**Enums** need no converter (ADR-0021). With no call they are stored as integers (`smallint`, `integer`
or `bigint` by the underlying type), as NHibernate does; `AsString(EnumNaming.SnakeCase)` stores the
member name as text and `AsNativeEnum("billing.order_status")` as a native PostgreSQL enum, each with
a naming policy (`PascalCase` by default, `SnakeCase`, `KebabCase`, `UpperSnakeCase`, `AsDeclared`, or
per-member names from a lambda). The default re-splits the member name into words, so `HTTPError` is
stored as `HttpError`: exact member names need `AsDeclared`. One enum stored two ways in one factory
is allowed for mapped columns but ambiguous as a parameter, scalar or DTO member. A `[Flags]` enum is an integer. Every name is computed by the
generator at compile time; reading a value the enum does not declare throws, naming the column. Torpor
runs no DDL, but `factory.EnumDdl()` (or `EnumDdlScript.For(catalog.EnumColumns, dialect)`) returns the `CREATE TYPE` and the
`CHECK` constraint text that keeps each column to the accepted values, for the application's
migrations. An enum that no entity maps cannot be projected into a DTO.

### 3.1 JSON documents (`jsonb`)

A `Field` or `Property` member of a class or struct type is stored in one PostgreSQL `jsonb`
column with `AsJsonb(metadata)` (ADR-0027). The metadata is the System.Text.Json source-generated
`JsonTypeInfo<T>` of the document, so serialization is AOT-safe and never uses a reflection-based
overload; it works on a plain `NpgsqlSlimDataSourceBuilder`, with no `EnableDynamicJson`.

```csharp
Property(profile => profile.Settings).Column("settings").AsJsonb(AppJsonContext.Default.Settings);
```

- The metadata is `Context.Default.Member` of a `JsonSerializerContext`, or an accessible static
  `JsonTypeInfo<T>` member, of the document type: a `Pin?` field takes the metadata of `Pin`. The
  generator reads it from syntax and never runs it.
- A nullable member maps SQL NULL to null. The JSON `null` in a column is refused, naming the
  column (the document type in a projection); malformed JSON throws `JsonException`.
- Documents may be mutable. The snapshot of a document keeps its serialized UTF-8 bytes in
  `JsonbSnapshot`, so an edit inside a loaded document is written, and a reverted edit is not.
  Clean dirty checks use a pooled per-thread writer (`0 B` allocated up to 64 KiB), while still
  serializing at load, dirty check, and write; equality is byte-for-byte UTF-8 equality of the
  serializer's output, not PostgreSQL's canonical JSON (a `[JsonIgnore]` member is not part of the
  document). A full refresh (`EntityRefresh.Full`) takes the row's document and recaptures its
  snapshot. A JSON property the document type does not declare is dropped when the document is
  written back; keep such properties with `[JsonExtensionData]`.
- A DTO projection reads a registered document type, and a native SQL hole binds one as `jsonb`
  (`canvas @> {document}`), through the registry the generated `AddTo` fills. Two different
  metadata instances for one document type make it ambiguous there, naming both contexts.
- Generated nested typed criteria descriptors on `<Entity>Columns` let criteria queries filter,
  order, and test containment and key/element existence inside `jsonb` documents without
  reflection or runtime expression trees (ADR-0037; §9 item 4).
- Not allowed (TORP0120): with `ConvertedBy` or an enum storage, on an identifier, a tenant, a
  component field, or a document type the driver or Torpor already binds as a value, whose
  registration would take over every parameter of it: a provider type (`string`, `byte[]`...),
  `object`, an enum, or a collection of a provider type or of its nullable (`string[]`,
  `List<int>`, `int?[]`...). An unreadable or mismatched metadata expression, or a context
  generated code cannot see, is TORP0121.
- Static JSON schema diagnostics are `TORP0210`–`TORP0219` (non-blocking `Info` with
  `NonBlockingTag` for uninferable converters, static `JsonTypeInfo<T>`, cycles/limits, dynamic
  enums, polymorphic/extension shapes, unsupported/hidden leaves, and `WhenWritingDefault` value
  types; blocking `Error` for invalid attribute arguments, nested member collisions, and
  duplicate wire names).

---

## 4. Session engine (`ISession`) and zero boxing

The `object[]` state arrays used internally by classic NHibernate (a major source of GC pressure)
are eliminated.

- **Typed identity map (L1 cache).** The untyped global dictionary is replaced by generic tables
  specialised per entity, `IdentityMap<TEntity, TId>` where `TId : IEquatable<TId>`.
  `session.Get<Order, OrderId>(id)` performs no boxing.
- **Shadow state in contiguous structs.** For each mapped entity the generator emits, in the
  infrastructure assembly, an `internal struct <Entity>Snapshot` holding the exact primitive and
  value-object column values.
- **Linear dirty checking.** Snapshots live in contiguous buffers
  (`EntityEntryTable<TEntity, TId, TSnapshot>`) inside the session. On `Flush()`, generated static
  methods compare the entity's current fields (read via `[UnsafeAccessor]`) against the snapshot
  struct — cache-friendly and allocation-free.
- **ADO.NET boundary and pluggable databases:**
  - **Read:** hydration by typed getter at an ordinal (`reader.IsDBNull(i)` + `reader.GetGuid(i)` /
    `reader.GetInt64(i)`). Per ADR-0006 (Decision 8) the ordinal comes from a column map
    resolved by name, specialized per struct so get-by-id still reads constant ordinals.
  - **Write:** generic, non-boxing parameters where the driver supports them (e.g.
    `NpgsqlParameter<T>.TypedValue`); any `DbParameter.Value` fallback is isolated in the final
    driver layer for legacy providers.
  - **Pluggable dialects:** mappings produce database-agnostic metadata; the dialect (PostgreSQL,
    SQL Server, SQLite) is injected into the `SessionFactory` configuration.
- **Second-level (L2) cache.** Deferred. See [ADR-0039](adr/0039-second-level-cache.md).

### 4.1 Status after the walking skeleton (Phase 3)

Implemented (ADR-0004; measured in
[`docs/benchmarks/0001-walking-skeleton.md`](benchmarks/0001-walking-skeleton.md)):

- `SessionFactory` and `ISession`: `Get`/`GetAsync`, `Add`, `Flush`/`FlushAsync`, explicit
  transactions, `Dispose`/`DisposeAsync`. A flush is all-or-nothing: a single statement runs in
  autocommit, and two or more go in one `DbBatch`. Over PostgreSQL that batch needs no
  transaction, since Npgsql runs it as one implicit transaction. Over another driver it is
  wrapped in one, and one command per write is used when the driver cannot batch (ADR-0004).
- `ISession.IsDirty()` inspects pending inserts, updates, deletes and collection cascades without
  I/O or tracking mutations. `ISession.State` always reports `SessionState.Open`, `Faulted` or
  `Closed`, even after disposal. Faulted dirty checks throw `InvalidOperationException`; closed
  checks throw `ObjectDisposedException` (ADR-0025). Implementers must supply both members.
- `ISession.Evict`, `Clear` and `Contains` detach entities without I/O (ADR-0031). `Evict`
  discards the entity's pending insert, update or delete, detaches its collections and cascades
  along collections mapped with both `Persist` and `Remove`; `Clear` does the same for every
  entity; `Contains` compares by reference and answers `false` for an entity marked for deletion.
  All three are refused while a flush or the dirty check runs and on a faulted session; `Evict`
  and `Clear` also while a statement executes. The entry table compacts its forgotten slots once
  they are at least 16 and half of its entries, keeping insert order and the batch-loading marks.
- Read-only entities (ADR-0032). `ISession.DefaultReadOnly`, `IsReadOnly` and `SetReadOnly`, a
  `SetReadOnly` modifier on a criteria and on a native query (before `AddEntity`), and
  `[Sql(ReadOnly = true)]` load entities that stay in the identity map with their lazy collections
  but keep no snapshot: they are never dirty-checked or updated, and a change made to one in memory
  is ignored. A writable explicit read (`Get`, a query the application runs) promotes a read-only
  instance, taking its current state as the snapshot; lazy and batched loads and `Initialize` do
  not. `Delete` and row locks are allowed; `Lock(…, Force)` and a changed collection of a read-only
  owner are refused with `InvalidOperationException`. An entity mapped `Mutable(false)` is
  read-only from its load or `Add` on and never becomes writable; its generated snapshot is empty.
  The entry table allocates its snapshot array only once an entry needs one, so a type read only
  read-only never allocates it.
- Stateless sessions (ADR-0033). `IStatelessSession` is opened from `SessionFactory` (including
  tenant overloads) or `SessionBuilder` and registered as scoped next to `ISession` in
  `Torpor.Hosting`: no identity map, no snapshots, no dirty check, no cascade, no flush.
  `Insert`, `Update` (every updatable column checked by version and tenant), `Delete` and their
  single-type `*Multiple` forms execute immediately; `Get`, `Refresh`, `Query<T>()`, and
  `CreateSQLQuery` hydrate fresh untracked instances, support `LockMode.Upgrade` / `UpgradeNoWait` /
  `UpgradeNoKey` inside transactions, load many-to-one references lazily-absent or via batched
  `Fetch`, and attach detached collection bags throwing `LazyInitializationException`.
- Provider ports beyond the dialect and the binder: `WriteBatching` and a failure classifier
  (`IFailureClassifier`, by default the SQLSTATE of a `DbException`) that decides whether a failed
  write outside a transaction stays pending or discards the session.
- Typed identity map plus contiguous snapshots in one table per entity,
  `EntityEntryTable<TEntity, TId, TSnapshot>` (a `Dictionary<TId, int>` into a snapshot buffer),
  instead of a separate `IdentityMap<TEntity, TId>`.
- Generated `sealed` persistence classes (static abstract `IEntityPersistence` contract): typed-getter
  hydration through `[UnsafeAccessor]`, `Changes` as a `ColumnSet` mask, and an `UPDATE` of only the
  changed columns. A clean entity issues no `UPDATE`.
- Write path: generic `Add<T>` on `IParameterBinder`, into the parameters of a command or a batch
  command; the Npgsql adapter binds `NpgsqlParameter<T>` with positional `$n` placeholders and no
  boxing.
- Dialects: `ISqlDialect` with `PostgreSqlDialect` only. One adapter: `Torpor.Npgsql`.

Planned, not implemented: SQL Server and SQLite dialects, deletes, relationships and FK ordering,
optimistic concurrency (`UPDATE` affecting 0 rows), every query style of §5 beyond get-by-id, and
lazy loading.

---

### 4.2 A session over the application's connection and transaction

An application that opens its own connection and begins its own transaction (for example to set
`app.tenant_id` for row-level security, or to write an outbox row with its own SQL) can have the
session read and write inside that same transaction (ADR-0018). The entry point follows
NHibernate's `WithOptions()` builder; `Transaction(...)` is Torpor's addition, since NHibernate
cannot receive one:

```csharp
await using var connection = await dataSource.OpenConnectionAsync(ct);
await using var transaction = await connection.BeginTransactionAsync(ct);

// the application's own statements: set_config('app.tenant_id', …, true), the outbox insert, …

await using (var session = factory.WithOptions()
    .Connection(connection)
    .Transaction(transaction)
    .OpenSession())
{
    // Torpor reads and writes
    await session.FlushAsync(ct);  // the last flush is the application's call
}

await transaction.CommitAsync(ct); // the application ends what it began
```

- Torpor never commits, rolls back, closes, opens or disposes what it did not create, and
  `BeginTransaction()` on such a session is refused. The session lives at most as long as the
  transaction.
- Dispose never writes: call `Flush()` before committing, in every flush mode (`Commit` behaves like
  `Manual` there). Under `Auto`, Torpor's own statements flush first, inside the transaction.
- Before the application's commit, refuse it without writing unless
  `session.State == SessionState.Open` and `!session.IsDirty()`. Check state first, since a faulted
  session's dirty check throws; disposal must not replace this explicit guard (ADR-0025).
  `Open` alone never means committable: a failed flush inside the session's own transaction marks
  it rollback-only without faulting the session, and these guards do not override that refusal.
- **After a failed flush or a failed driver call the session must be discarded and the application
  must roll back.** Either PostgreSQL has aborted the transaction, and Npgsql's `Commit()` of an
  aborted transaction reports success while committing nothing, or the transaction is intact with
  part of a flush applied (a stale version, a converter that threw), and a commit would keep that
  partial state. A usage error leaves the session usable; for a read only, so does a client-side
  failure before the driver call (preparing, binding, a converter) or a hydration failure. Any
  failure in a flush's write phase, and any failed driver call of a read, discards it.
- The connection must be open, of the factory's provider type (a wrapped connection is refused) and
  own the transaction; both must be supplied. A factory with `TenantIsolation.Database` refuses a
  supplied connection; the column model works, and keeping `app.tenant_id` equal to the session's
  tenant is the application's job.
- Hosting (`AddTorpor`) is unchanged: its scoped session owns its connection.

### 4.3 Pessimistic locking (`LockMode`)

A unit of work that reads a row, decides and writes can lock the row until its transaction ends
([ADR-0020](adr/0020-pessimistic-locking.md)). The names are NHibernate's; `UpgradeNoKey` is
Torpor's addition, and `Force` is NHibernate's explicit increment:

```csharp
using var transaction = session.BeginTransaction();          // or a supplied session (§4.2)

var invoice = session.Get<Invoice, Guid>(id, LockMode.Upgrade);            // FOR UPDATE
await session.LockAsync(other, LockMode.UpgradeNoWait, ct);                // FOR UPDATE NOWAIT
var person = await session.GetAsync<Person, PersonId>(personId, LockMode.UpgradeNoKey, ct);
                                                                           // FOR NO KEY UPDATE
await session.LockAsync(root, LockMode.Force, ct);   // version-only UPDATE: locks the row, increments its version
var page = await session.Query<Job>()
    .Where(JobColumns.State.Eq(JobState.Ready))
    .OrderBy(JobColumns.CreatedAt)
    .Take(10)
    .SetLockMode(LockMode.Upgrade)
    .ListAsync(ct);
```

- **A lock needs a transaction.** Every locking call (a mode other than `None`) throws
  `InvalidOperationException` before any I/O in a session without a transaction of its own or a
  supplied one: in autocommit the lock would be released before the caller saw the row. NHibernate
  sends it there; Torpor refuses.
- **A locked `Get` always goes to the database.** An identifier the session does not track is read
  with the lock (`null` when no visible row has it, another tenant or row-level security included).
  An entity it already tracks is locked by its key and, when it is versioned, its version
  (`SELECT key … WHERE key AND version [AND tenant] FOR UPDATE`): no row is a
  `StaleObjectStateException`. `Lock(entity, mode)` sends the same statement and refuses an instance
  the session does not track.
- **A lock verifies, it never refreshes.** The tracked instance keeps its state; only a versioned
  entity is known to hold the state of the row it locked. Map a version (`xmin` costs nothing) when
  that matters.
- **A locked criteria** writes the clause after the paging and locks the rows it returns, no other:
  `Count` ignores the lock, and a `Fetch` statement, like every lazy load, is not locked. A returned
  row whose tracked entity has another version is a `StaleObjectStateException`, thrown once the rows
  were read and before any fetch.
- **`UpgradeNoKey`** takes the lock of an update that changes no key. On PostgreSQL other
  transactions may still insert rows that reference the locked one, so it does not freeze the
  root's children; and a later delete of the root, or an update of a column of its primary key or of
  a full unique constraint or index, needs the stronger lock and waits for those transactions (a
  column that is only in a partial or an expression unique index does not). A unit of work that may
  do either locks with `Upgrade`.
- **`Force`** is NHibernate's explicit increment, for a tracked, versioned entity, on `Lock` and on
  `Get` of an entity the session already tracks ([ADR-0020](adr/0020-pessimistic-locking.md),
  Amendment 4). It sends at once the version-only update an owner guard sends (counter:
  `SET version = next WHERE key AND version`; `xmin`: `SET key = key WHERE key AND xmin RETURNING xmin`), which takes the row's lock and
  increments its version. The entity moves to the new version, so a column change flushed later in the same transaction is an ordinary checked update.
  With a counter it increments again, as in NHibernate, and two calls increment twice; with `xmin`
  the version becomes the id of the writing transaction and stays equal across rewrites of the same
  transaction. A stale row throws and leaves the version as it was. It is refused, before
  any I/O, for an entity without a version (use `Upgrade` or `UpgradeNoKey`), for an entity whose
  identifier was altered in memory, for a `Get` of an
  identifier the session does not track (load the entity first, then `Lock(entity, Force)`), and for
  a criteria. Any failure after the statement started fails the transaction. After a rollback
  the version in memory is ahead of the row, as after an accepted flush whose commit fails, so the
  unit of work restarts with a new session.
- **Failures.** A lock that cannot be taken is the driver's exception, unchanged (PostgreSQL
  `55P03` for `NOWAIT` and for `lock_timeout`, `40P01` for a deadlock). It, and a stale lock, make
  the session's transaction rollback-only, or discard a session over a supplied transaction.
- Not offered: NHibernate's `Read` and `Write`; `FOR SHARE`, `FOR KEY SHARE` and
  `SKIP LOCKED` (raw SQL covers them); `Refresh`.

### 4.4 Statement observability: logging, tracing, metrics

Every statement a session sends can be logged, traced and counted
([ADR-0028](adr/0028-statement-observability.md)):

```csharp
var factory = SessionFactory.Create(provider, OrderingMappings.AddTo, TenantIsolation.None,
    new SessionDiagnostics { LoggerFactory = loggerFactory }); // LogParameterValues, TraceStatementText: opt-in
```

- **Logging** through `Microsoft.Extensions.Logging`, category `Torpor.Statements`, with
  source-generated (AOT-safe) events: each executed statement at `Debug` (event 1001; a batch's
  statements 1003) with its text, duration, rows, session id and transaction id (`0` outside a
  transaction); a statement or batch the driver failed at `Error` (1002, 1004) with the exception;
  a cancelled one at `Debug` (1005, 1006). What Torpor raises after a read succeeded (no unique
  row, a hydration error, a stale row) leaves it logged as executed. Parameters are masked (`$1=?`) unless
  `LogParameterValues` is set. Masking covers what Torpor writes; the exception object of an `Error`
  event is the application's logging configuration to filter, and a span's status description holds
  the database's message only with `TraceStatementText`. A logger or listener that throws never
  changes a statement's outcome. With `Torpor.Hosting`, `AddTorpor` passes
  the container's `ILoggerFactory`, and `TorporOptions.LogParameterValues` and
  `TraceStatementText` carry the opt-ins.
- **Tracing:** the `Torpor` `ActivitySource` starts one `Client` activity per statement (span name
  `SELECT`, `INSERT`, …, or `BATCH INSERT`; tags `db.system.name`, `db.operation.name`,
  `db.operation.batch.size`, `db.namespace`, `db.response.returned_rows`, `torpor.rows_affected`,
  `error.type` and `db.response.status_code` (the SQLSTATE); `db.query.text` only with
  `TraceStatementText`) and one `torpor.flush` activity per flush that sends a statement, the parent
  of its statements. Subscribing to Npgsql's source as well gives two client spans per statement,
  and Npgsql's carries the text by default (ADR-0028, Decision 5).
- **Metrics:** the `Torpor` `Meter` records `torpor.flush.statements` and
  `torpor.flush.tracked_entities` per flush that sends a statement, and counts
  `torpor.stale_object.failures` by entity type.
- **Cost when off** (no logger at `Debug`, no listener): a check per statement and per flush, no
  allocation, pinned by `tests/Torpor.Allocations.Tests`. A listener that subscribes to every
  activity source (TUnit's HTML reporter is one) turns tracing on: give it a `ShouldListenTo` filter.
- The core references `Microsoft.Extensions.Logging.Abstractions` (Npgsql already does).
  Transactions (`BEGIN`, `COMMIT`, `ROLLBACK`) and the tenant schema verification of
  `Torpor.Npgsql` are not observed.

### 4.5 Schema validation

Torpor runs no DDL; it writes a create script for an empty schema as text
(`factory.GenerateSchemaCreationScript()`, [ADR-0040](adr/0040-schema-ddl-generation.md)). It writes
no `ALTER` of an existing table: the application's migration tool runs the script and the later
changes a person writes ([guide](guide/migrations.md#using-a-migration-tool)). A mapping that
disagrees with the database would otherwise fail only at the first statement that touches the
difference. `factory.ValidateSchemaAsync()` compares the whole catalog with the database at once,
NHibernate's `hbm2ddl validate` ([ADR-0029](adr/0029-schema-validation.md)):

```csharp
await factory.ValidateSchemaAsync();          // throws SchemaValidationException listing every mismatch
await factory.ValidateSchemaAsync(tenant);    // TenantIsolation.Database: one tenant's route
```

- **Compared:** every mapped table (a schema-qualified one in its schema, an unqualified one through
  the connection's search path, as Torpor's statements resolve it); every mapped column, its type
  and its nullability (both ways); the version column (`int4`/`int8` for a counter, the `xid` system
  column `xmin` for a generated version, both always `NOT NULL` even when the mapped member is
  nullable); the tenant column; the owner key a key-owning collection adds to its child's table (by
  type); every element collection's table (ADR-0036), whose key and tenant columns must be
  `NOT NULL`; the join table of every owning many-to-many collection (ADR-0035), whose columns must
  all be `NOT NULL`; ADR-0021's native enum types (exactly the mapping's labels) and check constraints (present,
  on the column, listing exactly the values or labels; a flags constraint by presence); and the
  columns no mapping writes that are `NOT NULL` without a default, which every insert would miss.
- **Types** are judged by the provider type: `int` needs `int4` exactly, a `string` takes `text`,
  `varchar(n)`, `bpchar`, `citext` or `name`, a `uint` `xid` only (ADR-0030), a `decimal` any
  `numeric(p, s)`, a `DateTime` `timestamptz` or `timestamp`, a document exactly `jsonb`, a native
  enum its own type; a domain is compared through its base type; a converter's provider type the
  reader does not know is not compared.
- **Not compared:** indexes, foreign keys, primary and unique constraints, lengths and precision,
  defaults, other check constraints, extra tables and extra optional columns.
- Every mismatch of the catalog is in one `SchemaValidationException` (`Mismatches`: kind, table,
  column, entity, message), ordered by table and column. It reads `pg_catalog` through one connection
  of the provider's data source (four queries over the search path's schemas and the mapped ones) and sends nothing else; building
  the factory never does it. The provider's `SchemaReader` does the reading:
  `NpgsqlProvider.Create` sets `PostgreSqlSchemaReader`.
- Under `TenantIsolation.Database` the factory's own provider is only the template: the call without
  a tenant refuses, and the application validates each route it cares about.
- With `Torpor.Hosting`, `TorporOptions.ValidateSchemaOnStart = true` (off by default) runs it when
  the host starts, so a mismatch fails startup; it is refused with database routing. It runs in the
  `StartingAsync` of a lifecycle service, which with the default sequential start
  (`HostOptions.ServicesStartConcurrently = false`) comes before any hosted service's `StartAsync`:
  migrate the schema before the host runs (or in an `IHostedLifecycleService.StartingAsync`
  registered before `AddTorpor`), never in an ordinary hosted service.
- A domain is compared through its final base type, and its NOT NULL and DEFAULT count as the
  column's. Nullability and enum check constraints are compared on tables only (not views,
  materialized views or foreign tables).

---

## 5. AOT query architecture

No dynamic `IQueryable`, and no dependency on Dapper.AOT or other external packages that box or
that cannot chain with Torpor's generators.

The runtime contract of native SQL, the AST, `FlushMode`, column matching and streaming is
[ADR-0006](adr/0006-query-runtime-contract.md), **accepted** by the owner on 2026-12-04. It is not
implemented yet, so §5.1–§5.3 below describe the decided design, not shipped behaviour. The query
API follows NHibernate's names (`CreateSQLQuery`, `AddEntity`, `List`, `UniqueResult`,
`ExecuteUpdate`, `SetResultTransformer(Transformers.AliasToBean<T>())`).

### 5.1 Neutral SQL AST

Statements are described by a lightweight, immutable SQL syntax tree (the "SqlAst": public node
types under `SqlStatement` and `SqlExpression`, created by validating static factories, namespace
`Torpor.Sql.Syntax`, together with `ISqlDialect` and `SqlTextWriter`). The active dialect renders
it to database-specific SQL by double dispatch (one `ISqlDialect.Write` method per node, so a new
node, or a new operator, which is always a new node, is a compile error in every dialect), writing
placeholders in the binder's style,
and the core caches the text — keeping the database pluggable. `ISqlDialect` is a public extension
point: Torpor's dialects live in the core, and a third party may ship its own. The generated
entity statements (get by id, insert, update) are built by the core from `EntityShape` when the
`SessionFactory` is built, not by the generator. Later compiled query styles can build the public
nodes directly in generated code. Native SQL (`session.CreateSQLQuery($"...")`) does not go
through the AST ([ADR-0006](adr/0006-query-runtime-contract.md), Decisions 1 and 2). A native
entity row of a tracked entity refreshes it as `EntityRefresh` says (ADR-0023, Amendment 2):
`Version` moves only the version, so a pending change of a member the native statement also wrote
is flushed over the native value (owner decision, #92); only `Full` keeps the native value. A select that
locks its rows is a `LockingSelectStatement` around the select, with one sealed lock node per
clause under `SqlRowLock` (`UpdateLock`, `UpdateLockNoWait`, `NoKeyUpdateLock`), so a dialect
cannot drop a lock, or write a strength it does not know, without failing to compile
([ADR-0020](adr/0020-pessimistic-locking.md), Decision 6).

### 5.2 Zero-boxing parameter transport

- A custom `[InterpolatedStringHandler]` (`SqlQueryHandler`, the argument of
  `ISession.CreateSQLQuery`) with generic `AppendFormatted<T>(T value)` overloads. Every hole is a
  parameter, never SQL text, except a mapped name and a `SqlFragment`
  ([ADR-0042](adr/0042-native-sql-parts.md)). Value objects bind through the conversions the mapping assembly's
  generated `AddTo` registers (what ADR-0004 called the generated `ISqlParamBinder<T>`), found at
  run time by a static slot.
- Each value is bound at once, through `IParameterBinder.Add<T>`, into the parameters of the
  command the query will execute; there is no intermediate `ParamBuffer`. The handler writes each
  placeholder in the style the binder declares (`$1` for Npgsql, `@p0` for named drivers); nothing
  is rewritten afterwards ([ADR-0006](adr/0006-query-runtime-contract.md), Decisions 3 to 5).
- `uint` is a provider type and `uint?` is in the core's nullable set
  ([ADR-0030](adr/0030-converted-versions.md), Decision 1): a row version (`xmin`) reads as a
  scalar or a DTO member and binds in a hole. Converted struct versions register their conversions in
  `AddTo` and round-trip through native SQL queries and DTOs the same way (Decisions 3–5). The Npgsql binder sends a `uint` as `xid` and an array
  or a list of them as `xid[]`, so `WHERE xmin = {version}` compares (Decision 2).

### 5.3 Four integrated query styles

| # | Style | API | Use case | Mechanism |
|---|---|---|---|---|
| 1 | Intercepted fluent | `session.Query<T>()` | Fixed, everyday queries | C# interceptors capture locals into generated stack structs; the generated code builds the public AST nodes (`SqlStatement`) at compile time (ADR-0006, Decision 1). |
| 2 | Descriptor-based dynamic | `session.Criteria<T>()` | Search screens with many runtime `if`s | Static generated descriptors (`OrderProps.Total`); no `Expression`, no reflection. |
| 3 | Compiled HQL | `[Hql("...")]` on `partial` methods | Complex, named queries | Validated against the domain model at compile time; invalid properties or types are **build errors**. |
| 4 | Native interpolated SQL | `session.CreateSQLQuery($"...")` | Hand-written SQL, DTO projection | NHibernate's API: `AddEntity<T>()` (tracked entities), `SetResultTransformer(Transformers.AliasToBean<SummaryDto>())` (generated, intercepted), `UniqueResult<T>()`/`List<T>()` (scalars), `ExecuteUpdate()`; replaces Dapper inside the same transaction. Safe composition (InterpolatedSql-style) is deferred (ADR-0006). |

A criteria may also read columns instead of its entity (`SetProjection`), and `[Query]` may
`select` a member or a `new` of members ([ADR-0041](adr/0041-projections-in-criteria.md)).

### 5.4 Safe value-object semantics in filters

- **Equality** (`==`, `!=`) expands to an `AND` of columns (flattened mode) or `ROW(...)`
  (composite mode).
- **Ordering comparisons** (`>`, `<`, `>=`, `<=`) are allowed for single-column value objects and
  **rejected at build time** for multi-column flattened value objects without an explicit ordering
  rule (prevents silent lexicographic bugs).

### 5.5 Eager loading without cartesian explosion

- **N:1** loads the targets of the returned parents with one `id = ANY($1)` statement after the
  parents' reader closes (`Fetch(OrderAssociations.Customer)`, `InitializeAsync`; ADR-0022), never a `JOIN`
  per reference and never an implicit load.
- **1:N collections** use `DbBatch` (several `SELECT`s in a single network round-trip), stitched in
  memory through `IdentityMap<TEntity, TId>`, so `Take`/`Skip` pagination stays exact in the
  database.

> A collection can own its key column ([ADR-0019](adr/0019-unidirectional-one-to-many.md)):
> `OneToMany<T>(field).Key("parent_id").Cascade(Cascade.All | Cascade.DeleteOrphans)` maps a child
> that has no member for its parent. Its INSERT carries the parent's key (one statement, never a
> NULL-then-UPDATE), removal from the collection deletes the row, and a child cannot change owner.
> The same ADR makes every UPDATE and DELETE check its affected rows (`StaleObjectStateException`
> when none), versioned or not.

> A collection of values has a child table without an entity
> ([ADR-0036](adr/0036-element-collections.md)): `Bag<T>(field).Table("...").Key("...")` with
> `.Element(...)` or `.Component(...)`. A changed bag is replaced whole, one `DELETE` by the owner's
> key and one `INSERT` per value, after the owner's version guard; an unchanged one costs a flag
> check. It loads through the same lazy read, `BatchSize`, `Fetch` and `Initialize`. Ordered lists,
> sets and maps are not built.

> Superseded by [ADR-0017](adr/0017-fetch-strategies.md): a lazy collection with
> `OneToMany(...).BatchSize(n)` loads up to n bags with one `fk = ANY($1)` statement (shipped);
> query-level `Fetch` loads collections and references with a second statement keyed by the
> returned ids, never a `JOIN` and never a `DbBatch` repeating the parents' predicate (designed,
> not built yet).

---

## 6. Package layout

| Package | Installed in | Depends on | Contents |
|---|---|---|---|
| `Torpor` | Infrastructure project | BCL (`System.Data.Common`) and `Microsoft.Extensions.Logging.Abstractions` (statement logging, ADR-0028) | Core: `ISession`, `SessionFactory`, the SQL AST, `SqlQueryHandler`, mapping / `[UnsafeAccessor]` source generator, the **ports** adapters implement (SQL dialect (`ISqlDialect`, with the public AST nodes it renders; ADR-0006, Decision 1), parameter binding, failure classification (`IFailureClassifier`), schema reading (`ISchemaReader`, ADR-0029)), plus the provider's `WriteBatching` capability. PostgreSQL's dialect, failure classifier and schema reader live here. |
| `Torpor.Npgsql` | Infrastructure project | `Torpor` (with its generator and build targets flowing to consumers, also through project references; ADR-0006 Decision 7), Npgsql | `NpgsqlProvider` (the core's PostgreSQL dialect + `NpgsqlParameterBinder`, with `WriteBatching.Atomic`, the core's `PostgreSqlFailureClassifier` and the core's `PostgreSqlSchemaReader`, ADR-0029): zero-boxing writes via `NpgsqlParameter<T>.TypedValue`, typed NULLs, Native AOT-safe with `NpgsqlSlimDataSourceBuilder` (ADR-0004, Slice 4). |
| `Torpor.SqlClient` | Infrastructure project | `Torpor`, Microsoft.Data.SqlClient | *Planned:* `SqlClientProvider` (a core SQL Server dialect + the SqlClient parameter binder). |
| `Torpor.Sqlite` | Infrastructure / tests | `Torpor`, Microsoft.Data.Sqlite | *Planned:* `SqliteProvider` (a core SQLite dialect + the Microsoft.Data.Sqlite parameter binder), also for fast in-memory tests. |

Dependency direction: adapters depend on the core; the core never references an adapter; the
domain never references Torpor at runtime.

The `Torpor` package's analyzer assembly, next to the mapping generator, holds
`MappedFieldSuppressor` (ADR-0002, amendment "Diagnostics on mapped fields"; TORPS0001 to
TORPS0006). It suppresses CS0649, CS0169, CS0414, IDE0044, IDE0051 and IDE0052 on the fields that
the generated accessors use, and only when the domain and its mappings are in the **same
compilation**: a domain project built apart from its Infrastructure keeps those diagnostics, so it
initializes the fields or scopes a pragma or editor configuration to them.

The `Torpor.*` ID prefix will be requested for reservation on nuget.org (see
[releasing.md](releasing.md)).

---

## 7. Technical risks and open questions

Raised while consolidating this specification. Each needs a decision (ideally an ADR) before the
corresponding feature is implemented.

1. **Cross-assembly access to the reference type.** The infrastructure cannot name an `internal`
   type of the domain.
   *Resolved by [ADR-0001](adr/0001-aot-member-access.md), superseded for references by
   [ADR-0022](adr/0022-explicit-reference-state.md):* the domain declares its own public
   `Reference<T, TId>`, the infrastructure names it once with `[assembly: ReferenceType(...)]`, and
   the generator checks its shape on metadata (TORP0068 to TORP0071) and the generated `Verify()`
   probes its behaviour at startup. There is no generated lazy type and no `Torpor.Domain` package.
2. **"Syntax tree only" is too strict.** Validating HQL, detecting value objects and resolving
   mapped types require the Roslyn **semantic model**. The real constraint is "compile-time
   analysis only, never execute user code". Consequence: the mapping DSL must be statically
   extractable (no loops, no computed names, no runtime branching inside mappings).
   *Resolved by [ADR-0002](adr/0002-mapping-dsl.md):* the generator uses the semantic model,
   never executes mappings, and reports non-extractable or conflicting constructs as build errors (TORP0001–TORP0026, listed in the ADR).
3. **Interceptors are per compilation.** An interceptor can only rewrite call sites inside the
   compilation where the generator runs. Every project that calls `session.Query<T>()` must
   reference the Torpor generator, not just the infrastructure project that holds the mappings.
   *Decided by [ADR-0003](adr/0003-generator-placement.md):* the generator ships inside the
   `Torpor` package, so every project using the API runs it. Confirm when interceptors are built.
   [ADR-0006](adr/0006-query-runtime-contract.md) (Decision 7) uses this for projections:
   the package's `build`/`buildTransitive` `.targets` append `Torpor.Generated` to
   `InterceptorsNamespaces`, and an open generic call site or a method group, which no interceptor
   can rewrite, is a diagnostic plus a run-time `NotSupportedException`. The generator must also
   reach projects that reference Torpor only transitively (an adapter-only project, or spec §6's
   `App → Infrastructure → Torpor.Npgsql`): the adapter declares the flow (`PrivateAssets="none"`)
   and `buildTransitive/Torpor.targets` adds the generator when the SDK did not, deduplicated.
4. **Generators do not see each other's output in the same compilation.** Code generated by
   the domain's own generators (if it has any) is visible to the infrastructure only as compiled
   metadata of the domain assembly. Mappings and domain types must therefore live in different projects, or the two
   generators must be merged.
   *Resolved by [ADR-0003](adr/0003-generator-placement.md):* mappings live in the infrastructure.
   The infrastructure compiles against the domain's **reference assembly**, which has no private
   class members, so private fields are declared in the mapping by name and type and verified at
   startup by the generated `Verify()`.
5. **`DbBatch` support varies by provider.** Npgsql supports it; Microsoft.Data.SqlClient is
   reported to (not verified); Microsoft.Data.Sqlite may report `CanCreateBatch == false`.
   *Resolved for writes ([ADR-0004, DbBatch flush](adr/0004-dialect-binding-and-runtime-contract.md#implementation-details-decided-in-phase-3-dbbatch-flush)):* the provider declares `WriteBatching`, and
   `WriteExecutionFactory.Create` probes `CanCreateBatch` once per `SessionFactory`, on a
   connection it never opens; without support a flush falls back to one command per write. The
   fallback is per provider capability, not per dialect. *Open for batched fetch*, which needs
   the same kind of sequential fallback.
6. **Zero boxing is provider-dependent.** Only providers with generic parameters (Npgsql) are truly
   boxing-free on writes; SQL Server and SQLite go through `DbParameter.Value`. The guarantee must be
   documented per dialect.
   *Decided by [ADR-0004, Decision 3](adr/0004-dialect-binding-and-runtime-contract.md#decision-3-write-path):*
   writes are generic down to the adapter, `Torpor.Npgsql` uses `NpgsqlParameter<T>.TypedValue`
   (the parameter type is checked by `ParametersAreGenericNpgsqlParameters` in Phase 3, Slice 4,
   and the allocations were measured equal to hand-written code in
   [benchmark 0001](benchmarks/0001-walking-skeleton.md), "ADR-0004 prototype 8, re-measured"), and adapters without generic parameters box in
   `DbParameter.Value`, isolated and documented per adapter. *Open:* that documentation, when the
   first such adapter (SqlClient or Sqlite) arrives.
7. **L2 cache snapshot versioning.** Deferred with the cache. See
   [ADR-0039](adr/0039-second-level-cache.md).
8. **Mutation through `[UnsafeAccessor]` on `readonly` fields and `init` properties.** Writing a
   `readonly` field through a `ref` works at runtime but bypasses language guarantees.
   *Resolved by [ADR-0001](adr/0001-aot-member-access.md):* the supported shapes are specified and
   tested under JIT and Native AOT. They cover `readonly` and `init` fields, private constructors,
   value objects, collections, generic entities, and base-class fields through the declaring type.
9. **Multi-targeting cost.** `net10.0` + `net11.0` doubles the build/test matrix from day one;
   features that are only available on `net11.0` must be isolated behind `#if NET11_0_OR_GREATER`.
   The Npgsql scenarios and the Ordering sample are published and run as Native AOT on both
   frameworks; `Ordering.Domain`, `Ordering.Persistence` and the testing libraries they reference
   are built for `net10.0` only. *Open:* the integration suite and the AOT spikes run on `net10.0` only; on `net11.0`
   they are not exercised ([ADR-0001](adr/0001-aot-member-access.md), "Environment verified");
   [ADR-0004](adr/0004-dialect-binding-and-runtime-contract.md#implementation-details-decided-in-phase-3-slice-4-npgsql)
   notes that Npgsql 11.0.0 ships a `net10.0` asset only, which the `net11.0` build of
   `Torpor.Npgsql` reuses.
10. **Name collision outside .NET.** "Torpor" is also a JavaScript framework (torpor.dev) and a game
    studio. Use "Torpor ORM" in titles and descriptions to make the project easy to find.
    *Mitigated by convention, not an architecture question:* the README and package descriptions say
    "Torpor ORM".
11. **Adapter naming and the dialect/driver split.** `Torpor.Npgsql` is named after the ADO.NET
    driver while `Torpor.SqlClient` / `Torpor.Sqlite` were first named after the database. A dialect
    (SQL text from `SqlAst`) and a driver binding (typed parameters, where zero boxing lives) are two
    different capabilities; a second driver for the same database would have no clean home.
    *Resolved by [ADR-0004](adr/0004-dialect-binding-and-runtime-contract.md):* adapters are named
    by driver (`Torpor.Npgsql`, `Torpor.SqlClient`, `Torpor.Sqlite`), dialects are pure text and live
    in the core (`Torpor.Sql.Dialects`), and each adapter package holds a parameter binder plus its
    provider factory. Other database knowledge, such as which SQLSTATEs leave a write's outcome
    unknown (`Torpor.Sql.Failures`), also lives in the core; the factory only wires it.
    `Torpor.Npgsql` is the first (Phase 3, Slice 4). [ADR-0006](adr/0006-query-runtime-contract.md)
    (Decision 1) moves the port `ISqlDialect` to `Torpor.Sql.Syntax`, next to the public AST
    nodes, and lets third parties implement it; Torpor's own dialects stay in `Torpor.Sql.Dialects`.
12. **Converter placement and overlap.** Domain projects must not reference Torpor (§2), so
    `IValueConverter<,>` implementations belong to the infrastructure, never to the value object
    itself. Its relationship with the generated `ISqlParamBinder<T>` (§5.2), null/`DBNull` handling
    and multi-column values were undefined. *Resolved by
    [ADR-0004](adr/0004-dialect-binding-and-runtime-contract.md):* `IValueConverter` (in
    `Torpor.Conversion`) is the only user-written conversion hook and is single-column;
    `ISqlParamBinder<T>` becomes a generated artifact, so the two never compete; a converter never
    sees NULL, which the field type decides (a lifted `ConvertedBy` for `T?`); multi-column values
    are components. Zero boxing on reads holds for the typed getters on any provider and, for other
    types, only where the provider's `GetFieldValue<T>` does not box (to be measured per provider).

13. **Synchronous I/O inside lazy getters.** Reading a reference runs no query: the domain sees the
    load state and a load is a session call, asynchronous first.
    *Resolved for references by [ADR-0022](adr/0022-explicit-reference-state.md):* the reference is
    the domain's own struct with named states (`Unloaded`, `Loaded`), `Target` throws when it is not
    loaded, and `session.InitializeAsync(owner, association)` or a query's `Fetch` loads it (one
    `id = ANY($1)` statement for many owners). Collections keep their lazy bag
    ([ADR-0009](adr/0009-one-to-many.md)): reading an uninitialized one still loads synchronously, and
    `InitializeAsync` is the asynchronous way; an explicit-state collection is out of scope until a
    model shows that hidden collection loads hurt.

14. **An ambient `TransactionScope` is invisible to the session.** With Npgsql's default
    `Enlist=true`, a connection opened inside a `System.Transactions.TransactionScope` joins it,
    but the session sees no transaction of its own, so a single write or an atomic batch runs as
    if in autocommit. On success it accepts the snapshots although the scope may still roll back,
    leaving snapshots of rows that are not in the database; on a server error it keeps the writes
    pending while PostgreSQL has aborted the ambient transaction. No policy is implemented
    ([ADR-0004, DbBatch flush](adr/0004-dialect-binding-and-runtime-contract.md#implementation-details-decided-in-phase-3-dbbatch-flush),
    "Not decided here").
    *Open:* detect the scope, refuse it, or defer accepting snapshots to its completion.

---

## 8. Roadmap backlog

1. **Batched writes and ID generation.** Native `DbBatch` on `Flush()` (*done for inserts and
   updates*, ADR-0004, "DbBatch flush"); topological ordering of
   `INSERT`/`UPDATE`/`DELETE` to respect foreign keys; ID strategies compatible with value objects
   (UUIDv7, HiLo, sequences).
   - **Configurable batch size (NHibernate parity).** NHibernate caps a batch with
     `adonet.batch_size` (0, the default, disables batching) and lets a session override it with
     `ISession.SetBatchSize`. Torpor batches by default and sends a whole flush as one batch, with
     no cap. Planned: a factory-wide batch size plus a per-session override, keeping "batch
     everything" as the default.
     - Once a cap splits a flush into several batches, the flush is no longer all-or-nothing
       outside a transaction. The choice of execution then needs the write count, and it belongs
       in `WriteExecutionFactory`, not in the executions (ADR-0004, "Not decided here").
2. **Optimistic concurrency and transactions.** `Version` / `RowVersion` mapping without polluting
   the domain; soft delete and static global filters; transaction integration. *The `int`/`long`
   version and `StaleObjectStateException` are in [ADR-0010](adr/0010-optimistic-concurrency.md);
   a version the database generates, PostgreSQL's `xmin`, is in
   [ADR-0016](adr/0016-database-generated-version.md); nullable and converted struct versions
   (`int?`, `long?`, `uint?`, `ConvertedBy`, seed `1` on insert) are in
   [ADR-0030](adr/0030-converted-versions.md); timestamp versions, soft delete and global
   filters remain open. A change of a collection's membership increments and checks the version of
   its loaded, versioned owner, in a version-only `UPDATE` sent first and verified before the rest of
   the flush, so two transactions that add children of one root conflict as a stale write instead of
   deadlocking; `OneToMany(...).OptimisticLock(false)`, or `Bag(...)`'s, opts a collection out
   ([ADR-0024](adr/0024-owner-version-on-collection-change.md)).*
3. **Mapping DSL in the infrastructure.** A static fluent syntax (`ClassMapping<T>` style) that
   Roslyn can extract without executing code (see risk 2). *First version in
   [ADR-0002](adr/0002-mapping-dsl.md)* (`Table`, `Id`, `Field`, `Property`, `Component`,
   `Column`, `ConvertedBy`, `DeclaredOn`). Writes, lazy references and collections followed ([ADR-0007](adr/0007-session-delete.md), [ADR-0008](adr/0008-many-to-one.md), [ADR-0009](adr/0009-one-to-many.md)).
4. **First-class JSON columns.** Owner requirement (2026-12-03): unlike NHibernate, JSON is a
   supported mapping mode, not an `IUserType` workaround. *The storage slice shipped in
   [ADR-0027](adr/0027-jsonb-columns.md) (§3.1):*
   - **AOT-safe serialization.** `AsJsonb(metadata)` on a `Field` or `Property` member names the
     source-generated `JsonTypeInfo<T>` (`System.Text.Json` `JsonSerializerContext`), e.g.
     `Property(x => x.Preferences).AsJsonb(AppJson.Default.Preferences)`. An unreadable or
     mismatched metadata expression is a build-time diagnostic (TORP0121). No reflection-based
     fallback (Npgsql's `EnableDynamicJson` is not AOT-safe).
   - **Column type:** PostgreSQL `jsonb`. `json` and other dialects wait for a consumer.
   - **Text transport.** The document travels as a `string` parameter named `jsonb` and is read
     with `GetString`, which a plain slim data source supports with no plugin; ADR-0027 measured it.
     A UTF-8 byte transport (`GetStream`/`Utf8JsonReader`) was not needed to meet that and stays a
     possible optimisation.
   - **Nullability is part of the contract (NRT).** SQL `NULL` and a JSON `null` literal are
     distinct. A non-nullable member rejects SQL `NULL` at hydration, every member rejects the JSON
     `null` naming the column (the document type in a projection), and a nullable one maps SQL
     `NULL` to `null`.
   - **Dirty checking.** The snapshot keeps the serialized UTF-8 bytes in `JsonbSnapshot`,
     compared byte-for-byte at flush via a pooled per-thread writer (`0 B` allocated up to 64 KiB),
     so an in-place edit is written and a reverted one is not. Avoiding serialization itself at
     every flush is outside #97 and remains open if ever needed.
   - **Use cases:**
     - collections of value objects kept in order, or read and written whole, instead of the child
       table of an element collection ([ADR-0036](adr/0036-element-collections.md));
     - polymorphism via `[JsonDerivedType]`;
     - large documents behind `LazyValue<T>` (§2.3), later.
   - **Querying inside documents — built ([ADR-0037](adr/0037-jsonb-criteria-queries.md)).**
     Generated nested typed descriptors on `<Entity>Columns` derive wire names statically from
     `JsonSerializerContext` attributes and emit neutral `Torpor.Sql.Syntax` JSON AST nodes
     rendered through the optional `IJsonSqlDialect` capability interface (`->`/`->>`, typed
     casts, `@>`, `?`, `?|`, `?&` via `ARRAY[$1, $2]::text[]`, `ORDER BY`). Static navigation
     allocates `0 B`, narrow/unsigned integers widen safely (no `uint` -> `xid`), string enums
     honor `[JsonStringEnumMemberName]`, and signature queries report `TORP0082` pointing to
     `<Entity>Columns`. Works identically on `ISession`, `IStatelessSession`, tenant-scoped
     queries, and plain `NpgsqlSlimDataSourceBuilder` (JIT and Native AOT).
   - **Later:** partial updates (`jsonb_set`) instead of rewriting the whole document.
5. **Stateless session (NHibernate parity) — built ([ADR-0033](adr/0033-stateless-session.md)).**
   - Separate `IStatelessSession` interface opened from `SessionFactory.OpenStatelessSession`
     (including tenant overloads) and `SessionFactory.WithOptions().OpenStatelessSession()`, plus
     scoped registration alongside `ISession` in `Torpor.Hosting` sharing one resolved tenant per
     scope.
   - **No unit of work:** no identity map, no snapshots, no dirty checking, no cascade, no flush, and
     no events or interceptors.
   - **Immediate and batched writes:** `Insert`, `Update` (all updatable columns checked by version
     and tenant), and `Delete` execute immediately; `InsertMultiple`, `UpdateMultiple`, and
     `DeleteMultiple` accept `IEnumerable<TEntity>`, enumerate once, and send one type at a time in
     order in one atomic batch or implicit transaction outside a user transaction.
   - **Detached reads:** `Get`, `Refresh`, `Query<T>()`, and `CreateSQLQuery` hydrate fresh
     untracked instances on every call (with `UniqueResult` comparing identifiers across joined rows),
     support `LockMode.Upgrade` / `UpgradeNoWait` / `UpgradeNoKey` inside transactions, load
     many-to-one references lazily-absent or via batched `Query<T>().Fetch(...)`, attach detached
     unfetched collection bags that throw `LazyInitializationException` on read or mutation, and
     return initialized **read-only** collection bags when fetched via `Query<T>().Fetch(...)`
     (`NotSupportedException` on mutating members). `SetReadOnly` on queries is accepted as a
     no-op.
6. **Isolation level (NHibernate parity); pessimistic locking is built.** Torpor's transactions
   are implicit by default and explicit for control (ADR-0006, Decision 9).
   - **Built ([ADR-0020](adr/0020-pessimistic-locking.md), §4.3):** row locking through
     `Get(id, LockMode)`, `ISession.Lock(entity, LockMode)` and `ICriteria<T>.SetLockMode`, with
     `LockMode { None, Upgrade, UpgradeNoWait, UpgradeNoKey, Force }` (PostgreSQL `FOR UPDATE`,
     `FOR UPDATE NOWAIT`, `FOR NO KEY UPDATE`, and the version-only update of `Force`). The three questions this item left open are
     answered there: the lock is one syntax node per clause, wrapped around the select, so a dialect
     must render each; a lock of an entity already loaded selects its key by its key and version
     under the lock, and never refreshes it; a lock outside the user's transaction is refused.
     NHibernate's `Read` and `Write` are not offered.
   - **Still planned:** `ISession.BeginTransaction(IsolationLevel)`, with NHibernate's name.
   - **Later, each when a model needs it** (ADR-0020, Open question 1): `FOR SHARE`,
     `FOR KEY SHARE`, `SKIP LOCKED` and a no-wait form of the no-key lock, each a new lock node;
     `ISession.Refresh(entity, LockMode)`; a `LockAcquisitionException` over the driver's `55P03`.
7. **Typed entity accessors (owner direction, 2026-12-05).** `ISession.Get<TEntity, TId>(id)`
   compiles with any `TId`. A type that is not the entity's key fails only at run time
   (`InvalidOperationException` from the session's tracker lookup). The owner wants typed access
   per entity as the main path: something like EF Core's `DbSet<T>`, but flexible, likely through
   generated extensions, so `Get`, `GetAsync` and the future query entry points take the entity's
   own key type. The generic calls stay available as the secondary, untyped path. **Designed in
   [ADR-0023](adr/0023-session-context-and-repositories.md)** as a property on a generated session
   context, and slice 1 shipped: a typed repository per aggregate root, whose `Get` takes the
   mapping's key type. The inputs that discussion started from:
   - The accessors live in the mapping assembly, where the generator knows each entity's key.
     Callers in other projects see them as ordinary public members, with no generator needed on
     their side.
   - A safety net for the generic calls: a new compile-time diagnostic (the next free id, TORP0027
     today) in every project that uses the API, reporting an identifier type that is not the
     entity's key. The mapping assembly would emit one assembly attribute per entity
     (`[assembly: TorporEntityKey(typeof(Order), typeof(OrderId))]`), read only by the compiler and
     never by reflection, and the generator would check each `Get<TEntity, TId>` call site against
     it. The run-time check stays for generic call sites the compiler cannot see through.
   - NHibernate familiarity (`ISession.Get<T>(object id)`) argues for keeping the session-level
     methods (ADR-0006, Decision 6); the accessors would be an addition, as `DbSet<T>` is in EF
     Core.

   Open, decide in its ADR:
   - the shape: extension methods on `ISession`, a generated set type per entity, or a property on
     a generated context;
   - naming that stays familiar to NHibernate users;
   - how the accessors reach the future query entry points (`CreateSQLQuery(...).AddEntity<T>()`).

8. **Mapped identifiers in native SQL (owner direction, 2026-12-05).** The owner wants to write
   complex native SQL (`WITH` clauses and the like) while still naming entities, properties and
   their mappings, so the SQL follows the mapping instead of repeating table and column names: "a
   mix of SQL and HQL". NHibernate offers `{o.*}` and `{o.Property}` in native SQL with
   `AddEntity("o", …)`, resolved by parsing the string. ADR-0006 rejected parsing native SQL, and
   deferred safe fragment composition and quoted identifiers (Decision 3). To be designed with the
   owner, together with item 7. Inputs for that discussion:
   - Typed identifier holes inside the same interpolated `CreateSQLQuery($"…")`: a hole of a
     dedicated identifier type (for example `{Table<Order>()}` or a generated
     `{OrderColumns.Total}`) renders the mapped, dialect-quoted name, while every other hole stays
     a parameter. It needs no parsing, it is injection-safe because only mapped names reach the
     text, and it is Native AOT-safe.
   - It is additive, assuming the final handler keeps generic parameter overloads (ADR-0006,
     Decision 3; to confirm in its ADR). A non-generic `AppendFormatted(SqlIdentifier)` overload
     wins over the generic one, so it can arrive after the interpolated `CreateSQLQuery` ships
     (`plans/query-apis-sql-and-ast.md`) without breaking it.
   - Compile-time safety comes from generated public metadata per entity in the mapping assembly
     (table and column names). That is the same metadata item 7's typed accessors need.
   - Rejected for now: a custom syntax inside the string (`{Order.Total}`), resolved at run time,
     which needs a parser, costs per execution, and is unsafe on concatenated strings.

   Open, decide in its ADR:
   - the names and the shape of the identifier helpers;
   - aliases and qualified columns (`o."total"`);
   - how a component maps to several columns (`{Columns<Order>(nameof(Order.Total))}`);
   - whether a hole can expand to a column list for `SELECT`.

9. **A persistence contract that does not name the entity (open option for the owner,
   2026-12-06).** The session's tracker is shared canonical code over `TEntity`, so under Native AOT
   each call into the generated persistence (`ReadId`, `Hydrate`, `Capture`) goes through a generic
   dictionary slot and is never inlined (benchmark 0004). A static interface whose members do not
   name `TEntity` (for example `ReadId<TColumns>` and a `Hydrate<TColumns>` returning the entity
   through a second interface or as `object`), implemented by a generated struct, lets ILC call
   them directly. Inputs for that discussion:
   - Benefit: at most about 2 ns per row for the query path's `ColumnMap` shape, the canonical
     overhead (x64 *shared* minus *exact*: 1.9 to 2.4 ns). The removal itself was measured on
     arm64 only (x64: n/a). It does not address the query path's gate residual, which sits mostly
     in the identity-map probe path (benchmark 0004). Making the persistence a struct alone
     changes nothing: the slot stays because `IEntityPersistence<__Canon, …>` still names the
     entity.
   - Cost: it breaks `IEntityPersistence` (public contract) and changes the generator and the
     tracker. To be designed together with item 7, which also changes what the mapping assembly
     generates.
   - Recorded in ADR-0006, Decision 8 (outcome of Phase 5's first item).

Items that need new AST nodes (JSON paths and predicates in item 4, a further lock clause of
item 6) break every third-party dialect, because each node adds an `ISqlDialect.Write` overload
(ADR-0006, Decision 1), as the three lock nodes and the locking select of ADR-0020 did. After 1.0
they ship only in a major release.
