# Concurrency: versions and locks

Two sessions that load the same row and both write it must not silently overwrite each other.
Torpor offers optimistic concurrency, with a version column, and pessimistic locks, with
`LockMode`.

## Every update and delete checks its row

Every `UPDATE` and `DELETE` a flush sends checks the rows it affected, versioned or not. No row
throws `StaleObjectStateException`: the row was deleted, changed (its version no longer matches),
or is hidden from the session by row-level security
([ADR-0019](../adr/0019-unidirectional-one-to-many.md), Decision 6).

After a `StaleObjectStateException` the write stays pending and the entity stays stale: the next
flush throws again. Dispose the session and redo the unit of work in a new one, which loads the row
at its current version ([ADR-0010](../adr/0010-optimistic-concurrency.md), Decision 4). Inside a
transaction, the transaction is rollback-only.

## A version counter

`Version<int>`, `Version<long>`, their nullable counterparts (`int?`, `long?`), or a struct value
object converted to `int` or `long` via `.ConvertedBy<TConverter, TProvider>()` (or
`.ConvertedBy<TConverter, TDomain, TProvider>()` when nullable, [ADR-0030](../adr/0030-converted-versions.md))
maps a counter the session increments on each update ([ADR-0010](../adr/0010-optimistic-concurrency.md)).
The domain only reads it:

```csharp
// samples/Ordering/Ordering.Domain/Versioning/VersionedEntity.cs
/// <summary>Base class of versioned entities; the persistence layer maintains the version.</summary>
public abstract class VersionedEntity
{
    private int _version;

    public int Version => _version;
}
```

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs
Version<int>("_version").DeclaredOn<VersionedEntity>();
```

The insert writes the member's value (0 for a new entity with a non-nullable counter), or seed `1` when a nullable
counter is `null`: `null` means "not persisted yet", and the session fills the member (through any
converter) only after the flush is accepted so a failed flush leaves it `null`. Each update sends
`SET ..., version = old + 1 WHERE id = ... AND version = old`, and each delete checks the version
too. Updating, deleting, `LockMode.Force`, or matching a row while a nullable version is `null`
throws `StaleObjectStateException`, and schema validation still expects the database column to be
`NOT NULL` (Torpor never stores NULL in a version column). After the flush succeeds, the member
holds the new value; a failed flush leaves it as it was.

Two sessions, one row:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, RefuseAStaleUpdate
winner.Annotate("Updated first");

await first.FlushAsync(cancellationToken);

Expect.That(
    winner.Version == 1,
    $"The first update should have made version 1, not {winner.Version}."
);

// ...

loser.Annotate("Updated second");

try
{
    await second.FlushAsync(cancellationToken);

    throw new ExpectationFailedException("The stale update was not refused.");
}
catch (StaleObjectStateException stale)
{
    Expect.That(
        stale.EntityType == typeof(Order),
        "The refusal names another entity type."
    );
    Expect.That(
        stale.Identifier.Equals(contested.Id),
        "The refusal names another order."
    );
}
```

## PostgreSQL's `xmin`

A table with no version column can use PostgreSQL's `xmin` system column, which changes on every
write of the row ([ADR-0016](../adr/0016-database-generated-version.md)). Map it as a generated
`uint`, `uint?`, or a struct value object converted to `uint`
([ADR-0030](../adr/0030-converted-versions.md)):

```csharp
// samples/Ordering/Ordering.Persistence/Customers/CustomerMapping.cs
Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);

// tests/Torpor.Npgsql.Scenarios/RowVersions/ConvertedVersionMappings.cs (converted nullable xmin)
Version<RowVersion?>("_version")
    .Column("xmin")
    .Generated(VersionGeneration.Always)
    .ConvertedBy<RowVersionConverter, RowVersion, uint>();
```

```csharp
// samples/Ordering/Ordering.Domain/Customers/Customer.cs
// PostgreSQL's xmin, set by the database on every write (ADR-0016). The table has no version column.
private uint _rowVersion;
```

The insert does not write it; each insert and update reads the new value back with `RETURNING`,
filling a nullable member only after the flush is accepted:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, RenameCustomer
var before = ana.RowVersion;

ana.Rename("Ana Maria");

await session.FlushAsync(cancellationToken);

Expect.That(ana.RowVersion != before, "The row version did not move with the update.");
```

Compared with a counter:

- `xmin` moves on **any** write by another transaction, including one that is not Torpor's and one
  that changes no value. It is stricter.
- It does not detect a change made by the session's **own** transaction: every row a transaction
  writes carries that transaction's id.
- Native SQL that reads the entity must select it explicitly: `SELECT *` does not return system
  columns (`SELECT t.*, t.xmin FROM ...`).
- `uint` and `uint?` are provider types ([ADR-0030](../adr/0030-converted-versions.md)): `xmin`
  reads as a scalar or a DTO member (`UniqueResult<uint?>`, `RETURNING xmin` in a `[Sql]` method),
  and a `uint` hole binds as `xid`, so `WHERE xmin = {version}` compares (an array or a list of them
  binds as `xid[]`). Schema validation accepts a `uint` member on an `xid` column only.

## Collections and the owner's version

A membership change of a collection (an added or removed child, `Clear`) increments the version of
a loaded, versioned owner in the same flush, before any child row is written
([ADR-0024](../adr/0024-owner-version-on-collection-change.md)). Two sessions that add children to
the same aggregate therefore conflict, as in NHibernate. A child's own change does not touch the
owner. Any change of an [element collection](mapping.md#element-collections-values-in-a-child-table)
does, since its values belong to the owner.

To let a collection change without contending on its owner, opt out per collection:

```csharp
// tests/Torpor.Npgsql.Scenarios/OwnerGuards/TallyMapping.cs (a test mapping)
OneToMany<TallyAudit>("_audit")
    .Key("tally_id")
    .Cascade(Cascade.All | Cascade.DeleteOrphans)
    .OptimisticLock(false);
```

## Pessimistic locks

A unit of work that reads a row, decides and writes can lock the row until its transaction ends
([ADR-0020](../adr/0020-pessimistic-locking.md)):

| `LockMode` | PostgreSQL | Use |
|---|---|---|
| `None` | no lock | the default |
| `Upgrade` | `FOR UPDATE` | read, decide, then update or delete the row |
| `UpgradeNoWait` | `FOR UPDATE NOWAIT` | the same, failing at once if another transaction holds it |
| `UpgradeNoKey` | `FOR NO KEY UPDATE` | update the row's columns while other transactions insert rows that reference it |
| `Force` | a version-only `UPDATE` | lock the row and increment its version now (NHibernate's explicit increment) |

**A lock needs a transaction.** Every locking call throws `InvalidOperationException` before any
I/O in a session without a transaction (its own, or a supplied one): in autocommit the lock would end
before the caller saw the row.

Lock with `Get`:

```csharp
// tests/Torpor.Npgsql.Scenarios/Locking/PessimisticLockScenarios.cs
await using var rival = LockRival.Open(database);
await using var session = Factory(database.DataSource).OpenSession();
var transaction = await session.Begin(api);

var account = await session.Get<Account, Guid>(api, id, LockMode.Upgrade);

await Assert.That(account!.Holder).IsEqualTo("locked");
await AssertLockNotAvailable(() => rival.RenameAsync(id, "rival"));

await transaction.Commit(api);
```

Lock a page of a criteria (the lock applies to the rows returned, after paging; `Count` ignores it):

```csharp
// tests/Torpor.Npgsql.Scenarios/Locking/PessimisticLockScenarios.cs
var page = await List(
    session
        .Query<Account>()
        .Where(AccountColumns.Id.In(first, second, outside))
        .OrderBy(AccountColumns.Holder)
        .Take(2)
        .SetLockMode(LockMode.Upgrade),
    api
);
```

(`List(criteria, api)` is that test's own helper for `ListAsync`.)

Lock an entity the session already holds with `Lock` / `LockAsync`.

- **A lock verifies; it does not refresh.** An entity the session already tracks keeps its state.
  When it is versioned, its version is compared with the locked row's, and a difference throws
  `StaleObjectStateException`. Map a version (`xmin` costs nothing) when the state matters.
- **A lock that cannot be taken** is the driver's exception, unchanged: PostgreSQL `55P03` for
  `NOWAIT` and `lock_timeout`, `40P01` for a deadlock. It makes the transaction rollback-only.
- `FOR SHARE`, `FOR KEY SHARE` and `SKIP LOCKED` are not modes; write them in native SQL or a
  [`[Sql]` method](queries.md#sql-methods).

### `LockMode.Force`

`Force` sends, at once, the version-only update a collection change sends: it takes the row's lock
and increments the version, so another session that loaded the old version fails its own write.

```csharp
// tests/Torpor.Npgsql.Scenarios/Locking/PessimisticLockScenarios.cs
var order = (await session.Get<Order, OrderId>(api, OrderId.From(id)))!;
var behind = (await other.Get<Order, OrderId>(api, OrderId.From(id)))!;

await session.Lock(api, order, LockMode.Force);

await Assert.That(order.Version).IsEqualTo(1);

// Another connection sees the row as committed: the increment is the transaction's until it ends.
await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(0);

await transaction.Commit(api);

await Assert.That((await scenario.Orders.FindAsync(id))!.Version).IsEqualTo(1);

behind.Annotate("late");

await Assert.That(async () => await other.Flush(api)).Throws<StaleObjectStateException>();
```

- It applies to `Lock`, and to `Get` of an entity the session already tracks. It is refused before
  any I/O for an entity without a version (use `Upgrade` or `UpgradeNoKey`), for a `Get` of an
  identifier the session does not track (load it first, then `Lock(entity, LockMode.Force)`), and
  for a criteria.
- A counter increments on each call, and again at a later flush of a column change. An `xmin`
  version becomes the writing transaction's id and stays equal across that transaction's writes.
- If the transaction rolls back, the version in memory is ahead of the row: start the unit of work
  again with a new session.

(The tests call the suite's `api` helpers: `session.Begin(api)` is `BeginTransactionAsync`,
`session.Get<...>(api, id, mode)` is `GetAsync<...>(id, mode)`, `session.Lock(api, ...)` is
`LockAsync(...)`; see the [guide's conventions](README.md#about-the-snippets).)
