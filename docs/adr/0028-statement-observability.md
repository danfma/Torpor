# ADR-0028: Statement observability: logging, tracing and metrics

- **Status:** Accepted for the confirmed parts (Decisions 1 to 8). The names listed under "Open
  questions" are the recommended defaults this branch implements; the owner may rename them before
  1.0.
- **Date:** 2026-12-11
- **Issues:** [#82](https://github.com/danfma/torpor/issues/82) (logging),
  [#83](https://github.com/danfma/torpor/issues/83) (tracing and metrics).
- **Owner decision (2026-12-11):** `Microsoft.Extensions.Logging`'s `ILogger`, with parameter values
  masked by default and an explicit opt-in to log them, is confirmed.

## Context

Nothing shows which SQL Torpor runs, how long it took, how many rows it touched, or which session
and transaction it ran in. Applications need three views of the same events:

- **Logs** through `Microsoft.Extensions.Logging` (#82): the statement text, its duration, its
  affected rows, its session and transaction. Parameter values are masked unless the application
  opts in. The definitions are source-generated (`[LoggerMessage]`), so they are AOT-safe, and
  nothing is paid when logging is off.
- **Traces** (#83): one `Activity` per statement and one per flush, following the OpenTelemetry
  database semantic conventions; the statement text is opt-in.
- **Metrics** (#83): statements per flush, tracked entities, stale-object failures. No allocation
  when no listener is attached.

### Where every statement passes

A survey of the execution points on `main` (106dfc4) finds two families, and every driver call of a
session belongs to one of them:

1. **`QueryCommand`** (`src/Torpor/Sessions/Queries/QueryCommand.cs`): every read (get by
   identifier, criteria, compiled LINQ, native SQL, collection and reference loads, staged and
   fetching queries, pessimistic locks) and every native non-query (`ExecuteUpdate`, `AffectedRows`,
   the version-only update of `LockMode.Force` in `ExplicitVersionIncrement`). Four methods execute:
   `Read`, `ExecuteAndReadAsync`, `ExecuteNonQuery`, `ExecuteNonQueryAsync`.
2. **The four `WriteExecution`s** of a flush (`src/Torpor/Sessions/Writes/`): `AutocommitStatement`,
   `StatementsInTransaction`, `BatchInTransaction`, `AtomicBatch`, each with a sync and an async
   flavour. `ReturnedVersion` and `WriteExecution.ReadBatchVersions` are helpers they call.

Both families reach the database through the session's `SessionConnection`: each execution calls
`SessionConnection.OpenFor` (or `OpenForAsync`) right before the driver call, which opens the
connection on first use and enlists the command or batch in the active transaction. No single call
both precedes and follows every driver call, so no single method can measure a duration.

The transaction statements (`BEGIN`, `COMMIT`, `ROLLBACK`) are `DbTransaction` calls, not commands.
`SchemaRouteVerification` in `Torpor.Npgsql` probes a tenant schema on a physical connection that
Npgsql opens, outside any session.

### Dependencies today

`Torpor` references no `Microsoft.Extensions` package. ADR-0012 kept hosting out of the core: the
core must work without dependency injection, and `Torpor.Hosting` composes it with the generic host.
`Npgsql` 11.0.0, which `Torpor.Npgsql` depends on, already references
`Microsoft.Extensions.Logging.Abstractions` 11.0.0. `ActivitySource` and `Meter` are in-box
(`System.Diagnostics.DiagnosticSource`).

## Decision 1: the seam is the session connection

`SessionConnection` owns observation. It holds the factory's `StatementObserver` (immutable,
shared by every session of the factory) and, once the first statement is observed, a per-session
`SessionObservation` (ids, the running statement's start time, activity and rows, and the running
flush). Each execution site makes the same calls on the connection, in the same places:

| Call | Where |
| --- | --- |
| `BeginStatement(command)` / `BeginStatement(batch)` | right after `OpenFor`/`OpenForAsync`, before the driver call |
| `RowRead()` | after each row a `QueryCommand` read returned |
| `EndStatement()` (reads), `EndStatement(affected)` (one command), `EndStatement(batch)` (a batch) | after the reader closed, or the rows were captured, before the command or batch is disposed |
| `FailStatement(command or batch, exception)` | in an exception filter (it returns `false`, so the exception is never caught) or the existing catch |

`QueryCommand`'s four methods and the four write executions (eight methods) are the twelve call
sites. Everything else (the decision whether to observe, timing, ids, the log events, activities and
instruments) lives in `src/Torpor/Diagnostics/`. A new execution path must make the same calls; the
unit tests cover each family.

The running statement's state lives on the connection, not in a local, because a session runs one
statement at a time (ADR-0006, Decision 11: a nested statement is refused before `OpenFor`). An
async execution therefore hoists no new local into its state machine. A statement that begins while
another is still recorded (a site that missed its end) ends the old one first, so an activity is
never left running.

**Rejected:** decorating `DbConnection`/`DbCommand`/`DbBatch`. It allocates a wrapper per command,
and it breaks the driver adapters, which cast to their own types (`NpgsqlParameterBinder` requires
an `NpgsqlParameterCollection`). **Rejected:** a `DiagnosticListener` per command, EF Core's style:
it needs a payload object per event, and its consumers are reflection-based.

Not observed: the transaction statements, which are not commands (open question 5), and
`SchemaRouteVerification`, which is not a session statement.

## Decision 2: the core takes `Microsoft.Extensions.Logging.Abstractions`

`Torpor` references `Microsoft.Extensions.Logging.Abstractions` (11.0.1). Its `[LoggerMessage]`
source generator ships in that package, which is what makes the definitions AOT-safe.

Reasons:

- `ILogger` is the port. A Torpor-owned logging interface would duplicate it, and every application
  would need an adapter to reach the logging it already has.
- It works without dependency injection: the application passes any `ILoggerFactory`
  (`LoggerFactory.Create(builder => builder.AddConsole())`, or its own) to the factory. The package
  is an abstraction, not hosting: ADR-0012's rule (no hosting dependency in the core) holds.
- Every PostgreSQL application already carries it: `Npgsql` 11 references it.
- On net10.0 it adds `Microsoft.Extensions.DependencyInjection.Abstractions` and
  `System.Diagnostics.DiagnosticSource` 11.0.1 to the graph (both also already there through
  Npgsql); on net11.0 it adds nothing.

**Rejected:** a Torpor-owned port in the core with the `ILogger` adapter in `Torpor.Hosting`. The
core would then define events, levels and a payload type of its own; the source-generated
definitions would live in hosting, so an application without hosting gets no logging, or writes the
adapter itself; and a port call per statement still needs its own "enabled" check.

## Decision 3: configuration, with and without hosting

A new immutable options record in the core, `Torpor.Diagnostics.SessionDiagnostics`:

```csharp
var factory = SessionFactory.Create(provider, OrderingMappings.AddTo, TenantIsolation.None,
    new SessionDiagnostics
    {
        LoggerFactory = loggerFactory,  // null (the default): no statement is logged
        LogParameterValues = false,     // the default: values are masked
        TraceStatementText = false,     // the default: no db.query.text on activities
    });
```

- `SessionFactory.Create(provider, register, tenantIsolation, diagnostics)` is a new overload; the
  existing overloads use `SessionDiagnostics.None`. `SessionFactory.Diagnostics` returns what the
  factory was built with. Every session of the factory, routed tenant sessions included, uses it.
- The logger is created once per factory, with the category `Torpor.Statements`.
- Tracing and metrics need no configuration: they are on whenever a listener subscribes to the
  `Torpor` activity source or meter (OpenTelemetry: `.AddSource("Torpor")`, `.AddMeter("Torpor")`;
  the names are constants of `Torpor.Diagnostics.TorporDiagnostics`). Only the statement text on
  activities is opt-in.

With `Torpor.Hosting`, `AddTorpor` passes the container's `ILoggerFactory` (resolved with
`GetService`, so a container without logging gets none) and two new `TorporOptions`,
`LogParameterValues` and `TraceStatementText`, both `false` by default. Statement logging is then
controlled the usual way, by the level of the `Torpor.Statements` category.

## Decision 4: log events

All events are `[LoggerMessage]` definitions in `Torpor.Diagnostics.StatementLog`, category
`Torpor.Statements`:

| Id | Name | Level | Message |
| --- | --- | --- | --- |
| 1001 | `StatementExecuted` | Debug | `Executed statement in {ElapsedMilliseconds} ms, {Rows} rows (session {SessionId}, transaction {TransactionId}) [{Parameters}]` + newline + `{Statement}` |
| 1002 | `StatementFailed` | Error | `Failed statement (session {SessionId}, transaction {TransactionId}) [{Parameters}]` + newline + `{Statement}`, with the exception |
| 1003 | `BatchStatementExecuted` | Debug | `Executed batch statement {Position} of {BatchSize} in {ElapsedMilliseconds} ms (the whole batch), {Rows} rows (session …, transaction …) [{Parameters}]` + newline + `{Statement}` |
| 1004 | `BatchFailed` | Error | `Failed batch of {BatchSize} statements (session …, transaction …)` + newline + every statement with its parameters, with the exception |

- **Rows:** for a write and a native non-query, the affected rows as the driver reports them
  (`-1` when it does not); for a read, the rows Torpor read from the reader (a unique result stops
  after the second).
- **Duration:** from right before the driver call to the end of the statement: the reader closed for
  a read, the rows captured for a write. Opening the connection is not included.
- **Session and transaction:** `SessionId` and `TransactionId` are process-wide sequence numbers
  (`long`), assigned the first time a session, or a transaction of it, is observed, so a session that
  is never observed pays nothing. `TransactionId` is `0` for a statement outside any transaction
  (autocommit). The application's supplied transaction (ADR-0018) gets an id like the session's own.
- **Failures** are logged whenever `Error` is enabled, even when the statement was not observed (the
  statement and its parameters come with the call), because a failure is rare and already costs an
  exception. The exception propagates unchanged. A stale write (0 rows) is not a failure of its
  statement: it is logged as executed with 0 rows, and counted by Decision 6.
- **An observer never changes an outcome.** A logger, a listener or an instrument callback that
  throws is ignored: logging must not turn a write that applied into a failure (an autocommit write
  would then be settled as an unknown outcome and discard the session).

### Masking

`Parameters` lists every parameter by its placeholder: `$1`, `$2` for
`PlaceholderStyle.Positional`, `@p0`, `@p1` for `Named`, joined by `, `.

- Masked (the default): `$1=?, $2=?`. Nothing about the value is read, not even whether it is NULL.
- With `LogParameterValues`: `$1='Ada', $2=42, $3=NULL`. Text, characters and GUIDs are quoted
  (a quote doubled); dates and times are quoted in the round-trip format (`'2026-12-11T10:30:00.0000000Z'`,
  a `TimeSpan` in `c`); numbers and booleans are written with the invariant culture; `byte[]` as
  `<16 bytes>`; an array as `{1, 2, 3}`. Reading a value boxes it (`DbParameter.Value`); only an
  application that opted in pays that.

## Decision 5: activities

One `ActivitySource` named `Torpor`, versioned with the assembly.

**A statement** is an activity of kind `Client`. Its operation name is `torpor.statement`; its
display name (the span name) is `db.operation.name`, or `db.system.name` when the operation is not
known. Tags (OpenTelemetry database semantic conventions, stable names):

| Tag | Value |
| --- | --- |
| `db.system.name` | `postgresql` for the core's `PostgreSqlDialect`; omitted for another dialect |
| `db.operation.name` | the statement's first keyword when it is `SELECT`, `INSERT`, `UPDATE`, `DELETE` or `WITH`; for a batch, `BATCH` followed by the common keyword when every statement shares it, otherwise `BATCH` |
| `db.operation.batch.size` | the number of statements of a batch (2 or more) |
| `db.namespace` | the connection's `Database` |
| `db.query.text` | only with `TraceStatementText`: the statement; a batch's statements joined by `; ` |
| `db.response.returned_rows` | a read: the rows read |
| `torpor.rows_affected` | a write or a native non-query: the affected rows |
| `torpor.session.id`, `torpor.transaction.id` | as in the log; the transaction only inside one |
| `error.type` | on failure, the exception's full type name; the status is `Error` with its message |

The statement activity is started in the method that awaits the driver, so it is
`Activity.Current` during the driver call: Npgsql's own activity, when enabled, becomes its child.

**A flush** that sends at least one statement is an activity of kind `Internal`, operation and
display name `torpor.flush`, started before the first write is executed and stopped after the last
one is verified: the statements are its children. Tags: `torpor.session.id`,
`torpor.flush.statements` (the statements sent), and `error.type` on failure. A flush with nothing
to write (an automatic flush before most queries) creates no activity. The cascade pass and the
dirty check before the first write are not inside it.

## Decision 6: metrics

One `Meter` named `Torpor`, versioned with the assembly:

| Instrument | Type | Unit | Recorded |
| --- | --- | --- | --- |
| `torpor.flush.statements` | `Histogram<int>` | `{statement}` | once per flush that sent a statement: how many |
| `torpor.flush.tracked_entities` | `Histogram<int>` | `{entity}` | once per such flush: the entities the session tracked when it ended |
| `torpor.stale_object.failures` | `Counter<long>` | `{failure}` | each `StaleObjectStateException` Torpor raises (a stale write, a stale lock or version check), tagged `torpor.entity.type` with the entity's full type name |

## Decision 7: zero cost when off

"Off" means: the factory has no logger factory, or its `Torpor.Statements` logger is disabled for
`Debug`; no listener subscribes to the `Torpor` activity source; no listener enabled the flush
instruments.

- Per statement, off costs `BeginStatement`'s check (a null check of the logger, or one
  `ILogger.IsEnabled` call, and `ActivitySource.HasListeners()`), one null check per row read, and a
  field check at the end. No `Stopwatch` timestamp, no per-session observation object, no
  allocation.
- Per flush, off costs `ActivitySource.HasListeners()` and two `Instrument.Enabled` reads.
- A stale-object failure reads `Counter.Enabled` before recording.
- Per session, the connection carries two more references (16 bytes on 64-bit).

A listener that subscribes to every activity source counts as attached, even when it samples
Torpor's activities out: `ActivitySource.HasListeners()` cannot tell. TUnit's HTML reporter is such a
listener, so every TUnit test process observes Torpor's statements; some APM agents are others.

**How it is tested.** `tests/Torpor.Allocations.Tests` turns TUnit's HTML reporter off in a module
initializer (`TUNIT_DISABLE_HTML_REPORTER`) and asserts first that the `Torpor` source has no
listener. It then measures, over the scripted driver, a
session's read by identifier and its flush with a factory configured with a disabled logger and no
listener, and asserts that both allocate exactly what the same work allocates with an unconfigured
factory; and that the connection's statement calls allocate nothing when off. A further test
attaches a listener and an enabled logger and asserts that the same work then allocates more, so the
measurement can see the observer at all. The run-time cost (not the allocations) is the
coordinator's local A/B benchmark gate.

## Decision 8: tests

- Unit tests over the scripted driver (`tests/Torpor.Tests/Diagnostics/`): the log text, masking and
  its opt-in, rows, duration, session and transaction ids, failures; one activity per statement and
  per flush, its tags and the opt-in text; the three instruments; an observer that throws leaves the
  outcome alone. Tests that attach an activity listener only sample activities of their own trace;
  the meter tests run alone (`[NotInParallel]`), because a meter listener sees the whole process.
- A PostgreSQL scenario (`tests/Torpor.Npgsql.Scenarios/Observability/`) run both under JIT
  (Testcontainers) and as a Native AOT binary (`scripts/test-npgsql-aot.sh`): the real binder's
  parameters masked and shown, the statement activity's tags, a batch.
- A hosting test: `AddTorpor` hands the container's logger factory and the two options to the
  factory.

## Deviations from NHibernate

NHibernate logs every statement to its `NHibernate.SQL` logger at `Debug`, with parameter values
(`show_sql` writes them to the console). Torpor logs at the same level but masks the values unless
the application opts in (owner decision). NHibernate has no tracing or metrics of its own.

## Consequences

- The core gains one package dependency, already present for every PostgreSQL application.
- Observability is a property of the factory. Changing it means building another factory.
- A new execution path must call the connection's statement methods; a statement that skips them is
  invisible, not wrong.
- Failure logging at `Error` duplicates what an application that logs its own exceptions already
  sees, with the statement added.

## Open questions (recommended defaults implemented)

1. **Names.** `SessionDiagnostics` (the options), `TorporDiagnostics` (the constants), the category
   `Torpor.Statements`, the event ids 1001 to 1004, the instrument names, the custom tags
   (`torpor.rows_affected`, `torpor.session.id`, `torpor.transaction.id`,
   `torpor.entity.type`), the activity operation names (`torpor.statement`, `torpor.flush`).
2. **Levels.** Executed statements at `Debug` (NHibernate's level; EF Core uses `Information`),
   failures at `Error` (EF Core's level). A cancelled statement is logged as a failure too.
3. **`db.system` or `db.system.name`.** The issue names `db.system` and `db.operation`, the names
   before the conventions' 1.30; this branch emits the stable `db.system.name` and
   `db.operation.name` only.
4. **`db.query.text` opt-in.** The conventions recommend collecting parameterized text by default;
   the issue asks for opt-in, which is implemented. Native SQL may hold literals the application
   wrote, which argues for keeping it.
5. **Transactions.** `BEGIN`, `COMMIT` and `ROLLBACK` are not logged or traced. Recommended next:
   one `Debug` event and one activity per transaction, through the same seam.
6. **A duration histogram.** The conventions' `db.client.operation.duration` is not recorded;
   recommended once the A/B gate shows the per-statement timestamp is affordable when only metrics
   listen.
7. **A dialect's system name.** Only the core's PostgreSQL dialect has one; a public
   `DatabaseProvider` property can come with the second dialect.
