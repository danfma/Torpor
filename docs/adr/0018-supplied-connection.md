# ADR-0018: A session over the application's connection and transaction

- **Status:** Accepted (2026-12-08) and implemented on branch `feat/provided-connection` (slices 1 to 4; the sample of slice 6 was skipped, see *Amendments*).
- **Date:** 2026-12-08
- **Amends** [ADR-0006](0006-query-runtime-contract.md) (Decisions 9, 10 and 11: who the "user's transaction" is, what a failed statement does inside it, and who owns the connection) and [ADR-0013](0013-multi-tenancy.md) (Decision 1, opening; Decision 2, routing). Their headers should point here once implemented. The public surface grows (`SessionFactory.WithOptions()`, `SessionBuilder`); nothing public is removed or changed, so no commit needs `!` unless the implementation changes an existing public signature.
- **Why now:** the owner approved it for the first pilot: a modular monolith on PostgreSQL 18 that opens its own `NpgsqlConnection`, begins its own transaction, runs `SELECT set_config('app.tenant_id', …, true)` for row-level security, writes an outbox row with raw SQL or Dapper, and wants Torpor's reads and writes in that same transaction.
- **Evidence:** the code at `aeac2fb` (`origin/main`): `src/Torpor/Sessions/{SessionConnection,Session,SessionFactory,ISession,OpenReaderGuard,FlushMode}.cs`, `src/Torpor/Sessions/Transactions/*`, `src/Torpor/Sessions/Flushing/*`, `src/Torpor/Sessions/Writes/{AutocommitOutcome,WriteExecutionFactory}.cs`, `src/Torpor/Sessions/Queries/{QueryCommand,EntityQueryRun}.cs`, `src/Torpor/Sessions/MultiTenancy/*`. One throwaway console probe, not committed, run on 2026-12-08 against `postgres:18-alpine` (PostgreSQL 18.7, arm64) with Npgsql 11.0.0 and NHibernate 5.7.1 (`NpgsqlDriver`, `PostgreSQL83Dialect`, one assigned-`Guid` entity mapped by code). Each fact below is marked **observed** (probe item), **documented** (source) or **reasoned**.

## Context

### Today: the session owns everything

`SessionConnection` takes the provider's `DbDataSource`, creates its `DbConnection` on first use and opens it on first execution (ADR-0006, Decision 3). `OpenFor(command|batch)` sets `Transaction` to the active transaction, if any. `BeginTransaction` creates the driver transaction, and `Dispose` disposes the transaction, then the connection. Everything above it assumes that ownership:

- **The implicit transaction** (`ImplicitTransaction`) begins a transaction around a multi-write flush, or around an auto-flush and its native statement, when the user has none (ADR-0006, Decision 9).
- **The autocommit flush** (`AutocommitStatement`, `AtomicBatch`) writes with no transaction, and `AutocommitOutcome` settles a failure: a write whose outcome is unknown discards the session, so a retry cannot insert twice (the standing rule of ADR-0004/ADR-0006, and `tasks/lessons.md`).
- **The user's transaction** (`SessionTransaction`, from `ISession.BeginTransaction`) is what `Session.InExplicitTransaction` tests. It decides the flush policy's execution (`FlushPolicy.ExecutionFor(kind, inTransaction)`), whether query rows are staged (`EntityQueryRun.Stages`), and whether a flush runs in a transaction (`FlushProfile.InTransaction`). A failed flush or a failed driver call of a statement makes it rollback-only (`Session.FailFlush`, `RollbackOnlyOnFailure` through `IUserTransactionSource.Current`).
- **`OpenReaderGuard`** refuses a statement, a flush, a transaction change or a dispose while a statement of the same session executes (ADR-0006, Decision 11).
- **Tenant routing** (ADR-0013, Decision 2) picks the provider, and so the data source, at `OpenSession(tenant)`.

### What the pilot needs

Torpor's statements must run on the application's connection and join the application's transaction. Torpor must never end that transaction or release that connection, and a failure must never leave the application believing that Torpor's part succeeded.

### NHibernate (the names and semantics we follow)

- **The entry point.** `ISessionFactory.WithOptions()` returns an `ISessionBuilder` with `Connection(DbConnection)`, `Interceptor`, `NoInterceptor`, `ConnectionReleaseMode`, `AutoClose`, `AutoJoinTransaction`, `FlushMode` and `OpenSession()` (**observed**, by reflection). The tenant is set with the extension `Tenant(string | TenantConfiguration)` on the same builder (**observed**, by reflection: `NHibernate.SessionBuilderExtensions.Tenant`). The older `ISessionFactory.OpenSession(DbConnection)` is `[Obsolete("Please use WithOptions instead.")]` (**observed**).
- **What it owns then.** The NHibernate reference documentation, *User provided ADO.NET connection*: "An ISessionFactory may open an ISession on a user-provided ADO.NET connection … The application must be careful not to open two concurrent ISessions on the same ADO.NET connection!" (**documented**). After `Dispose` the supplied connection is still `Open` and the application's transaction still runs a command (**observed**, N4). `ISession.Close()` returns the supplied connection, still open (**observed**, N6). NHibernate does not open a supplied connection that is closed: the first `Get` fails at the driver and the connection stays `Closed` (**observed**, N12).
- **A transaction the application began.** NHibernate has no way to receive a `DbTransaction`: `GetCurrentTransaction()` is `null` in such a session (**observed**, N2). Statements still join the application's transaction, because PostgreSQL's transaction belongs to the connection (**observed**, N1: a flushed insert is invisible to another connection, visible after the application commits, and gone after the application rolls back). But NHibernate does not know it is in a transaction:
  - under `FlushMode.Auto`, neither a native query nor an HQL query flushes a pending `Save` first (**observed**, N8: count 0, both);
  - `session.BeginTransaction()` reaches the driver and fails there: `TransactionException: Begin failed with SQL exception` (**observed**, N3);
  - after the application commits, a `Flush` silently writes in autocommit (**observed**, N10: the row is visible).
- **After an exception.** The reference documentation, *Exception handling*: if the session throws, roll the transaction back and discard the session (**documented**). NHibernate does not enforce it: after a failed flush (duplicate key) the next `Get` reaches the database and fails with `25P02: current transaction is aborted` (**observed**, N11).

### Npgsql 11 and PostgreSQL 18 (what Torpor can rely on)

- **P1.** `NpgsqlTransaction.Connection` is the connection while active, and is still that connection (not `null`) after `Commit` or `Rollback` (**observed**). After `Dispose` it throws `ObjectDisposedException: NpgsqlTransaction` (**observed**). After the connection is closed it is `null` (**observed**, P8). So an ended but undisposed transaction cannot be told apart from an active one through `DbTransaction`.
- **P2.** Setting `DbCommand.Transaction` or `DbBatch.Transaction` to a committed, rolled-back or disposed transaction throws `InvalidOperationException: Transaction is already completed`, before anything is sent (**observed**). A command with `Transaction = null` on that connection then runs in autocommit (**observed**).
- **P3.** Setting a command's `Transaction` to a transaction of **another** connection is accepted, and the command executes on its own connection (**observed**). Npgsql does not check it, so Torpor must.
- **P4.** A command with `Transaction = null` on a connection whose transaction is active runs inside that transaction (**observed**: rolled back with it).
- **P5.** A second command while a reader is open on the same connection throws `NpgsqlOperationInProgressException: A command is already in progress: <sql>` (a `DbException`, not an `InvalidOperationException`) before anything is sent; `State` is still `Open`, and only Npgsql's own `FullState` reports `Open, Fetching` (**observed**).
- **P6.** After a failed statement the transaction is aborted: the next statement fails with `25P02` (**observed**). **`Commit()` of an aborted transaction does not throw, and nothing is committed**: a row inserted before the failure is absent afterwards (**observed**). PostgreSQL turns the `COMMIT` into a `ROLLBACK` and Npgsql reports success.
- **P7.** `BeginTransaction` while one is active throws `InvalidOperationException: A transaction is already in progress; nested/concurrent transactions aren't supported.` (**observed**).
- **P9.** `NpgsqlDataSource.CreateConnection()` returns `Npgsql.NpgsqlConnection`, the same type the application's `OpenConnection()` returns (**observed**).

## Decision 1: the API, NHibernate's builder

```csharp
await using var connection = await dataSource.OpenConnectionAsync(ct);
await using var transaction = await connection.BeginTransactionAsync(ct);

// the application's own statements: set_config('app.tenant_id', …, true), the outbox insert, …

await using (var session = factory.WithOptions()
    .Connection(connection)
    .Transaction(transaction)      // Torpor's addition (Deviation D1)
    .Tenant(tenantId)              // only when the factory requires a tenant (Decision 7)
    .OpenSession())
{
    // Torpor reads and writes
    await session.FlushAsync(ct);  // the last flush is the application's call (Decision 4)
}

await transaction.CommitAsync(ct); // the application ends what it began
```

- `SessionFactory.WithOptions()` returns a new `SessionBuilder` (public, sealed, in `Torpor.Sessions`). Its members return the same builder, as NHibernate's do:
  - `Connection(DbConnection connection)`; `null` throws `ArgumentNullException`.
  - `Transaction(DbTransaction transaction)`; `null` throws `ArgumentNullException`.
  - `Tenant(TenantIdentifier tenant)` and `Tenant(TenantScope scope)` (`null` scope throws `ArgumentNullException`). They select what `OpenSession(tenant)` and `OpenSession(TenantScope.Global)` select today; the last call wins. The builder holds the choice as one internal value, `TenantSelection` (none, a tenant, or global), and maps it to the matching `SessionOpeningPolicy` call (`OpenWithoutTenant`, `OpenForTenant`, `OpenGlobal`) in one `switch`, never as nullable fields tested with `if`.
  - `ISession OpenSession()`.
- A later call to the same member replaces the earlier value (NHibernate's builder does the same). A builder may open any number of sessions; each `OpenSession()` validates what the builder holds at that moment. The builder is not thread-safe.
- A builder with neither a connection nor a transaction opens exactly the session the matching `SessionFactory.OpenSession` overload opens (same policy calls, same exceptions). The existing overloads stay and are not rewritten through the builder.
- `OpenSession()` sends nothing to the database. Its only driver calls are the checks of Decision 2: reading `connection.State` and `transaction.Connection`, and creating and disposing one unopened connection of the provider for the type check. There is no async variant, as there is none for `OpenSession` today.
- Not offered (NHibernate members with no Torpor meaning yet): `Interceptor`, `NoInterceptor`, `ConnectionReleaseMode`, `AutoClose`, `AutoJoinTransaction`, `FlushMode`. The flush mode is set on the session afterwards (`session.FlushMode = …`), as for any session.

A session opened with a connection and a transaction is called a **supplied session** below; every other session is an **owned session**, unchanged by this ADR.

## Decision 2: validation at `OpenSession()`, in this order

Each check throws before the session exists. Tests assert the exception type and the fragment in quotes.

1. **Both or neither.** A connection without a transaction, or a transaction without a connection: `InvalidOperationException`, "supply both the connection and its transaction". A connection without a transaction is refused rather than run in autocommit on a borrowed connection: that mode would need its own rules for the implicit transaction and `BeginTransaction` on a connection Torpor does not own, and the pilot does not need it (Open question 1).
2. **Routing.** A factory created with `TenantIsolation.Database(...)`: `InvalidOperationException`, "cannot use a supplied connection with TenantIsolation.Database". Refused for every scope, tenant or global, before the route is resolved: `IMultiTenancyConnectionProvider.ResolveProvider` is not called (Decision 7).
3. **Tenant**, exactly as `OpenSession()` / `OpenSession(tenant)` / `OpenSession(TenantScope.Global)` decide today, through the same `SessionOpeningPolicy` calls and with the same exceptions and messages (a missing tenant under the column model, an invalid identifier, a tenant on a factory without isolation).
4. **Driver.** `connection.GetType()` differs from the type of a connection created by the provider's `DataSource.CreateConnection()` (created, never opened, disposed): `InvalidOperationException`, "is not a connection of the factory's provider". The check is an internal member of `DatabaseProvider` (for example `bool IsConnectionOf(DbConnection connection)`), since the provider owns the data source. Two things depend on it: the catalog's binder and dialect were compiled for that provider, and `WriteExecutionFactory` memoizes `CanCreateBatch` per provider from a connection of that type (`WriteExecutionFactory.CanCreateBatch`), an answer that holds for the supplied connection only because it has the same type. The probe connection is created on every supplied `OpenSession()`, not memoized: this is the supplied path only, it performs no I/O (P9; the same probe `WriteExecutionFactory.Create` makes), and it keeps the check free of shared state. A wrapped connection (a profiler's) is therefore refused (Open question 4).
5. **Open.** `connection.State != ConnectionState.Open`: `InvalidOperationException`, "the supplied connection must be open". Torpor never opens a connection it did not create (NHibernate does not either, N12, but fails later at the driver; Deviation D3).
6. **Same connection.** `ReferenceEquals(transaction.Connection, connection)` is false: `InvalidOperationException`, "the supplied transaction does not belong to the supplied connection". This catches another connection's transaction (Npgsql would accept it silently, P3) and a transaction of a connection that was closed (`null`, P8). Reading `transaction.Connection` of a disposed Npgsql transaction throws `ObjectDisposedException` (P1); it propagates unchanged. A committed or rolled-back but undisposed transaction passes this check (P1) and is caught at the first statement (Decision 5).

## Decision 3: ownership, the contract

The contract the pilot accepted is kept; nothing in it proved unsound.

- **Torpor never commits, rolls back, closes or disposes what it did not create.** In a supplied session no code path calls `Commit`, `Rollback`, `Dispose`/`DisposeAsync` on the supplied transaction, or `Open`, `Close`, `Dispose`/`DisposeAsync` on the supplied connection, in any outcome: success, failure, cancellation, or dispose of the session (sync and async).
- **The session lives at most as long as the supplied transaction.** The application disposes the session before (or without) ending its transaction. Torpor detects a violation only where the driver does (Decision 5).
- **Torpor never begins a transaction in a supplied session.** `ISession.BeginTransaction()` / `BeginTransactionAsync()` throw `InvalidOperationException`, "the session runs in the application's transaction", before any I/O and before any driver call (so not Npgsql's P7 message). The refusal comes from the user-transaction slot (Decision 6), checked by the session before it asks the connection to begin. The session stays usable: it is a usage error. No nested rule (savepoints) is offered: the application can use its own savepoints, but rolling back to one that covers Torpor's writes leaves the session's snapshots ahead of the database, and the session must then be disposed (documented, not detected). The implicit transaction never begins either (Decision 4).
- **Dispose.** `Dispose`/`DisposeAsync` of a supplied session keeps `OpenReaderGuard`'s refusal while a statement executes (the check in `Session.Dispose`, shared with owned sessions), then marks the session disposed and drops its references to the connection and the transaction without touching them. Afterwards the application's connection is `Open` and its transaction runs commands and commits (scenario 3). Pending changes are dropped: **dispose never writes** (NHibernate parity: closing a session does not flush) and does not throw because changes are pending, since an exception from `Dispose` would replace the one already propagating through a `using` block. The documented pattern is an explicit `Flush` before the application's commit (Decision 4).
- **Two sessions on one connection** are not detected (NHibernate documents the same warning). Each has its own identity map and guard; used one after the other, both work; interleaved readers fail at the driver (P5).

## Decision 4: the supplied transaction is the session's user transaction

From the session's point of view the supplied transaction is "the user's transaction" for its whole life, with one difference: Torpor cannot end it. Everything ADR-0006 decides for the inside of a user's transaction applies unchanged:

- **Flushes join it.** Every flush, of any size, runs as `StatementsInTransaction` or `BatchInTransaction` with every command and batch enlisted in the supplied transaction (`FlushProfile.InTransaction` is true). `AutocommitStatement` and `AtomicBatch` are never chosen, and `ImplicitTransaction` never begins, commits or rolls back (its `EnsureStarted` already skips when the connection is in a transaction).
- **`FlushMode.Auto`** flushes before every Torpor-issued statement that flushes inside a user's transaction today: criteria `List`/`UniqueResult`/`Count`, native `ISQLQuery` queries and `ExecuteUpdate` (`FlushThenExecute`). No implicit transaction is wrapped around them. A `Get` that misses and a lazy load do not flush, as today. This is a deviation from NHibernate, which does not auto-flush there (N8; Deviation D2).
- **The last flush is the application's call.** Torpor never sees the application's commit, so nothing flushes "before commit": `FlushMode.Commit` behaves like `FlushMode.Manual` in a supplied session (it never flushes on its own), and `Auto` flushes only before Torpor statements. The application calls `session.Flush()`/`FlushAsync()` before its commit, in every mode. The modes are not refused: they keep their meaning for Torpor's own statements.
- **The application's own SQL is invisible to Torpor.** Torpor does not flush before Dapper or raw ADO.NET on the same connection. If that SQL must see Torpor's pending changes (for example an outbox row with a foreign key to a row Torpor inserts), the application flushes first, or issues it through `session.CreateSQLQuery`, which auto-flushes. Raw updates to rows the session already tracks are not seen by its identity map (as in NHibernate).
- **Rows are not staged.** Tracked query results join the identity map as they are read (`EntityQueryRun.Stages` is false), as inside a user's transaction.
- **A successful flush is accepted at once.** Entries become clean and in-memory versions advance (ADR-0010, ADR-0016) when the flush succeeds, before the application commits. If the application then rolls back, the session's snapshots describe writes the database does not hold; the contract says the session does not outlive the transaction, and a later statement fails at enlistment (Decision 5). Identity-map hits after that are not detected.

## Decision 5: failures, and the unknown-outcome rule when the application owns the transaction

- **Nothing Torpor writes is durable until the application commits.** There is no autocommit write, so ADR-0004/0006's unknown-outcome rule (`AutocommitOutcome`) never runs in a supplied session: no write can have committed behind a failure. What remains of the rule: **any failure Torpor cannot vouch for makes the session unusable, and the application must roll back.**
- **A failed flush discards the session.** Wherever the code marks a user's transaction rollback-only today, a supplied session is discarded instead:
  - `Session.FailFlush`: **any** exception thrown inside `WriteAll`/`WriteAllAsync`'s `try`, that is from `Guard.Enter()` on. That covers a server error, a lost connection, a timeout, a cancellation, a `StaleObjectStateException`, a tenant ownership refusal, a provider that reports `-1` for a checked write, the connection found no longer open, the enlistment refused (below), and also a client-side failure while a write is prepared or bound (a converter that throws): the flush cannot tell how many earlier writes reached the database.
  - `RollbackOnlyOnFailure` (renamed `UserTransactionOnFailure`, Decision 6): a failed driver I/O call of a `Get` miss, a criteria query, a native query or command, a lazy or batched load.

  After that, every member except dispose throws the "must be discarded" `InvalidOperationException`, and the original exception propagates unchanged. Torpor does not roll back. The message of `Session.MustBeDiscarded()` is generalized, because "after a rollback, or a commit or rollback that failed" is not why a supplied session is discarded: "The session must be discarded: a database call failed inside its transaction, or its transaction rolled back or ended with an unknown outcome, so its tracked entities may no longer match the database. Dispose it and open a new session." (tests match the fragment "must be discarded").
- **What stays usable.** Exactly what leaves a user's transaction committable today stays usable here, and nothing else: a usage error (the guard, `BeginTransaction` refused, an argument error); for **reads only**, a client-side failure before the driver call (preparing or binding the command of a `Get` miss or a query, a converter) and a hydration failure after rows were read (ADR-0006, Decision 10); and a failure raised before the flush's write phase (the cascade pass's validation in `CascadeCollections`, which runs before `Guard.Enter()`). No new classification is introduced.
- **The application must not commit after a Torpor failure.** PostgreSQL aborts the transaction on the first failed statement, and a later `Commit()` reports success while committing nothing (P6). This is documented on `WithOptions`, in the spec paragraph and in the README; Torpor cannot prevent it. The pilot's pattern is `try { …; await session.FlushAsync(); await tx.CommitAsync(); } catch { await tx.RollbackAsync(); throw; }`.
- **A supplied transaction that already ended.** If the application commits or rolls back while the session is alive, the next Torpor statement fails when it is enlisted: Npgsql throws `InvalidOperationException: Transaction is already completed` before sending anything (P2). Torpor does not detect it itself (P1 gives no portable signal) and does not wrap the exception. In a flush it is a flush failure and discards the session. In a read, `OpenFor` runs before the driver call that `RollbackOnlyOnFailure` guards (`QueryCommand.Read` calls `OpenFor` outside the reaction), so the session is not discarded, and every later statement fails the same way. Either way nothing runs in autocommit (unlike NHibernate, N10). This guarantee rests on the driver refusing to enlist a command in a completed transaction, as Npgsql does (P2); it is a driver contract, recorded in the remarks of `DatabaseProvider` next to the existing one about affected rows ("providers must report affected rows").
- **A supplied connection that closed or broke.** The existing check applies: a supplied connection counts as opened from the start, so any statement on a connection that is no longer `Open` throws the existing "opened and is no longer open; a session never reopens it" `InvalidOperationException` before any I/O. As with the enlistment failure, the two paths differ: in a read the check runs in `OpenFor`, outside the reaction, so the session is not discarded; in a flush it runs inside `WriteAll`'s `try`, so the session is discarded.
- **The application's reader open on the same connection.** Torpor's `OpenReaderGuard` only sees Torpor's statements. A Torpor statement issued while the application has a reader open on that connection (an unbuffered Dapper query, or application code run from inside a Torpor callback such as a value converter) is refused by Npgsql with `NpgsqlOperationInProgressException` before anything is sent (P5). Torpor does not detect it (the core cannot read Npgsql's `FullState`); because it is a driver-call failure, the session is discarded (for a read and for a flush alike), although the transaction is not aborted. The reverse, the application issuing SQL inside a Torpor callback while Torpor's reader is open, fails in the application's code with the same exception.

## Decision 6: the design, one ownership strategy, a connection seam and a user-transaction slot

One strategy, chosen once by the composition root (the factory or the builder) when the session opens, gives the session its connection and its initial user transaction. No member of the session branches on "supplied". Names may change in review; behaviour may not.

1. **`SessionOwnership`** (internal abstract class, namespace `Torpor.Sessions`, beside `Session`, because it depends on both the connection and the transactions):
   - `SessionConnection Connect(DatabaseProvider provider)`;
   - `IUserTransaction? InitialTransaction(Action discardSession)`.

   Two sealed implementations: `OwnedBySession`, a stateless singleton (`OwnedBySession.Instance`) that returns `new OwnedConnection(provider.DataSource)` and `null`; and `SuppliedByApplication(DbConnection, DbTransaction)`, one per supplied `OpenSession()`, that returns `new SuppliedConnection(connection, transaction)` and `new SuppliedTransaction(discardSession)`. `SessionFactory.OpenSession(...)` passes `OwnedBySession.Instance`; the builder passes `OwnedBySession.Instance` or a `SuppliedByApplication`. The `Session` constructor takes the ownership and calls both members once.

2. **`SessionConnection` becomes abstract** and moves with its subclasses and `OpenReaderGuard` (which it owns and exposes through `Guard`) to `Torpor.Sessions.Connections`, so the new namespace does not depend back on `Torpor.Sessions`. It does not reference `Torpor.Sessions.Transactions`, as today.
   - A protected constructor `(DbConnection? connection, DbTransaction? transaction, bool opened)` sets the fields. `OwnedConnection(DbDataSource)` passes `(null, null, false)`; `SuppliedConnection(DbConnection, DbTransaction)` passes `(connection, transaction, true)`.
   - The hot members stay **non-virtual** with their current bodies: `CreateCommand`, `CreateBatch`, `OpenFor`, `OpenForAsync`, `Guard`, `InTransaction`, `IsOpen`, `Detach`, `BeginTransaction`, `BeginTransactionAsync`. In a supplied session `BeginTransaction` is never reached: the session refuses first (item 3), and `ThrowIfInTransaction` stays as the backstop because the supplied transaction is active.
   - Only two things are abstract: creating the connection (`protected abstract DbConnection CreateConnection()`, called by `Created()` when `_connection` is null, which never happens in `SuppliedConnection`, whose override throws `UnreachableException`), and releasing (`Dispose`/`DisposeAsync`: `OwnedConnection` keeps today's body; `SuppliedConnection` marks itself disposed and drops both references without calling them).
   - The supplied path then runs the same `OpenFor` code as an owned session after its first open: `Created()` finds the connection, `_opened` is true, the open check runs, and `Transaction` is set to the supplied transaction. `Detach` never clears it, because only `ImplicitTransaction` and `SessionTransaction` call `Detach`, each with its own transaction.

3. **The user's transaction becomes an internal interface**, `IUserTransaction` in `Torpor.Sessions.Transactions`, implemented by `SessionTransaction` and by a new `SuppliedTransaction`. Its members are named for what the session asks, not for one implementation:
   - `void FailedInside()`: a flush or a driver call failed inside the transaction. `SessionTransaction` marks itself rollback-only (today's `MarkRollbackOnly`); `SuppliedTransaction` discards the session.
   - `void RefuseBegin()`: called by `Session.BeginTransaction[Async]` after today's checks, in this order: `ThrowIfUnusable()`, `Guard.ThrowIfReading()`, then `_transaction?.RefuseBegin()`, then (async only) the token check and the connection's begin. `SessionTransaction` throws today's "A transaction of this session is still active; commit, roll back or dispose it first."; `SuppliedTransaction` throws Decision 3's message.
   - `Dispose()`/`DisposeAsync()`: `SessionTransaction` as today; `SuppliedTransaction` does nothing.

   `Session._transaction` and `IUserTransactionSource.Current` are typed `IUserTransaction?`. `BeginTransaction` still creates and returns a `SessionTransaction`, and `ITransactionOwner.TransactionEnded` still compares references. `Session.InExplicitTransaction` and `IQueryOrigin.InExplicitTransaction` are renamed `InUserTransaction` (the supplied transaction is not explicit), the reaction struct `RollbackOnlyOnFailure` is renamed `UserTransactionOnFailure` (it calls `Current?.FailedInside()`, which no longer always means rollback-only), and the docs of `IUserTransactionSource`, `UserTransactionOnFailure`, `EntityQueryRun.Stages` and `FlushPolicy.ExecutionFor` say "the user's transaction (a `SessionTransaction`, or the application's supplied one)". A supplied session starts with `_transaction` set to its `SuppliedTransaction`, so `InUserTransaction` is true for its whole life and Decision 4 follows from the existing code.

**Cost on the owned path, and how we know.** (a) By construction: every per-statement member is non-virtual and unchanged. Per owned session the change adds: one virtual call to create the connection (it replaces the direct call to `DbDataSource.CreateConnection()`), two virtual calls on the shared `OwnedBySession.Instance` at construction (`Connect`, `InitialTransaction`), and one virtual `Dispose` or `DisposeAsync`; per `BeginTransaction`, one null check of the slot; per failure, one interface dispatch (`FailedInside`); per dispose of a `SessionTransaction`, one interface dispatch. No allocation is added: `OwnedBySession` is a singleton, and one `OwnedConnection` replaces one `SessionConnection`. The implementer checks that `OpenFor`, `OpenForAsync`, `CreateCommand` and `CreateBatch` have the same bodies as on `main` and lists the members that became virtual in the commit message. (b) By measurement: the `GetByIdBenchmarks` and `LoadModifyFlushBenchmarks` rows with `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- --filter '*GetById*' '*LoadModifyFlush*' --launchCount 3`. If the cloud sandbox is unavailable, run `scripts/run-benchmarks.sh` with the same filter on both refs in one session and say so. Either way record it in `docs/benchmarks/0012-supplied-connection.md`: allocated bytes per operation must be identical, and a time difference within the measured noise is not a regression. If neither run is possible, write the file as "unmeasured", with argument (a), as `0005`–`0010` did.

## Decision 7: tenancy

- **Column model** (`TenantId(...)` mappings, or `TenantIsolation.Column`): allowed. `.Tenant(tenant)` or `.Tenant(TenantScope.Global)` is required exactly as for `OpenSession`. Torpor's filter, fill and write checks apply unchanged, on top of the application's row-level security. Torpor does not set `app.tenant_id` and does not compare it with its own tenant: keeping both equal is the application's job (Open question 6).
- **No tenancy** (the pilot's shape, `tenant_id` an ordinary column): allowed, with no `.Tenant(...)`. Row-level security is entirely the application's.
- **Routing** (`TenantIsolation.Database`): refused for every scope (Decision 2, check 2). A supplied connection bypasses the route, and Torpor cannot verify that the connection reaches the tenant's database or schema, so allowing it would make routing silently advisory. A global session under routing is refused too: it would talk to whatever the application connected to instead of the template, and keeping one rule is simpler. It can be relaxed later without a break.

## Decision 8: hosting, sync and async

- **Hosting is out of scope.** `AddTorpor` is unchanged; its scoped `ISession` is an owned session. An application that supplies connections resolves the singleton `SessionFactory` and calls `WithOptions()`. `TorporOptions.DefaultFlushMode` does not apply to builder sessions; they start in `FlushMode.Auto`, as `SessionFactory.OpenSession` does.
- **Sync and async** behave identically: every rule above holds for `Flush`/`FlushAsync`, `Get`/`GetAsync`, `List`/`ListAsync`, `Dispose`/`DisposeAsync`, and so on. Every fake-database test below runs both ways (`SessionApi.Sync`/`Async`, as the existing tests do), and so do the PostgreSQL scenarios.

## Decision 9: tests the implementation has

Fake database: `tests/Torpor.Samples.Tests/Sessions/Fakes` (`FakeDatabase` records commands, `Events` and transaction calls) or `tests/Torpor.Tests/Sessions/Fakes` (`ScriptedDriver`); pick per test. The fakes gain, in slice 2 before the first test that needs them, what Npgsql does and they lack: a transaction that records `Commit`/`Rollback`/`Dispose` calls made by anyone; a connection that records `Open`/`Close`/`Dispose` and can be closed by the test; a command and a batch whose `Transaction` setter throws `InvalidOperationException("Transaction is already completed")` for a fake transaction the test completed (P2); a transaction whose `Connection` the test can set to another connection or to `null`. Every test below is written first and seen failing for the stated reason; each rule with a mutation gets that mutation check (the mutation applied, the build at 0 errors, at least one test failing; see `tasks/lessons.md`). "Pin" means the test fixes behaviour that no single local mutation isolates.

| # | Rule | Test (sync and async unless noted) | Mutation that must fail it |
|---|---|---|---|
| T1 | Decision 2.1 | connection only, and transaction only, throw "supply both"; on a routing factory too (2.1 is checked before 2.2) | drop the check |
| T2 | Decision 2.2 | routing factory refuses; a counting `IMultiTenancyConnectionProvider` saw 0 calls; also for `TenantScope.Global` | check after resolving the route |
| T3 | Decision 2.3 | column factory: no tenant throws today's message; with a tenant, the session's `TenantIdentifier` is it and a `Get` binds it | skip the policy |
| T4 | Decision 2.4 | a connection of another `DbConnection` type throws "is not a connection of the factory's provider" | drop the check |
| T5 | Decision 2.5 | a closed connection throws "must be open"; the fake recorded no `Open` | drop the check |
| T6 | Decision 2.6 | a transaction of another connection, and one whose `Connection` is `null`, throw "does not belong" | drop the check |
| T7 | Decision 1 | a builder with neither connection nor transaction opens an owned session (on a provider with `WriteBatching.None` or `InTransaction`, it creates its own connection and begins an implicit transaction for two writes); `Tenant` called twice keeps the last; one builder opens two working sessions (sync only) | pin |
| T8 | Decision 4 | one pending insert, `Flush`: one command, its `Transaction` is the supplied transaction, and no begin, commit or rollback was recorded | construct `SuppliedConnection` without the transaction (the command leaves with `Transaction == null`) |
| T9 | Decision 4 | several writes with a batching provider: one batch, its `Transaction` is the supplied transaction, no begin | same |
| T10 | Decision 4 | `FlushMode.Auto`: `Add`, then a criteria `List`, a native query and an `ExecuteUpdate`: the insert runs once, before the first of them, all enlisted, no implicit transaction; rows of the query are in the identity map (not staged) | start the supplied session with an empty slot (`InitialTransaction` returns `null`) |
| T11 | Decision 4 | `FlushMode.Commit` and `Manual`: no flush before a query; an explicit `Flush` writes | pin |
| T12 | Decision 3 | `BeginTransaction` throws "the session runs in the application's transaction", no driver call recorded, the session still works | `SuppliedTransaction.RefuseBegin` does nothing |
| T13 | Decision 3 | `Dispose`/`DisposeAsync` after a successful flush, after a failed flush (T15's setup), and after a cancelled `FlushAsync`: the fake connection and transaction recorded no `Close`, `Dispose`, `Commit` or `Rollback`; with pending changes no command is sent at dispose | `SuppliedConnection` releases like `OwnedConnection` |
| T14 | Decision 3 | dispose while a statement executes is refused | pin (the guard is shared with owned sessions) |
| T15 | Decision 5 | a flush that fails at the driver: the original exception propagates, the next `Get` throws "must be discarded", no rollback recorded | `SuppliedTransaction.FailedInside` does nothing |
| T16 | Decision 5 | a stale versioned update (0 rows) discards the session | same |
| T17 | Decision 5 | a converter that throws while a flush binds a write discards the session | same |
| T18 | Decision 5 | a read whose driver call fails discards the session | same |
| T19 | Decision 5 | a client-side failure of a read (a converter that throws while binding a `Get`'s key) leaves the session usable | discard on every exception of `QueryCommand` |
| T20 | Decision 5 | the application completes the fake transaction, then a `Get` miss: "Transaction is already completed", the session is still usable for identity-map hits (not discarded); no command ran | pin |
| T21 | Decision 5 | the application completes the fake transaction, then a `Flush` with a pending insert: "Transaction is already completed", then "must be discarded"; no command ran | pin |
| T22 | Decision 5 | the application closes the fake connection, then a `Get` miss: "no longer open", not discarded; a `Flush` with a pending insert in a second session: "no longer open", then discarded; no `Open` recorded in either | pin |
| T23 | Decision 6 | owned sessions unchanged: the existing suite passes untouched except for constructing `OwnedConnection` where tests built `SessionConnection`, and the `using Torpor.Sessions.Connections` and renames that follow | n/a |

## Decision 10: PostgreSQL scenarios (JIT and Native AOT)

A new abstract class in `tests/Torpor.Npgsql.Scenarios` (for example `Sessions/SuppliedConnectionScenarios.cs`), run under JIT by a sealed subclass in `tests/Torpor.Npgsql.IntegrationTests` and under Native AOT by one in `tests/Torpor.Npgsql.AotTests`, as `RowSecurityScenarios` is. It reuses the row-level security fixture of `tests/Torpor.Npgsql.Scenarios/RowSecurity` (`finance.ledger_entries` under `FORCE ROW LEVEL SECURITY`, a `NOBYPASSRLS` non-owner role, `LedgerEntry` from `Torpor.Testing.Publishing.RowSecurity`) and its `[NotInParallel]` grants key. Each scenario runs sync and async. "The application" means plain Npgsql calls in the test.

1. **Commit.** The application opens a connection as the restricted role, begins a transaction and runs `set_config('app.tenant_id', <mine>, true)`. A supplied session then: `Get` of the tenant's seeded row (found) and of a foreign row (null); a criteria `List` over both keys (only the tenant's); `Add` of a new entry; an update of the loaded entry; `Delete` of another seeded entry of the tenant; `Flush`. The application then inserts an outbox row with raw `NpgsqlCommand` on the same transaction (an `outbox` table in the fixture's schema, no RLS; extend the fixture's DDL), disposes the session and commits. A fresh connection (as the owner) sees the insert, the update, the delete and the outbox row.
2. **Rollback.** The same steps up to the outbox insert, then the application rolls back: nothing is visible. Torpor never ended the transaction: after the rollback the session is disposed cleanly (no exception). A variant fails a Torpor flush on purpose (an insert with another tenant's id, refused by the policy with `42501`): the session is discarded, the application's `Commit()` reports success and the outbox row inserted earlier is absent (pins P6 for the documentation), and a rollback instead of a commit is clean.
3. **Torpor disposes first.** After a flush the session is disposed (sync and async); the connection is `Open`, the transaction runs a raw `SELECT` and an insert and commits, and both Torpor's and the raw rows are visible.
4. **The application ends first** (pins P2, which Decision 5 relies on). The application commits; the session's next `Get` miss throws `InvalidOperationException` containing "Transaction is already completed", and no row was written in autocommit.

## Implementation slices (in order; each one green, committed and pushed)

1. **Refactor, no behaviour change.** `SessionConnection` abstract in `Torpor.Sessions.Connections` with `OwnedConnection`; `SessionOwnership` with `OwnedBySession.Instance`; `IUserTransaction` (`FailedInside`, `RefuseBegin`) implemented by `SessionTransaction`; `IUserTransactionSource.Current` and `Session._transaction` retyped; `InExplicitTransaction` renamed `InUserTransaction`; `RollbackOnlyOnFailure` renamed `UserTransactionOnFailure`; `OpenReaderGuard` moved with the connection; the generalized discard message. Tests: the whole suite green, T23. Commit as `refactor(sessions): …`.
2. **The builder and its validation.** The fake extensions of Decision 9 first. Then `SessionFactory.WithOptions()`, `SessionBuilder` with `TenantSelection`, `SuppliedByApplication`, `SuppliedConnection`, `SuppliedTransaction`, `DatabaseProvider.IsConnectionOf`, and the routing refusal in `SessionOpeningPolicy` (for example a virtual `EnsureAcceptsSuppliedConnection()` that `DatabaseOpening` overrides to throw). Tests T1–T7, then T12–T14.
3. **Behaviour inside the supplied transaction.** T8–T11 and T15–T22. Most should pass once slice 2 is in; each is still seen red first (against the named mutation where there is one, or a deliberately broken build) and the evidence kept. The driver contract sentence in the remarks of `DatabaseProvider` (Decision 5).
4. **PostgreSQL scenarios** 1–4 under JIT, then `scripts/test-npgsql-aot.sh` for AOT.
5. **Documentation.** XML docs on `SessionFactory.WithOptions`, `SessionBuilder`, and `ISession` (`BeginTransaction`'s exceptions; the class remarks on disposal and discarding); a paragraph in `docs/specification.md` §4 ("A session over the application's connection and transaction", with the snippet of Decision 1 and the P6 warning); one line in `README.md` *Status*; the header of ADR-0006 and ADR-0013 pointing here; this ADR's status; `docs/benchmarks/0012-supplied-connection.md` (Decision 6). Do not edit `plans/`.
6. **Sample (conditional).** Add one walkthrough step to `samples/Ordering` that opens a connection and a transaction, saves through a supplied session and commits, only if it fits in one new file of about 80 lines and touches no existing step; otherwise skip it and say so in the report. AOT coverage does not depend on it (scenarios 1–4 run under AOT).

## Deviations from NHibernate

| # | NHibernate | Torpor | Why |
|---|---|---|---|
| D1 | No way to pass a `DbTransaction`; the session does not know the application's transaction (N2) | `SessionBuilder.Transaction(DbTransaction)`, required with `Connection` | Torpor must know the transaction to enlist commands (`Transaction` must be set for drivers other than Npgsql, P4 notwithstanding), to auto-flush inside it, to refuse `BeginTransaction` with a clear message, and to fail instead of autocommitting once it ended (N3, N8, N10). |
| D2 | Under `Auto`, no flush before queries in a transaction NHibernate did not begin (N8) | Flushes before Torpor statements, inside the supplied transaction | A supplied transaction is a user's transaction (Decision 4); ADR-0006 already flushes inside one. |
| D3 | A closed supplied connection is accepted and fails at first use (N12) | Refused at `OpenSession()` | Earlier, clearer failure; Torpor never opens what it did not create. |
| D4 | A connection without a transaction is accepted | Refused | Open question 1. |
| D5 | The session stays callable after a failed flush (N11) | Discarded | The standing rule; after a server error PostgreSQL has aborted the transaction anyway (P6), and after a client-side failure the flush may have applied only part of its writes. |
| D6 | `ISessionBuilder` interface with eight members | `SessionBuilder` sealed class with five members | Only what has a Torpor meaning. |
| D7 | Tenancy and a supplied connection combine freely | Routing refused | Decision 7. |

## Consequences

- The pilot runs Torpor and its own SQL in one transaction under row-level security; the limit `RowSecurityScenarios` pins (a transaction-local setting never reaches an autocommit statement) disappears for supplied sessions.
- The application takes on the flush before its commit and the rollback after any Torpor failure. Forgetting the flush loses Torpor's changes silently; committing after a failure commits nothing and reports success (P6). Both are documented, neither is detected.
- Owned sessions are unchanged in behaviour and, by construction, in cost (Decision 6).

## Amendments

Recorded while implementing; none changes a decision's behaviour.

1. **Names.** the design's `OwnedSession` is `OwnedBySession` and its `SuppliedSession` is `SuppliedByApplication` (the body above uses the new names) (review: the old names read as `Session`); the validator of Decision 2.4 to 2.6 is `SuppliedConnectionRules.EnsureUsable` in `Torpor.Sessions.Connections`; `TenantSelection` lives in `Torpor.Sessions.MultiTenancy` and holds a `TenantIdentifier?` (never `default`). `SessionBuilder.OpenSession()` delegates to an internal `SessionFactory.Open(connection, transaction, tenant)`.
2. **The namespace move was done** (`SessionConnection` and `OpenReaderGuard` now live in `Torpor.Sessions.Connections`); the fallback was not needed.
3. **Message capitalization.** The exception messages start with a capital letter ("Supply both the connection and its transaction", "The supplied connection must be open", "The session runs in the application's transaction"); the quoted fragments of Decision 2, 3 and 9 are matched case-sensitively by the tests with that capital.
4. **Routing message.** "The factory cannot use a supplied connection with TenantIsolation.Database: a supplied connection bypasses the tenant's route."
5. **A small change on the owned path** (found by the architecture review): in `BeginTransactionAsync`, `RefuseBegin` runs before the cancellation check, as Decision 6.3 orders it. An owned session with an active explicit transaction and an already cancelled token now throws `InvalidOperationException` ("A transaction of this session is still active…") where it threw `OperationCanceledException` before. Both are usage errors raised before any I/O; no test depended on the order. The message is now one factory, `SessionConnection.TransactionStillActive()`, shared by `SessionTransaction.RefuseBegin` and the connection's backstop.
6. **Benchmark gate (Decision 6b).** `sbx` is not installed in the implementation sandbox, so `scripts/run-benchmarks-cloud.sh` could not run. The fallback of Decision 6 ran with a shorter job than planned; see `docs/benchmarks/0012-supplied-connection.md` for the exact command, every round and the verdict (allocations identical; time not distinguishable from noise).
7. **Slice 6, the sample, was skipped.** The Ordering walkthrough runs hosted steps in one list in `OrderWalkthrough.cs` over scoped sessions, and hosting is out of scope (Decision 8). A step over a supplied session needs the `NpgsqlDataSource` and the factory in the step and a registration in that existing list, which touches an existing file, so it does not meet the condition of one new file that touches no existing step. Scenarios 1 to 4 cover Native AOT.
8. **Left open from the reviews:** `DatabaseProvider.IsConnectionOf` compares the exact type, as Decision 2.4 decided, and creates one connection object per supplied `OpenSession()`; `SessionFactory.Open` still tests the nullable pair (`connection`, `transaction`) with an `if`, where a `ConnectionSelection` value like `TenantSelection` would remove the test (it matters only if Open question 1 adds a mode).

## Open questions (for the owner; none blocks the implementation)

1. A supplied connection without a transaction (NHibernate's common case): autocommit and implicit transactions on a borrowed connection, `BeginTransaction` allowed and owned by Torpor.
2. `ISession.IsDirty()` (NHibernate's name), so the application can assert that nothing is pending before it commits.
3. `FlushMode` on the builder (NHibernate has it), and whether hosting's `DefaultFlushMode` should apply to builder sessions.
4. Wrapped connections (profilers): accept any `DbConnection` and let the binder fail, or unwrap.
5. Savepoints as a nested rule, with the session rolled back to a snapshot.
6. Torpor setting `app.tenant_id` itself from the session's tenant (a provider-level hook), or verifying it.
7. A hosting integration that opens the connection and the transaction per scope and hands both to the scoped session.
