# Sessions, transactions and flush

A session (`ISession`) is one unit of work over one database connection. It keeps an identity map
of the entities it loaded or was given, and writes their changes when it flushes. It is not
thread-safe: open one per unit of work from the shared `SessionFactory`, or let the host give one
per scope ([getting started](getting-started.md)). The connection opens on first use and closes
when the session is disposed. For a job that writes many rows and needs no unit of work, see
[stateless sessions](#stateless-sessions).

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
- the cascades of collections ([mapping](mapping.md#one-to-many-collections));
- an `INSERT` per link added to an owning
  [many-to-many collection](mapping.md#many-to-many-collections) and a `DELETE` per link removed, or,
  for a replaced list, one `DELETE` of the owner's links and an `INSERT` per link (many links of one
  join table [go as one statement](mapping.md#many-to-many-collections) on PostgreSQL);
- a `DELETE` and an `INSERT` per value for each changed
  [element collection](mapping.md#element-collections-values-in-a-child-table).

A change reverted before the flush is not written, except in an element collection: any mutation
marks it changed, so adding a value and removing it again still rewrites its rows. A flush with
nothing to write opens no connection.

**Order.** The flush sends, in this order ([ADR-0007](../adr/0007-session-delete.md),
[ADR-0024](../adr/0024-owner-version-on-collection-change.md)):

1. a version-only update of each versioned owner whose collection changed (the owner guard);
2. every insert, parents before the entities that reference them;
3. every update;
4. the deletes, then the inserts, of many-to-many join rows;
5. the deletes, then the inserts, of element collection rows;
6. every delete, children before their parents.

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
updates, deletes or writes join or element collection rows runs in a transaction Torpor begins and commits
for it, so that a stale row rolls the whole flush back. Removing a link that is no longer there is
a stale row too. When the database refuses a write, every
change stays pending and the flush can be retried. When the outcome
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
| `Faulted` | must be discarded: a transaction of it rolled back, a commit or rollback had an unknown outcome, a flush had an unknown outcome, an applied write returned no generated version or failed version conversion, accepting flushed entries failed, or a flush or driver call failed inside a supplied transaction |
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

## Evict, Clear and Contains

A session's identity map grows with every `Get`, query row, `Add` and lazy load. A long job (an
import, a batch over thousands of rows) keeps it small with `Evict` and `Clear`
([ADR-0031](../adr/0031-evict-clear-contains.md)). None of the three sends a statement.

| Call | Does |
|---|---|
| `session.Evict(entity)` | stops tracking the instance and **discards its pending change**: the next flush writes nothing for it, whether it was added, changed or marked for deletion |
| `session.Clear()` | evicts every entity and discards every pending write; the session keeps its transaction, connection, flush mode and the capacity it grew to |
| `session.Contains(entity)` | tells whether the session tracks this instance, compared by reference; `false` for another instance with the same identifier and for an entity marked for deletion |

So a job that changes entities flushes **before** it clears, or the changes are lost:

```csharp
// tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.Eviction.cs
for (var index = 0; index < ids.Length; index++)
{
    last = await session.Get<Order, OrderId>(api, OrderId.From(ids[index]));
    last!.Annotate($"pass {index}");

    if (index % 20 == 19)
    {
        await session.Flush(api);
        session.Clear();
    }
}
```

What else to know:

- **After eviction.** A later `Get` of the same identifier reads the row into a new instance. The
  evicted instance is one the session does not track: `Delete` deletes its row by identifier, `Add`
  inserts it as new (which fails on the key while the row exists). There is no re-attach.
- **Collections.** The evicted entity's collections are detached. An uninitialized one throws
  `LazyInitializationException` when read or added to; an initialized one keeps its members as an
  ordinary list. The members in memory of a collection mapped with `Cascade.All`, and the ones
  removed from it since it was read, are evicted too, recursively; nothing is loaded for that, and
  references are not cascaded.
- **Inside a transaction.** Writes already flushed stay in it, and row locks stay held until it
  ends: `Evict` and `Clear` neither commit nor roll back.
- **After a failed flush** that left the session usable, `Evict` drops the entity whose write failed
  so the others can be flushed.
- **When they are refused.** All three throw `InvalidOperationException` when called from code a
  flush or `IsDirty()` runs, and on a faulted session; `Evict` and `Clear` also while a statement
  of the session is still executing (from a converter, for instance). A disposed session throws
  `ObjectDisposedException`.

The session drops the slots of evicted entities once they are at least 16 and half of its entries,
so evicting as you go keeps memory flat too.

## Read-only entities

A read-only entity is tracked like any other (one instance per identifier, lazy collections,
`Delete`), but the session keeps no snapshot of it: it is never dirty-checked and never updated
([ADR-0032](../adr/0032-read-only-entities.md)). **A change made in memory to a read-only instance
is ignored without notice**, and `IsDirty()` answers `false` for it. In exchange a listing saves
the snapshot of every row (a `jsonb` document is not serialized for it either), and the flushes
after it compare nothing.

| Where | Says read-only for |
|---|---|
| `session.DefaultReadOnly = true` | every load that says nothing else: `Get`, criteria, native `AddEntity`, `[Sql]` and signature queries, fetches, lazy and batched loads, `Initialize`. Changing it changes no entity already tracked |
| `.SetReadOnly(true)` or `.SetReadOnly(false)` on a query ([queries](queries.md#read-only-queries)) | the entities that query and its fetches load, overriding the default in either direction |
| `session.SetReadOnly(entity, readOnly)` | one tracked instance; `session.IsReadOnly(entity)` reads its mode |
| `Mutable(false)` in the mapping ([mapping](mapping.md#immutable-entities-mutablefalse)) | every instance of the type, always |

The common sequence is a read-only listing, then the row the user picks, loaded to edit it:

```csharp
// tests/Torpor.Npgsql.Scenarios/ReadOnly/ReadOnlyScenarios.cs
var listed = await List(ListingOf(session, note).SetReadOnly(true), api);

// A change to a read-only row is ignored without notice.
unpicked.Annotate("never written");

var picked = await session.Get<Order, OrderId>(api, OrderId.From(first));

picked!.Annotate("edited");
await session.Flush(api);
```

`Get` returns the instance the listing read and **promotes** it: a writable explicit read (`Get`, a
query the application runs, and that query's fetches) makes a read-only instance writable, with
its current state as the snapshot. The flush above writes only `picked`, and a versioned update is
still checked against the version the listing read, so a change made by someone else since the
listing fails as stale. A change made while the instance was read-only becomes the baseline and is
not written, with one exception: a plain list of your own put in a collection field, such as a new
`List<T>`, is taken by the next flush as a list you assigned then. A promotion is refused, and the instance stays
read-only, while a many-to-many it owns holds a list that Torpor wrapped and whose join rows the
session does not know ([Many-to-many collections](mapping.md#many-to-many-collections)). A lazy or
batched collection load, `Initialize` and a query that says `SetReadOnly(true)` never promote.

What else to know:

- **`SetReadOnly(entity, true)`** drops the snapshot, and with it any pending change;
  **`SetReadOnly(entity, false)`** takes the current state as the snapshot, so only a later change
  is written (see the exception and the refusal above).
- **`Add`** of a new instance under `DefaultReadOnly` adds a writable one: the default applies to
  loads.
- **`Delete`** of a read-only instance deletes its row, checking the version it was read with; an
  `Add` that cancels the delete returns it read-only.
- **Locks.** The row locks (`Upgrade`, `UpgradeNoWait`, `UpgradeNoKey`) of a read-only instance are
  allowed: they write nothing. `Lock(entity, LockMode.Force)` would update its version and throws
  `InvalidOperationException`; make it writable first. A query may be locked and read-only at once.
- **Collections.** A read-only entity's collections load as any other's, in the session's default
  mode. A change to the membership of a read-only owner's collection is refused at the flush with
  `InvalidOperationException` (and `IsDirty()` reports it): make the owner writable first, then
  change the collection.
- **A refresh** (`EntityRefresh.Full`) overwrites a read-only instance and leaves it read-only.
- **`Evict`, `Clear` and `Contains`** treat a read-only entry as any other.
- **Refusals.** `IsReadOnly` and `SetReadOnly` throw `InvalidOperationException` for an instance
  the session does not track or a type it does not map, and `SetReadOnly` also for an entity a
  flush is writing.
- **What it saves.** Over the scripted driver, a read-only list of 100 sample orders allocates
  11,224 B less than a tracked one (the snapshot array) and the flush after it allocates nothing
  (`tests/Torpor.Allocations.Tests/ReadOnlyAllocationTests.cs`). A session that reads one type
  both ways saves the comparisons but not the snapshot memory. `torpor.flush.tracked_entities`
  counts read-only entries, which are tracked ([observability](observability.md)).

> **Coming from NHibernate.** The names are NHibernate's (`DefaultReadOnly`, `IsReadOnly`,
> `SetReadOnly` on the session and on a query, `Mutable(false)`), and so is the rule that a change
> to a read-only instance is never written. Where Torpor differs:
>
> 1. **A writable explicit read promotes** a read-only instance, as above. NHibernate keeps the
>    first mode: `Get` returns the read-only instance and its edits are lost.
> 2. **A changed collection of a read-only owner is refused** at the flush. NHibernate writes the
>    membership change and increments the owner's version with a version-only `UPDATE`, leaving the
>    instance at the version it was read with.
> 3. **Row locks of a read-only instance are allowed**, and `Lock(…, Force)` throws
>    `InvalidOperationException`. NHibernate refuses both with `ObjectDeletedException`.
> 4. **A lazy reference** of a read-only entity is loaded, when `Initialize` loads it, in the
>    session's default mode. NHibernate's read-only query makes the reference's proxy read-only.
>    Lazy collections follow the session's default in both.
> 5. **`IsReadOnly` and `SetReadOnly` of an instance marked for deletion** answer and accept the
>    call. NHibernate throws `HibernateException`.
> 6. An untracked instance throws `InvalidOperationException`, not `TransientObjectException`.
> 7. On native SQL, `SetReadOnly` comes before `AddEntity`; NHibernate calls it after.
> 8. `SetReadOnly` and `IsReadOnly` are generic, like `Add` and `Delete`.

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

## Stateless sessions

An `IStatelessSession` is for a job that reads or writes many rows and has no unit of work to keep:
an import, a batch processor, an ETL step, a nightly clean-up
([ADR-0033](../adr/0033-stateless-session.md)). It has no identity map, no snapshots, no dirty
check and no cascade, so what it keeps does not grow with the rows it has read or written, and
nothing happens at a flush because there is none. Every read and write executes immediately against
the database. (One multiple write holds all its own rows at once: see
[splitting a large import](#several-rows-in-one-call).) It is NHibernate's `IStatelessSession`, and
it is not a mode of `ISession`: it is a separate interface, with no `Add`, `Flush`, `FlushMode`,
`IsDirty`, `Lock`, `Initialize`, `Evict`, `Clear` or `Contains`.

`factory.OpenStatelessSession()` opens one, with the same `TenantIdentifier` and `TenantScope`
overloads as `OpenSession`. The builder of `factory.WithOptions()` opens one over a connection and
a transaction you supply, with `Connection(...)`, `Transaction(...)` and `OpenStatelessSession()`.

Opening sends nothing; the connection opens on first use and the session is not thread-safe, as
for `ISession`. With `Torpor.Hosting`, `AddTorpor` also registers `IStatelessSession` as scoped
([getting started](getting-started.md#with-the-generic-host)).

### Immediate writes

`Insert`, `Update` and `Delete` (and `InsertAsync`, `UpdateAsync`, `DeleteAsync`) each send one
statement and return. Outside a transaction each commits on its own.

- **`Insert`** writes every mapped column. The identifier is yours: Torpor has no identity keys. A
  version the database generates (`xmin`) comes back with the statement and is stored in the
  instance; a counter version nullable and `null` is seeded to `1` once the row exists.
- **`Update`** has no snapshot to compare, so it writes **every updatable column** (everything but
  the key, the version and the tenant) and checks the version the instance carries. A row that
  changed since the instance was read, was deleted, never existed, or belongs to another tenant
  affects no row, and the call throws `StaleObjectStateException`. After it succeeds, the instance
  holds the new version, so the next `Update` of it checks that one.
- **`Delete`** deletes by identifier (and version, and tenant) and throws
  `StaleObjectStateException` when no row matched.

```csharp
// tests/Torpor.Npgsql.Scenarios/Stateless/StatelessWriteScenarios.cs
await session.Insert(api, note);
// ...
note.Edit("second");
await session.Update(api, note);
```

### Several rows in one call

`InsertMultiple`, `UpdateMultiple` and `DeleteMultiple` (and their async forms) take an
`IEnumerable<TEntity>` of **one** type (so `IList<T>` properties such as `parent.Children` and
lazy sequences work directly without casting), enumerate it once, and send its rows together, in
the sequence's order, as one `DbBatch` where the provider has one. On PostgreSQL, `UpdateMultiple`
of two or more rows sends a single `UPDATE ... FROM unnest(...) WITH ORDINALITY ... RETURNING`
command when `WriteBatching != WriteBatching.None`, the connection supports batches
(`CanCreateBatch`), and arrays are enabled on the data source (`NpgsqlSlimDataSourceBuilder`
requires `EnableArrays()`), keeping the same all-or-nothing transaction, stale-row attribution in
input order, and pre-commit version checks. Without arrays enabled, or for entities whose
updatable, key, or version columns have provider type `byte`, `byte?`, `sbyte`, `sbyte?`, or an
array/collection type (other than `byte[]`, while `string` and `jsonb`/enum-converted columns
remain eligible), it falls back automatically to `NpgsqlBatch` (or individual commands in one
transaction under `WriteBatching.None` or when `CanCreateBatch` is `false`). In a
table-per-hierarchy mapping the rows of one call may be of several concrete types. If at least one
type has two or more rows that can go as `unnest` arrays, an update is split by type inside one
transaction: each such type sends its own `unnest` command, another type with two or more rows a
batch of its own, and a type with one row a single statement. Otherwise the call is not split and is
sent as any call that cannot use `unnest`. Outside a
transaction, a call of two rows or more sends an insert in one atomic batch or an implicit
transaction, and an update or a delete in a transaction of the call's own, because a row that
affects nothing must undo the others; a call of one row is a single write, one autocommit
statement. A mixed import calls once per type, parents first, because the foreign keys decide the
order:

```csharp
// tests/Torpor.Npgsql.Scenarios/Stateless/StatelessTenantScenarios.cs
await using (
    var session = Factory().OpenStatelessSession(TenantIdentifier.From(world.Mine))
)
{
    // The foreign key makes the order the job's: folders, then the documents that name them.
    await session.InsertMultiple(api, folders);
    await session.InsertMultiple(api, documents);
    // ...
}
```

**A call is all or nothing.** Outside a transaction, Torpor runs it in one atomic batch or an
implicit transaction of its own: if any row fails (a key that exists, a foreign key, a stale
version), none is written, and no instance takes a new version. Inside a transaction, the call
joins it and the transaction decides. A `StaleObjectStateException` names the identifier of the
row that was stale.

- An empty sequence of an allowed entity type does nothing and opens no connection (type-level
  refusals throw before enumerating even on an empty sequence). A `null` element throws
  `ArgumentException` before anything is sent.
- The same instance twice is not detected: two inserts fail on the key, two updates of a versioned
  entity fail stale, and the call is undone.
- The call copies the references of your collection when it starts, so adding or removing elements
  while it runs has no effect on it.

**Splitting a large import.** A multiple call is one command or batch built in memory: its
statements, its
parameters and a copy of the references of its collection all exist at once, and nothing is sent
in chunks. For a very large import, split the collection into calls of a size the process and the
server take, and decide what a failure undoes. Each chunk in a call of its own is its own
all-or-nothing unit, and the chunks before a failing one stay written. To make the whole import one
unit, open a transaction of the session and call the chunks inside it; a failing chunk makes the
transaction rollback-only, and the application rolls it back:

```csharp
// tests/Torpor.Npgsql.Scenarios/Stateless/StatelessTransactionScenarios.cs
var import = await session.Begin(api);

foreach (var chunk in boards.Chunk(ChunkSize))
{
    await session.InsertMultiple(api, chunk);
}

await import.Commit(api);
```

### Reading

`Get`, `Refresh`, `Query<T>()` and `CreateSQLQuery($"...")` (with their async forms) read rows
directly from the database and hydrate fresh untracked instances. Nothing flushes beforehand because
no unit of work is pending.

- **Aliasing (no identity map).** Every read queries the database without consulting any cache, so
  two reads of the same row return two distinct instances, and even within one
  `CreateSQLQuery(...).AddEntity<T>().List()` over a join, repeated rows of the same entity hydrate
  distinct instances. Compare identifiers, never object references. `UniqueResult` (and
  `UniqueResultAsync`) checks identifiers: if every returned row has the same identifier it returns
  the first instance, and if more than one distinct identifier appears it throws
  `NonUniqueResultException`.
- **`Refresh`.** `Refresh` / `RefreshAsync` re-reads the row by identifier (and tenant) and
  overwrites every mapped member except its key, leaving collections untouched. A loaded many-to-one
  reference whose foreign key did not change keeps its loaded target instance, while one whose
  foreign key changed (or became `NULL`) replaces it with the new unloaded key or empty reference.
  If no visible row exists (missing or belonging to another tenant) it throws
  `ObjectNotFoundException`. Any failure (missing row, tenant check, lock error, or converter
  failure) leaves the instance untouched.
- **References.** Many-to-one references hydrate `Unloaded` with only their key and never trigger a
  lazy query. To load them eagerly, call `Query<T>().Fetch(association)`: it fetches one or several
  distinct reference keys in one extra statement (`ObjectNotFoundException` if a key has no visible
  row), sharing each loaded target instance by key *within that call* (not across separate reads or
  across two associations to the same target type).
- **Collections.** Entities read by a stateless session receive a detached bag in their collection
  fields. Unfetched collections stay uninitialized (`LazyCollections.IsInitialized` is `false`),
  and enumerating or mutating them throws `LazyInitializationException` naming the stateless
  session. To load a collection eagerly, call `Query<T>().Fetch(association)`: the collection returns
  initialized (`LazyCollections.IsInitialized` is `true`, `IList<T>.IsReadOnly` is `true`) and
  **read-only** (with inverse owner references linked), so reads, `Count` and enumeration work,
  while `Add`, `Insert`, `Remove`, `RemoveAt`, `Clear` and the indexer setter throw
  `NotSupportedException`. If you pass such an instance to an `ISession` later,
  `ISession.Initialize` refuses it (`ArgumentException`), `Add` rebinds it into a writable collection
  of that `ISession`, and `Delete` replaces it with an uninitialized bag so flush deletes reload
  the children from the database by the owner's key. An
  [element collection](mapping.md#element-collections-values-in-a-child-table) works the same way,
  with two exceptions: changing an unfetched one throws `NotSupportedException` too, and `Delete`
  leaves the field as it is and deletes the rows by the owner's key, without loading them.
- **Keyset paging with `UpdateMultiple`.** Read one page with `Query<T>()`, mutate its instances,
  and send the page with `UpdateMultiple` so memory holds one page at a time:

```csharp
// tests/Torpor.Npgsql.Scenarios/Stateless/StatelessReadScenarios.cs
var cursor = default(OrderNumber?);

while (true)
{
    var page = await List(
        NextPageQuery(session, ids, cursor).OrderBy(OrderColumns.Number).Take(pageSize),
        api
    );

    if (page.Count == 0)
    {
        break;
    }

    foreach (var order in page)
    {
        order.Annotate($"processed-{order.Number.Value}");
    }

    await session.UpdateMultiple(api, page);

    cursor = page[^1].Number;
}
```

- **Row locks and `SetReadOnly`.** `Get(id, lockMode)`, `Refresh(entity, lockMode)` and
  `Query<T>().SetLockMode(lockMode)` accept `LockMode.None`, `LockMode.Upgrade`,
  `LockMode.UpgradeNoWait` (which fails immediately with PostgreSQL `55P03` against a held row) and
  `LockMode.UpgradeNoKey`. Any locking mode requires an active transaction and throws
  `InvalidOperationException` outside one. `LockMode.Force` is refused (`InvalidOperationException`
  on `Get` and `Refresh`; `ArgumentOutOfRangeException` on `Query<T>().SetLockMode`).
  `SetReadOnly` on criteria and native SQL is accepted as a no-op because stateless results are
  already untracked.

### What a stateless session ignores

There is no unit of work to carry anything beyond the row you hand it:

- **Collections are ignored on writes, and read-only or detached on reads.** `Insert` and `Update`
  do not cascade or synchronise the members of a collection and leave the instance's list
  untouched; reads attach a detached bag that throws `LazyInitializationException` when unfetched
  and is read-only (`NotSupportedException` on mutating members) when fetched via
  `Query<T>().Fetch(...)`.
- **References are written, not cascaded.** The foreign key column receives the target's key,
  whether the reference holds only the key or the loaded target. A target without a row fails at
  the database, so insert parents before children yourself.
- **No cascade of any kind on `Delete`.** Children are neither loaded nor deleted. A parent whose
  children still reference it fails at the database, unless the schema itself cascades.
- **The child of a key-owning collection cannot be inserted.** Its table holds its owner's key,
  but the entity has no member for it, so only the owner's collection can supply it:
  `Insert` throws `InvalidOperationException`. Insert it through its owner in an `ISession`.
  `Update` and `Delete` of such a child work.
- **An entity mapped `Mutable(false)` cannot be updated**, and one whose only columns are its key
  and tenant, with no version, has nothing to update. Both throw `InvalidOperationException` before
  any statement.

### Tenants

A session opened for a tenant behaves as an `ISession` does ([multi-tenancy](multi-tenancy.md)). An
instance with no tenant takes the session's, which `Insert`, `Update` and `Delete` fill before the
statement; an instance of another tenant, or a loaded reference target of another (or no) tenant,
throws `TenantMismatchException` before any statement is sent, and a multiple call that meets one
sends nothing and fills nothing. Every `UPDATE` and `DELETE` is qualified by the session's tenant, so
an instance that names another tenant's row by identifier finds no row.

Reads follow the same isolation: `Get`, `Refresh`, `Query` and reference or collection `Fetch` are qualified by
the session's tenant, so another tenant's row is never returned (`Get` returns `null` and `Refresh`
throws `ObjectNotFoundException`). `CreateSQLQuery(...).AddEntity<T>()` verifies the tenant of every
hydrated row and throws `TenantMismatchException` if the SQL returned a row from another tenant. An
explicit global session refuses reading tenant-scoped entities with `InvalidOperationException`.

### Failures and the state of the session

The session stays usable more often than an `ISession` does, because it keeps nothing pending that
a failure would make wrong. `session.State` says which:

| What happened | Outside a transaction | Inside the session's own transaction | Inside a transaction you supplied |
|---|---|---|---|
| a usage error: an unmapped type, a refusal above | `Open` | `Open`, the transaction can still commit | `Open` |
| a failure on your side before the statement was sent (binding, a converter) | `Open`, nothing sent | `Open`, the transaction can still commit | `Open` |
| a missing row on `Refresh` or reference `Fetch` (`ObjectNotFoundException`), a converter or tenant check failure while hydrating rows, or `NonUniqueResultException` | `Open` | `Open`, the transaction can still commit | `Open` |
| a failed driver call on a read (server error, lock failure, lost connection, timeout) | `Open` | the transaction is rollback-only | the session is `Faulted` |
| the server rejected a write, or no row matched (`StaleObjectStateException`) | `Open`, nothing applied | the transaction is rollback-only | the session is `Faulted` |
| the outcome of a write is unknown (a lost connection, a timeout after sending), or a write applied and its version could not be accepted | `Faulted` | the transaction is rollback-only | `Faulted` |
| the commit or the rollback itself failed (its outcome is unknown), of your transaction or of the implicit one of a multiple call | `Faulted` | `Faulted` | not applicable |
| you roll the transaction back | not applicable | **`Open`** | not applicable |

A `Faulted` session must be disposed: open a new one. A disposed session is `Closed`, and every call
on it throws `ObjectDisposedException`. A rolled-back transaction leaves the session
`Open`, unlike an `ISession`, which is discarded: a stateless session has no snapshot that
describes writes the database no longer holds.

What a rollback does not undo is the **instances**: they keep what the session did to them, a
counter version it advanced, an `xmin` it stored, a tenant it filled. After a rollback, or after a
`StaleObjectStateException`, read the rows again (with `Get`, `Query` or `Refresh`) before writing
them again. A failed write itself leaves the version alone; only an unset tenant, filled before the
statement, stays filled, and a failed read leaves the instance untouched.

A session over your own connection and transaction follows the same table: Torpor never commits,
rolls back, closes or disposes what it was given, and a failed driver call (write or read), a write
that finds no row or one whose outcome is unknown faults the session, so that the application rolls
back ([multi-tenancy](multi-tenancy.md#a-session-over-your-own-connection-and-transaction)).

```csharp
// tests/Torpor.Npgsql.Scenarios/Stateless/StatelessTransactionScenarios.cs
private IStatelessSession Supplied(
    NpgsqlConnection connection,
    NpgsqlTransaction transaction
) =>
    Factory()
        .WithOptions()
        .Connection(connection)
        .Transaction(transaction)
        .OpenStatelessSession();
```

### Do not change an entity until its call ends

A call reads the entities while it binds and sends them, and writes the versions back when it
succeeds. An entity passed to a call must not be changed, by your code on another thread or by a
value converter, until the call returns (or its task completes). The tenant of every entity is
verified again immediately before it is bound, so an instance that was changed to another tenant
in between is refused, but a change made while that very entity is being bound is not detected.

### Observability and hosting

A batch is one `torpor.statement` activity with `db.operation.batch.size`, and a call sent statement
by statement is one activity each, as for `ISession`. A stateless session records no flush activity
and no flush metrics. `torpor.stale_object.failures` counts its stale writes. In a scope that
resolves both `ISession` and `IStatelessSession`, each has a connection of its own and the same
tenant.
