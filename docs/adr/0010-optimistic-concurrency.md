# ADR-0010: Optimistic concurrency by a version column

- **Status:** Accepted (2026-12-07), implemented in Phase 4 of `plans/developer-journey-8020.md`. The NHibernate rows marked **observed** were run against NHibernate 5.7.1 (`tests/Torpor.Reference.NHibernate/Versions/OptimisticLockingReference.cs`, 8 tests, all passing).
- **Date:** 2026-12-07
- **Amended by** [ADR-0019](0019-unidirectional-one-to-many.md), Decision 6: Decision 3 no longer applies to versioned entities only; every `UPDATE` and `DELETE` checks its affected rows and a 0-row write throws `StaleObjectStateException`, version or not.
- **Builds on** [ADR-0002](0002-mapping-dsl.md) (the mapping DSL), [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (flush, write executions, failure and discard rules), [ADR-0007](0007-session-delete.md) (`Delete`; a 0-row `DELETE` was silent) and [ADR-0009](0009-one-to-many.md) (a collection change does not bump the owner; decided here, Decision 5).
- **Amends** ADR-0004 (the header of ADR-0004 points back here): a write execution learns how many rows each versioned write affected. `IEntityPersistence` gains two `static abstract` members, `BindVersion` and `AdvanceVersion`, and `EntityShape.Create` an optional version column, so every implementer changes and the commits are marked `!`. `EntityStatementSyntax.Update` and `Delete` gain the version predicate; no AST node and no `ISqlDialect` member is added.
- **Amended by [ADR-0016](0016-database-generated-version.md) (2026-12-08):** a database-generated version (`Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always)`) beside the counter; `Version` returns `VersionMapping<T>` (no `ConvertedBy`), TORP0038 loses its converter branch, and writes of such a version return it through `RETURNING`. It answers Open question 1 for `xmin`.
- **Amended by [ADR-0020](0020-pessimistic-locking.md) (2026-12-08):** Open question 5, the `Lock` half: `ISession.Lock(entity, LockMode)` and `Get(id, LockMode)` verify a tracked entity's version under a row lock (`SELECT key … WHERE key AND version … FOR UPDATE`), and `IEntityPersistence` gains `MatchesRowVersion` *(renamed from `HasRowVersion` on 2026-12-10)*, which compares a row's version column with the entity's.
**Amended by [ADR-0024](0024-owner-version-on-collection-change.md) (2026-12-09): Decision 5 and its deviations row "Collection change of a versioned owner" are **superseded**: a membership change of a loaded, versioned owner now increments and checks the owner's version, in a guard sent before the rest of the flush; its Open question 2 is answered.
- **Amended by [ADR-0030](0030-converted-versions.md) (2026-12-11):** a counter may be `int?`, `long?` or a struct converted to `int` or `long` (`ConvertedBy`); a null counter means "not persisted yet", is inserted with the seed `1` and holds it after the flush.
- **Risks addressed:** specification §8 item 2 (`Version` without polluting the domain).
- **Evidence:** the code at `4be3533`: `src/Torpor/Mapping/ClassMapping.cs`, `src/Torpor/Sql/EntityShape.cs`, `src/Torpor/Sql/Syntax/EntityStatementSyntax.cs`, `src/Torpor/Sessions/EntityStatements.cs`, `src/Torpor/Sessions/Writes/*`, `src/Torpor/Sessions/Tracking/EntityTracker.cs`, `src/Torpor/Sessions/Session.cs` (`WriteAll`, `FailFlush`), `src/Torpor.Generators/Mapping/*`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0037 in the mapping generator, TORP0032 in the domain one), `samples/Ordering/*`, `tests/Torpor.Samples.Tests/Sessions/Fakes/*`. NHibernate behaviour was observed with `tests/Torpor.Reference.NHibernate` (a `Ledger` with an `int` version by field and an inverse bag of `Entry`, statements recorded through an `IInterceptor`).

## Context

Two sessions can load the same row and both write it; the second silently overwrites the first. `Order` in the sample already inherits a `_version` field that the persistence layer is meant to maintain (spec §8 item 2), but today it is an ordinary column: nothing increments it and nothing checks it.

Facts that shape the design:

- **The domain must not change.** The version is a private field (or an auto-property) the entity exposes read-only; Torpor reads and writes it through the same accessors as every other member (ADR-0001).
- **The AST needs no new node.** Assigning a bound parameter and comparing a column with a bound parameter are `Assignment` and `Equality`; NHibernate also binds the new version (**observed**: `update ledgers set version = ?, name = ? where id = ? and version = ?`), so a third-party dialect has nothing to implement.
- **A flush may be one statement or one batch** (ADR-0004). Npgsql reports the rows each batched command affected in `DbBatchCommand.RecordsAffected`; the flush already walks the writes in the order it adds the commands.
- **A zero-row write is not a driver failure.** The classifiers of ADR-0004 see only exceptions, so nothing in the unknown-outcome rule applies unless the flush has already committed other writes.

## Decision 1: the mapping DSL

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        // ...
        Version<int>("_version").DeclaredOn<VersionedEntity>();   // a private field, by name
        // or, for an auto-property of the entity:
        // Version(order => order.Revision);
    }
}
```

- **Name: `Version`**, NHibernate's (`<version>`, mapping-by-code's `Version`). Two overloads like `Field`/`Property`: `Version<TVersion>(string field)` and `Version<TVersion>(Func<TEntity, TVersion> property)`. Both return `ColumnMapping<TVersion>`, so `.Column(...)` and `.DeclaredOn<T>()` work and the column defaults like any other member (`_version` → `version`).
- **`TVersion` is `int` or `long`**, non-nullable, no converter. **Value-object versions are not supported**: a version is an arithmetic counter the persistence layer owns, and a type with its own factory and validation invites the domain to set it. `ConvertedBy` on a version is rejected (**TORP0038**, with a wrong type). A timestamp version (`DateTimeOffset`) is left for later (Open question 1).
- **At most one `Version` per entity** (**TORP0039**). A member mapped by `Version` and by `Field`, `Property` or `Id` as well is the existing duplicate-member error (TORP0008), so there is no separate "version on an unmapped member": `Version` *is* the mapping, and a field or property that cannot be found fails as `Field`/`Property` do (build for a property, `Verify()` for a private field).
- **Initial value: the insert writes the member's current value**, which is `0` for a new entity. NHibernate seeds `1` whatever the member holds (**observed**: a new `Ledger` is stored with `version = 1`). Torpor does not overwrite the member: it is the domain's own default, and a reader of the table sees `0` for "never updated". Listed as a deviation.
- **Overflow wraps.** The next version is `unchecked(version + 1)` in the generated code, in the bound parameter and in the member alike, so a version at `int.MaxValue` wraps to `int.MinValue` consistently in memory and in the database and the next write still matches (equality, not order, is what the check uses), whatever `CheckForOverflowUnderflow` the user's project has. A `long` version cannot realistically wrap; an `int` one needs 2^32 updates of one row.
- **The version is not dirty-checked.** `Changes` never reports it, so an entity changes only when a real column does, and an entity whose only difference is its version is not written.

## Decision 2: the statements and the in-memory value

- **`UPDATE`**: `SET <changed columns>, version = $n WHERE <key> AND version = $m`. The new value (`old + 1`) and the old one are bound parameters; the version assignment is last in the `SET` list and the version comparison last in the `WHERE`, so parameter order is: changed columns in ascending ordinal order, the new version, the key, the old version. `Update` rejects the version ordinal in the changed set, as it rejects a key ordinal.
- **`DELETE`**: `WHERE <key> AND version = $n`, bound by `BindVersion` after the tracked key.
- **`INSERT` is unchanged**: it binds every column, the version included.
- **After success** the session writes `old + 1` into the entity's member (`AdvanceVersion`) when it accepts the writes, before it captures the snapshot, so the next flush checks the new value. Nothing is written into the member before the flush succeeds, so a failed flush leaves every in-memory version as it was (NHibernate's value after a failed flush is also the old one, **observed**: 5 after a stale update of a row seeded with 5).
- **`BindVersion` and `AdvanceVersion` are empty for an unversioned entity**, which the JIT inlines away; the shape tells the statements whether a version exists. An unversioned entity renders the same SQL as before (the golden statements do not change).

## Decision 3: a stale write is `StaleObjectStateException`

- A versioned `UPDATE` or `DELETE` that affects 0 rows throws **`Torpor.Sessions.StaleObjectStateException`** (NHibernate's name, **observed** to be thrown for a stale update, a stale delete and a delete of a row another session already deleted). It derives from `InvalidOperationException` like `ObjectNotFoundException`, with `EntityType` and `Identifier`, and a message naming the type and the identifier: `The 'Ordering.Domain.Orders.Order' with identifier '…' was updated or deleted by another session, or no longer exists: its version no longer matches the row.`
- **The provider must report affected rows.** The check needs the count: `ExecuteNonQuery`'s result for one command, `RecordsAffected` for a batched one. A driver that reports -1 (no count) would silently disable the check, so for a checked write a negative count throws an `InvalidOperationException` saying the provider did not report affected rows; it is a contract violation of `DatabaseProvider`, documented there, not a stale write, and it does not name a known outcome. The execution has already sent the write, so it may have applied: the check runs outside the failure settling of ADR-0004, the session is not discarded, and the write stays pending. The caller should discard the session; the next flush would resend it and a stale write would follow. Settling this as an unknown outcome is not done, because a driver that breaks the contract is a defect to fix, not a runtime state to recover from.
- **Unversioned entities keep the silent 0-row behaviour** of ADR-0007; nothing in an unversioned flush looks at the affected rows.
- **How the flush finds the statement.** A tracker tells whether a write is checked (`ChecksRows(kind)`: its entity type has a version and the kind is not an insert) and builds the exception for it. One command: the execution compares the `ExecuteNonQuery` result. A batch: `Fill` records the position of each checked write (an allocation only when one exists) and, after `ExecuteNonQuery`, the execution reads `batch.BatchCommands[position].RecordsAffected`. A stale write names its own entity.
- **A flush with a checked write must be able to roll back.** A batch outside any transaction is atomic only for failures: a stale write is 0 rows, not an error, so the other writes of the batch would already be committed. The session therefore sends a flush of several writes through the implicit transaction (`BatchInTransaction`, the path an explicit transaction takes, whatever the provider's batching) when one of them is an update or a delete of a versioned type. The test is skipped altogether in a session that has no versioned tracker, and when the provider would not pick an atomic batch for several writes outside a transaction (`WriteExecutionFactory.NeedsCheckedWriteLookahead`: `None` and `InTransaction` batching never choose between the two executions by it), and otherwise costs one lookahead over the pending updates and deletes of versioned trackers (`PendingWriteCursor.HasCheckedWrite`); an insert-only flush stays atomic, and so does any flush of unversioned entities. The price is a begin and a commit per such flush. A single write stays autocommit: its 0 rows leave nothing to undo. The choice lives in `WriteExecutionFactory.For(FlushProfile)`, whose profile (`Several`, `InTransaction`, `HasCheckedWrite`) the session fills; `Session` no longer decides between executions. `AtomicBatch` cannot receive a checked write by construction (trackers are registered before the writes of a flush, and the lookahead sees every pending one), so it carries no row check: if one arrives it throws an internal-invariant `InvalidOperationException` before anything is sent.

## Decision 4: how a stale flush leaves the session

ADR-0004's rules apply unchanged, with one classification:

- **The outcome of a stale write is known**: nothing was written for it, and the flush as a whole is rolled back (implicit transaction) or is a single statement (autocommit). So the session is **not** discarded by the unknown-outcome rule; the stale exception is raised after the statement's `Settle` step, not through it.
- **Writes return to pending** (`RejectWrites`), the user's transaction is made **rollback-only**, an implicit transaction is rolled back (what `WriteAll` already does for any failure). In-memory versions are untouched (Decision 2).
- **After a stale exception the session must be discarded by the caller, as in NHibernate** (its session is unusable after an exception). Torpor does not enforce it, to keep the ADR-0004 rule single (a discard means the outcome is unknown), so what remains is plain, not usable:
  - The entity stays dirty and stale and its write stays pending. Under `FlushMode.Auto`, every later `Flush`, native query or command, and commit flushes first and throws again (pinned by a test). Under `FlushMode.Commit`, a stream is refused while writes are pending (`RejectPendingThenExecute`) and the commit flush throws again. `Get` of the entity returns the stale instance.
  - What still works: the in-memory entities (nothing was changed), reads that do not flush, disposing the session, and a flush after something outside the session made the row match again (the tests retry a flush that finds the row).
  - **The recovery is a new session**, which reloads the row at its current version; the exception's documentation says so.
- **The only discard** would be an `AtomicBatch` with a checked write, which cannot happen (Decision 3).

## Decision 5: collections do not bump the owner's version (a deviation, observed) — superseded by [ADR-0024](0024-owner-version-on-collection-change.md)

NHibernate **observed**: adding an entry to, or removing one from, an inverse bag of a versioned owner updates the owner (`update ledgers set version = ? … where id = ? and version = ?`), because `optimistic-lock` defaults to true for a collection, and it bumps it in memory (5 → 6) and in the database. Torpor does **not**: a membership change writes the children's rows only. Reasons: the owner row is unchanged, so a version bump is an extra `UPDATE` per flush, and an owner-only `UPDATE` with no changed column needs a statement shape the entity statements do not have; the children's foreign keys already protect integrity. The cost: two sessions adding lines to one order do not conflict, and neither does one adding a line while another reads the order's total. An owner that needs the check changes a column of its own in the same unit of work. It is recorded here and in the Phase 4 summary; Open question 2 holds the bump for later.

## Decision 6: diagnostics

| Id | Meaning |
|---|---|
| TORP0038 | The version member is not a non-nullable `int` or `long`, or `Version` is combined with `ConvertedBy` |
| TORP0039 | An entity declares more than one `Version` |

Both are mapping-generator errors, added to `AnalyzerReleases.Unshipped.md`. `Verify()` probes the accessor of the version like any member.

## Tests the implementation has

- **Fake database** (`SessionVersioningTests`): an update sends the version in `SET` and in `WHERE` with the right parameters; the in-memory version is incremented after the flush and not before, nor after a failed one; a delete carries the predicate; a 0-row update and a 0-row delete throw `StaleObjectStateException` naming the type and identifier, in sync and async, in autocommit, in an implicit transaction and in an explicit one (which turns rollback-only); the writes stay pending and a native statement after a stale flush throws again; a batch of several writes with one stale statement is sent in a transaction, names the stale entity and rolls the others back; an unversioned entity with a 0-row update and delete stays silent; a collection membership change sends no owner update.
- **Statement syntax** (`EntityStatementSyntaxTests`): the versioned update and delete text, the unversioned ones unchanged.
- **Generator** (`VersionMappingTests`): the emitted shape, changes and binding for a field, a property and a `long`; TORP0038 (and nothing else is reported: an invalid version is emitted as a plain member) and TORP0039; the version excluded from `Changes`.
- **PostgreSQL scenarios**, JIT and Native AOT (`NpgsqlScenarios`): two sessions update one row and the second fails; a stale delete fails; the version increments in the database across flushes; a flush with a stale and a fresh write leaves the fresh one unwritten.
- **Mutation:** removing the version predicate from the `UPDATE`/`DELETE` syntax makes the concurrent-update scenario and the fake-database predicate test fail (checked by hand, 0 build errors before the run, then restored).

## Deviations from NHibernate

| Topic | NHibernate | Torpor |
|---|---|---|
| Initial version | seeds `1` | the member's current value (`0` by default) |
| `SET version` | the new value bound | the new value bound (same); `old + 1` computed by the session |
| Collection change of a versioned owner | bumps the owner (**observed**) | ~~does not (Decision 5)~~ superseded: it does, in a guard (ADR-0024) |
| After a stale exception | the session is unusable | the same in effect: not discarded by Torpor, but its writes stay pending and fail again; the recovery is a new session (Decision 4) |
| Version types | `int`, `long`, `short`, timestamps, `byte[]` | `int` and `long` |
| Flush of several writes with a versioned update or delete | batch per the driver | in the implicit transaction (Decision 3) |
| Optimistic lock by all columns (`optimistic-lock="all"`/`dirty`) | supported | not supported |

## Open questions

1. **A timestamp or trigger-maintained version** (`DateTimeOffset`, a trigger-set column). Recommended: not before a real need. PostgreSQL's `xmin` is decided in [ADR-0016](0016-database-generated-version.md) (a database-generated `Version<uint>`, equality only, wraparound-safe).
2. **Bump the owner on a collection change.** Recommended: add it as `OneToMany(...).OptimisticLock(false)`-style opt-in/out only when a model needs it, with the version-only `UPDATE` shape; do not make it the default.
3. **The lookahead of Decision 3 recomputes dirty checks** of the versioned trackers' loaded entities in a flush of several writes. Recommended: measure it with `--compare main` (load-modify-flush) before optimising; `docs/benchmarks/` records the result if it matters.
4. **Enforcing the discard after a stale write.** Recommended: keep it documented, not enforced (Decision 4); revisit if a user reports silent re-staling.
5. **`Lock`/`Refresh`-style explicit version checks** and a `Version` that the domain may read through a typed accessor (spec §8 item 7).
