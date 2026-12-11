# Sessions, transactions and flush

A session (`ISession`) is one unit of work over one database connection. It keeps an identity map
of the entities it loaded or was given, and writes their changes when it flushes. It is not
thread-safe: open one per unit of work from the shared `SessionFactory`, or let the host give one
per scope ([getting started](getting-started.md)). The connection opens on first use and closes
when the session is disposed.

The snippets are steps of the Ordering sample's walkthrough
(`samples/Ordering/Ordering.App/OrderWalkthrough.cs`); each step runs in a scope of its own, so each
gets a new session.

## Add, get and delete

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, AddOrder
var order = new Order(
    state.OrderId,
    OrderNumber.From("2026-0001"),
    Money.From(99.90m, CurrencyCode.From("brl"))
);

await using var transaction = await session.BeginTransactionAsync(cancellationToken);

session.Add(order);

await transaction.CommitAsync(cancellationToken);
```

- `Add` performs no I/O. The insert is sent by the next flush, here the commit's.
- `GetAsync<TEntity, TId>(id)` returns the tracked instance when the session has one, and reads the
  row otherwise; `null` when there is no row. Within one session an identifier is always the same
  instance:

  ```csharp
  // samples/Ordering/Ordering.App/OrderWalkthrough.cs, LoadOrderTwice
  var first = Expect.Found(
      await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
      "Order not found."
  );

  var second = await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken);

  // ...
  Expect.That(ReferenceEquals(first, second), "The second Get returned another instance.");
  ```

- `Delete(entity)` performs no I/O either. After it, `Get` of that identifier returns `null`
  without a query, and the flush sends the `DELETE`
  ([ADR-0007](../adr/0007-session-delete.md)):

  ```csharp
  // samples/Ordering/Ordering.App/OrderWalkthrough.cs, DeleteOrder
  session.Delete(order);

  Expect.That(
      await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken) is null,
      "A deleted order was still returned by Get."
  );

  await session.FlushAsync(cancellationToken);
  ```

There is no `Update`: change a loaded entity through its own methods, and the flush finds the
change.

## What a flush writes

`Flush()` and `FlushAsync()` compare every tracked entity with the snapshot taken when it was
loaded, and send only what changed:

- an `INSERT` per added entity;
- an `UPDATE` of only the changed columns per changed entity, and nothing for a clean one;
- a `DELETE` per deleted entity;
- the cascades of collections ([mapping](mapping.md#one-to-many-collections)).

A change reverted before the flush is not written. A flush with nothing to write opens no
connection.

**Order.** The flush sends, in this order ([ADR-0007](../adr/0007-session-delete.md),
[ADR-0024](../adr/0024-owner-version-on-collection-change.md)):

1. a version-only update of each versioned owner whose collection changed (the owner guard);
2. every insert, parents before the entities that reference them;
3. every update;
4. every delete, children before their parents.

The order follows the mappings' references, not the order of the calls:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, CreateOrderForCustomer
order.PlaceFor(ana);

// The order is added before its customers; the flush still inserts the customers first.
session.Add(order);
session.Add(ana);
session.Add(bia);

await session.FlushAsync(cancellationToken);
```

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, DeleteOrderAndCustomers
// The flush deletes the order before the customers it points to, whatever mark order was used.
await session.FlushAsync(cancellationToken);
```

Inserts come before deletes even within one type: deleting a row and inserting another that reuses
a unique value fails on the insert. Flush between the `Delete` and the `Add`.

**Atomicity.** Outside a transaction, a flush is all-or-nothing. One write runs in autocommit.
Several inserts go in one `NpgsqlBatch`, which PostgreSQL applies atomically; a flush that also
updates or deletes runs in a transaction Torpor begins and commits for it, so that a stale row
rolls the whole flush back. When the database refuses a write, every change stays pending and the
flush can be retried. When the outcome
is unknown (the connection broke mid-flight), the session is faulted and must be discarded
([session state](#session-state)).

## Flush modes

`session.FlushMode` decides when the session flushes on its own
([ADR-0006](../adr/0006-query-runtime-contract.md), Decision 9):

| Mode | Flushes before native SQL and criteria | Flushes at commit |
|---|---|---|
| `Auto` (default) | yes, when there is something to write | yes |
| `Commit` | no | yes |
| `Manual` | no | no: only an explicit `Flush` writes |

Under `Auto`, a query or command run outside a transaction with changes pending runs the flush and
the statement in one implicit transaction. Hosting sets the mode of each scoped session from
`TorporOptions.DefaultFlushMode`.

## Transactions

`BeginTransaction()` / `BeginTransactionAsync()` begins a transaction of the session. Commit
flushes first (unless the mode is `Manual`). Rollback, or disposing the transaction without a
commit, rolls back and **discards the session**: its snapshots may describe writes the database no
longer holds.

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, RollBackOrder
await using var transaction = await session.BeginTransactionAsync(cancellationToken);

session.Add(order);

await session.FlushAsync(cancellationToken);
await transaction.RollbackAsync(cancellationToken);
```

Inside a transaction, a failed flush keeps the changes pending and makes the transaction
rollback-only: its commit throws, and it can only be rolled back.

To run the session inside a transaction your code began on its own connection (to set
`app.tenant_id` for row-level security, or to write an outbox row), see
[a session over your connection](multi-tenancy.md#a-session-over-your-own-connection-and-transaction).

## Session state

`session.State` reports the lifecycle ([ADR-0025](../adr/0025-session-state-and-dirty-check.md)).
Reading it never throws.

| State | Means |
|---|---|
| `Open` | usable |
| `Faulted` | must be discarded: a transaction of it rolled back, a commit or rollback had an unknown outcome, a flush had an unknown outcome, or a flush or driver call failed inside a supplied transaction |
| `Closed` | disposed |

`session.IsDirty()` tells whether a flush would send at least one `INSERT`, `UPDATE` or `DELETE`,
without I/O and without changing anything. It throws on a faulted or closed session, so check the
state first. An application that commits its own transaction uses both before the commit:

```csharp
// tests/Torpor.Npgsql.Scenarios/SuppliedConnection/SuppliedConnectionScenarios.cs
private static void RefuseUnsafeCommit(ISession session)
{
    if (session.State == SessionState.Faulted)
    {
        throw new InvalidOperationException("The session is faulted; refuse the commit.");
    }

    if (session.State == SessionState.Closed)
    {
        throw new InvalidOperationException("The session is closed; refuse the commit.");
    }

    if (session.IsDirty())
    {
        throw new InvalidOperationException(
            "The session holds unsaved writes; refuse the commit."
        );
    }
}
```

`Open` does not mean committable: a failed flush inside the session's own transaction leaves the
session `Open` and the transaction rollback-only.

A lost connection alone does not fault the session. Identity-map hits and `Add` keep working, and
every operation that needs the connection throws `InvalidOperationException`. The session never
reopens its connection: dispose it and open a new one.

## A native write and the entities the session tracks

Native SQL that writes a row the session tracks (`UPDATE ... RETURNING *` read with `AddEntity`)
returns the tracked instance unchanged by default. `EntityRefresh` says otherwise
([ADR-0023](../adr/0023-session-context-and-repositories.md), Amendment 2):

| `EntityRefresh` | The tracked instance |
|---|---|
| `None` (default) | keeps its in-memory state |
| `Version` | takes the row's version only; a pending change stays pending and is checked against the new version |
| `Full` | takes the row's state and snapshot; pending changes are discarded (NHibernate's `Refresh`) |

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlReturningScenarios.cs
var loaded = await session.Get<Order, OrderId>(api, OrderId.From(id));

var returned = await session
    .CreateSQLQuery(
        $"UPDATE orders SET notes = 'changed by SQL', version = version + 1 WHERE id = {id} RETURNING *"
    )
    .AddEntity<Order>(refresh)
    .UniqueResult(api);
```

`Version` suits a native write of one member while the session changes another: the flush checks
the pending change against the row's new version and writes it. It does not guard a member both
sides changed: a pending change of the member the native statement also wrote is flushed over the
native value. When the native write must win, use `Full`, which discards the pending change:

| Pending in memory | Native statement writes | Flush with `None` or `Version` | Flush with `Full` |
|---|---|---|---|
| `notes = "memory"` | `notes = 'native'` | the row's `notes` is `memory` | the row's `notes` stays `native` |

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlReturningScenarios.cs
loaded.Annotate("memory");

// The native write does not bump the counter, as a hand-written statement may forget to.
_ = await session
    .CreateSQLQuery($"UPDATE orders SET notes = 'native' WHERE id = {id} RETURNING *")
    .AddEntity<Order>(refresh)
    .UniqueResult(api);

await session.Flush(api);
```

A `[Sql]` repository method takes the same setting as `[Sql("...", RefreshEntity = EntityRefresh.Full)]`.
An entity that is new, or being written by a flush, is never refreshed, and a collection is not part
of a row.

(The test calls the suite's `Get(api, ...)` and `UniqueResult(api)` helpers, which call `GetAsync`
or `Get`, `UniqueResultAsync` or `UniqueResult`; see the [guide's conventions](README.md#about-the-snippets).)
