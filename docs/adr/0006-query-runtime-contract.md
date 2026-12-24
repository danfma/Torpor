# ADR-0006: Query runtime contract (native SQL and the neutral SQL AST)

- **Status:** Accepted (2026-12-04, by the owner), after review rounds 1, 2 and 3 (architecture
  review, backend review, blind review) and the owner's API-naming principle. The owner approved
  both tables of "Deviations from NHibernate", and decided two points at acceptance:
  - D2 is option (iii): outside an explicit transaction, `List`, `UniqueResult` and `ExecuteUpdate`
    run their auto-flush and their statement in one implicit transaction (Decision 9);
  - `ISqlDialect` stays a public extension point, with public AST nodes and double dispatch
    (Decision 1).
- **Date:** 2026-12-04
- **Note** ([ADR-0023](0023-session-context-and-repositories.md), Decision 9, 2026-12-23): the syntax tree has one more public node, `FunctionCall`, and `ISqlDialect` one more required overload.
- **Amended by [ADR-0018](0018-supplied-connection.md) (2026-12-08):** Decisions 9, 10 and 11: a transaction the
  application supplied is the session's user transaction, so a failure inside it discards the session
  instead of marking it rollback-only, and the connection is no longer always owned by the session.
- **Amended by [ADR-0020](0020-pessimistic-locking.md), Decision 6 (2026-12-08):** Decision 1 gains
  one statement, `LockingSelectStatement` (a `SelectStatement` and its lock), a fourth node base,
  `SqlRowLock`, with three sealed lock nodes (`UpdateLock`, `UpdateLockNoWait`, `NoKeyUpdateLock`),
  and four required `ISqlDialect` overloads, none with a default.
- **Amended by [ADR-0016](0016-database-generated-version.md), Decision 2 (2026-12-08):**
  `InsertStatement.Into` and `UpdateStatement.Of` take an optional `RETURNING` column list
  (`Returning`), which a dialect renders after the statement; no `ISqlDialect` member is added.
- **Amended by [ADR-0027](0027-jsonb-columns.md), Decision 7 (2026-12-11):** Decision 5 gains a
  JSON document registration claimed by its `JsonTypeInfo<T>` instance.
- **Amended by [ADR-0029](0029-schema-validation.md), Decision 3 (2026-12-11):** Decision 7's
  binary contract with generated code gains `Torpor.Sql.ColumnDefinition` (its constructor) and
  `IEntityPersistence.ColumnDefinitions`, which generated persistence implements explicitly.
- **Amended by [ADR-0030](0030-converted-versions.md), Decision 1 (2026-12-11):** Decision 4's
  nullable set gains `uint?` (17 types) and Decision 5's provider list gains `uint` (19 types); the
  examples of a type outside the set become `ushort?`.
- **Amended by [ADR-0041](0041-projections-in-criteria.md), Decision 4 (2026-12-23):** Decision 1
  gains two statements, `DistinctSelectStatement` and `DistinctCountStatement`, and two required
  `ISqlDialect` overloads.
- **Amended by [ADR-0041](0041-projections-in-criteria.md), Decision 2 (2026-12-23):** Decision 7's
  `IProjection<T>` contract becomes `Validate(ValueConversions, ProjectionColumnReaders)` and
  `Read(reader, columns, readers, conversions)`, and gains `static virtual bool UsesColumnReaders`,
  which a hand-written projection declares to be accepted by a criteria.
- **Amended by [ADR-0042](0042-native-sql-parts.md) (2026-12-24):** Decision 3's deferred
  fragments are built: `SqlFragment`, spliced by a hole, with `And`, `Or` and `Where`. `AppendLiteral`
  of the handler gains `[ConstantExpected]`.
- **Amended (2026-12-23, typed id arrays, accepted by the owner):** Decision 5
  gains entries for arrays and lists of a registered type ("Collections of a registered type").
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md):
  - Decision 1: the dialect's statement methods become one `Write` method per public AST node
    (double dispatch), and any assembly may implement `ISqlDialect`;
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
| Contract | generated code depends on the node types | generated entity code does not touch the nodes | every new statement adds a dialect method |
| Future query styles | needed by intercepted queries | their generated code can build the public nodes directly (see below) | each style needs its own methods |

**Decision: B.** The core builds the entity statements from `EntityShape`. The nodes are
immutable, sealed, **public** classes in `Torpor.Sql.Syntax`.

**The node set is exactly what Phase 3 renders**: select by key, insert, and update by key.

- Statements:
  - `SelectStatement`: a select list of `ColumnReference`s, a table, and an optional `WHERE`;
  - `InsertStatement`: a table, its `ColumnReference`s, and one `SqlExpression` value per column;
  - `UpdateStatement`: a table, its `Assignment`s, and a `WHERE`.
- Expressions:
  - `ColumnReference`: a column name, written with `WriteIdentifier`;
  - `ParameterReference`: a zero-based index, with no value;
  - `Equality`: `left = right`;
  - `Conjunction`: `AND`.
- **Supporting type, not a node:** `Assignment` (`column = value`), a public sealed class holding
  a `ColumnReference` and an `SqlExpression`. It has no `Accept` and no `Write` overload: the
  dialect writes an `UPDATE`'s assignments itself, calling `Accept` on each part.
- A table is a `string` name, written with `WriteIdentifier`, as `EntityShape` holds it today.
  *(Amended 2026-12-08, `feat!`: a table is a `Torpor.Sql.TableName`, a value object with an
  optional schema and the table name, both unquoted and never parsed. It replaces the `string` in
  `EntityShape.Table`, in `EntityShape.Create`, and in `Table` and the factory of `SelectStatement`,
  `InsertStatement`, `UpdateStatement`, `DeleteStatement` and `CountStatement`. It is not a node: it
  has no `Accept` and no `Write` overload, like `Assignment`. A dialect writes each part with
  `WriteIdentifier` and joins them with its own separator (`"academic"."enrollments"`), so a
  dialect that writes only `Name` silently drops the schema: this is the one thing a third-party
  dialect must change besides the type. The factories reject `default(TableName)`, where they
  rejected a blank string. Decision and mapping DSL: ADR-0002, "Amendment: schema-qualified
  tables".)*
- Factories take their lists as `ReadOnlySpan<T>` (an array or a collection expression), copy them
  at construction and expose them as `ReadOnlySpan<T>`, like `EntityShape`. The
  abstract bases are `SqlStatement` and `SqlExpression`. Their constructors are internal, so the
  node set belongs to Torpor: a third party implements dialects, not nodes.
- **Not in the public set yet: `ORDER BY`, `LIMIT`, `OFFSET`.** No consumer in this plan uses
  them: native SQL bypasses the AST, and Phase 3 renders only the three entity statements. Fixing
  them now would also fix their shape too early. For example, literal-only `LIMIT`/`OFFSET` would
  block parameterized paging, where one cached text serves every page. They arrive as nodes with
  the plan that has a consumer (compiled queries). Before 1.0, adding them is a break marked `!`,
  like any node change.
- **One operator, one node.** A new operator (`<`, `LIKE`, `IS NULL`) is a new sealed node with its
  own `Write` overload, never a field of an existing node. A closed operator enum is rejected:
  `Write` would then switch over it and need a default branch, which is the run-time failure
  double dispatch removes. So every `Write` overload handles exactly one shape.
- **Creation: public static factories that validate.** Each sealed node, and `Assignment`, has a
  private constructor and one public static factory. It throws `ArgumentException` (or
  `ArgumentOutOfRangeException`, `ArgumentNullException`) on invalid input:
  - `ColumnReference.Named(name)`: a non-null, non-empty, non-whitespace name;
  - `ParameterReference.At(index)`: `index >= 0`;
  - `Equality.Of(left, right)`: non-null operands;
  - `Conjunction.Of(terms)`: at least two terms, none null;
  - `Assignment.Of(column, value)`: non-null column and value;
  - `SelectStatement.From(table, columns, where)`:
    - a non-empty table;
    - a non-empty column list with no null element;
    - `where` may be null (no `WHERE`);
  - `InsertStatement.Into(table, columns, values)`:
    - a non-empty table;
    - a non-empty column list and a value list, neither with a null element;
    - as many values as columns;
  - `UpdateStatement.Of(table, assignments, where)`:
    - a non-empty table;
    - a non-empty assignment list with no null element;
    - a non-null `where`. An `UPDATE` of every row would need its own node, decided when a
      scenario needs it.

  A node is therefore valid SQL structure whoever builds it: the core, a generated query or a
  dialect's test. The exact factory names are fixed in Phase 3.
- **Namespace.** `ISqlDialect` and `SqlTextWriter` are in `Torpor.Sql.Syntax`, next to the nodes
  they visit and write, because the nodes' `Accept` names the writer, which names the dialect. `PostgreSqlDialect` and the
  internal `SqlRenderer` stay in `Torpor.Sql.Dialects`. The only edge is `Dialects` → `Syntax`,
  with no cycle (the rule of Decision 5). `Syntax` depends only on `Torpor.Sql`
  (`PlaceholderStyle`, `EntityShape`), which references neither.

**Is `ISqlDialect` an external extension point?**

| | A. Public nodes, with double dispatch: one dialect method per node, so a new node breaks every dialect at compile time (chosen) | B. Not an extension point: internal nodes and an `internal` `Render` member (round 3) |
|---|---|---|
| Contract | every node and `ISqlDialect` become public API | nodes stay internal and can evolve |
| Third-party dialect | possible, in any assembly | not possible |
| A node the dialect does not know | a compile error in that dialect | a run-time `NotSupportedException` |
| Compiled queries in user assemblies | can build nodes directly | need a public description that the core translates |

**Decision: A (owner, 2026-12-04).** No technical restriction prevents exposing the dialect; the
only cost is API surface, and the owner accepts it.

- **The port.** `ISqlDialect` (`Torpor.Sql.Syntax`) is public and implementable anywhere:

  ```csharp
  public interface ISqlDialect
  {
      string QuoteIdentifier(string identifier);
      void Write(SelectStatement statement, SqlTextWriter writer);
      void Write(InsertStatement statement, SqlTextWriter writer);
      void Write(UpdateStatement statement, SqlTextWriter writer);
      void Write(ColumnReference expression, SqlTextWriter writer);
      void Write(ParameterReference expression, SqlTextWriter writer);
      void Write(Equality expression, SqlTextWriter writer);
      void Write(Conjunction expression, SqlTextWriter writer);
  }
  ```

- **Double dispatch.** Each node has a public `Accept(SqlTextWriter writer)` that calls the
  `Write` overload for its own type on `writer.Dialect`. A dialect writes a child node by calling
  the child's `Accept(writer)`, never its own `Write`. There is no type switch and no default
  branch. *(Amended 2026-12-04, Phase 3 review; see "Amendment: the writer owns the dialect"
  below.)*
- **A new node is a compile error.** Adding a node adds a `Write` overload to `ISqlDialect`, with
  no default interface implementation. Every dialect, in Torpor or elsewhere, fails to compile
  until it handles the node. Nothing fails at run time with `NotSupportedException`.
- **`SqlTextWriter`** (public, `Torpor.Sql.Syntax`) collects the text. Its whole surface:

  ```csharp
  public sealed class SqlTextWriter
  {
      public SqlTextWriter(ISqlDialect dialect, PlaceholderStyle placeholders);
      public ISqlDialect Dialect { get; }           // the dialect every Accept dispatches to (amended 2026-12-04)
      public void Write(string text);               // keywords, operators, punctuation: raw text
      public void Write(char character);
      public void WriteIdentifier(string identifier); // dialect.QuoteIdentifier(identifier)
      public void WriteParameter(int index);        // the driver's placeholder, through PlaceholderWriter
      public override string ToString();            // the text written so far
  }
  ```

  - **A class, not a `ref struct`.** A `ref struct` cannot be passed through the interface's
    `Write` methods without `ref` on every overload. Rendering is cached per statement shape, so
    one allocation per render costs nothing that matters. It is backed by a `StringBuilder`.
  - **Keywords are raw text.** The dialect writes them with `Write`; the writer has no keyword
    API, because keywords are the dialect's knowledge.
  - **`WriteIdentifier` goes through `QuoteIdentifier`**, so a dialect cannot forget to quote a
    table or column name, and quoting stays in one place.
  - **`WriteParameter(int index)`** writes a placeholder in the driver's `PlaceholderStyle`,
    through the internal `PlaceholderWriter`. The driver declares the style (adapter); the dialect
    never formats a placeholder itself.
  - The public constructor lets a third-party dialect test its output.
- **Amendment: the writer owns the dialect (2026-12-04, Phase 3 review, owner's decision).** The
  first shape, `Accept(ISqlDialect, SqlTextWriter)`, took the dialect twice: once in the writer's
  constructor, for `WriteIdentifier`, and once in `Accept`, for dispatch. Nothing tied the two.
  - *Mismatch.* `statement.Accept(dialectB, new SqlTextWriter(dialectA, style))` mixed one
    dialect's layout with another's quoting.
  - *Decorators.* A dialect that overrides one `Write` and delegates the rest to
    `PostgreSqlDialect.Instance` lost its override on every child, because the inner dialect
    dispatched children with `child.Accept(this, writer)`.

  So `SqlTextWriter` exposes `Dialect`, `Accept` takes only the writer and dispatches to
  `writer.Dialect`, and dialects dispatch children with `child.Accept(writer)`. A rendering that
  goes through `Accept` has one dialect by construction, and a decorator sees every node.
  `ISqlDialect` keeps one `Write` per node and no default implementations.
  - *Precondition.* `Write` stays public, so it can still be called with a writer of another
    dialect, and its children would then go to the writer's dialect. The `writer` parameter of
    every `Write` therefore requires the writer's dialect to be that dialect or a decorator of it;
    code that renders a node calls `Accept`, not `Write`.
  - *Decorators.* A decorator delegates the node it is writing with `inner.Write(node, writer)`.
    Calling `node.Accept(writer)` for that node dispatches back to the decorator and recurses into a
    stack overflow, which .NET cannot catch. `Accept` is only for children. This is documented on
    `ISqlDialect`; a run-time guard would need every `Accept` to bracket the call with writer state
    (a depth counter in a `try`/`finally`), so it is not added.
- **Precedence belongs to each dialect (2026-12-04, Phase 3 review).** The node factories fix the
  structure, not the parentheses. `PostgreSqlDialect` parenthesizes an `=` operand that is not a
  column or a parameter (`=` is non-associative and binds tighter than `AND`), and writes
  conjunction terms, `VALUES` items and assigned values bare. Adding `OR`, `NOT`, literals or any
  other operator node means revisiting that rule in every dialect, Torpor's and third parties',
  because a new node's `Write` overload is a compile error but its precedence is not.
- **The core renders.** An internal `SqlRenderer` creates the writer with the dialect and the
  binder's style, calls `statement.Accept(writer)`, and takes the final text from
  `writer.ToString()`, once. There is no `Render` member on `ISqlDialect`; the `internal` `Render`
  of round 3 is dropped.
- **Where dialects live.** ADR-0004 placed PostgreSQL's dialect in the core, and it stays there
  (`PostgreSqlDialect`); so will the dialects Torpor ships. A third party may now ship a dialect in
  its own adapter assembly. `DatabaseProvider` receives it from the adapter, as
  `NpgsqlProvider.Create` passes `PostgreSqlDialect.Instance` today.
- **The cost, recorded.** Every node, `SqlStatement`, `SqlExpression`, `SqlTextWriter` and
  `ISqlDialect` are public contract. They follow Decision 7's binary-contract rule: before 1.0, a
  node change (a new node, a new member, a renamed one) is a break marked `!`; from 1.0, a new node
  needs a major release, because it breaks every dialect.
- The dialect stays stateless. Torpor's dialects stay BCL-only.
- `EntityStatementSyntax` (internal, `Torpor.Sql.Syntax`) builds the select-by-key, insert and
  update-by-key nodes from `EntityShape`.
  - Parameters follow the order ADR-0004 documents.
  - It keeps only the `EntityShape` rules: an empty mask, an ordinal outside the shape and a key
    ordinal in the mask are rejected. These checks move from `PostgreSqlDialect.Update`.
    `BindUpdate` still checks key ordinals independently. Structural checks (an empty column
    list, a negative parameter index) belong to the node factories.
  - It stays internal: it is the core's composition, not an extension point.
- **Column context.** Only `EntityStatementSyntax` guarantees that every placeholder is assigned
  to or compared with a column. A dialect guarantees nothing about it, and neither does a
  statement built elsewhere. A statement whose placeholder has no column context types its NULLs
  by Decision 4's rule.
- **Cache.** `EntityStatements` keeps its role, key (`ColumnSet`) and bound (64 masks per entity).
  It now builds the AST and renders it through `SqlRenderer`. The rendered text must stay
  byte-identical to today's (Phase 3).
  - *Uncached path (noted 2026-12-04, Phase 3 review).* A mask past the bound is rendered on every
    flush, and rendering now costs more than `main`'s single `StringBuilder`: per changed column
    one `Assignment` and one `ParameterReference`, the assignment array copied once more by
    `UpdateStatement.Of`, the set of column names that rejects a column assigned twice, the key's `Equality` (plus a `Conjunction` and its array for a composite
    key), the writer and its `StringBuilder`, and one quoted string per identifier. A single key
    allocates no term array, and `QuoteIdentifier` allocates only the quoted string when there is
    no `"` to escape. Only wide entities that change more than 64 distinct column sets pay it;
    under the bound the text is cached.
- **Tests outside `Torpor.Tests`.** `Torpor.Samples.Tests` has no `InternalsVisibleTo` and calls
  `PostgreSqlDialect.Instance.Update(...)` today (`OrderPersistenceTests`,
  `InvoicePersistenceTests`, `SprawlPersistenceTests`). `Update` disappears with the statement
  methods. Public nodes do not change the remedy: building the same `UPDATE` by hand would
  duplicate the internal `EntityStatementSyntax` instead of testing it. Phase 3 rewrites those
  assertions to check the SQL the session sends (`FakeDatabase.Commands`, the fake driver's log in
  that project), as the session scenarios already do. No new `InternalsVisibleTo` is added.
- **Later compiled queries** (`session.Query<T>()`, compiled HQL). A side benefit of public
  nodes: code generated in the user's assembly can build them directly, at build time or as
  cached static fields. This revises round 3, where generated code would have emitted a
  description for the core to translate. The plan that adds those styles decides how. The entity
  statements stay built by the core from `EntityShape`.
  - **Risk for that plan.** Generated code must render through a public core entry point that
    uses the session's binder style and the core's text cache. It must not create its own
    `SqlTextWriter`: the placeholder style is the driver's (ADR-0004), and a private writer would
    bypass the cache and could pick the wrong style. The public `SqlTextWriter` constructor exists
    for dialect tests, not for query execution. The entry point itself is designed in that plan.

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
  - *Decided in Phase 4 (slice C), unspecified before.* `PreparedSqlQuery` is a public
    `readonly struct` with an internal constructor that wraps the query under construction, so a
    query allocates one object of its own (the query), not two. Its `default` holds nothing: the
    handler's constructor throws `InvalidOperationException` when `PrepareSQLQuery` returns one
    (a decorator that does not forward it). A handler rejected for another origin is consumed
    first: `CreateSQLQuery` returns its buffer and disposes its command, then throws, so the
    rejection leaks nothing either.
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
  - *Checked in Phase 4 (slice C), Npgsql 11.0.0, by decompiling `NpgsqlCommand`.* Its
    constructors call `GC.SuppressFinalize(this)`, so an unexecuted command costs the garbage
    collector no finalization. The same check found that `NpgsqlConnection.CreateCommand` hands out
    a disposed command it cached (`CachedCommand`): a disposed command goes back to its connection
    and the next `CreateCommand` returns it. Disposing a command twice could therefore reset a
    command another query already uses, so "idempotently" is implemented as "exactly once": a
    result method takes the command out of the query before anything can fail, and only its
    holder disposes it.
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
  - **A broken connection** (recorded in Phase 4). Once the connection that opened is no longer
    open (the server ended the backend, the network failed), the session stays usable for what
    needs no connection: identity-map hits, `Add`, `FlushMode`. Every operation that needs the
    connection (a `Get` miss, a flush with pending writes, `BeginTransaction`, a query) throws
    `InvalidOperationException` before any I/O, saying that the session must be disposed. The
    session is neither discarded nor reconnected.
    - This is coherent with ADR-0004's discard rules. ADR-0004 discards when tracked state may no
      longer match the database: a rollback, a commit or rollback that failed, an autocommit
      write whose outcome is unknown. The failure that broke the connection was settled by those
      rules when it happened: inside the user's transaction it made it rollback-only, and ending
      that transaction discards the session; a write in autocommit whose connection is no longer
      open has an unknown outcome and discards it (`AutocommitOutcome`); a read changed nothing.
      From then on nothing reaches the database, so no new divergence can arise: a write refused
      by the check was never sent, stays pending and keeps its snapshot.
    - Discarding would only forbid the identity-map hits, which remain correct. Reconnecting would
      split the unit of work across two connections without the user knowing.

**Fragments.** Safe fragment composition (spec §5.3, "InterpolatedSql-style") is deferred to a
later plan. It needs parameter renumbering across fragments and a quoted-identifier fragment, and
no scenario of this plan needs it. Built since:
[ADR-0042](0042-native-sql-parts.md). Nothing is renumbered, because a fragment holds no
placeholder.

## Decision 4: NULLs and `Nullable<T>` without a column context

- **The core never passes `Nullable<X>` to `IParameterBinder`.** The binder's `T` stays non-null,
  as its contract says.
  - A `Nullable<X>` hole with a concrete type takes the `where T : struct` overload. It binds `X`
    or `AddNull<X>`. That overload resolution prefers it for `int?` is *likely*; Phase 4 verifies
    it. *Verified in Phase 4 (slice C):* a concrete `uint?` hole, outside the core's set, binds
    `uint` and `AddNull<uint>` instead of throwing, which only the `struct` overload can do
    (`AConcreteNullableHoleTakesTheStructOverload`).
  - A generic caller with an unconstrained `T` (for example `Find<T>(…) => …{v}…` called with
    `T = int?`) reaches `AppendFormatted<T>(T value)`. There, `default(T) is null &&
    typeof(T).IsValueType` (constant per instantiation) identifies a `Nullable<X>`. Native AOT
    cannot turn an arbitrary `Nullable<X>` into `X` without reflection, so it binds through a
    nullable entry of Decision 5's registry, found by `ValueSlot<T>`.
- **The core's nullable set.** The core registers, in every factory, one nullable entry (bind and
  read) for each of these 16 types, and no other:
  `bool?`, `byte?`, `short?`, `int?`, `long?`, `float?`, `double?`, `decimal?`, `char?`, `Guid?`,
  `DateTime?` (the value types of ADR-0004's typed set), and `sbyte?`, `DateTimeOffset?`,
  `DateOnly?`, `TimeOnly?`, `TimeSpan?`.
  - The core owns this list (`Torpor.Conversion`). It does not depend on any adapter's table.
  - `sbyte` is in it because ADR-0004 Slice 4 already treats it as a native provider type (typed
    NULL `smallint`, asserted by `ATypedNullHasTheTypeOfANonNullValue`). It has no typed getter on
    `DbDataReader`, so its entry reads with `GetFieldValue<sbyte>`.
  - A value object's nullable entry comes from `AddStructConversion` (Decision 5).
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
| Cost | none | one array read per hole or read; one virtual call more for a value object, a scalar read of a core nullable (`UniqueResult<int?>`) and an unconstrained-`T` hole of a core nullable (amended in Phase 4, below) |

**Decision: B.** The generated `ISqlParamBinder<T>` of ADR-0004 becomes these registrations.

New public methods on `MappingCatalog`, called by the generated `TorporMappings.AddTo`:

```csharp
void AddStructConversion<TDomain, TProvider, TConverter>()
    where TDomain : struct where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>;           // slots of TDomain and TDomain?
void AddClassConversion<TDomain, TProvider, TConverter>()
    where TDomain : class where TProvider : notnull
    where TConverter : IValueConverter<TDomain, TProvider>;           // slot of TDomain
void AddComponent<TComponent>() where TComponent : struct;           // marks TComponent and TComponent?
```

- **Atomic registration.** A struct value object registers `T` and `T?` in one call, so no caller
  can leave `OrderId` registered and `OrderId?` not, and an ambiguity always marks both slots.
  There is no separate nullable method.
- **`Nullable<X>` cannot be registered.** `where TDomain : struct` and `where TDomain : class`
  both exclude `Nullable<X>` at compile time, unlike `notnull`, which only warns (`CS8714`).
- **Provider types are rejected at run time.** A registration whose `TDomain` is in the provider
  list below throws `ArgumentException`, naming the type: such a converter applies to its mapped
  column only. So a direct call cannot hijack or make ambiguous the core's `int?` entry.

- **Ownership (no namespace cycle).** `ValueConversions` (`Torpor.Conversion`) owns everything:
  `ValueSlot<T>`, the entry types, the entry array and the core's nullable set (Decision 4).
  - `MappingCatalog` (`Torpor.Sessions`) forwards each registration to a builder in
    `Torpor.Conversion`.
  - `CompiledCatalog` holds the built `ValueConversions` instance. Its `Compile` triggers the
    build (`MappingCatalog` asks its builder), so the registry is frozen with the entities, and
    registering into the catalog afterwards does not reach it (amended in Phase 4).
  - The dependency is one way, `Torpor.Sessions` → `Torpor.Conversion`; `Torpor.Conversion`
    references no session type.
- **Slots.** One entry per `ValueSlot<T>.Index`, in an array like `EntitySlot`. There is no
  reflection and no hashing.
  - The internal part of an entry binds a value or its NULL, and reads a column.
  - The public `ValueConversions.Read<T>` reads a column for generated projection code
    (Decision 7).
- **What is registered.** The generator keys each registration by the converter's `TDomain`, not
  by the field's type, and emits one `AddStructConversion` or `AddClassConversion` per distinct
  (`TDomain`, `TProvider`, converter) triple.
  - A lifted field (`Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, OrderId,
    Guid>()`) emits the same `AddStructConversion<OrderId, Guid, OrderIdConverter>()` as an
    `OrderId` field.
  - It emits `AddComponent` once per component type.
- **What is not registered.** A converter whose `TDomain` is a provider type is never registered:
  the generator skips it, and the catalog rejects it (above). The provider types are exactly 18:
  `bool`, `byte`, `short`, `int`, `long`, `float`, `double`, `decimal`, `char`, `string`, `Guid`,
  `DateTime` (ADR-0004's typed set), `sbyte`, `byte[]`, `DateTimeOffset`, `DateOnly`, `TimeOnly`
  and `TimeSpan`.
  - Otherwise one mapping's `DateTimeOffset → long` converter would silently apply to every
    `DateTimeOffset` parameter, scalar and DTO member of the factory. Such a converter applies to
    its mapped column only.
  - The generator (netstandard2.0) cannot reference the core, so it keeps a copy of this list. A
    generator test asserts that the copy equals the core's.
  - A component whose type is a provider type (`Component<TimeSpan>(…)`) is not marked either: the
    generator emits no `AddComponent` for it, which the catalog would reject (amended in Phase 4).
- **A `Nullable<X>` provider type is rejected (amended in Phase 4).** `where TProvider : notnull`
  only warns, so `AddStructConversion` and `AddClassConversion` throw `ArgumentException` for a
  `Nullable<X>` `TProvider`, and the generator reports TORP0025 for such a converter: the binder
  never receives a `Nullable<X>` (Decision 4).
- **Idempotent.** Registering the same (`T`, `TProvider`, converter) triple again is a no-op,
  whether from two mappings or from two mapping assemblies. The same holds for `AddComponent<T>`
  twice. A converter that implements `IValueConverter<T, …>` for two provider types and is
  registered with both counts as two registrations, so `T` is ambiguous (amended in Phase 4: the
  key is the whole triple, not the pair).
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
- **Collections of a registered type (built 2026-12-23).** Each element registration also gives
  `ValueConversions` an entry for `T[]` and `List<T>` (for a struct, `T?[]` and `List<T?>` too),
  built from the converter when the registry is built, with no reflection and no
  `MakeGenericType`.
  - A hole converts element by element into one array of the provider type and binds it as one
    parameter: no per-element boxing; one array per execution, plus a small holder when elements can be
    NULL. A NULL element stays NULL; a null
    collection binds the NULL of the array; an empty one binds an empty array. As for a plain
    `DateTime[]`, a null or empty collection over a `DateTime` provider is typed `timestamp[]`,
    whatever the kind of the values it would hold; the statement casts it where that matters.
  - Binding `T[]` of an ambiguous `T` throws; reading it stays with the driver. A registration of the collection type itself wins over
    the derived entry.
  - Binding an array or list of a type with a `byte` or `sbyte` provider (the driver writes `byte[]` as one binary
    value), or of NULL-able elements over a value provider type outside the core set and `uint` throws
    `InvalidOperationException`. Reading such a collection is left to the driver.
  - An array or list of a native database enum binds its labels through
    `AddArrayWithDatabaseType`, naming the element's type (ADR-0004, "Amendment: arrays of a
    named database type").
  - There is no entry for JSON documents. `IReadOnlyList<T>` and other interfaces are not covered,
    because the driver does not accept them for a provider type either.
  - `[Sql]` methods bind through the same hole. Criteria and `[Query]` `Contains` bind one
    parameter per value through the column's converter and were not affected.
- **Which calls pay the virtual call (amended in Phase 4, measured in benchmark 0002).** Every call
  pays the slot read. A miss (a provider type, an unregistered type) then reads or binds as is,
  with no virtual call. A hit calls its entry once: a value object; a `Nullable<X>` of the core's set
  read as a scalar (`UniqueResult<int?>`), whose entry Decision 4 registers; and an
  unconstrained-`T` hole whose `T` is such a nullable. A concrete `int?` hole takes the `struct`
  overload, which looks up `int` and misses; a generated projection reads `X` after `IsDBNull`, so
  neither pays it.
- **`InternalsVisibleTo` (Phase 4).** Besides `Torpor.Tests`, the core grants it to two assemblies:
  - `Torpor.Generators.Tests`, to compare the generator's copy of the provider types with the
    core's internal list;
  - `Torpor.Benchmarks`, because only Torpor creates a `ValueConversions` and the microbenchmark
    needs one. Revisit it once slice C gives a public path to a factory's registry (a projection
    or a scalar query), and measure through that path instead.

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
    - *Decided in Phase 4 (slice C).* The slot is `ValueSlot<T>` and the mark is an entry of
      Decision 5's registry: `MappingCatalog.Add` registers a rejected entry for the entity type,
      so `EnsureScalar<T>`, which every scalar call already runs, rejects it at no extra cost. It
      follows the registry's rules: the same entity twice is idempotent, an entity type that a
      converter also claims is ambiguous, and the entity cannot be a parameter hole or a
      projection member either (binding an entity was never meaningful; its identifier is).
    Without it, column 0 would be read as an `Order` through `GetFieldValue<Order>` and fail with
    a driver error.
  - *Decided in Phase 4 (slice C).* "Single-column" means exactly one column: `Begin` throws
    `InvalidOperationException` for a result of none (a command without `RETURNING`) or several,
    naming the returned columns, before the first row, so an empty result is checked too. The
    scalar reads use `CommandBehavior.Default`, not `SingleRow` or `SingleResult`, so closing the
    reader still consumes a later statement and surfaces its error (Decision 10).
  - *Decided in Phase 4 (slice C).* The usage errors of `UniqueResultAsync`, `ListAsync` and
    `ExecuteUpdateAsync` (a second execution, an unusable session, an unsupported `T`, a mapped
    entity) throw from the call, as `GetAsync`'s do; a failure of the flush or the driver faults
    the task. A query that failed before its execution is spent too: a second call throws
    "already used". *Amended after review:* a token already cancelled at the call returns a
    cancelled task before the query takes its command, so the query stays usable with another
    token; likewise `ISessionTransaction.CommitAsync` checks its token before any I/O under every
    mode, so a cancelled commit neither ends the transaction nor discards the session.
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

The generator runs in every project that uses the API (ADR-0003); "Packaging" below makes sure
it reaches projects that reference Torpor only transitively. For each `Transformers.AliasToBean<T>()` with a
concrete `T`, it emits a projection and an interceptor. This also sets up the interceptor
mechanism that intercepted queries (spec §5.3, style 1) need.

**The public port the generated code implements**, following `IEntityPersistence`:

```csharp
public interface IProjection<TResult> where TResult : class      // Torpor.Sessions.Queries
{
    static abstract ProjectionShape Shape { get; }                // the accepted names per member
    static abstract void Validate(ValueConversions conversions);  // before any I/O
    static abstract TResult Read(DbDataReader reader, ColumnMap columns, ValueConversions conversions);
}

public abstract class ResultTransformer<TResult> where TResult : class   // internal constructor
{
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ResultTransformer<TResult> Generated<TProjection>()     // what the interceptor returns
        where TProjection : IProjection<TResult>;

    internal abstract RowReader<TResult> CreateReader(CompiledCatalog catalog);
}
```

- `ProjectionShape` (`Torpor.Sql`) lists each member's accepted names and whether it is needed
  (see "Missing members"). It is immutable, like `EntityShape`.
- `ColumnMap` (`Torpor.Sql`) has an internal constructor. Only Torpor creates one.
  `default(ColumnMap)` is invalid: Torpor never passes it, and generated code never creates one.
- **`Read` takes the concrete `ColumnMap`, not a generic `TColumns`** (note, 2026-12-05, Phase 3
  review). This is deliberate, not an asymmetry to fix in Phase 6.
  - A projection always matches by name: no statement Torpor renders gives a DTO its column order.
    So its map is always a resolved `ColumnMap`, and a generic `Read<TColumns>` would have one
    instantiation.
  - `IEntityPersistence` is generic because entities have two maps: `OrderedColumns` for
    get-by-id, and `ColumnMap` for queries.
  - A concrete parameter keeps `Read` a non-generic static abstract call from the shared
    `ProjectionRowReader<TResult, TProjection>`. A generic method instantiated from canonical code
    is the leading hypothesis for the tracker's Native AOT cost (Decision 8, gate decision).
  - Should a second map type ever matter for projections, `Read<TColumns>` arrives as a break
    marked `!`, before 1.0. Phase 6's decision on absent members ("Missing members") may change
    this parameter in any case.
- `ValueConversions` (`Torpor.Conversion`) is per factory. Its public `Read<T>(DbDataReader,
  int ordinal)` reads a single-column value object through Decision 5's registry.
- **`ResultTransformer<T>` is stateless and shareable.** `Generated<TProjection>()` returns one
  cached instance per (`TResult`, `TProjection`), a `static readonly` field of an internal
  `ProjectionTransformer<TResult, TProjection>`. It holds no factory, no column map and no reader.
  - So a user may keep it in a `static readonly` field, pass it down, and use it from several
    factories and threads at once, as NHibernate users do with `Transformers.AliasToBean<T>()`.
  - `SetResultTransformer` stores it in the query. At execution, the query calls
    `CreateReader(session's catalog)`, which creates a new
    `ProjectionRowReader<TResult, TProjection> : RowReader<TResult>` for that execution only.
  - The per-execution state (the resolved `ColumnMap`) lives in that reader. The per-factory
    column-map cache lives in the session's `CompiledCatalog` (Decision 8). Neither is reachable
    from the transformer.
- **`Validate(conversions)` runs before any I/O.** The query calls it at execution, after the
  usability checks and before the auto-flush, the open and the execution, as the scalar
  materializers check their `T` (Decision 6).
  - The generated body calls `conversions.EnsureReadable<T>(memberName)` for each member that
    goes through `ValueConversions` (not the provider types). A component or ambiguous `T` throws
    there, naming the member.
  - So a structural error fails on every execution, even with 0 rows or on a NULL, and never after
    an auto-flush has written anything.
  - The cost is one array read per such member per execution.
- **Binary contract.** `IProjection<T>`, `ProjectionShape`, `ColumnMap`, `ValueConversions`,
  `ResultTransformer<T>.Generated<TProjection>()` and the signature of
  `Transformers.AliasToBean<T>()` (which the interceptor reproduces) are called by generated code
  compiled into user assemblies. This ADR is the source of the rule, and it applies equally to
  `IEntityPersistence`, `IColumnMap`, `OrderedColumns` and `MappingCatalog`'s `Add`,
  `AddStructConversion`, `AddClassConversion` and `AddComponent`, which the generated
  `TorporMappings.AddTo` calls. *Amended in Phase 4 (slice C):* it applies too to the calls the C#
  compiler lowers an interpolated `CreateSQLQuery($"…")` into, which are compiled into user
  assemblies: the `SqlQueryHandler(int, int, ISession)` constructor, `AppendLiteral(string)`, both
  `AppendFormatted` overloads, `ISession.CreateSQLQuery(ref SqlQueryHandler)`, and
  `PreparedSqlQuery`, which `ISession.PrepareSQLQuery` returns to the handler. *Amended in
  Phase 6:* a projection reads through `ProjectionColumnMap` (not `ColumnMap`), and generated code
  also calls `ProjectionShape.Create`/`NullInMember`, `ProjectionMember.Needed`/`Optional` and
  `ValueConversions.EnsureReadable` ([ADR-0015](0015-dto-projection-runtime-shape.md)). A surface
  test pins them (`PublicQueryContractTests`):
  - the generator ships in the `Torpor` package (ADR-0003), so a project's generated code matches
    the Torpor version it compiled against;
  - before 1.0, any release may break these types; the break is recorded as `refactor!:` or
    `feat!:`, and user assemblies are rebuilt;
  - from 1.0, a minor release changes them only additively, and a break needs a major release.

**The generated code.**

- **One projection per `T` per compilation**, where "distinct" is
  `SymbolEqualityComparer.IncludeNullability`. The generator emits one projection type for each
  distinct `T`, and one interceptor method per `T` that carries one `[InterceptsLocation]` per
  call site.
  - **Why nullability is part of the key.** For a generic DTO `PageItem<TValue>`,
    `AliasToBean<PageItem<string>>()` and `AliasToBean<PageItem<string?>>()` are one CLR type, but
    the first has a non-nullable `Value` member (NULL throws) and the second a nullable one. NRT is
    behaviour in Torpor, so they need two projections.
  - The interceptor's signature then carries the call's exact annotations. Merging both into one
    interceptor would warn on the return type's nullability, an error under
    `TreatWarningsAsErrors`.
  - The cost is one more projection per annotation variant actually used. The column-map cache is
    keyed by `TProjection`, so the two never share maps.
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

**Packaging: the generator and the targets must reach every project that calls the API.**

Two layouts reference `Torpor` only transitively:

- (1) a project that references only `Torpor.Npgsql`, as `samples/Ordering/Ordering.App` does;
- (2) spec §6's layout: `App → ProjectReference(Infrastructure) → PackageReference(Torpor.Npgsql)`.

**What NuGet declares.** `Torpor.Npgsql.csproj` references `Torpor` with a plain
`ProjectReference`, so its package declares `<dependency id="Torpor" exclude="Build,Analyzers" />`
(NuGet's default `PrivateAssets` is `contentfiles;analyzers;build`). Layout (2) adds the same
default on the infrastructure's `PackageReference`. By the declarations alone, neither layout gets
the generator.

**What the SDK does (probed on 2026-12-04, SDK 11.0.100).** I used local packages that mimic the
layouts (a package with `analyzers/dotnet/cs/Torpor.Generators.dll` and
`buildTransitive/*.targets`, a wrapper depending on it with `exclude="Build,Analyzers"`, and
`App → ProjectReference → PackageReference` chains). In every layout:

- the consumer imported the `buildTransitive` targets;
- the consumer also received the analyzer, although its `project.assets.json` lists no
  `analyzers` asset for the package. The SDK takes analyzers from every package in the restore
  graph, whatever NuGet's exclusion says.

That flow contradicts the declared exclusion, so Torpor does not rely on it. The SDK could start
honouring the exclusion, and an older SDK may already do so.

**Decision: guarantee it in three places.**

1. **The adapter declares the flow.** `Torpor.Npgsql`'s reference to `Torpor` gets
   `PrivateAssets="none"`, which packs as `include="All"` (checked by packing a probe). Every
   later adapter does the same.
2. **`buildTransitive/Torpor.targets` adds the generator when it is missing.** A target
   `AfterTargets="ResolveLockFileAnalyzers"` adds
   `$(MSBuildThisFileDirectory)../analyzers/dotnet/cs/Torpor.Generators.dll` as an `Analyzer` item
   only when no `Analyzer` item named `Torpor.Generators` exists.
   - Probed on the same layouts plus a direct reference with `ExcludeAssets="analyzers"`: exactly
     one `Torpor.Generators` reached `CoreCompile` in each.
   - An earlier hook, `AfterTargets="ResolvePackageAssets"`, ran before the SDK added package
     analyzers and produced two. So the hook point matters, and the Phase 6 test pins it.
3. **The run-time error names the cause.** The un-intercepted `AliasToBean<T>` throws
   `NotSupportedException`. Besides the escape hatches, it says that the Torpor generator may not
   have run in the calling project, and how to check (the build's analyzer list).

- **The mapping generator** is covered by the same targets. It runs in more projects, but emits
  nothing where there is no mapping (`MappingGenerator` adds the registry only when it found
  entries), so the added reach is harmless.
- **Rejected: a direct `Torpor` reference in every calling project.** It works, but it is a rule
  users forget, and forgetting it fails only at run time.
- Phase 2 makes change 1 and checks the packed nuspec. Phase 6 makes change 2 and 3. Its
  packed-package test covers layouts (1) and (2) with the real packages, and a direct reference,
  asserting that the generator ran exactly once in each.

**Call sites the generator cannot rewrite.**

- **Open generic**: `AliasToBean<X>()` where `X` is a type parameter or contains one anywhere
  (`Envelope<T>`, `T[]`, `List<T>`): a diagnostic. The body of the un-intercepted
  `AliasToBean<T>` throws `NotSupportedException`, naming `T`. The diagnostic and
  the exception name the escape hatches:
  - call `Transformers.AliasToBean<OrderSummary>()` in a caller where `T` is concrete, and pass
    the `ResultTransformer<T>` down to the generic code;
  - or implement `IProjection<T>` by hand and pass `ResultTransformer<T>.Generated<MyProjection>()`.
- **Any reference that is not an invocation** (a method group, as in
  `Func<ResultTransformer<OrderSummary>> f = Transformers.AliasToBean<OrderSummary>;`): a
  diagnostic, with the same escape hatches. `nameof(Transformers.AliasToBean)` is allowed.
- **An invocation Roslyn cannot intercept**: whenever `GetInterceptableLocation` returns `null`,
  for example a call inside an expression tree (`Expression<Func<…>>`). A diagnostic, with the
  same escape hatches. The generator never assumes a location exists.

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
  - A property matched by a parameter is not set again, with one exception: a `required`
    property, when the constructor lacks `[SetsRequiredMembers]`. C# then requires it in the
    object initializer (`CS9035`), so the generated code reads the column once into a local and
    passes it to both the parameter and the property.
  - With `[SetsRequiredMembers]` on the constructor, `required` no longer forces anything, and its
    properties follow the `set`/`init` rules below.
  - Public `set` or `init` properties not matched by a parameter are filled from columns.
- **Missing members** (no column for them):
  - a non-optional constructor parameter throws before the first row, naming it and the returned
    columns;
  - so does a `required` property, and any `init` property;
  - an optional parameter receives its declared default;
  - a `set` property is left as constructed, as in NHibernate (`if (column present) dto.X = …;`
    after construction).
- **Open for Phase 6: representing absent members** (note, 2026-12-05, Phase 3 review).
  - *Decided (2026-12-08, Phase 6):* option 2, `ProjectionColumnMap`, which `Read` now takes
    instead of `ColumnMap` ([ADR-0015](0015-dto-projection-runtime-shape.md), Decision 1).
  - `ColumnMap` cannot say "absent": its constructor rejects negative and repeated reader
    ordinals, and entity hydration keeps that invariant. Yet `Read(reader, ColumnMap, …)` must
    know which optional parameters and `set` properties have no column.
  - Options, to decide before Phase 6's generated `Read` is written:
    1. a presence set from `ProjectionShape`, passed alongside the map;
    2. a separate map type for projections, which allows absent members;
    3. an explicit absent marker inside `ColumnMap` that entity resolution can never produce.
  - Each changes `Read`'s signature or `ColumnMap`'s contract, so the choice is a break marked
    `!`, made before 1.0.
- **Why an `init` property needs its column.**
  - An `init` property can only be set in the object initializer, never conditionally after it
    (`CS8852`).
  - Writing `default` when the column is missing would overwrite the property's initializer. The
    generator cannot reproduce that initializer, which lives in constructor IL and is not in
    metadata (ADR-0003 finding 4).
  - One initializer branch per combination of present columns is exponential.
  - The remaining paths are rejected:
    - `[UnsafeAccessor]` on the backing field: backing fields are not in reference assemblies,
      and a custom `init` accessor has none;
    - `[UnsafeAccessor(UnsafeAccessorKind.Method)]` on `set_X`: it is not proven under Native AOT
      for `init` setters (ADR-0001 proved field access only);
    - `with` on records: one copy per row per missing member.
  - This is part of D6.
- **Member types.**
  - The typed set and the other provider types of ADR-0004 are read directly.
  - Any other type is read through `ValueConversions.Read<T>`: a registered value object
    converts; an unregistered type goes to `GetFieldValue<T>`.
  - **A nullable member `X?`** reads `IsDBNull` first. On NULL it is `null`; otherwise it reads `X`,
    through the typed getter for a provider type, or `ValueConversions.Read<X>`. It never reads
    `X?` through the registry. So `uint?` or `MyEnum?` work (`GetFieldValue<X>`, with `X` known at
    build time) without being in the core's nullable set.
  - A component or ambiguous member, nullable or not, throws in `Validate`, before any I/O (see
    above), not at a row.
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
- The new TORP ids are defined in Phase 6 and recorded here: TORP0045 to TORP0055, listed in
  [ADR-0015](0015-dto-projection-runtime-shape.md), Decision 4, which also records what Phase 6
  observed about the interceptor (a non-generic interceptor of the generic call works; a call in
  an expression tree gets a location, so the generator recognizes it) and about packaging.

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
- `ColumnMap` maps every shape ordinal to a real reader ordinal: non-negative, no two the same,
  enforced by its constructor. Entity hydration relies on that, since an entity needs every mapped
  column. It cannot express an absent column, which Decision 7's projections need for optional
  parameters and `set` properties ("Missing members"). Phase 6 decides how they are represented.
- `IColumnMap` may be implemented outside Torpor. The tests do: a reversed map proves that
  generated code reads every column through the map. It is public contract, like
  `IEntityPersistence`, so a new member arrives only as a default interface member, never as an
  abstract one that would break those implementations. (Note, 2026-12-05, from the Phase 3 review.)
- Native AOT and RyuJIT specialize a generic method per struct `TColumns`. That leaves no runtime
  cost to measure and avoids a second break later. The cost is a second instantiation of the
  hydrate code per entity.
  - *Note, 2026-12-04 (benchmark 0002).* The claim is qualified, not refuted.
    - JIT, in-memory reader: a replica of this shape took about 5 ns more than today's
      `Hydrate(DbDataReader)`, while it neither read nor converted the key. The ordinals reach the
      getters through `columns[i]`, and the inliner decides before they fold to constants, so it
      kept a getter as a call.
    - Native AOT: unmeasured. The only numbers came from a closed-world throwaway program and
      compared unequal work.
    - The session will call `Hydrate<TColumns>` from shared tracker code. That costs 1 to 2 ns per
      row today and should carry over.

    Phase 3 judges `ReadId<TColumns>` plus `Hydrate<TColumns>` against today's `Hydrate` on
    `NpgsqlRowBenchmarks`, under JIT and Native AOT. See `docs/benchmarks/0002-hydration.md`.
  - *Outcome and gate decision, 2026-12-05 (Phase 3, benchmark 0002, "Phase 3: the new hydration
    contract"). Decided by the supervisor under the owner's delegation, and restated after review.*
    - **The first measurement is withdrawn.** It was an earlier version of benchmark 0002's
      section, superseded in the same pull request, and its hand-written baseline
      differed between `main` and the branch. The corrected runs use one baseline. That gives
      three cloud runs each, on x64 under JIT and Native AOT, and two local Native AOT arm64
      pairs.
    - **The gate metric** is P50 against the hand-written `DbDataReader` row of the same run,
      within 2%, with no regression against `main` beyond the measured noise floor. "Within 2% of
      the sealed reader" is informative only: with the identical baseline, hand-written code
      through `DbDataReader` is itself 1.6 to 3.0% from the sealed reader, on `main` too.
    - **`ReadId` plus `Hydrate<OrderedColumns>`, the direct shape, passes:**
      - JIT x64: −1.72, +0.31 and +1.00%;
      - Native AOT x64: −0.42, +1.73 and +0.06%;
      - Native AOT arm64: −0.1 and −0.2%, against +0.4 and +0.8% on `main`.
    - **The direct call over a `ColumnMap` does not pass in two of six runs:** JIT x64 +2.99% and
      Native AOT x64 +2.15%. No query uses it before Phase 5, which benchmarks the tracker path
      over `ColumnMap`.
    - **The session's tracker shape under Native AOT x64 sits at or just over the 2% limit on both
      sides:** +2.55, +2.83 and +1.82% on the branch, against +2.00, −1.59 and +2.05% on `main`.
      On arm64 it is +0.9 and +0.9%, against +0.2 and +1.0%.
      - This is a cost that exists on `main` too. A difference between `main` and the branch is
        not established under the gate metric.
      - Only the demoted ratio-to-sealed metric, compared across sandboxes where identical code
        moves by up to 3.2 points, puts the branch further from the sealed row in every run (about
        6 to 13 ns). That is context, not evidence.
      - It is not isolated: the ILC output was not inspected.
    - **Accepted exception:** that tracker cost under Native AOT x64.
      - The change is accepted because the key is read once, and because `Load` no longer hydrates
        tracked rows: the collation case is correct, and a hit after the second probe saves the
        hydration. The direct shape also passes, and no regression is established.
      - No JIT advantage for the tracker is claimed. `main`'s replica measured 7 to 20 ns over
        Torpor in these runs, against 0.7 ns in Phase 2, and its commit was not kept for a rerun.
      - Exit condition: Phase 5 inspects the ILC output of the tracker's `Load` path on `main` and
        on the branch, names the cause, and fixes it or records that there is no fix, before
        `Materialize`'s shape is fixed. Queries repeat that call per row.
    - **Local JIT gate:** get by id passes. Load-modify-flush passes on the median of four
      interleaved rounds, about 753.7 against 779.1 µs. The rule was changed to the median after
      the run, and rounds 2 to 4 started above the load rule (benchmark 0002, "Local JIT gate").

    So the claim that specialization "leaves no runtime cost to measure" holds for the direct
    shape. For the session's shape under Native AOT it stays open until the Phase 5 item.
  - *Outcome, 2026-12-06 (Phase 5, slice A, benchmark 0004). Decided by the implementing agent
    under the owner's delegation.*
    - **The cause is named: shared canonical code over `TEntity`.** The tracker is compiled once
      for every reference-type entity (`EntityTracker<__Canon, OrderId, OrderSnapshot, __Canon>`).
      Each call into `TPersistence` loads a precomputed slot of the generic dictionary, tests it
      for a fat pointer and calls through it, so the callee is never inlined. ILC's output on
      arm64 and x64 shows the same three slot calls before Phase 3 (`Hydrate`, `IdOf`, `Capture`)
      and after (`ReadId<OrderedColumns>`, `Hydrate<OrderedColumns>`, `Capture`): the generic
      method instantiation adds no lookup. A struct persistence keeps the slot, because the
      constrained call goes through `IEntityPersistence<__Canon, …>`.
    - **Cost:** 1.9 to 3.9 ns per row on x64 and 0.9 to 2.5 ns on arm64 (in-memory reader), 0.4
      to 0.8% of an Npgsql row.
    - **No fix within the contract. Open option for the owner:** a persistence contract whose
      static members do not name `TEntity`, implemented by a generated struct. It removes the slot
      (direct calls, level with exact code, measured on arm64 only; x64: n/a). Benefit: at most
      about 2 ns per row for the query path's `ColumnMap` shape (the canonical overhead; x64
      *shared* minus *exact* 1.9 to 2.4 ns). Cost: breaking `IEntityPersistence` and the
      generator, and changing the tracker. An API redesign, so it is not adopted here; spec §8
      item 9 carries it.
    - **The query path, against plain hand-written code.** Over a `ColumnMap`, probing an
      identity map of 16 other orders, it is +2.9 to +8.8% from hand-written `DbDataReader` code
      by P50 on the branch and +5.6 to +11.2% on `main` (same code), in all twelve cloud runs.
    - **Gate decision (supervisor, under the owner's delegation, 2026-12-06).** A tracked query
      must probe, so the query path is judged against `HandWrittenTracked`, hand-written code that
      looks the key up in a `Dictionary<OrderId, Order>` first, at constant ordinals (accepted):
      ≤2% on P50 in the same run, and no regression against `main` beyond the noise floor. Since
      `6db724f` both maps hold the same 16 seeded orders in every BenchmarkDotNet process.
    - **Verdict (`6db724f`, benchmark 0004, branch only, two runs each): an accepted exception,
      not a pass.** Native AOT misses in both runs (+2.59 and +2.66%, about 13 ns); JIT passes in
      both (+1.27 and −1.60%). Under Native AOT, Torpor's probe costs 31.1 and 29.4 ns against
      24.2 and 17.2 ns for the plain probe, and the `ColumnMap` row sits 6.1 and 1.0 ns above
      constant-ordinal code, so most of the residual sits in Torpor's probe path; why it costs
      more than a plain `Dictionary` probe is not isolated. The probe change of `a98d91b` (an
      inlined `TryFindIndex`, checked on arm64 only) is not shown to reduce the cost. Exit
      condition: slice B's `ColumnMap` variant of the baseline and its probe investigation.
      Phase 3's exception stays accepted with its cause named; the canonical overhead does not
      decide this gate (the path without the probe had no residual).
    - **No regression against `main` (rerun at `3c74ad1`, one run each, same harness on both
      sides):** not established. `TorporMaterialize`'s P50 differs by +18.8 ns (JIT) and −16.3 ns
      (Native AOT), within how far identical rows move between the two sandboxes (up to 24 ns).
      The same code is within 2% of `HandWrittenTracked` on `main`'s sandboxes (−1.29%, +0.98%) and
      outside it on the branch's (+3.41%, +3.04%), so the gate ratio moves 2 to 5 points between
      sandboxes (benchmark 0004).
    - **Phase 5 slice B (2026-12-06, benchmark 0004): inconclusive.** Same-sandbox A/B against
      `main` (`24d4fda`), three rounds each. On the head side `TorporMaterialize` is within 2% of
      both baselines (median of the rounds' ratios against `HandWrittenTrackedColumnMap`: JIT
      −0.56%, Native AOT +0.54%, one Native AOT round at +2.26%; against `HandWrittenTracked`:
      JIT +1.23%, Native AOT +0.04%), and no regression against `main` is found. But on the base
      side the same, unchanged code is +2.47% against `HandWrittenTracked` under Native AOT (ratio
      of the medians; +3.02, +2.85 and +2.47% per round): the
      two builds shift identical rows by different amounts (about 2.3 points between those two
      rows), more than the gate's margin. So the difference to slice A is within same-sandbox
      build noise, and the exception's status stays open. The staged path is reported, not
      gated: +19.1% (JIT) and +21.8% (Native AOT) over `HandWrittenTrackedColumnMap` per row,
      opening and dropping the set on every row.
- **The key is read once.** `Hydrate` receives the identifier and never reads or converts the key
  column again.
  - On `Get(requestedId)`, the map was already missed for `requestedId`. It calls `ReadId`, the
    row's own key.
    - When the row's key equals `requestedId` (one `EqualityComparer<TId>.Default.Equals` call, the
      comparer of the identity map; for `TId : IEquatable<TId>` it calls `IEquatable<TId>.Equals`), the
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
    - A miss calls `Hydrate`. Outside an explicit transaction, `List` and `UniqueResult` stage the
      new entity and publish it only when the call succeeds (Decision 9, "Entity rows are
      staged").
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
  - A DTO needs its non-optional constructor parameters, its `required` properties and its `init`
    properties (Decision 7).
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
  text, and shapes grow with call sites, not with values. A query composed from `SqlFragment` parts
  has one text per combination of parts instead ([ADR-0042](0042-native-sql-parts.md), Decision 6).
- **Bound.** 64 entries per cache, like the `UPDATE` cache. Past it, a map is resolved per
  execution and not cached. The bound guards conditional or future composed text.
- **Validation.** An entry stores the full header: every name, `FieldCount` long. Each execution
  compares it with the reader, O(columns), with no allocation. On a mismatch (for example
  `SELECT *` after a migration) the map is resolved again and replaces the entry. So a schema
  change is resolved once, not on every execution.
- *Decisions, 2026-12-06 (Phase 5, slice A), where the text above leaves room. Decided by the
  implementing agent under the owner's delegation.*
  - **Errors.** A missing or ambiguous column throws `InvalidOperationException`, as Torpor's other
    result-shape errors do (`ScalarColumn`). An ambiguous column throws as soon as it is found and
    wins over missing ones; all missing columns are reported together, with the returned header.
    Why: the user fixes an ambiguity by aliasing first, and one message lists every missing
    column.
  - **What the resolver validates.** `EntityColumnResolver.Validated` checks one entry per shape
    column and every reader ordinal below `FieldCount`, and throws `ArgumentException` or
    `ArgumentOutOfRangeException` like `ColumnMap`'s constructor: a failure there is a matching
    bug, not a user error.
  - **Columns that differ only in case are rejected (2026-12-06, after the second blind review;
    decided by the supervisor).** Result columns are matched ignoring case, so two mapped columns
    of one entity that differ only in letter case (`status` and `Status`, distinct quoted columns
    in PostgreSQL) would claim the same result column. `EntityShape.Create` rejects them
    (`ArgumentException`), and the generator reports them as TORP0026, matching Decision 7's rule
    for DTO members.
  - **Header comparison.** Exact: the same `FieldCount` and the same names, compared ordinally.
    A header that differs only in case resolves again once; that costs one resolution and keeps
    the check a plain comparison.
  - **A failed resolution leaves the entry.** A header that throws (missing or ambiguous) does not
    remove or replace the cached map, so the next execution with the old header still hits.
  - **The bound and stale entries.** Replacing a stale entry never counts against the bound, so a
    full cache still follows a schema change for a cached text. As in the `UPDATE` cache, the
    bound is approximate under concurrent first use.
  - **Where it lives.** `EntityColumnMapCache` (internal, `Torpor.Sessions.Queries`), created by
    `CompiledEntity` from the entity's shape and name, as `CompiledEntity.ColumnMaps`.
    *Moved in Phase 5 (slice B, after the architecture review):* `EntityColumnMapCache` and
    `EntityColumnResolver` live in `Torpor.Sql`, next to `ColumnMap` and `EntityShape`, so the
    session's trackers (`Torpor.Sessions.Tracking`) can hand them out without depending on the
    query namespace.

## Decision 9: `FlushMode`

`FlushMode` (`Torpor.Sessions`) has three values: `Auto` (the default), `Commit` and `Manual`.

- It is a settable property of `ISession`, so it can change mid-session, as in NHibernate
  (observed).
- The setter validates `Enum.IsDefined` (`ArgumentOutOfRangeException`).
- The setter throws on a disposed or discarded session, like every member. *Amended in Phase 4
  (slice C, review):* the getter does not, since reading the mode touches nothing.
- Setting it is allowed while a reader is open, because it does no I/O.

| Mode | Before a native query or command | At `ISessionTransaction.Commit` |
|---|---|---|
| `Auto` | flushes everything: inside the explicit transaction, or in one implicit transaction with the statement (see "Implicit by default, explicit for control") | flushes |
| `Commit` | does not flush | flushes |
| `Manual` | does not flush | does not flush; the changes stay pending |

- **No query spaces.** Torpor does not parse native SQL, so under `Auto` every native statement
  sees every pending change (D1), with or without an explicit transaction (D2). A clean flush
  costs one scan and 0 B (ADR-0004).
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
  `QueryExecution` singleton (table below). `StatementKind` is `Query`, `Stream` or `Command`;
- `BeforeCommit(...)` and `BeforeCommitAsync(...)` run before a commit: `Auto` and `Commit` flush
  the session, `Manual` does nothing.

**Implicit by default, explicit for control (owner, 2026-12-04; D2 option (iii)).**

- **No explicit transaction (the default).** Under `Auto`, `List`, `UniqueResult` and
  `ExecuteUpdate` run their auto-flush and their statement in one implicit transaction, which
  commits when the call succeeds and rolls back when it fails.
  - A failed call leaves no trace: no write committed, and no entity added to the identity map
    (see "Entity rows are staged").
  - A successful call, a read included, commits the auto-flushed writes, as an explicit `Flush()`
    would. Those writes stay committed even if the application fails afterwards.
- **An explicit `BeginTransaction()`** is the option when the user wants control: several
  statements in one unit, or pessimistic control. Then the flush and every statement join that
  transaction, and nothing is implicit. The user's `Commit` or `Rollback` decides.
- **Not in this plan:** `BeginTransaction(IsolationLevel)` and NHibernate's `LockMode`
  (`Get(id, LockMode.Upgrade)`, `session.Lock`, `SetLockMode`), which `ISession` lacks today. They
  are spec §8's "Pessimistic locking and isolation level (NHibernate parity)" item.

| Mode | Any statement, explicit transaction | `Query` (`List`, `UniqueResult`), no transaction | `Stream` (`AsyncEnumerable`), no transaction | `Command` (`ExecuteUpdate`), no transaction |
|---|---|---|---|---|
| `Auto` | `FlushThenExecute` | `FlushWithStatement` | `RejectPendingThenExecute` | `FlushWithStatement` |
| `Commit`, `Manual` | `ExecuteOnly` | `ExecuteOnly` | `ExecuteOnly` | `ExecuteOnly` |

- **`FlushWithStatement`** (named `FlushWithCommand` in round 2; it serves queries too).
  - With no pending write, the statement runs alone in autocommit: one round trip, and no
    transaction is started.
  - With pending writes:
    1. It starts the `ImplicitTransaction` (`EnsureStarted`).
    2. It flushes with the execution `WriteExecutionFactory.For(several, inTransaction: true)`
       picks, so even one write joins the transaction instead of autocommitting.
    3. It runs the statement in that transaction. A query is fully read (`List`, `UniqueResult`)
       before the commit, and its new entities are staged.
    4. It commits.
    5. It accepts the writes (`AcceptWrites()`), as `Session.Flush` does after its commit.
    6. It publishes the staged entities to the identity map, then returns the result.
  - On failure before or at the commit, `ImplicitTransaction`'s rules apply. It rolls back, the
    writes return to pending, and the staged entities are dropped. A failed rollback, or a commit
    whose outcome is unknown, discards the session.
  - **Cost:** one `COMMIT` round trip, plus `BEGIN` unless Npgsql sends it with the first
    statement (measured in Phase 4), and only when writes are pending. A clean session pays
    nothing.
    - *Measured in Phase 4 (slice C), Npgsql 11.0.0, PostgreSQL 17.* `BEGIN` costs no round
      trip: `NpgsqlTransaction.Init` only prepends it (`PrependInternalMessage`), and it leaves in
      the same write as the first statement; `Commit` is its own round trip
      (`ExecuteInternalCommand`). A TCP proxy that counted the client's bursts, sync and async,
      saw: auto-flush of one insert plus a query, 3 round trips (`BEGIN`+`INSERT` | `SELECT` |
      `COMMIT`); the same with `ExecuteUpdate`, 3; an explicit `Flush()` in autocommit and then the
      query, 2; a clean session's query, 1. So option (iii) costs exactly one round trip more than
      an unwrapped flush, and only when writes are pending. Benchmark 0003 records the probe and the
      end-to-end comparison of `UniqueResult<T>` and `ExecuteUpdate` with Dapper, EF Core and
      NHibernate.
  - Sending the writes and the statement as one atomic `DbBatch` would save round trips. It is
    deferred to a benchmark.
- **`RejectPendingThenExecute`** (streams, no explicit transaction). A stream cannot be wrapped
  without holding a transaction open across the enumeration. So with pending writes it throws
  `InvalidOperationException` before any I/O ("pending changes and no transaction: call Flush() or
  open a transaction before streaming"). Without pending writes it streams.

**Entity rows are staged outside an explicit transaction.** `AddEntity<T>()` results of `List` and
`UniqueResult` with no explicit transaction (implicit transaction or autocommit) do not touch the
identity map while rows are read.

- Each row calls `ReadId`, then probes the identity map. A hit returns the tracked instance and
  changes nothing.
- On a miss it probes the call's staging set, so a duplicate row within the result gives the same
  instance. Only then does it call `Hydrate`, capture the snapshot, and stage the entity.
- Only when the call succeeds (all rows read, then the commit and `AcceptWrites()` if an implicit
  transaction ran) are the staged entities added to the identity map as `Loaded`.
- On any failure the staging set is dropped.
- *How staging plugs into the tracker (2026-12-06, Phase 5, slice A; amended after the slice A
  reviews). Decided under the owner's delegation.*
  - **Signature.** `EntityTracker<TEntity>.Materialize(DbDataReader, ColumnMap, out bool added)`.
    It is declared on `EntityTracker<TEntity>`, because `AddEntity<TEntity>()` names no identifier
    type and reaches the tracker through the session's untyped lookup.
    - *Changed on 2026-12-06 (after the second blind review):* it gained `out bool added`, true
      when the row created a new entity, whether tracked or staged. A stream needs it for the
      discard rule above (a driver failure after a new entity discards the session). Accepted
      because it is a by-ref `bool` the closed tracker writes on a path it already takes: no extra
      virtual call, no allocation, and no state left on the tracker between rows. The
      alternatives cost more: a second virtual call per row to ask, or a per-call counter on the
      tracker that every statement would have to reset.
    - *Staging adds no parameter.* Slice B adds a staging set held by the tracker. Staging is per
      call, not per row, so a field set when the call opens and cleared when it ends carries it; a
      parameter would make every row of every query pass state that only changes once per call.
      - *Amended in slice B (after the blind review):* whether a row stages is not inferred from
        the open set, which a nested call of another kind could see. The call that opened it
        reads through `MaterializeStaged` (same signature: probe the map, then the set, hydrate,
        probe the map again, stage), and every other call through `Materialize`, which never
        stages. The choice is a `bool` in the call's `EntityRows<T>`, fixed for the call, so it
        still costs no parameter per row.
  - **A separate set, not a state in `EntityEntryTable`.** Staged rows stay invisible to `Get`;
    `Add` of a staged key throws while the call is open (below). Both run while a reader is open
    (Decision 11). A "staged" entry state inside the table would either expose staged rows to
    `Get` or add a state branch to `Get`'s hit path, and dropping them on failure would break the table's append-only invariant (an index
    stays valid for the session; an entity `Add`ed after the staged rows would sit behind them).
    So the set is its own small collection, discarded whole.
  - **Owner of the set.** The entity statement's `Execute` and `ExecuteAsync` open the set, then
    read the rows inside a `try` whose catch drops the set and rethrows. The open sits before that
    `try`, never inside it. Its `Complete` step publishes the set (after the implicit commit and
    `AcceptWrites()` when there was one). Opening a set while one is already open throws: that
    invariant catches a leaked set at the next query instead of letting two calls share one. A
    commit failure after the statement executed discards the session (`ImplicitTransaction`'s
    rules), and the set goes with it.
  - **A staged key is reserved while the call is open (supervisor, 2026-12-06).** `Add` of a
    staged key throws, as it does for a tracked key ("another instance … is already tracked"):
    NHibernate's rule for saving a second instance of a loaded row (`NonUniqueObjectException`).
    The reservation ends when the call publishes or drops the set, so a failed call leaves no
    trace once it returns. A key added before its row is read is a hit on the map and is never
    staged.
  - **The re-entrancy window during `Hydrate`.** A converter may call `Add` for the row's own key
    while the row hydrates, after the probes missed. So after `Hydrate`, `Materialize` probes the
    identity map again before staging; if the key is now tracked, it throws the same
    "already tracked" error, which drops the set. `Complete` therefore never meets a staged key
    that is already tracked.
  - **`Complete` is all-or-nothing.** It validates every staged key against the map before it adds
    any, then adds them all; and it clears the set in a `finally`, so a publish failure can never
    leave a set open and wedge the tracker. Without staging (slice A, inside an explicit
    transaction) a converter's `Add` during `Hydrate` already makes `AddLoaded` throw "already
    tracked".
  - **Scope.** The design covers one entity type per result, which is all `AddEntity<T>()` gives.
    Several entity types per result (several `AddEntity` calls, or associations) would need a
    per-call set owned by the session and indexed by tracker; that is the extension path, not
    built now.
  - **Re-entrancy: the guard comes first (amended in slice B, after the blind review).** The text
    first relied on the set's "already open" and on the driver (Npgsql has no MARS) to stop a
    converter that calls back into the session while rows are read. That was not enough: a nested
    query with pending writes ran its auto-flush before any open, reused the outer call's implicit
    transaction, and on failure rolled it back and detached it; a converter that caught the error
    let the outer call "commit" nothing and publish. So slice B brings forward the core of
    Decision 11's `OpenReaderGuard`: from before a statement's first driver call until its reader
    closed, a statement execution (checked before its flush hook), a `Get` miss, a flush,
    `BeginTransaction`, and `Commit`/`Rollback` of the user's transaction throw
    `InvalidOperationException` before any I/O. The outer call is never touched: a converter that
    catches the refusal leaves it running with its transaction intact; one that does not fails it
    through its own drop and rollback. "Already open" stays as a second line (a test drives it
    without a session), and its open still sits outside the drop-on-catch block. The commit of a
    call's implicit transaction also throws, and discards the session, when that transaction is
    gone instead of committing nothing silently (`ImplicitTransaction.CommitBegun`).
  - **Cost, to measure in slice B.** A staged miss probes three times: the identity map, the set,
    and the map again after `Hydrate`.
    Slice B measures the staged path against `HandWrittenTracked` (benchmark 0004).
- *Decided in Phase 5 (slice B), where the text above leaves room. Decided by the implementing
  agent under the owner's delegation.*
  - **Where the statement lives.** `AddEntity<T>()` returns `SqlEntityQuery<T>`, which reads rows
    through `EntityRows<T>` (the entity row reader: `Begin` takes the map from
    `CompiledEntity.ColumnMaps`, `Read` calls `MaterializeStaged` or `Materialize`) inside the
    materializers `EntityList<T>` and `UniqueEntity<T>`. Outside an explicit transaction the
    statement is `StagedRows<TResult, TMaterializer>`, which wraps `MaterializedRows` with the open,
    the drop and the publish (`CompletesOnSuccess` true). Inside one it is plain `MaterializedRows`
    (`CompletesOnSuccess` false), so the clean asynchronous path keeps no state machine there.
    Why: the struct statements already compose the run sequence, and the choice is made once per
    call, not per row.
  - **When the choice is made.** At the result method's call, from the session's transaction then,
    the same moment `FlushPolicy.ExecutionFor` reads it, through one predicate
    (`IQueryOrigin.InExplicitTransaction`) that both read, so they cannot diverge. `StagedRows`
    takes the staging protocol from its materializer (`IEntityMaterializer<TResult>.Staging`, a
    narrow `IEntityStaging` of the tracker), so the set it opens is the one the rows stage into.
    The entity-rows factory is a port of its own (`IEntityRowsSource`), received only by the
    untyped query. The untyped and the typed query share the
    command's ownership rules through `OwnedCommand` (Decision 3). (After the architecture
    review.) Under `Commit` and `Manual` with no
    explicit transaction (autocommit) rows are staged too, as the text says ("implicit transaction
    or autocommit").
  - **One set per tracker, reused.** The tracker creates its `StagedEntities` on its first staged
    call and empties it at each publish or drop, instead of allocating one collection per call.
    Why: a get-by-id session never allocates it, and a later call reuses the set's storage,
    allocating only when it stages more entities than any earlier call of the session. Not yet
    measured: the benchmark's `[GlobalSetup]` calls the staged row once, which hides the first
    call's allocations. The cost: a set that grew for a large result keeps its capacity for the
    session's life; sessions are short-lived.
  - **A failed open disposes the command.** The "already open" failure happens before the command
    executes, so `StagedRows` disposes it (`QueryCommand.Abandon`), keeping Decision 3's
    "disposed exactly once". It drops nothing.
  - **The message of a reserved key.** `Add` of a staged key throws `InvalidOperationException`
    ("… is being read by a query of this session; add it after the query returns"), also for the
    staged instance itself. Why: the caller learns why the key is taken and when it frees; the type
    matches the "already tracked" error.
  - **Publishing with no open set throws.** It is a statement bug, not a user error.
  - **Get-by-id does not see the set**, as the text says ("staged rows stay invisible to `Get`").
    A `Get` miss during the read can only come from a converter, and the guard refuses it. The
    publish validation stays as the backstop (a tracker-level test drives it through `Load`).
  - **A failed commit leaves the set open** on the tracker of the discarded session, as the text
    says; every later call of that session throws before reaching it.
  - **The consumed query's message.** "This query was already used: a query executes once, and
    AddEntity hands it over to the query it returns", for a second `AddEntity`, a result method
    after it, and a call after execution alike.

Why staging is needed: a failed statement can leave rows that never existed. A second row may
throw (`NonUniqueResultException`, a converter, cancellation), or an `INSERT … RETURNING` may fail
after some rows were sent. Without staging, those rows would stay tracked as `Loaded` in a session
that remains usable. Staging costs one small collection per call that hydrates a new entity; the
hydration itself is not repeated.

- **Inside an explicit transaction** rows join the identity map as they are read, as `Get` does.
  The rows are what that transaction sees. A rollback discards the session
  (`Session.TransactionEnded`), so no entity of rolled-back data survives in a usable session.
- **A stream outside an explicit transaction cannot stage**: its caller sees each entity before
  the end. A stream runs only in autocommit (it is rejected with pending writes). Its entities
  join as read. If a driver I/O call fails (Decision 10's boundary) after the stream added at
  least one new entity, the session is discarded, because the server statement failed and those
  entities may be rows it rolled back. A client-side failure (a converter, a NULL in a
  non-nullable member) leaves the entities: the statement itself succeeded in autocommit, so they
  are committed rows.

**Why the implicit transaction (rejected alternatives).** A flush outside a transaction commits.
An auto-flush before a read commits the pending writes, as an explicit `Flush()` would; every
option that flushes accepts that on success. The difference is the failure case. If the auto-flush
is not wrapped and the query then fails (a syntax error, a missing DTO column, a failing
`INSERT … RETURNING`), the writes are already committed by a call that failed. That is why
NHibernate never auto-flushes outside a transaction.

| | (i) Flush, reads not wrapped (round 2): rejected | (ii) NHibernate parity, no auto-flush outside a transaction: rejected | (iii) Implicit transaction (accepted) |
|---|---|---|---|
| Read sees the pending changes | yes | no: it reads the database as committed (stale, as in NHibernate) | yes |
| A failed read | leaves the flushed writes committed | writes nothing | rolls back; the writes return to pending |
| Stream with pending writes | flushes and commits, then streams | streams without flushing | throws; without pending writes it streams |
| Extra cost when writes are pending | none beyond the flush | none | one `COMMIT`, perhaps a `BEGIN` |
| Behaves like `ExecuteUpdate` | no | yes (neither flushes) | yes (both atomic) |

- **(i) is rejected** because a read call that fails would leave its auto-flushed writes committed,
  and reads and commands would behave differently. On success, (i) and (iii) commit the same
  writes.
- **(ii) is rejected** because native SQL would then miss pending changes outside a transaction
  and return stale results silently, which the owner wants to avoid (D1).

- **`FlushThenExecute`** (inside the explicit transaction) flushes as `Flush()` does, then
  executes.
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
  the identity map as they are read. A stream outside an explicit transaction that fails at a
  driver I/O call after adding a new entity discards the session (Decision 9, "Entity rows are
  staged").
- *Phase 5 slice B brought the guard's core forward (see Decision 9, "Re-entrancy: the guard
  comes first").* What slice B built, which differs from the text below:
  - `OpenReaderGuard` is a mutable struct held in a field of `SessionConnection` and reached by
    reference (`SessionConnection.Guard`), so it adds no allocation per session. `Session`,
    `SessionTransaction` (which now receives the connection) and the queries reach it through the
    connection; it is not handed to them at construction.
  - Its API is `Enter()` (it checks, then records), `Exit()` and `ThrowIfReading()`; it records
    "a statement executes", not the reader. `QueryCommand` enters before its first driver call
    (before opening the connection) and exits after the reader closed or the command failed. A
    flush enters it for the whole of its writes (`WriteAll`), so a `ToProvider` converter that
    calls back into the session is refused too.
  - Checked before any I/O: a query's result method (with its usage checks, before the token
    check, so it throws from the call and spends the query), `QueryRun` again before the flush
    hook, a `Get` miss (before the command is created or the key bound; from `GetAsync`'s call),
    `Flush`, `BeginTransaction`, `Commit`, `Rollback`, the dispose of an active transaction, and
    the dispose of the session. *Decided:* the session's dispose during a read is refused, not
    deferred: deferring would need a pending-dispose state that every exit path honours, while
    refusing keeps the connection, the user's transaction and `ImplicitTransaction` untouched
    under the running call, so `ImplicitTransaction` can never hold a disposed transaction.
  - The reader itself, and the forced `Close`/`CloseAsync` of a dispose that this text describes,
    arrive with slice C's streams; until then a dispose during a read throws instead of closing.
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
`Torpor.Conversion` (Decision 5); `IColumnMap`, `ColumnMap`, `OrderedColumns`, `ProjectionShape`,
`ProjectionColumnMap` and `ProjectionMember` (the last two *added in Phase 6*, see
[ADR-0015](0015-dto-projection-runtime-shape.md)) are in `Torpor.Sql`.
The public AST nodes (`SqlStatement`, `SqlExpression` and their sealed
subclasses), `ISqlDialect`, `SqlTextWriter` and the internal `EntityStatementSyntax` are in
`Torpor.Sql.Syntax`; `PostgreSqlDialect` and the internal `SqlRenderer` are in
`Torpor.Sql.Dialects`, which depends on `Syntax` and not the other way round (Decision 1). `FlushPolicy`, `StatementKind`, `QueryExecution` and its
strategies (`ExecuteOnly`, `FlushThenExecute`, `FlushWithStatement`, `RejectPendingThenExecute`)
are in `Torpor.Sessions.Flushing`:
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
   *Phase 4 (slice C).* The `QueryExecution` that `FlushPolicy` picks composes around
   `QueryCommand` through three non-generic hooks: `BeforeStatement` (flush, or refuse) returns
   whether it began a transaction around the statement; only then does the caller run
   `AfterStatement` (commit, accept the writes) after the reader closed, or `StatementFailed`
   (roll back, return the writes to pending) on failure. The run sequence is written once in the
   query, generic over a struct statement (`MaterializedRows<TResult, TMaterializer>` or
   `AffectedRows`) and non-virtual, so no virtual generic method is needed. The session reaches
   the policy through `IFlushTarget` and the query reaches the session through `IQueryOrigin`.
   An asynchronous call whose flush completes synchronously and begins nothing returns the
   statement's own task, so a clean session adds no state machine. *After review:* the sequence
   lives in `QueryRun`, which owns the command from the start and ends every successful call with
   the statement's `Complete(TResult)` step, after the implicit commit when there was one, on the
   scoped and the unscoped paths alike; scalars and commands declare it empty
   (`CompletesOnSuccess` is false), so their clean path keeps no state machine. Phase 5's entity
   results publish their staged entities there. *Review round 2:* `Execute` and `Complete` act on
   one statement instance on every path (the sync scoped path takes it by `ref`; the async one
   keeps it as its own local), so state an execution leaves in the struct reaches `Complete`. A
   struct statement's `ExecuteAsync` must set that state before its first `await`: an `async`
   method of a struct works on a copy of `this`. The usage checks of the async result methods (a
   spent query, an unusable session, a type that cannot be read) also come before the token check,
   so they throw from the call even with a token already cancelled.
3. **Materializer per cardinality.** List, unique result and stream, each sync and async, written
   once over `RowReader<T>`. Scalar `UniqueResult<T>` has its own materializer (Decision 6).

*Names in the code (2026-12-06, aligned after the Phase 5 slice A review).* Phase 4 merged items 2
and 3 into one struct per result: `IMaterializer<TResult>` has `Begin(DbDataReader)` (resolves or
validates the column map once per execution, before the first row; the text's `Prepare`) and
`Take(DbDataReader)` (takes one row and says whether to read another; the text's `Read`), and
`MaterializedRows<TResult, TMaterializer>` runs it through a constrained type parameter. The scalar
materializers are `ScalarList<T>` and `UniqueScalar<T>`, and get by id's is `EntityById<TEntity,
TId>`. `RowReader<T>` and `ProjectionRowReader<T, TProjection>` above, and in Decision 7, name the
same roles; Phases 5 and 6 build the entity and projection materializers on `IMaterializer`.

**Cost.** `RowReader<T>.Read` is one virtual call per row, never per column.

- ADR-0004 rejected a virtual call per row for get-by-id and dirty checking.
- Here it buys one set of materializers instead of one per shape.
- Phase 5 benchmarks it against Dapper. A struct reader can remove it if it shows.

## Public contract changes (pre-release, approved by the owner)

Breaks ship as `refactor!:` or `feat!:`, as ADR-0004 did for the binder.

| Type | Before | After | Kind |
|---|---|---|---|
| `ISqlDialect` | `Torpor.Sql.Dialects`; `SelectById`, `Insert`, `Update(EntityShape, …)`; implementable anywhere | `Torpor.Sql.Syntax`; `QuoteIdentifier` plus one `Write(node, SqlTextWriter)` per AST node (double dispatch); still implementable anywhere | break (namespace and members) |
| `Torpor.Sql.Syntax` | n/a | public nodes `SqlStatement`, `SqlExpression`, `SelectStatement`, `InsertStatement`, `UpdateStatement`, `ColumnReference`, `ParameterReference`, `Equality`, `Conjunction`, each created by a validating static factory and with `Accept(SqlTextWriter)`, plus the supporting `Assignment`; no `ORDER BY`/`LIMIT`/`OFFSET` yet | additive; public contract: before 1.0 every node change is a break marked `!` (Decision 1) |
| `Torpor.Sql.Syntax` (`SqlTextWriter`) | n/a | sealed class: constructor `(ISqlDialect, PlaceholderStyle)`, `Dialect`, `Write(string)`, `Write(char)`, `WriteIdentifier`, `WriteParameter(int)`, `ToString()` | additive; public contract (Decision 1) |
| `Torpor.Sql.TableName` (2026-12-08) | the table of `EntityShape` and of every statement node is a `string` | `readonly record struct TableName` (`Schema`, `Name`, `From(name)`, `From(schema, name)`); `EntityShape.Table`/`Create` and the `Table`/factory of the five statement nodes take it | break for `ISqlDialect` implementers, callers of the node factories and of `EntityShape.Create` (generated code follows the generator) |
| `IEntityPersistence` | `Hydrate(DbDataReader)` | `ReadId<TColumns>` and `Hydrate<TColumns>(reader, columns, id)` | break |
| `ISessionTransaction.Commit` | always flushes first | flushes first unless `FlushMode.Manual` | break (behaviour) |
| `ISession` | n/a | `FlushMode`, `CreateSQLQuery`, `PrepareSQLQuery` | additive for callers; breaks other implementations |
| `MappingCatalog` | n/a | `AddStructConversion`, `AddClassConversion`, `AddComponent` | additive; with `Add`, a binary contract with generated code (Decision 7) |
| `Torpor.Sessions.Queries` | n/a | `ISQLQuery`, `ISQLQuery<T>`, `SqlQueryHandler`, `PreparedSqlQuery`, `ResultTransformer<T>`, `Transformers`, `IProjection<T>`, `NonUniqueResultException` | additive |
| `Torpor.Sql` / `Torpor.Conversion` | n/a | `IColumnMap`, `ColumnMap`, `OrderedColumns`, `ProjectionShape`, `ProjectionColumnMap`, `ProjectionMember` (the last two added in Phase 6, see [ADR-0015](0015-dto-projection-runtime-shape.md)), `ValueConversions` | additive; a binary contract with generated code (Decision 7) |
| `Torpor.Npgsql` package | `Torpor` dependency with `exclude="Build,Analyzers"` | `include="All"`: the generator and `buildTransitive` targets reach its consumers | packaging fix (Decision 7) |

Generated code changes with the generator. User code is affected only where it implements
`ISqlDialect` or `ISession`, or calls `IEntityPersistence` directly. In this repository,
`Torpor.Samples.Tests` calls `PostgreSqlDialect.Instance.Update` and is rewritten in Phase 3
(Decision 1).

## Deviations from NHibernate (approved by the owner)

### (a) Behaviour

| # | NHibernate 5.7.1 (observed) | Torpor | Reason |
|---|---|---|---|
| D1 | Inside a transaction, `Auto` flushes before native SQL only when its query spaces (`AddSynchronizedQuerySpace`, `AddEntity`) intersect the pending changes. A plain `CreateSQLQuery(...).List()` or `ExecuteUpdate()` does not flush. | `Auto` flushes before every native statement. | Torpor does not parse native SQL, so it has no query spaces. NHibernate's rule would then degenerate to "never flush" and return stale results silently, which the owner wants to avoid. A clean flush costs 0 B. |
| D2 | Outside a transaction, no mode auto-flushes, not even `Always` (`AutoFlushIfRequired`: "do not auto-flush while outside a transaction"). Its effect: a read never commits anything, at the price of not seeing pending changes. | **Option (iii), accepted by the owner.** Implicit by default: with no explicit transaction, `List`, `UniqueResult` and `ExecuteUpdate` run their auto-flush and their statement in one implicit transaction, so a failure rolls both back and the writes return to pending. `AsyncEnumerable` with pending writes throws (call `Flush()` or open a transaction); without them it streams. Explicit for control: with `BeginTransaction()`, the flush and every statement join that transaction, and nothing is implicit. | Outside a transaction a flush commits. A successful read commits the auto-flushed writes, as an explicit `Flush()` would; the risk is the failure case, where an unwrapped auto-flush leaves writes committed by a call that failed. That is NHibernate's reason never to auto-flush there. (iii) keeps fresh reads (D1), and a failed call leaves no trace: no committed write, and no entity added to the identity map (rows are staged until the call succeeds). Its cost: one `COMMIT` round trip (Npgsql sends `BEGIN` with the first write: measured in Phase 4, Decision 9), only when writes are pending; a clean session pays nothing. A stream cannot be wrapped without holding a transaction open across the enumeration, so that case fails loudly. **Rejected:** (i) flushing without wrapping reads, because a failed read would leave the writes committed and reads would differ from `ExecuteUpdate` (on success, (i) and (iii) commit the same writes); (ii) NHibernate parity, because native SQL would then miss pending changes and return stale results silently. Isolation levels and `LockMode` are spec §8's "Pessimistic locking and isolation level" item. |
| D3 | `FlushMode.Always` exists. | Not offered. | It equals Torpor's `Auto` (D1). It returns with declared query spaces. |
| D4 | After a native statement fails inside a transaction, `Commit` succeeds, `WasCommitted` is `true`, and nothing is committed. | The transaction becomes rollback-only and `Commit` throws. The same holds for `Get` (Phase 2). | A commit must not report success for a transaction PostgreSQL rolled back. This matches ADR-0004's failed-flush rule. |
| D5 | Scalar `UniqueResult<int>` returns `0` for an SQL NULL and for 0 rows. `UniqueResult<int?>` returns `null` for 0 rows. | `UniqueResult<T>` throws on 0 rows or NULL for a non-nullable value type. `int?`, reference types and typed `UniqueResult()` keep NHibernate's `null`. | A silent `0` hides data. `UniqueResult<int>` cannot represent "no value", so it says so. |
| D6 | `AliasToBean` (observed: `AliasToBeanMatching`; source: `SetProperty`): a column with no matching member throws `PropertyNotFoundException`; a member with no column keeps its default; a column matches the member name, case-sensitive first and then ignoring case, never a snake_case form (`placed_label` throws for `PlacedLabel`); an SQL NULL read into an `int` member writes `0`; private members and fields are filled too, and reflection sets `init` properties like any other. | An extra column throws (parity). A `set` property with no column is left as constructed (parity). A non-optional constructor parameter, a `required` property or an `init` property with no column throws before the first row. A column also matches the member's snake_case name. An SQL NULL in a non-nullable member throws, naming the member and the column. Only public members and constructors are used. | snake_case is ADR-0002's column convention, so `placed_at` is the name a Torpor user writes. A silent `0` hides data, as in D5. A missing value for a constructor parameter or a `required` member has no default to fall back to. Generated code cannot set an `init` property conditionally (`CS8852`), and cannot see its initializer to keep it (Decision 7). It reads what metadata shows (ADR-0003 finding 2); private members and fields would need reflection. |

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
| `IResultTransformer` | `ResultTransformer<T>` | A generic abstract class that only Torpor instantiates: typed results, no reflection (Decision 7). |
| `IProjection` (in `NHibernate.Criterion`, a Criteria projection such as `Projections.RowCount()`) | `IProjection<TResult>` | A different concept: it is the row reader of a DTO projection. The name clash is open for the owner to keep or rename before a release. |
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
- after review round 3: `MappingGenerator` (registry emitted only with entries), the `sbyte` entry
  of `NullParameterTypes` and `ATypedNullHasTheTypeOfANonNullValue`, and the NuGet probes of
  Decision 7's "Packaging" (local packages mimicking `Torpor`, an adapter with
  `exclude="Build,Analyzers"`, and `App → ProjectReference → PackageReference` chains, on SDK
  11.0.100);
- `IValueConverter` (`notnull` constraints).
