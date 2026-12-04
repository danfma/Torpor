# ADR-0006: Query runtime contract (native SQL and the neutral SQL AST)

- **Status:** Proposed (2026-12-04), revised after review rounds 1 and 2 (architecture review,
  backend review, blind review) and the owner's API-naming principle. The owner approves it, including
  both tables of "Deviations from NHibernate (owner decision needed)", before Phase 2 of
  [`plans/query-apis-sql-and-ast.md`](../../plans/query-apis-sql-and-ast.md) starts.
- **Date:** 2026-12-04
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md):
  - Decision 1: the dialect's statement methods, and who may implement `ISqlDialect`;
  - Decision 2: the generated `ISqlParamBinder<T>` becomes value conversions that `AddTo`
    registers;
  - Decision 4: `Hydrate` and fixed ordinals;
  - Slice 3: "`Commit` flushes first";
  - Slice 4: the bullet on NULLs without a column context.
- **Closes** ADR-0004's "Not decided here: connection lifetime".
- **Risks addressed:** specification §7 risk 3 (interceptors per compilation), for projections.
- **Evidence:** the code at `0c45d96` (named below); NHibernate 5.7.1, observed by
  `tests/Torpor.Reference.NHibernate` (32 tests, all passing; see "Evidence"); NHibernate's source
  at tag `5.7.1`.

## Owner principle: NHibernate's API is the primary surface

The owner's rule (2026-12-04):

- Copy NHibernate's API and most of its behaviour. Someone who knows Hibernate must feel at home
  reading the code.
- Behaviour may differ where performance or correctness justify it, and EF Core ideas are welcome.
- Torpor-only additions are labelled as additions. Each gets a name a Hibernate user recognises.

Decision 6 applies it. "Deviations from NHibernate" lists every behaviour and naming difference,
each with its reason.

This refines spec §1's "no binary or API compatibility with classic NHibernate": Torpor is not
binary- or source-compatible with NHibernate, but its API is deliberately familiar.

## Context

What exists today:

- `ISqlDialect` (`src/Torpor/Sql/Dialects/ISqlDialect.cs`) has `QuoteIdentifier`, `SelectById`,
  `Insert` and `Update(EntityShape, ColumnSet, PlaceholderStyle)`.
  - `PostgreSqlDialect` builds each string with a `StringBuilder`.
  - It writes placeholders through the internal `PlaceholderWriter`, an extension on
    `PlaceholderStyle`.
  - It checks the ordinal range and rejects key ordinals in `Update`.
- The placeholder style comes from the driver, through `IParameterBinder.Placeholders`.
  `NpgsqlParameterBinder` answers `PlaceholderStyle.Positional` (`$1`).
- `EntityStatements` renders `SELECT` by key and `INSERT` when `CompiledCatalog.Compile` builds
  the factory. It caches each `UPDATE` per `ColumnSet`, up to 64 masks per entity.
- Generated `IEntityPersistence.Hydrate(DbDataReader)` reads fixed ordinals (`reader.GetGuid(0)`,
  ...) in `EntityShape` order. A non-nullable value-type column has no `IsDBNull` check
  (ADR-0002).
- `EntityTracker.Load` hydrates first and checks the identity map after. A row of a tracked
  entity therefore allocates an entity that is thrown away.
- `SessionConnection` opens one connection on first use and keeps it until the session is
  disposed. Nothing guards a second command while a reader is open.
- `SessionTransaction.Commit` always calls `ITransactionOwner.FlushBeforeCommit`.
  - A failed flush calls `MarkRollbackOnly` (`Session.FailFlush`).
  - A driver error in `Session.Get` does not mark it.
- `NpgsqlParameterBinder.NullParameter<T>` uses `default(T) is null` to mean "reference type".
  That test is also true for `Nullable<T>`.
- No query API exists beyond `Get`. There is no `FlushMode`, no interceptor, and no generated code
  outside the mapping assembly.

## Decision 1: the neutral SQL AST, and who implements a dialect (amends ADR-0004, Decision 1)

**Who builds the AST of the generated statements?**

| | A. Generator, at build time (old spec §5.1) | B. Core, from `EntityShape`, when the factory is built (chosen) | C. No AST: one dialect method per statement |
|---|---|---|---|
| Code size | one AST per entity in every user assembly | one builder in the core | none |
| `UPDATE` per mask | still built at run time | built at run time, as today | as today |
| Contract | generated code depends on the node types | nodes stay internal (see below) | every new statement adds a dialect method |
| Future query styles | needed by intercepted queries | they emit a public shape; the core builds the nodes (see below) | each style needs its own methods |

**Decision: B.** The nodes are immutable, sealed classes in `Torpor.Sql.Syntax`.

- Statements:
  - `SelectStatement`: select list, from, where, order by, limit and offset;
  - `InsertStatement`;
  - `UpdateStatement`.
- Expressions:
  - `ColumnReference`;
  - `ParameterReference`: a zero-based index, with no value;
  - `Comparison`: equality only, for now;
  - `Conjunction`: `AND`.
- Arrays are copied at construction and exposed as `ReadOnlySpan<T>`, like `EntityShape`. The
  abstract base is `SqlStatement`.

**Is `ISqlDialect` an external extension point?**

| | A. Public nodes, with double dispatch: a visitor with one method per node, so a new node breaks every dialect at compile time | B. Not an extension point (chosen) |
|---|---|---|
| Contract | every node becomes public API | nodes stay internal and can evolve |
| Third-party dialect | possible | not possible |

**Decision: B.**

- ADR-0004 placed dialects in the core, because they are database knowledge. Adapters hold only
  the driver binder. A new database is therefore a core change, and no third party needs to
  implement a dialect.
- `ISqlDialect` stays public, because `DatabaseProvider` receives it from the adapter
  (`NpgsqlProvider.Create` passes `PostgreSqlDialect.Instance`). It keeps the public
  `QuoteIdentifier`.
- It gains an `internal` abstract member: `string Render(SqlStatement statement, PlaceholderStyle
  placeholders)`. Another assembly therefore cannot implement it.
- The nodes are `internal` too. `Torpor.Tests` reaches them through the existing
  `InternalsVisibleTo`.
- `Torpor.Samples.Tests` has no `InternalsVisibleTo` and calls the public
  `PostgreSqlDialect.Instance.Update(...)` today (`OrderPersistenceTests`, `InvoicePersistenceTests`,
  `SprawlPersistenceTests`). Phase 3 rewrites those assertions to check the SQL the session sends
  (`CommandLog`), as the session scenarios already do. No new `InternalsVisibleTo` is added.
- The dialect stays stateless and BCL-only. An unknown node throws `NotSupportedException`.
- It writes each `ParameterReference` in the driver's `PlaceholderStyle`, through
  `PlaceholderWriter`. The driver declares the style (adapter); the core writes it from the enum.
- `EntityStatementSyntax` (core, `Torpor.Sql.Syntax`) builds the select-by-key, insert and
  update-by-key nodes from `EntityShape`.
  - Parameters follow the order ADR-0004 documents.
  - It rejects an empty mask, an ordinal outside the shape and a key ordinal. These checks move
    from `PostgreSqlDialect.Update`. `BindUpdate` still checks key ordinals independently.
- **Column context.** Only `EntityStatementSyntax` guarantees that every placeholder is assigned
  to or compared with a column. `Render` itself guarantees nothing about it. A future statement
  whose placeholder has no column context types its NULLs by Decision 4's rule.
- **Cache.** `EntityStatements` keeps its role, key (`ColumnSet`) and bound (64 masks per entity).
  It now builds the AST and calls `Render`. The rendered text must stay byte-identical to today's
  (Phase 3).
- **Later compiled queries** (`session.Query<T>()`, compiled HQL). Their generated code lives in
  the user's assembly and cannot name the internal nodes. It follows the entity model instead: the
  generator emits a public, immutable description of the query, as it emits `EntityShape` today,
  and the core builds the nodes from it. The plan that adds those styles designs that description.
  Public nodes or a public builder stay possible there, as a later decision, if a description
  cannot express a query.

## Decision 2: native SQL does not go through the AST

- A literal-text node would only wrap a string the dialect cannot change, so native SQL bypasses
  the AST.
- The interpolated handler (Decision 3) writes the literal text as is, plus one placeholder per
  hole, numbered from 0. It uses `PlaceholderWriter` and the binder's `Placeholders`.
- Users must not write placeholders (`$1`) in the literal text. Torpor does not parse SQL to
  detect them.

## Decision 3: the interpolated handler, parameter transport and lifecycle

`CreateSQLQuery([InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql)` is on `ISession`
(Decision 6). `SqlQueryHandler` is a public `ref struct`, attributed
`[InterpolatedStringHandler]`. Its constructor receives the session.

**Why a `ref struct`.** It holds a pooled buffer and the prepared command. A `ref struct` cannot
be copied into a closure, boxed or stored in a field, so neither can outlive the call, as with the
BCL's `DefaultInterpolatedStringHandler`. The price: a hole cannot contain `await`
(`{await GetIdAsync()}` does not compile). The user awaits into a local first. This is documented.

**Literal or parameter.**

- `AppendLiteral` is SQL text.
- Every hole is a parameter, always, whatever its type. `{name}` with a `string` is a parameter,
  never text.
- There is no `string` overload of `CreateSQLQuery`, and no `AppendFormatted` overload with a
  format or an alignment. So a plain string, a concatenated string and `{x:N2}` do not compile.

**Generic, no boxing.** There are two overloads: `AppendFormatted<T>(T value)` and
`AppendFormatted<T>(T? value) where T : struct`. Decision 4 has the `Nullable<T>` rules.

**Transport: build the command at once (chosen), instead of spec §5.2's columnar `ParamBuffer`.**

- A `ParamBuffer` needs one typed column per primitive and a generic slot per value-object type.
  It would hold every value twice and add a copy. Binding at once keeps zero boxing with no
  buffer.
- The handler's constructor calls `ISession.PrepareSQLQuery()` (Decision 6). That call:
  - checks that the session is usable, so a disposed or discarded session throws here,
    `ObjectDisposedException` or `InvalidOperationException`, before anything is created;
  - returns a `PreparedSqlQuery` that holds a `DbCommand`, the binder, the factory's value
    conversions and its **origin**, the session that prepared it.
- **`CreateSQLQuery` checks the handler** before it builds the query:
  - a handler with no prepared query (`default(SqlQueryHandler)`, or one already passed to
    `CreateSQLQuery`) throws `ArgumentException`. `CreateSQLQuery` clears the handler it consumes;
  - a handler whose origin is not `this` throws `InvalidOperationException`. A routing decorator
    that prepares on session A and creates on session B fails here, instead of running A's
    command under B's transaction.
- Each hole goes straight into `command.Parameters` through `IParameterBinder.Add<T>`. That
  allocates the same `NpgsqlParameter<T>` a write allocates.
- The text is written to a pooled character buffer. `CreateSQLQuery` turns it into the
  `CommandText` string and returns the buffer to the pool.
- **Eager work.** Building the query checks usability and binds the values. Nothing opens a
  connection, flushes or executes before a result method is called.

**Lifecycle.**

- **Single use.** A query executes once. A second result call, or a second enumeration of
  `AsyncEnumerable`, throws `InvalidOperationException`. It never touches the disposed command.
- **Usability is checked again at execution.** Every result method (`List`, `UniqueResult`,
  `ExecuteUpdate`, the first `MoveNextAsync`) first checks that the origin session is still usable
  and that no reader is open (Decision 11), before any flush, open or execution. A session disposed
  or discarded since the query was built throws `ObjectDisposedException` or
  `InvalidOperationException`, never a driver error and never SQL on a discarded session.
- **Who disposes the command (one rule).** The query disposes it, idempotently:
  - after execution;
  - on any failure before execution: the usability check, the open-reader guard, a cancelled
    token, a failed auto-flush, a failed `AddEntity` or `SetResultTransformer`.

  The session tracks no query. Session dispose disposes only the command of an open stream,
  through its reader (Decision 11). A query that is never executed is left to the GC. Its command
  was never executed, so it holds no connection and no server resource, only its parameters. This
  is documented. Whether the provider's command suppresses `Component`'s finalizer is checked for
  Npgsql in Phase 4; either way, the finalizer releases nothing for an unexecuted command.
- **A hole that throws.** When `AppendFormatted` itself fails (for example on an ambiguous
  conversion, Decision 5), it returns the pooled buffer and disposes the command before
  rethrowing. An exception thrown by the user's own hole expression skips the handler: the buffer
  and the unexecuted command go to the GC, by the rule above.
- **Decorators.** An `ISession` decorator repeats `[InterpolatedStringHandlerArgument("")]` on its
  own `CreateSQLQuery`. Without it, a call through the concrete decorator type does not compile,
  because the handler has no constructor without the session.
- **Creating the connection is split from opening it.** `SessionConnection` creates its
  `DbConnection` when the first command needs one, and opens it at the first execution. The
  rules:
  - It records "opened" separately from "created". A connection that was opened and is no longer
    `Open` is never reopened: the operation throws. This keeps "one connection from first use to
    dispose", and keeps `AutocommitOutcome`'s still-open test meaningful.
  - A failed or cancelled first open leaves it created and not opened. The next execution tries
    again on the same object.
  - Commands are enlisted in the current transaction at execution, not at creation.

**Fragments.** Safe fragment composition (spec §5.3, "InterpolatedSql-style") is deferred to a
later plan. It needs parameter renumbering across fragments and a quoted-identifier fragment, and
no scenario of this plan needs it.

## Decision 4: NULLs and `Nullable<T>` without a column context

- **The core never passes `Nullable<X>` to `IParameterBinder`.** The binder's `T` stays non-null,
  as its contract says.
  - A `Nullable<X>` hole with a concrete type takes the `where T : struct` overload. It binds `X`
    or `AddNull<X>`. That overload resolution prefers it for `int?` is *likely*; Phase 4 verifies
    it.
  - A generic caller with an unconstrained `T` (for example `Find<T>(…) => …{v}…` called with
    `T = int?`) reaches `AppendFormatted<T>(T value)`. There, `default(T) is null &&
    typeof(T).IsValueType` (constant per instantiation) identifies a `Nullable<X>`. Native AOT
    cannot turn an arbitrary `Nullable<X>` into `X` without reflection, so it binds through a
    nullable entry of Decision 5's registry, found by `ValueSlot<T>`.
- **The core's nullable set.** The core registers, in every factory, one nullable entry (bind and
  read) for each of these 15 types, and no other:
  `bool?`, `byte?`, `short?`, `int?`, `long?`, `float?`, `double?`, `decimal?`, `char?`, `Guid?`,
  `DateTime?` (the value types of ADR-0004's typed set), and `DateTimeOffset?`, `DateOnly?`,
  `TimeOnly?`, `TimeSpan?`.
  - The core owns this list (`Torpor.Conversion`). It does not depend on any adapter's table.
  - A value object's nullable entry comes from `AddNullableConversion` (Decision 5).
  - **Outside the set** (`uint?`, `ushort?`, an enum's `Nullable<E>`, a provider struct): an
    unconstrained-`T` hole and a nullable scalar read (`UniqueResult<uint?>`, `List<uint?>`)
    throw `NotSupportedException` before any I/O, naming the type. The message gives the remedy:
    a concrete `X?` hole (the `struct` overload), or `X` read from a non-null column.
- **A NULL binds with `IParameterBinder.AddNull<TProvider>()`.** `int?` binds `AddNull<int>`, and
  `OrderId?` binds `AddNull<Guid>` through Decision 5.
- **The binder types the NULL when it can.** This is the adapter's own knowledge; the core only
  calls `AddNull<X>`. For Npgsql:
  - a reference type binds `NpgsqlParameter<T>` without a value, which Npgsql types from `T`
    (`string` → `text`, `byte[]` → `bytea`; verified in ADR-0004 Slice 4);
  - a value type in the adapter's internal NULL table binds its `NpgsqlDbType`.
  - So `{(int?)null} IS NULL` is expected to work. A Phase 4 scenario verifies it.
- **What stays untyped:** `DateTime` (its PostgreSQL type depends on `Kind`) and value types
  outside the table. Without a column context, PostgreSQL fails with `42P18`. The user writes a
  cast in the text (`{at}::timestamptz`); this is documented. Torpor does not guess a type.
- ADR-0004's "query APIs must type it explicitly" therefore becomes: "the binder types every NULL
  it can; the rest needs an SQL cast".
- **Bug, fixed in Phase 2.** `NpgsqlParameterBinder.NullParameter<T>` tests `default(T) is null`,
  which is also true for `Nullable<X>`. It must test `!typeof(T).IsValueType`, and both `Add<T>`
  and `AddNull<T>` must reject a `Nullable<X>` with `ArgumentException`.

## Decision 5: value conversions across projects (amends ADR-0004, Decision 2)

A query in an application project cannot name the internal converters of the mapping assembly
(ADR-0003).

| | A. Interceptor in the calling compilation | B. Runtime registry keyed by a static slot (chosen) |
|---|---|---|
| Reach | lowered `AppendFormatted` calls have no syntax location, so only `CreateSQLQuery(...)` is interceptable, and the handler has already run by then | any project |
| Converter access | needs the internal converter of another assembly | the mapping assembly registers its own converters |
| Cost | none | one array read per hole; one virtual call per value-object hole |

**Decision: B.** The generated `ISqlParamBinder<T>` of ADR-0004 becomes these registrations.

New public methods on `MappingCatalog`, called by the generated `TorporMappings.AddTo`:

```csharp
void AddConversion<TDomain, TProvider, TConverter>()
    where TDomain : notnull where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>;           // slot of TDomain
void AddNullableConversion<TDomain, TProvider, TConverter>()
    where TDomain : struct where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>;           // slot of TDomain?
void AddComponent<TComponent>() where TComponent : struct;           // marks TComponent and TComponent?
```

- **Ownership (no namespace cycle).** `ValueConversions` (`Torpor.Conversion`) owns everything:
  `ValueSlot<T>`, the entry types, the entry array and the core's nullable set (Decision 4).
  - `MappingCatalog` (`Torpor.Sessions`) forwards each registration to a builder in
    `Torpor.Conversion`.
  - `CompiledCatalog` only holds the built `ValueConversions` instance.
  - The dependency is one way, `Torpor.Sessions` → `Torpor.Conversion`; `Torpor.Conversion`
    references no session type.
- **Slots.** One entry per `ValueSlot<T>.Index`, in an array like `EntitySlot`. There is no
  reflection and no hashing.
  - The internal part of an entry binds a value or its NULL, and reads a column.
  - The public `ValueConversions.Read<T>` reads a column for generated projection code
    (Decision 7).
- **What is registered.** The generator keys each registration by the converter's `TDomain`, not
  by the field's type, and emits one `AddConversion` per distinct (`TDomain`, converter) pair,
  plus `AddNullableConversion` when `TDomain` is a struct.
  - A lifted field (`Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, OrderId,
    Guid>()`) registers `OrderId` and `OrderId?`, the same calls as an `OrderId` field.
  - It emits `AddComponent` once per component type.
- **What is not registered.** A converter whose `TDomain` is a provider type is never registered.
  The provider types are exactly: `bool`, `byte`, `short`, `int`, `long`, `float`, `double`,
  `decimal`, `char`, `string`, `Guid`, `DateTime` (ADR-0004's typed set), `byte[]`,
  `DateTimeOffset`, `DateOnly`, `TimeOnly` and `TimeSpan`.
  - Otherwise one mapping's `DateTimeOffset → long` converter would silently apply to every
    `DateTimeOffset` parameter, scalar and DTO member of the factory. Such a converter applies to
    its mapped column only.
  - The generator (netstandard2.0) cannot reference the core, so it keeps a copy of this list. A
    generator test asserts that the copy equals the core's.
- **Idempotent.** Registering the same (`T`, converter) pair again is a no-op, whether from two
  mappings or from two mapping assemblies. The same holds for `AddComponent<T>` twice.
- **Ambiguous.** Two different registrations for the same `T` mark its slots (`T` and `T?`) as
  ambiguous:
  - two different converters;
  - a converter and `AddComponent` (one mapping converts `T`, another maps it as a component).

  The mappings stay valid. Using `T` or `T?` as a parameter, a scalar or a projection member then
  throws `InvalidOperationException`, naming both registrations.
- **Components.** `AddComponent<Money>()` marks `Money` and `Money?`. Either one used as a
  parameter, a scalar or a projection member throws `InvalidOperationException`: "a multi-column
  value object; use its members". The message names no columns, because they differ per owner
  (`total_amount`, `unit_price_amount`). Expanding a component is deferred.
- **Lookup.** Every hole pays the slot read.
  - A hit converts to the provider value and binds it.
  - A miss binds `T` as is, and a type the driver cannot write fails at execution.
- **Reads** go through the same entry, with the typed getter of ADR-0004 Decision 2 where one
  exists.

## Decision 6: API shape (NHibernate's names first)

NHibernate's `ISession.CreateSQLQuery`, `ISQLQuery`, `AddEntity`, `List`, `UniqueResult`,
`ExecuteUpdate` and `SetResultTransformer(Transformers.AliasToBean<T>())` are the surface.
Everything below is in `Torpor.Sessions.Queries` (Decision 12), except `ISession` and `FlushMode`
in `Torpor.Sessions`.

```csharp
public interface ISession
{
    FlushMode FlushMode { get; set; }                                   // Auto by default
    ISQLQuery CreateSQLQuery([InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql);

    [EditorBrowsable(EditorBrowsableState.Never)]
    PreparedSqlQuery PrepareSQLQuery();                                 // the seam the handler calls
}

public interface ISQLQuery
{
    ISQLQuery<TEntity> AddEntity<TEntity>() where TEntity : class;      // tracked entities
    ISQLQuery<TResult> SetResultTransformer<TResult>(ResultTransformer<TResult> transformer)
        where TResult : class;                                          // Transformers.AliasToBean<T>()
    T? UniqueResult<T>();          ValueTask<T?> UniqueResultAsync<T>(CancellationToken cancellationToken = default);
    IList<T?> List<T>();           ValueTask<IList<T?>> ListAsync<T>(CancellationToken cancellationToken = default);
    int ExecuteUpdate();           ValueTask<int> ExecuteUpdateAsync(CancellationToken cancellationToken = default);
}

public interface ISQLQuery<TResult> where TResult : class
{
    IList<TResult> List();         ValueTask<IList<TResult>> ListAsync(CancellationToken cancellationToken = default);
    TResult? UniqueResult();       ValueTask<TResult?> UniqueResultAsync(CancellationToken cancellationToken = default);
    IAsyncEnumerable<TResult> AsyncEnumerable(CancellationToken cancellationToken = default); // Torpor addition
}

public static class Transformers
{
    public static ResultTransformer<TResult> AliasToBean<TResult>() where TResult : class; // intercepted, Decision 7
}

public sealed class NonUniqueResultException : InvalidOperationException;  // NHibernate's name
```

- **Untyped `ISQLQuery`** reads column 0, like NHibernate's scalar `UniqueResult<long>()` and
  `List<string>()`.
  - **A mapped entity type is rejected.** `List<Order>()` or `UniqueResult<Order>()` on a type the
    factory maps throws `InvalidOperationException` before any I/O: "Order is a mapped entity; use
    AddEntity<Order>()". The check is one array read on a static slot of `T` with no constraint,
    which the compiled catalog marks for each mapped entity. `EntitySlot<T>` cannot serve: it
    requires `T : class`, so an unconstrained `T` cannot name it.
    Without it, column 0 would be read as an `Order` through `GetFieldValue<Order>` and fail with
    a driver error.
  - `UniqueResult<T>()` has its own materializer. It reads at most two rows.
    - 2+ rows throw `NonUniqueResultException`. Torpor keeps NHibernate's name, but derives it
      from `InvalidOperationException`: NHibernate's derives from `HibernateException`, and Torpor
      has no such root. Two equal scalars also throw: NHibernate compares the boxed values by
      reference, so it throws too (observed: `TwoEqualScalarRowsThrow`).
    - 0 rows and SQL NULL are treated alike.
    - A non-nullable value type (`UniqueResult<int>`, `UniqueResult<OrderId>`) throws, naming
      `T` (D5).
    - `UniqueResult<int?>` returns `null`.
    - A reference type returns `null`. `T?` on an unconstrained `T` makes the compiler see
      `UniqueResult<string>` as `string?`. The runtime cannot see reference nullability, so the
      annotation is honest instead of a guess.
  - `List<T>()` returns `IList<T?>`, for the reason `UniqueResult<T>()` returns `T?`:
    `List<string>()` is `IList<string?>` to the compiler, and the runtime cannot check reference
    nullability. For a value type `T?` is `T` itself, so `List<int>()` is `IList<int>`. SQL NULL
    in a non-nullable value type throws, naming `T` and the row.
  - A nullable struct reads through the core's nullable set or a value object's nullable entry
    (Decision 4): `IsDBNull`, then the typed getter of `X`. Any other `Nullable<X>` throws
    `NotSupportedException` before any I/O. `UniqueResult<DateTimeOffset?>` is verified under
    Native AOT in Phase 4.
- **`AddEntity` and `SetResultTransformer` are called once, before execution.** Each returns an
  `ISQLQuery<T>` that takes over the prepared command. The untyped query is then consumed: any
  later call on it (a second `AddEntity`, `SetResultTransformer`, a result method) throws
  `InvalidOperationException`. A call after execution throws too (single use, Decision 3).
  `AddEntity<T>()` of an unmapped `T` throws `InvalidOperationException` at once and disposes the
  command.
- **`AliasToBean<T>()` of a mapped entity type is allowed** (NHibernate parity): it returns plain,
  untracked instances filled like any DTO, outside the identity map. Unlike `List<Order>()`, whose
  column-0 read could only fail with a cast error, this has a defined result. Documented.
- **Typed `ISQLQuery<TResult>`.**
  - `UniqueResult()`: 0 rows return `null`. 2+ rows throw `NonUniqueResultException`, unless
    every row gave the same instance, which it then returns. It reads until a different instance
    or the end. That is NHibernate's
    `UniqueElement`, a reference comparison (observed: `TwoRowsOfTheSameEntityGiveThatEntity`).
    In practice it applies to entity rows, which the identity map makes one instance; every DTO
    row is a new instance.
  - `List()` returns a `List<TResult>` typed as `IList<TResult>`, as NHibernate does.
  - `TResult : class`: a struct result cannot express "no row" in `UniqueResult()`, and a
    `record struct` has two public constructors. So struct DTOs are rejected (Decision 7).
- **`AsyncEnumerable`** (Torpor addition: NHibernate's `Enumerable<T>()` throws
  `NotSupportedException` for SQL queries).
  - It is an async iterator whose token parameter has `[EnumeratorCancellation]`, so
    `.WithCancellation(ct)` and the argument are combined.
  - It is lazy: the flush, the connection open and the execution happen on the first
    `MoveNextAsync`.
- **`ExecuteUpdate`** returns the driver's rows affected, as NHibernate's does.
- **No LINQ-style `Single` or `FirstOrDefault`.** `UniqueResult` is NHibernate's
  single-or-default. A first row of many is the user's `LIMIT 1`: native SQL is the user's.
- **`ISession` is wrappable, not fakeable, for native SQL.**
  - `PrepareSQLQuery` is a public, `[EditorBrowsable(Never)]` seam. A decorator (logging,
    tracing, tenancy) forwards it and `CreateSQLQuery` to the inner session, so the handler binds
    into the real session's command.
  - The decorator must send both calls to the same inner session: `CreateSQLQuery` rejects a
    prepared query from another session (Decision 3).
  - `PreparedSqlQuery`, `ResultTransformer<T>` and the query classes have internal constructors.
    A fake `ISession` that wraps no real one cannot build a query: its `PrepareSQLQuery` throws
    `NotSupportedException`.
  - A query needs the session's connection, transaction and catalog, so tests use a real session
    over the fake ADO.NET classes, as `Torpor.Tests` does. This is documented on `ISession`.
- **Deferred:** a sync stream, a per-query flush mode (`SetFlushMode`) and declared query spaces
  (`AddSynchronizedQuerySpace`).

## Decision 7: projections (`SetResultTransformer(Transformers.AliasToBean<T>())`)

NHibernate's `AliasToBean<T>` fills a DTO by reflection, which Native AOT cannot do. Torpor keeps
the call shape and generates the reader.

| | A. Interceptor on `Transformers.AliasToBean<T>()` (chosen) | B. Attribute on the DTO | C. Registration in the infrastructure | D. `[ModuleInitializer]` per compilation, filling a `ProjectionSlot<T>` registry |
|---|---|---|---|---|
| Dependency direction (spec §2, §6) | DTO references nothing | DTO assembly references `Torpor`: rejected for shared contracts | DTO references nothing | DTO references nothing |
| What the generator sees (ADR-0003 finding 2) | public members | the same | the same | the same |
| Which reader a call uses | the one generated in the caller's compilation | the DTO's | the infrastructure's | the first one registered in the process |
| Open generic call sites and method groups | not rewritable: a diagnostic | fine | fine | only if another loaded module registered `T` |
| User code | NHibernate's own call | an attribute | one line per DTO | NHibernate's own call |

**Decision: A.**

- **D is rejected.** It is global mutable state: every compilation that uses `T` registers a
  reader, and the first module loaded wins.
  - Two assemblies compiled against different versions of a DTO register different readers. Which
    one runs then depends on load order, not on the call site.
  - Under JIT, an open generic call site works only if a module that registered `T` happens to be
    loaded already. That is the same gap as A, made nondeterministic.
  - Every module registers all its DTOs at load, used or not.
  - A covers fewer call sites, but each covered one is deterministic, and the uncovered ones are
    build diagnostics.
- B and C were rejected in round 1: B breaks the dependency direction, and C adds one line per DTO
  and drops NHibernate's call.

The generator runs in every project that uses the API (ADR-0003), provided the package flow of
`Torpor.Npgsql` lets it (see "Packaging" below). For each `Transformers.AliasToBean<T>()` with a
concrete `T`, it emits a projection and an interceptor. This also sets up the interceptor
mechanism that intercepted queries (spec §5.3, style 1) need.

**The public port the generated code implements**, following `IEntityPersistence`:

```csharp
public interface IProjection<TResult> where TResult : class      // Torpor.Sessions.Queries
{
    static abstract ProjectionShape Shape { get; }                // the accepted names per member
    static abstract TResult Read(DbDataReader reader, ColumnMap columns, ValueConversions conversions);
}

public abstract class ResultTransformer<TResult> where TResult : class   // internal constructor
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ResultTransformer<TResult> Generated<TProjection>()     // what the interceptor returns
        where TProjection : IProjection<TResult>;
}
```

- `ProjectionShape` (`Torpor.Sql`) lists each member's accepted names and whether it is needed
  (see "Missing members"). It is immutable, like `EntityShape`.
- `ColumnMap` (`Torpor.Sql`) has an internal constructor. Only Torpor creates one.
  `default(ColumnMap)` is invalid: Torpor never passes it, and generated code never creates one.
- `ValueConversions` (`Torpor.Conversion`) is per factory. Its public `Read<T>(DbDataReader,
  int ordinal)` reads a single-column value object through Decision 5's registry.
- `Generated<TProjection>()` wraps the internal adapter
  `ProjectionRowReader<TResult, TProjection> : RowReader<TResult>`.
- **Binary contract.** `IProjection<T>`, `ProjectionShape`, `ColumnMap`, `ValueConversions`,
  `ResultTransformer<T>.Generated<TProjection>()` and the signature of
  `Transformers.AliasToBean<T>()` (which the interceptor reproduces) are called by generated code
  compiled into user assemblies. This ADR is the source of the rule, and it applies equally to
  `IEntityPersistence`, `IColumnMap` and `OrderedColumns`:
  - the generator ships in the `Torpor` package (ADR-0003), so a project's generated code matches
    the Torpor version it compiled against;
  - before 1.0, any release may break these types; the break is recorded as `refactor!:` or
    `feat!:`, and user assemblies are rebuilt;
  - from 1.0, a minor release changes them only additively, and a break needs a major release.

**The generated code.**

- **One projection per `T` per compilation.** The generator emits one projection type for each
  distinct `T` in a compilation, and one interceptor method per `T` that carries one
  `[InterceptsLocation]` per call site.
- **`file`-scoped.** The projection types and the class holding the interceptors are `file`
  types, in namespace `Torpor.Generated`. A test project that sees the application's internals
  (`InternalsVisibleTo`) therefore gets no `CS0433` conflict, the problem `MappingRegistryEmitter`
  avoids for the mapping registry by using the assembly name as namespace.
- The interceptor has the signature of the constructed call and returns
  `ResultTransformer<OrderSummary>.Generated<OrderSummaryProjection>()`. That a non-generic
  interceptor may intercept a generic call is *likely*; Phase 6 verifies it.

**Enabling interceptors.**

- The `Torpor` package ships `build/Torpor.targets` and `buildTransitive/Torpor.targets` with
  `<InterceptorsNamespaces>$(InterceptorsNamespaces);Torpor.Generated</InterceptorsNamespaces>`.
- They are `.targets`, not `.props`, so they are imported after the project body. A project that
  sets the property without appending cannot erase Torpor's namespace.
- SDK 11.0.100's `Microsoft.CSharp.Core.targets` passes the property to the compiler.
  `CSharpExtensions.GetInterceptableLocation` exists in the pinned Roslyn 4.14.0 without an
  experimental flag. Both were checked.
- Projects in this repository that reference the generator as an analyzer set the property
  themselves.

**Packaging: the generator and the targets must reach a `Torpor.Npgsql`-only consumer.**

- Today `Torpor.Npgsql.csproj` references `Torpor` with a plain `ProjectReference`. NuGet's
  default `PrivateAssets` (`contentfiles;analyzers;build`) packs it as `<dependency id="Torpor"
  exclude="Build,Analyzers" />`.
- So a project that references only `Torpor.Npgsql`, as `samples/Ordering/Ordering.App` does,
  gets `Torpor.dll` but neither the generator nor `buildTransitive/Torpor.targets`.
  `AliasToBean<T>()` would compile with no diagnostic and throw at run time. The mapping
  generator has the same gap today; it is pre-existing.
- **Decision:** `Torpor.Npgsql` lets them flow. Its reference to `Torpor` gets
  `PrivateAssets="none"`.
  - Checked on 2026-12-04 by packing a probe project: the default gives `exclude="Build,Analyzers"`,
    and `PrivateAssets="none"` gives `include="All"`.
  - Every later adapter does the same.
- **Rejected: users reference `Torpor` directly.** A provider package that needs a second
  reference to work is a trap, and the failure is silent.
- Phase 2 makes the change and checks the packed nuspec. Phase 6's packed-package test uses a
  consumer that references only `Torpor.Npgsql`.

**Call sites the generator cannot rewrite.**

- **Open generic** (`AliasToBean<T>()` with `T` a type parameter): a diagnostic. The body of the
  un-intercepted `AliasToBean<T>` throws `NotSupportedException`, naming `T`. The diagnostic and
  the exception name the escape hatches:
  - call `Transformers.AliasToBean<OrderSummary>()` in a caller where `T` is concrete, and pass
    the `ResultTransformer<T>` down to the generic code;
  - or implement `IProjection<T>` by hand and pass `ResultTransformer<T>.Generated<MyProjection>()`.
- **Any reference that is not an invocation** (a method group, as in
  `Func<ResultTransformer<OrderSummary>> f = Transformers.AliasToBean<OrderSummary>;`): a
  diagnostic, with the same escape hatches. `nameof(Transformers.AliasToBean)` is allowed.

**Supported DTOs.**

- **A non-abstract class or record class**, accessible from a `file` type in the calling
  compilation, with at least one public constructor, read through public members only. Each of
  these is a diagnostic:
  - an inaccessible type: a `private` or `protected` nested type, or a `file` type of another
    file;
  - an abstract class;
  - a class with no public constructor (a domain entity with a private one, such as `Order`);
  - a type that passes `where TResult : class` but is not a class: an interface, a delegate, an
    array, `string`, `object`.

  A struct needs no diagnostic: `where TResult : class` already rejects it (`CS0452`).
- **The constructor.** Exactly one public constructor is used: the only one, or a record's
  primary constructor. A record's copy constructor is ignored. More than one candidate is a
  diagnostic.
- **Constructor parameters and properties.** A parameter matches the property whose name equals
  its own under `StringComparison.OrdinalIgnoreCase` (`placedAt` ↔ `PlacedAt`).
  - A parameter accepts the column names of the property it matches, or, without one, the names
    derived from its own name.
  - A property matched by a parameter is not set again.
  - Public `set` or `init` properties not matched by a parameter are filled from columns.
- **Missing members** (no column for them):
  - a non-optional constructor parameter, or a `required` property, throws before the first row,
    naming it and the returned columns;
  - an optional parameter receives its declared default;
  - any other settable property is left as constructed, as in NHibernate.
- **Member types.**
  - The typed set and the other provider types of ADR-0004 are read directly.
  - Any other type is read through `ValueConversions.Read<T>`: a registered value object
    converts; an unregistered type goes to `GetFieldValue<T>`.
  - A component throws at the first row (Decision 5).
  - A build-time diagnostic for components is impossible across projects. The calling project
    cannot tell a component from a converted value object, because mapping constructors are not
    in metadata (ADR-0003 finding 4).
- **Nullability.** It follows NRT.
  - Unlike entity hydration, a DTO checks `IsDBNull` for every non-nullable member, and throws a
    clear error naming the member and the column. Arbitrary SQL (outer joins) returns NULLs that
    an entity's schema contract excludes. NHibernate writes the type's default instead (D6).
  - An oblivious member is a diagnostic, like TORP0020.
- **Duplicate accepted names.** Two members that accept the same name (`UserId` and `UserID`
  both accept `user_id`) are a diagnostic.
- The new TORP ids are defined in Phase 6 and recorded here.

## Decision 8: hydration and column matching (amends ADR-0004, Decision 4)

**Hydration contract.**

```csharp
// IEntityPersistence<TEntity, TId, TSnapshot>
static abstract TId ReadId<TColumns>(DbDataReader reader, TColumns columns)
    where TColumns : struct, IColumnMap;
static abstract TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, TId id)
    where TColumns : struct, IColumnMap;   // replaces Hydrate(DbDataReader)
```

- `IColumnMap` (`Torpor.Sql`) maps a shape ordinal to a reader ordinal. It has two structs:
  - `OrderedColumns`: `columns[i]` is `i`, so after specialization get-by-id reads the same
    constant ordinals as today;
  - `ColumnMap`: backed by an `int[]`.
- Native AOT and RyuJIT specialize a generic method per struct `TColumns`. That leaves no runtime
  cost to measure and avoids a second break later. The cost is a second instantiation of the
  hydrate code per entity.
- **The key is read once.** `Hydrate` receives the identifier and never reads or converts the key
  column again.
  - On `Get(requestedId)`, the map was already missed for `requestedId`. It calls `ReadId`, the
    row's own key.
    - When the row's key equals `requestedId` (`TId : IEquatable<TId>`, so one `Equals` call), the
      first probe already covered it, and it calls `Hydrate` with no second probe. That is the
      common case.
    - When they differ, it probes `TryFind(rowId)` before hydrating. Under a non-binary collation,
      `Get("ABC")` misses, the database returns the row whose key is `"abc"`, and `"abc"` may
      already be tracked. A hit returns the tracked instance; a miss calls `Hydrate`. Today's
      `EntityTracker.Load` probes after reading the row for the same reason; skipping it would
      make `AddLoaded` throw "already tracked".
  - In a query, it calls `ReadId`, then `TryFind`.
    - A hit returns the tracked instance and hydrates nothing, so its state is not overwritten
      (that state is observed in NHibernate).
    - A miss calls `Hydrate`.
- This also removes the entity that `Load` allocates and throws away today.

**Matching rules.**

- Names match with `StringComparison.OrdinalIgnoreCase`, because PostgreSQL folds unquoted names
  to lower case. The comparison is ordinal, so no culture (Turkish `I`) changes `Id` ↔ `id`.
  - An entity accepts its mapped column names (`EntityShape`).
  - A DTO member accepts its snake_case name (ADR-0002's convention: `PlacedAt` → `placed_at`)
    or its member name. NHibernate accepts only the member name, case-sensitive first, then
    ignoring case (D6).
- Each needed item takes the result column that matches one of its names.
  - None: missing.
  - More than one (`placed_at` and `PlacedAt`, or a join's two `id` columns): ambiguous. It
    throws, naming the columns. The user aliases.
- **Missing or extra.**
  - A missing needed column throws before the first row, naming the missing and the returned
    columns.
  - An entity needs every mapped column, because a partial entity would break dirty checking.
  - A DTO needs its non-optional constructor parameters and `required` properties (Decision 7).
  - **Extra columns:** an entity ignores them. A DTO throws before the first row, naming the
    column, as NHibernate's `AliasToBean` does (`PropertyNotFoundException`, observed:
    `AnExtraColumnThrows`). A misspelt alias then fails loudly instead of leaving a member unset.
- **Duplicate entity rows** (from a join) give the same instance twice in a list, as NHibernate
  does without `DistinctRootEntity`.

**Column-map cache.**

- **Where it lives.**
  - Entities: one cache per `CompiledEntity`.
  - Projections: one cache per projection type, `ProjectionCacheSlot<TProjection>.Index`, a static
    slot like `EntitySlot`. It indexes an array the compiled catalog grows lazily, copying it under
    a lock. A lookup is an array read; there is no `Type` dictionary.
  - The key is `TProjection`, not `TResult`: two compilations generate two projections for one DTO,
    and their member order may differ (source order in one, metadata order in the other). Each
    keeps its own maps.
- **Key.** `CommandText`. Holes are always parameters, so a call site always produces the same
  text, and shapes grow with call sites, not with values.
- **Bound.** 64 entries per cache, like the `UPDATE` cache. Past it, a map is resolved per
  execution and not cached. The bound guards conditional or future composed text.
- **Validation.** An entry stores the full header: every name, `FieldCount` long. Each execution
  compares it with the reader, O(columns), with no allocation. On a mismatch (for example
  `SELECT *` after a migration) the map is resolved again and replaces the entry. So a schema
  change is resolved once, not on every execution.

## Decision 9: `FlushMode`

`FlushMode` (`Torpor.Sessions`) has three values: `Auto` (the default), `Commit` and `Manual`.

- It is a settable property of `ISession`, so it can change mid-session, as in NHibernate
  (observed).
- The setter validates `Enum.IsDefined` (`ArgumentOutOfRangeException`).
- The getter and setter throw on a disposed or discarded session, like every member.
- Setting it is allowed while a reader is open, because it does no I/O.

| Mode | Before a native query or command | At `ISessionTransaction.Commit` |
|---|---|---|
| `Auto` | flushes everything, inside or outside a transaction | flushes |
| `Commit` | does not flush | flushes |
| `Manual` | does not flush | does not flush; the changes stay pending |

- **No query spaces.** Torpor does not parse native SQL, so under `Auto` every native statement
  sees every pending change. A clean flush costs one scan and 0 B (ADR-0004). This is D1 and D2.
- **`Commit` flushes first unless the mode is `Manual`.** This amends ADR-0004 Slice 3, for
  NHibernate parity (`SessionImpl.FlushBeforeTransactionCompletion`). Under `Manual` the changes
  stay pending after the commit, and a later flush writes them. NHibernate does the same
  (observed: `ManualKeepsTheChangesPendingAfterACommitForALaterFlush`).
- **`FlushMode.Always` is rejected.** NHibernate's `Always` differs from `Auto` only by ignoring
  query spaces. Torpor's `Auto` already ignores them, so it would be a second name for the same
  thing (D3). It returns if declared query spaces are added.
- **The flush runs when a result method executes**, never when `CreateSQLQuery` builds the
  command.

**Who decides the execution.** The selection follows `WriteExecutionFactory`. `FlushPolicy` is a
singleton per mode, chosen by the setter. It has two strategy members:

- `QueryExecution ExecutionFor(StatementKind kind, bool inTransaction)` picks a stateless
  `QueryExecution` singleton (table below);
- `BeforeCommit(...)` and `BeforeCommitAsync(...)` run before a commit: `Auto` and `Commit` flush
  the session, `Manual` does nothing.

| Mode | `Query` | `Command`, user transaction | `Command`, no transaction |
|---|---|---|---|
| `Auto` | `FlushThenExecute` | `FlushThenExecute` | `FlushWithCommand` |
| `Commit`, `Manual` | `ExecuteOnly` | `ExecuteOnly` | `ExecuteOnly` |

- **`FlushWithCommand`.**
  - With no pending write, the command runs alone in autocommit: one round trip.
  - With pending writes:
    1. It starts the `ImplicitTransaction` (`EnsureStarted`).
    2. It flushes with the execution `WriteExecutionFactory.For(several, inTransaction: true)`
       picks, so even one write joins the transaction instead of autocommitting.
    3. It runs the command in that transaction.
    4. It commits.
  - On failure, `ImplicitTransaction`'s rules apply. It rolls back and the writes return to
    pending. A failed rollback or commit discards the session. So a failed call leaves no trace.
  - Sending the writes and the command as one atomic `DbBatch` would save two round trips. It is
    deferred to a benchmark.
- **`FlushThenExecute`** flushes as `Flush()` does, then executes.
  - Outside a transaction, a query is not wrapped, because that would hold a transaction open
    across a stream. A query that fails after the flush leaves the flushed writes committed.
  - **Caveat:** `INSERT … RETURNING` read through `UniqueResult` or `List` is a query, so outside
    a transaction it is not atomic with its auto-flush. When that matters, use an explicit
    transaction. This is documented.
- **At commit, `SessionTransaction`'s flush call is unchanged.** It still calls
  `ITransactionOwner.FlushBeforeCommit[Async]`. (Decision 11 does change the class: it receives
  the `OpenReaderGuard`.) `Session` implements that by delegating to
  `FlushPolicy.BeforeCommit[Async]`. `ITransactionOwner` keeps its three members.
- `QueryCommand`, `Session` and `SessionTransaction` never branch on the mode.
- **`IFailureClassifier` is not involved.** A native command outside any transaction changes no
  tracked state, so whether it applied does not affect the session. Its failure propagates and
  the session stays usable. Inside the implicit transaction, the rollback decides.
- **The identity map stays stale after a native command**, as in NHibernate (observed). This is
  documented.

## Decision 10: a native statement that fails inside the user's transaction

- **The boundary.** Exactly the exceptions that escape the driver's I/O calls (`ExecuteReader*`,
  `ExecuteNonQuery*`, `Read*`, and the reader's `Close`, `Dispose` and `DisposeAsync`) after
  Torpor's pre-I/O checks, whatever their type,
  make the user's transaction **rollback-only**, like a failed flush (ADR-0004). `Commit` then
  throws `InvalidOperationException`.
  - **Included:** `DbException`, `IOException`, `TimeoutException`, and an
    `OperationCanceledException` raised during those calls. Npgsql wraps a server cancellation
    (`57014`) in it, and that cancellation aborts the PostgreSQL transaction.
  - **Excluded:**
    - the token check before any I/O;
    - Torpor's own errors: a missing or ambiguous column, a cardinality error, a NULL in a
      non-nullable value, a usage error;
    - converter exceptions;
    - `DbDataReader.Get*` failures such as `InvalidCastException`, which are client-side.
    None of these touches the database transaction.
- **The reader's dispose is included** because Npgsql consumes the rest of the result there, and
  can surface a server error from a later statement of multi-statement SQL. `NextResult*` is not
  listed: no API of this ADR reads a second result.
- **A failure while streaming.** `MoveNextAsync` releases the reader before rethrowing, so the
  user can call `Rollback` (Decision 11).
- **Why.** PostgreSQL has already aborted the transaction: later statements fail with `25P02`.
  NHibernate then lets `Commit` succeed, reports `WasCommitted`, and commits nothing (observed).
  Torpor refuses to report a rollback as a commit (D4).
- **`Session.Get` has the same gap today.** A driver error in `Get` or `GetAsync` inside the
  user's transaction does not mark it. D4 covers it. Phase 2 fixes it, with the same boundary,
  and generalizes the message "rollback-only because a flush inside it failed"
  (`SessionTransaction`).
- Savepoints, to continue after an error, are deferred.

## Decision 11: streaming and connection lifetime (closes ADR-0004's open item)

- The session keeps one connection from first use to dispose (Decision 3's split rules). A stream
  holds its reader on that connection while it is enumerated. Entities hydrated by a stream join
  the identity map as they are read.
- **The guard is its own collaborator.** `OpenReaderGuard` (internal, `Torpor.Sessions`) records
  the open reader. `SessionConnection` owns it, and `Session` and `SessionTransaction` receive it
  at construction. `ITransactionOwner` keeps only flush and completion (its three members today).
  - `Enter(reader)` and `Exit()`: `QueryCommand` records and releases the reader.
  - `ThrowIfReading()`: the check below.
  - `Close()` and `CloseAsync()`: the forced close of "Dispose always works".
- **What throws while a reader is open.** `InvalidOperationException` ("a query result is still
  being read; finish or dispose it"):
  - a `Get` miss;
  - every `Flush`, even a clean one, so the rule has no exceptions;
  - another query's execution;
  - `BeginTransaction`;
  - `ISessionTransaction.Commit` and `Rollback`. `SessionTransaction` calls
    `OpenReaderGuard.ThrowIfReading()` before touching the driver transaction.

  Npgsql has no MARS, so the driver would fail anyway, with a less clear error.
- **Allowed while reading:** identity-map hits, `Add` and `FlushMode`. They need no connection.
- **Dispose always works.** Disposing the session, or a transaction that has not completed, first
  closes the open reader, best-effort.
  - The sync path calls `OpenReaderGuard.Close()`.
  - The async path calls `CloseAsync()`, which uses `DbDataReader.DisposeAsync`, so there is no
    sync-over-async (ADR-0004 Decision 6).
  - A transaction that already committed or rolled back closes nothing on dispose. A stream
    started after its completion belongs to no transaction of it, so its dispose must not close
    that stream.
  - Then it proceeds as today.
- **After a forced close.** The stream records that its owner closed it. Its next `MoveNextAsync`
  throws `ObjectDisposedException` itself, instead of relying on the driver's error (Npgsql
  throws `InvalidOperationException` on a closed reader). The command's dispose is idempotent.

## Decision 12: where query execution lives

Namespace `Torpor.Sessions.Queries`, folder `src/Torpor/Sessions/Queries`. The public query API
(`ISQLQuery`, `ISQLQuery<T>`, `SqlQueryHandler`, `PreparedSqlQuery`, `ResultTransformer<T>`,
`Transformers`, `IProjection<T>`, `NonUniqueResultException`) and its internal types share it,
because a namespace has no visibility. `ISession`, `FlushMode` and the internal `OpenReaderGuard`
stay in `Torpor.Sessions`. `ValueConversions`, `ValueSlot<T>` and the entries are in
`Torpor.Conversion` (Decision 5); `IColumnMap`, `ColumnMap`, `OrderedColumns` and
`ProjectionShape` are in `Torpor.Sql`. `FlushPolicy`, `StatementKind`, `QueryExecution` and its
strategies (`ExecuteOnly`, `FlushThenExecute`, `FlushWithCommand`) are in `Torpor.Sessions.Flushing`:
`FlushPolicy` also serves the commit path, so `Session`'s commit does not depend on the query
namespace.

The execution is built from three composed axes, so they do not multiply into one class per
combination. The internals are:

1. **Row source.** `QueryCommand` executes the prepared command on the session connection, sync
   or async. It applies the `QueryExecution` that `FlushPolicy` picked, enlists the transaction,
   applies Decision 10's boundary and records the open reader.
2. **Row reader per result shape.** `RowReader<T>` has two members:
   - `Prepare(DbDataReader)` resolves or validates the column map once per execution;
   - `Read(DbDataReader)` reads one row.

   The implementations are the entity reader (through the tracker), `ProjectionRowReader<T,
   TProjection>` and the scalar reader.
3. **Materializer per cardinality.** List, unique result and stream, each sync and async, written
   once over `RowReader<T>`. Scalar `UniqueResult<T>` has its own materializer (Decision 6).

**Cost.** `RowReader<T>.Read` is one virtual call per row, never per column.

- ADR-0004 rejected a virtual call per row for get-by-id and dirty checking.
- Here it buys one set of materializers instead of one per shape.
- Phase 5 benchmarks it against Dapper. A struct reader can remove it if it shows.

## Public contract changes (pre-release, owner decision needed)

Breaks ship as `refactor!:` or `feat!:`, as ADR-0004 did for the binder.

| Type | Before | After | Kind |
|---|---|---|---|
| `ISqlDialect` | `SelectById`, `Insert`, `Update(EntityShape, …)`; implementable anywhere | `QuoteIdentifier` plus an `internal` `Render(SqlStatement, PlaceholderStyle)`; implementable only in `Torpor` | break |
| `IEntityPersistence` | `Hydrate(DbDataReader)` | `ReadId<TColumns>` and `Hydrate<TColumns>(reader, columns, id)` | break |
| `ISessionTransaction.Commit` | always flushes first | flushes first unless `FlushMode.Manual` | break (behaviour) |
| `ISession` | n/a | `FlushMode`, `CreateSQLQuery`, `PrepareSQLQuery` | additive for callers; breaks other implementations |
| `MappingCatalog` | n/a | `AddConversion`, `AddNullableConversion`, `AddComponent` | additive |
| `Torpor.Sessions.Queries` | n/a | `ISQLQuery`, `ISQLQuery<T>`, `SqlQueryHandler`, `PreparedSqlQuery`, `ResultTransformer<T>`, `Transformers`, `IProjection<T>`, `NonUniqueResultException` | additive |
| `Torpor.Sql` / `Torpor.Conversion` | n/a | `IColumnMap`, `ColumnMap`, `OrderedColumns`, `ProjectionShape`, `ValueConversions` | additive; a binary contract with generated code (Decision 7) |
| `Torpor.Npgsql` package | `Torpor` dependency with `exclude="Build,Analyzers"` | `include="All"`: the generator and `buildTransitive` targets reach its consumers | packaging fix (Decision 7) |

Generated code changes with the generator. User code is affected only where it implements
`ISqlDialect` or `ISession`, or calls `IEntityPersistence` directly. In this repository,
`Torpor.Samples.Tests` calls `PostgreSqlDialect.Instance.Update` and is rewritten in Phase 3
(Decision 1).

## Deviations from NHibernate (owner decision needed)

### (a) Behaviour

| # | NHibernate 5.7.1 (observed) | Torpor | Reason |
|---|---|---|---|
| D1 | Inside a transaction, `Auto` flushes before native SQL only when its query spaces (`AddSynchronizedQuerySpace`, `AddEntity`) intersect the pending changes. A plain `CreateSQLQuery(...).List()` or `ExecuteUpdate()` does not flush. | `Auto` flushes before every native statement. | Torpor does not parse native SQL, so it has no query spaces. NHibernate's rule would then degenerate to "never flush" and return stale results silently, which the owner wants to avoid. A clean flush costs 0 B. |
| D2 | Outside a transaction, no mode auto-flushes, not even `Always` (`AutoFlushIfRequired`: "do not auto-flush while outside a transaction"). | `Auto` flushes outside a transaction too. `ExecuteUpdate` and its flush run in one implicit transaction. | A Torpor flush outside a transaction is all-or-nothing (ADR-0004); NHibernate's would be a series of autocommitted statements. A result should not depend on whether a transaction is open. **Alternative:** NHibernate parity (no auto-flush outside a transaction). |
| D3 | `FlushMode.Always` exists. | Not offered. | It equals Torpor's `Auto` (D1). It returns with declared query spaces. |
| D4 | After a native statement fails inside a transaction, `Commit` succeeds, `WasCommitted` is `true`, and nothing is committed. | The transaction becomes rollback-only and `Commit` throws. The same holds for `Get` (Phase 2). | A commit must not report success for a transaction PostgreSQL rolled back. This matches ADR-0004's failed-flush rule. |
| D5 | Scalar `UniqueResult<int>` returns `0` for an SQL NULL and for 0 rows. `UniqueResult<int?>` returns `null` for 0 rows. | `UniqueResult<T>` throws on 0 rows or NULL for a non-nullable value type. `int?`, reference types and typed `UniqueResult()` keep NHibernate's `null`. | A silent `0` hides data. `UniqueResult<int>` cannot represent "no value", so it says so. |
| D6 | `AliasToBean` (observed: `AliasToBeanMatching`; source: `SetProperty`): a column with no matching member throws `PropertyNotFoundException`; a member with no column keeps its default; a column matches the member name, case-sensitive first and then ignoring case, never a snake_case form (`placed_label` throws for `PlacedLabel`); an SQL NULL read into an `int` member writes `0`; private members and fields are filled too. | An extra column throws (parity). A member with no column is left as constructed (parity), except a non-optional constructor parameter or a `required` property, which throws. A column also matches the member's snake_case name. An SQL NULL in a non-nullable member throws, naming the member and the column. Only public members and constructors are used. | snake_case is ADR-0002's column convention, so `placed_at` is the name a Torpor user writes. A silent `0` hides data, as in D5. Constructors and `required` members have no NHibernate counterpart, and a missing value for them has no default to fall back to. Generated code reads what metadata shows (ADR-0003 finding 2); private members and fields would need reflection. |

**Parity, not deviations (observed):** typed `UniqueResult()` returns the instance when every row
gave the same one (`TwoRowsOfTheSameEntityGiveThatEntity`); two equal scalar rows throw
(`TwoEqualScalarRowsThrow`); a loaded entity is not overwritten by a query row; a native command
leaves loaded entities stale.

### (b) Naming and shape

| NHibernate | Torpor | Reason |
|---|---|---|
| `CreateSQLQuery(string)` plus `SetParameter("id", v)` and `:id` | `CreateSQLQuery($"… {v} …")`, the interpolated handler; no `string` overload | Every hole is a parameter: no injection through concatenation, no names to parse, zero boxing (Decision 3). |
| `AddEntity(typeof(T))`, `AddEntity("p", typeof(T))` returning `ISQLQuery`, then `List<T>()` | `AddEntity<T>()` returning `ISQLQuery<T>`, then `List()` | Generic: no `System.Type`, AOT-safe, and the result type is stated once. There is no alias form, because Torpor does not parse `{p.*}`. |
| `SetResultTransformer(Transformers.AliasToBean<T>())` returning `ISQLQuery`, filled by reflection | The same call, intercepted, returning `ISQLQuery<T>`; generated reader; constructors and `init` supported | Native AOT forbids reflection (Decision 7). |
| `List<T>()` returning `IList<T>`, `UniqueResult<T>()` returning `T`, on `ISQLQuery`; `List<Order>()` without `AddEntity` reads column 0 | Kept for single-column results, annotated `IList<T?>` and `T?`; a mapped entity type is rejected ("use AddEntity<T>()"); entity and DTO results use `ISQLQuery<T>.List()` and `UniqueResult()` | Same names; the type comes from `AddEntity` or the transformer. The runtime cannot check reference nullability, so the annotation does not promise non-null elements (Decision 6). |
| `NonUniqueResultException : HibernateException` | `NonUniqueResultException : InvalidOperationException` | Same name; Torpor has no exception root of its own. |
| `ListAsync`, `UniqueResultAsync`, `ExecuteUpdateAsync` return `Task` | The same names return `ValueTask` | ADR-0004 Decision 6. |
| `Enumerable<T>()` (throws for SQL queries) | Addition: `ISQLQuery<T>.AsyncEnumerable()` | Streaming, which NHibernate lacks for SQL queries; named after `Enumerable`. |
| `AddScalar`, `AddJoin`, `SetMaxResults`, `SetFirstResult`, `AddSynchronizedQuerySpace`, `SetFlushMode` | Not offered | They need SQL parsing or rewriting (`AddJoin`, paging), or are deferred (`SetFlushMode`, query spaces). Paging is the user's `LIMIT`/`OFFSET`. |
| `FlushMode.Always`, `Unspecified`, `Never` | Not offered | D3; `Unspecified` has no use without per-query modes; `Never` is NHibernate's obsolete alias of `Manual`. |
| `ISession` and its queries can be implemented freely | `ISession` is wrappable through `PrepareSQLQuery`, not fakeable for native SQL | A query needs the session's connection, transaction and catalog (Decision 6). |

## Deferred (with reasons)

- **Safe fragment composition and quoted identifiers** (Decision 3). No scenario of this plan
  needs them, and they need a renumbering design.
- **Declared query spaces, a per-query flush mode, and `FlushMode.Always`** (Decision 9). They
  are only an optimization of D1.
- **One atomic batch for the flush and the command** (Decision 9). It is an optimization, to be
  decided by a benchmark.
- **A sync stream** (Decision 6). It can be added without changing the contract.
- **Expanding a multi-column value object** as a parameter, a scalar or a DTO member
  (Decision 5). It needs a column-expansion rule. Until then, Torpor throws a clear error.
- **Savepoints** after a failed native statement (Decision 10).
- **A factory-wide default `FlushMode`.** The session property is enough for this plan.

## Consequences

- **Spec.** This revision updates spec §4 (hydration), §5 and §7 risk 3. §4.1 and the README are
  updated at the end of the plan.
- **Phases.**
  - Phase 2 fixes the binder's `Nullable<T>` test (Decision 4), `Get`'s rollback-only gap
    (Decision 10) and `Torpor.Npgsql`'s package flow (Decision 7).
  - Phase 3 implements Decision 1 and Decision 8's hydration contract, and rewrites the
    `Torpor.Samples.Tests` assertions that call the dialect. The rendered statements must stay
    byte-identical.
  - Phase 4 implements Decisions 3, 4, 5, 9, 10 and 12 for scalars and `ExecuteUpdate`.
  - Phase 5 covers entity results and Decision 11.
  - Phase 6 covers projections (Decision 7).
- **Zero boxing.** The guarantee extends to parameters on drivers with generic parameters
  (Npgsql), as for writes (spec §7 risk 6).
- **The reference project** (`tests/Torpor.Reference.NHibernate`) is part of `Torpor.slnx`. It
  runs in CI's required `build` job and in the release workflow's test step; this is intended.
  - NHibernate is pinned (`Directory.Packages.props`), so the run is deterministic.
  - A change in the reference's behaviour must fail loudly, because ADR-0006's parity claims
    rest on it.
  - Filtering it out of `release.yml` would add a release-only step that cannot be run locally
    first (`tasks/lessons.md`, 2026-12-03).
  - The cost is one more `postgres:17-alpine` container and about 10 s per run.

## Evidence

### NHibernate 5.7.1, observed

`tests/Torpor.Reference.NHibernate` (namespace `Torpor.NHibernateReference`) is JIT only and
targets net10.0. It is in `Torpor.slnx`, not in an AOT suite.

- It maps a `Parcel` with an assigned `Guid` identifier, so a saved parcel is inserted only by a
  flush.
- It uses `PostgreSQL83Dialect` and `NpgsqlDriver`, as the benchmark contender does, against a
  Testcontainers `postgres:17-alpine`.
- A native statement that sees the parcel proves a flush happened before it.

Run on 2026-12-04 with `dotnet test --project tests/Torpor.Reference.NHibernate -c Release`:
32 passed, 0 failed.

| Test | Observed |
|---|---|
| `Flushing.AutoFlushBeforeNativeSql.ASessionStartsInAutoMode` | default `FlushMode` is `Auto` |
| `…InsideATransactionAQueryWithNoQuerySpaceDoesNotFlush` | no flush (count 0) |
| `…InsideATransactionAQuerySynchronizedOnTheTableFlushes` | flush (count 1) |
| `…InsideATransactionAQuerySynchronizedOnAnotherTableDoesNotFlush` | no flush |
| `…InsideATransactionAnEntityQueryFlushesTheEntityTable` | `AddEntity` flushes |
| `…InsideATransactionAQuerySynchronizedOnTheTableFlushesADirtyEntity` | without spaces, the old label; with them, the changed label |
| `…InsideATransactionACommandWithNoQuerySpaceDoesNotFlush` | `ExecuteUpdate` changes 0 rows |
| `…InsideATransactionACommandSynchronizedOnTheTableFlushes` | `ExecuteUpdate` changes 1 row |
| `…OutsideATransactionAQuerySynchronizedOnTheTableDoesNotFlush` | no flush |
| `…OutsideATransactionAnEntityQueryDoesNotFlush` | no flush |
| `…OutsideATransactionACommandSynchronizedOnTheTableDoesNotFlush` | no flush |
| `Flushing.FlushModesAtQueryAndCommit.AlwaysFlushesInsideATransactionBeforeAQueryWithNoQuerySpace` | flush |
| `…AlwaysDoesNotFlushOutsideATransaction` | no flush |
| `…CommitDoesNotFlushBeforeAQueryButFlushesAtCommit` | no flush before the query; committed at `Commit` |
| `…ManualDoesNotFlushBeforeAQueryNorAtCommit` | no flush; nothing committed |
| `…ManualKeepsTheChangesPendingAfterACommitForALaterFlush` | nothing committed by the first `Commit`; a later `Flush` and `Commit` write it |
| `…AutoFlushesAtCommit` | committed |
| `…TheModeCanChangeInTheMiddleOfASession` | `Manual`, then `Auto`, in one transaction: 0, then 1 |
| `NativeSql.NativeSqlAndTheSessionState.AnEntityQueryReturnsTheLoadedInstanceWithoutOverwritingIt` | the same instance; its in-memory state is not overwritten |
| `…ANativeCommandLeavesALoadedEntityStale` | 1 row changed; the loaded entity and `Get` keep the old label |
| `…AFailedStatementInsideATransactionLetsCommitRunAndCommitsNothing` | `Commit` throws nothing, `WasCommitted` is `true`, no row committed. This rests on PostgreSQL turning that `COMMIT` into a rollback and on Npgsql not reporting it, as much as on NHibernate. |
| `Results.UniqueResultCardinality.NoRowGivesNull` | `UniqueResult<int?>` on 0 rows: `null` |
| `…NoRowReadAsAValueTypeGivesItsDefault` | `UniqueResult<int>` on 0 rows: `0`, no error |
| `…TwoRowsThrow` | `NonUniqueResultException` |
| `…NullReadAsAValueTypeGivesItsDefault` | `UniqueResult<int>` on an SQL NULL: `0`, no error |
| `…TwoEqualScalarRowsThrow` | `SELECT 1 UNION ALL SELECT 1`: `NonUniqueResultException` |
| `…TwoRowsOfTheSameEntityGiveThatEntity` | two rows of one parcel (`AddEntity`): the parcel, no error |
| `Projections.AliasToBeanMatching.AQuotedAliasFillsThePropertyAndLeavesTheOthersUnset` | `"Label"` fills `Label`; `Count` keeps `0` |
| `…AnUnquotedAliasFoldedToLowerCaseFillsTheProperty` | `AS Label` arrives as `label` and fills `Label` |
| `…ASnakeCaseColumnDoesNotMatchAPascalCaseProperty` | `placed_label` for `PlacedLabel`: `PropertyNotFoundException` |
| `…AnExtraColumnThrows` | a column with no member: `PropertyNotFoundException` |
| `…ANullReadIntoAValueTypePropertyGivesItsDefault` | SQL NULL into `int Count`: `0`, no error |

### NHibernate source (tag `5.7.1`, commit `4eed85bc`)

The observations agree with the source:

- [`SessionImpl.AutoFlushIfRequired`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L1048-L1065)
  returns early when `!ConnectionManager.IsInActiveTransaction` ("do not auto-flush while outside
  a transaction"), before any mode is checked.
- [`ListCustomQuery`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L1789-L1794)
  (native queries) and
  [`ExecuteNativeUpdate`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L2306-L2313)
  both call it with the query's spaces.
- [`DefaultAutoFlushEventListener`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Event/Default/DefaultAutoFlushEventListener.cs#L22-L75)
  flushes when `ActionQueue.AreTablesToBeUpdated(querySpaces)` is true or the mode is `Always`.
  It skips modes below `Auto`.
- [`ActionQueue.AreTablesToBeUpdated`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Engine/ActionQueue.cs#L319-L356)
  intersects each action's spaces with the query's, so an empty set never flushes.
- A query's spaces are only the ones added by `AddSynchronizedQuerySpace` or
  `AddSynchronizedEntity*`
  ([`SQLCustomQuery`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Loader/Custom/Sql/SQLCustomQuery.cs#L25-L40),
  [`SqlQueryImpl`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SqlQueryImpl.cs#L393-L417)),
  plus the persister spaces of `AddEntity` returns
  ([`CustomLoader`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Loader/Custom/CustomLoader.cs#L47-L58),
  line 105).
- [`SqlQueryImpl.Enumerable<T>`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SqlQueryImpl.cs#L196-L204)
  throws `NotSupportedException` ("SQL queries do not currently support enumeration").
- [`FlushBeforeTransactionCompletion`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/SessionImpl.cs#L2018-L2022)
  flushes at commit unless `FlushMode.Manual`.
- The [`FlushMode` setter](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/AbstractSessionImpl.cs#L343-L347)
  is a plain assignment, so the mode can change at any time.
- [`AbstractQueryImpl.UniqueElement`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/AbstractQueryImpl.cs#L968-L984)
  returns the first element when every other one is the same reference (`list[i] != first`), and
  throws `NonUniqueResultException` otherwise. A boxed scalar is a new reference per row.
- [`AliasToBeanResultTransformer.SetProperty`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Transform/AliasToBeanResultTransformer.cs#L130-L146)
  tries properties then fields, case-sensitive and then `OrdinalIgnoreCase`, public and
  non-public, and calls `OnPropertyNotFound` (`PropertyNotFoundException`) otherwise. Its
  [constructor](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Transform/AliasToBeanResultTransformer.cs#L47-L57)
  requires a parameterless constructor.
- [`NonUniqueResultException`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/NonUniqueResultException.cs)
  derives from `HibernateException`.

### Torpor code checked for this ADR

At `0c45d96`:

- the dialect and binding ports: `ISqlDialect`, `PostgreSqlDialect`, `PlaceholderStyle`,
  `PlaceholderWriter`, `IParameterBinder`, `ParameterSink`;
- the catalog and statements: `EntityShape`, `EntityStatements`, `IEntityPersistence`,
  `CompiledCatalog`, `EntitySlot`;
- the generated `OrderPersistence.Hydrate` (`samples/Ordering`, Release);
- the session: `EntityTracker`, `Session`, `SessionConnection`, `SessionTransaction` (its
  rollback-only message), `WriteExecutionFactory`, `BatchInTransaction` (`EnsureStarted`),
  `SessionFactory`;
- the Npgsql adapter: `NpgsqlParameterBinder` (`NullParameter<T>`) and `NullParameterTypes`;
- after review round 2: `EntityTracker.Load` and `EntityEntryTable` (the probe after reading the
  row), `ITransactionOwner` (three members), `SessionTransaction.Dispose` (`_completed`),
  `MappingRegistryEmitter` (namespace per assembly), `TypeAccessibility`, `Torpor.Npgsql.csproj`
  and its packed nuspec, and the `Torpor.Samples.Tests` calls to `PostgreSqlDialect.Instance`;
- `IValueConverter` (`notnull` constraints).
