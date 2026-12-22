# ADR-0039: Second-level cache

- **Status:** Proposed
- **Date:** 2026-12-22
- **Issue:** [#100](https://github.com/danfma/torpor/issues/100)
- **Diagnostics:** TORP0260 to TORP0269 (reserved; TORP0260 to TORP0263 assigned below)
- **Builds on:** [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (unknown outcome),
  [ADR-0006](0006-query-runtime-contract.md) (typed reads, column maps),
  [ADR-0012](0012-hosting.md) (core without hosting), [ADR-0013](0013-multi-tenancy.md) (tenancy),
  [ADR-0016](0016-database-generated-version.md) (`xmin`),
  [ADR-0018](0018-supplied-connection.md) (supplied transaction),
  [ADR-0020](0020-pessimistic-locking.md) (`LockMode`),
  [ADR-0022](0022-explicit-reference-state.md) (references),
  [ADR-0032](0032-read-only-entities.md) (`Mutable(false)`),
  [ADR-0033](0033-stateless-session.md) (stateless session),
  [ADR-0034](0034-table-per-hierarchy-inheritance.md) (hierarchies).
- **Evidence:** Torpor code at `875e020e`. NHibernate source and manual at tag `5.7.1`.
  [HybridCache documentation](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid)
  updated 2026-12-03, and package `Microsoft.Extensions.Caching.Hybrid` 11.1.0. A throwaway probe
  on .NET 10, run under JIT and Native AOT (see [Probe](#probe)). Nothing here is built.

## Decisions for the owner

**Recommendation: do not build it now. Accept the small design below, so that a real need can start
from it.** No user asked for it (issue #100 says so). A cache adds a way to read stale data, and
with tenants a way to leak data. Today it would save one round trip per primary-key read, and only
for rows that never change.

| # | Question | Options | Recommendation and cost |
|---|---|---|---|
| 1 | Build it now? | (a) no; (b) slices 1 to 4; (c) more of NHibernate | **(a)**. Cost: users cache reference data themselves (see [Worth](#what-it-is-worth-today)). Trigger: the numbers of slice 0, from a real application. |
| 2 | Which entities, when it is built? | (a) only `Mutable(false)`; (b) also versioned, mutable entities; (c) all | **(a)**. Cost: no help for "read often, changed rarely" data. (b) needs the rules in [Later](#later-mutable-entities) and its own approval. |
| 3 | Where do entries live? | (a) memory of the process, in the core, no new package; (b) `HybridCache`; (c) `IDistributedCache` | **(a)**. Cost: each node warms its own cache, and Torpor owns about one small class of storage. |
| 4 | How stale may a deleted row be on another node? | (a) until a lifetime ends, 5 minutes by default; (b) a message between nodes | **(a)**. Cost: for up to that time, a node can return a row that another node deleted. |
| 5 | May a read inside a transaction fill the cache? | (a) no; (b) yes, until the session writes | **(a)**. Cost: an application that opens a transaction for every request never warms the cache. (b) can store a row from an old snapshot. |
| 6 | Query cache and collection cache? | (a) out of scope; (b) planned | **(a)**. Cost: a list query always reaches PostgreSQL. |
| 7 | `README.md:10` and `docs/specification.md:191` promise a second-level cache. Keep them? | (a) say "designed, not built"; (b) keep | **(a)**, if question 1 is (a). Cost: a two-line change in another commit. |

## Context

### What it is worth today

The cache can only save a read by primary key: `Get`, or the load of a reference. The measured cost
of that read is almost all round trip:

| Read of one row by key | Time | Source |
|---|---:|---|
| Torpor, Docker on a Mac | 324 µs | `docs/benchmarks/0001-walking-skeleton.md:110` |
| Torpor, Linux sandbox | 98 to 129 µs | `docs/benchmarks/0009-developer-journey-audit.md:114` |
| Lookup plus typed reads of a cached row | about 0.05 µs | the probe; no entity, no tracking, no strings |

So a hit saves about 100 to 330 µs in these setups. A real network differs; it was not measured.
A hit also needs no pooled connection. It still creates the entity, its strings and its entry in the
identity map.

The saving is often smaller than it looks:

- **References already load in batches.** One statement reads all missing targets of a call
  (`src/Torpor/Sessions/Queries/ReferenceTargetsReader.cs`). The cache saves one round trip per
  call, not one per row, and only when every key hits.
- **Lists do not use it.** Most screens run queries.
- **A remote cache does not help.** Reading Redis is a round trip too. It can take load off
  PostgreSQL, but it does not remove the network from a primary-key read. Only process memory does.

What a user can do now: load the reference rows once into a singleton dictionary of immutable DTOs,
or put `HybridCache` in front of a projection. This covers most needs, and the application knows its
own rules for stale data. The one thing it cannot do is fill a mapped reference with a tracked
entity. That is the real value of this feature.

### What NHibernate does

- **Regions and strategies.** Each class or collection picks a region and `read-only`,
  `nonstrict-read-write` or `read-write` (`doc/reference/modules/performance.xml:719-741`).
- **Entries are dehydrated state**, not instances (`CacheEntry`, written by
  `Engine/TwoPhaseLoad.cs:154-172`). The key holds root entity name, id and tenant
  (`Cache/CacheKey.cs:67`).
- **`read-write` uses soft locks.** The writer locks the key before the `UPDATE`
  (`Action/EntityUpdateAction.cs:77`) and replaces or releases it after the transaction (`:149`,
  `:158`). A locked key sends readers to the database. Locks time out.
- **The query cache** stores identifiers. `UpdateTimestampsCache` holds the last write time of each
  table, and any later write to a table makes every cached query on it stale
  (`Cache/UpdateTimestampsCache.cs:94-101`).
- **Stateless sessions ignore the cache** (`Impl/StatelessSessionImpl.cs:412-414`).

The parts that cause trouble:

1. **Query cache.** One write to a busy table empties it in effect. It holds only ids, so without an
   entity cache every hit loads its entities by id. The manual says most queries do not benefit
   (`performance.xml:971`), and warns about stale results when the timestamps region expires first.
   Since 5.4 it takes no locks, which the release notes say may slightly increase stale results.
2. **`read-write` in a cluster.** It needs a provider with distributed locks. The built-in ones have
   none (`performance.xml:788-790`).
3. **Transactions are mandatory.** Without an explicit transaction the cache does not work as intended
   (`performance.xml:669-671`).
4. **Native SQL.** A native update with no declared query space evicts every entity region
   (`Engine/Query/NativeSQLQueryPlan.cs:49`, `Impl/SessionFactoryImpl.cs:644-649`).
5. **Collection cache.** It holds ids, so it has the same "ids, then N loads" problem, and it must be
   evicted when a child changes, even through another owner.

EF Core's page on
[advanced performance](https://learn.microsoft.com/en-us/ef/core/performance/advanced-performance-topics)
describes no shared entity cache, so it gives no design to follow.

Only `read-only` avoids the locks and the write races. The manual calls it the simplest, the fastest
and safe in a cluster (`performance.xml:767-772`). **That is the subset worth having.**

### What Torpor has that helps

- `Hydrate`, `ReadId`, `Refresh` and `MatchesRowVersion` take any `DbDataReader`
  (`src/Torpor/Sessions/IEntityPersistence.cs:75-101`, `:229`). `EntityTracker.Load` does too
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:837`).
- Every converter works over one of 19 provider types (`src/Torpor/Conversion/ProviderTypes.cs`).
- An immutable entity already has no update and no dirty check (ADR-0032, Decision 7).

And one false friend. `docs/specification.md:191` says the cache serializes `<Entity>Snapshot`.
**That cannot work for the entities we want:** a `Mutable(false)` entity has an empty snapshot, and
`Capture` returns `default` (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:595-604`).
Other snapshots hold domain values, so they would need a serializer for every domain type.

## Decision

These decisions apply only if question 1 becomes "yes".

### 1. The surface

```csharp
// In a ClassMapping<Currency>:
Table("currencies");
Mutable(false);
Cache(CacheUsage.ReadOnly);

// The factory opts in. Without this, the mapping flag does nothing.
new SecondLevelCacheOptions
{
    Expiration = TimeSpan.FromMinutes(5),
    MaximumEntriesPerRegion = 10_000,
};

session.CacheMode = CacheMode.Ignore;                    // this session never reads or fills it
factory.Evict<Currency, CurrencyCode>(code);             // one row
factory.Evict<Currency>();                               // the whole region
```

`SessionFactory.Create` gets one more overload with the options, and `TorporOptions` one property.
Names follow NHibernate: `Cache`, `CacheUsage`, `CacheMode`, `Evict` on the factory. `CacheUsage` has
only `ReadOnly` and `CacheMode` only `Normal` and `Ignore`; a value with no behaviour is not added.
On a factory with tenants, `Evict` of one row also takes the tenant.

### 2. The entry is the row, in provider values

An entry is a `byte[]` with every mapped column in shape order: an offset table with a NULL mark,
then the values. The values are what the driver returned, **before** any converter.

- **Write.** The generator emits one new static member for cached entities. It reads each column with
  the typed getter that `Hydrate` uses and appends it to a writer. The row is buffered
  (`CommandBehavior.SingleRow`, not sequential, `src/Torpor/Sessions/Session.cs:936`), so reading a
  column twice is allowed.
- **Read.** `CachedRowReader`, an internal `DbDataReader` over the `byte[]`, goes through the normal
  path: `Load`, then `Hydrate`, converters, loaders and tracking. There is no second hydration.
- **No reflection and no boxing.** `GetFieldValue<T>` compares `typeof(T)` with the 19 types. The
  probe read `Guid`, `long`, `decimal`, `uint` and `DateTimeOffset` with 0 B under Native AOT.
- **Converters** run on a hit exactly as on a row. If a converter changes, old entries stay valid,
  because they do not contain its output.
- **`jsonb`** is stored as the text the driver returned. It is parsed again on each hit, so each
  session has its own document. `JsonbSnapshot` is not used: it is the serializer's output, for dirty
  checks.
- **`DateTime` and `decimal`** keep their kind and scale. A test covers every provider type.

**Schema or mapping change.** Entries live in the memory of one factory, and a factory has one
compiled mapping. An old mapping can never read a new entry, so version 1 needs no version in the
key. A store shared by processes would need one: a hash, emitted by the generator, of the table, the
columns in order, their provider types and the entry format. This is a rule for any later provider.

### 3. The key, and the tenant

Each region belongs to one factory and one root entity: `(CacheScope, TId)`. `TId` is the domain key,
compared by its own `IEquatable<TId>`, so a lookup does not box. Two factories never share entries.

`CacheScope` has no default. Only the code that opens a session creates it, from the tenant strategy:

| Factory | Entity | Scope |
|---|---|---|
| `TenantIsolation.Database` | any | the session's tenant **and** its `DatabaseProvider` instance; the explicit global session has its own scope |
| Column tenancy | has a tenant column | the session's tenant |
| Column tenancy | global | shared by all tenants |
| No tenancy | any | shared |

The trap is in the first row. `IEntityOwnership.TenantGuid` is `null` for an entity with no tenant
column (`src/Torpor/Sessions/Tracking/EntityOwnership.cs:36`). With database or schema routing that
is usually every entity, so a key built from it would **mix tenants**. The scope must come from
`SessionOpening` (`src/Torpor/Sessions/MultiTenancy/SessionOpening.cs:11-15`). The provider is in the
key because an application may move a tenant to another database while it runs. ADR-0013 (Decision 8)
already asks for this.

There is a second barrier for column tenancy only: the cached row holds the tenant column, and
`VerifyRow` checks it before the key is read (`EntityOwnership.cs:84-95`). With routing the row usually has
no tenant, so the key is the only barrier.

**Row-level security is not compatible with this cache.** PostgreSQL hides rows for each role or
setting; a cache does not know them. A table with row-level security must not be cached.
`ValidateSchemaAsync` reports a cached entity whose table has `relrowsecurity`. An application that
does not run the validation gets no warning, so the guide must say it clearly.

### 4. When it is read and filled

| Operation | Reads the cache | Fills the cache |
|---|---|---|
| `Get` that misses the identity map | yes | yes, outside a transaction |
| Reference load (`Initialize`, `Fetch`) | yes, key by key; one statement for the rest | yes, outside a transaction |
| `Get` with a `LockMode` other than `None` | no | no |
| `Get` with a fetched association | no (version 1) | no |
| Criteria, native SQL, any `EntityRefresh` | no | no |
| Stateless session | no, as NHibernate | no |
| Supplied transaction (ADR-0018) | no | no |
| Owned transaction that already flushed a write or ran `ExecuteUpdate` | no, until it ends | no |

- **Fills happen only outside a transaction.** Then the statement has its own new snapshot. A
  repeatable-read transaction could store a row that is long gone, and a transaction that inserted
  the row could store it before a rollback.
- **A missing row is never stored.** Otherwise a later insert would stay invisible.
- **The identity map comes first.** `Evict` and `Clear` of a session (ADR-0031) do not touch the
  second level. After them, a `Get` may be answered from the cache.
- **Read-only.** The entity is tracked read-only, as every `Mutable(false)` instance.
- **Hierarchies (ADR-0034).** The region is the root's, and the row holds the discriminator, so a hit
  chooses the subtype and raises `WrongClassException` as a row does.

### 5. Eviction, commit and races

An immutable row can still be deleted by the session. It can also be changed by a native
`ExecuteUpdate`, which is what our own error message recommends
(`src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs:109`).

**Mechanism.** Each region has an array of counters, and each key maps to one. A reader takes the
counter **before** it sends the `SELECT` and stores it in the entry. A hit is valid only when the
entry's counter equals the current one. To evict is to increment. So a slow reader that puts an old
row after an eviction stores an entry that nobody will use. No lock is needed, and two keys on one
counter only cost an extra miss.

| Event | Action |
|---|---|
| Delete flushed, commit succeeds | evict the key after the commit, before the call returns |
| Native `ExecuteUpdate` succeeds and commits | evict all regions of the factory: Torpor does not parse the SQL |
| Rollback | nothing: no other session could see the change |
| **Unknown outcome** (`TransactionOutcome.Unknown`, or `AutocommitOutcome` discards the session) | evict, then refuse fills on that counter for a fence time |
| Write in a supplied transaction | the same, at the flush: Torpor never sees the application's commit |
| Stateless delete | the same rules. NHibernate's stateless `Delete` makes no cache call (`Impl/StatelessSessionImpl.cs:547-554`) |

The fence exists because the server may commit **after** the client sees the failure. A read between
the two would store the old row with a current counter. The fence is 60 seconds. A transaction that
lives longer can still leave a stale entry, until its lifetime ends. NHibernate's soft locks have the
same limit. Eviction does no I/O, so it cannot fail and make a good commit look failed.

**What the cache cannot see:** other nodes, other systems, `ON DELETE CASCADE`, and SQL that writes
inside a query (`INSERT ... RETURNING` through `List`). For these the only limit is `Expiration`, which
is absolute, not sliding. A data source that reads from a replica adds the replica's delay.

### 6. The provider

| | Process memory (chosen) | `HybridCache` 11.1.0 | `IDistributedCache` |
|---|---|---|---|
| Synchronous `Get` | yes | no synchronous method | yes |
| Refuses a stale fill after an eviction | yes, with the counters | **no** (probe) | no: no compare-and-set |
| Other nodes | lifetime | the memory of other servers is not invalidated (documented) | shared, one round trip |
| Native AOT | no warnings expected | works with `byte[]`, but publishes with IL2026, IL2104 and IL3053 (probe) | depends on the provider |
| Cost of a hit | the array itself | 136 B and a copy of the array | a round trip |
| New dependency | none | one package | abstractions package |

The second row decides it. In the probe, a fill was in progress while `RemoveAsync` ran, and
the next read returned the **old** value. `RemoveByTagAsync` gave the same result. That is acceptable
for a cache of pages. It is not acceptable for an ORM that promises to evict on commit.

Tags are also logical: they mark older entries as invalid and delete nothing (documented).

There is no public provider interface in version 1. One implementation does not show which interface is
right. If a remote store is needed later, it goes in its own package, as `Torpor.Hosting` keeps
hosting out of the core (ADR-0012, rejected alternative 1).

The store has a hard entry limit. When a region is full, an expired or arbitrary entry is dropped. It
is not a general-purpose cache.

### 7. Deviations from NHibernate

| NHibernate | Torpor | Reason |
|---|---|---|
| Three strategies | `ReadOnly` only | correctness: the others need locks or accept lost updates |
| `read-only` allowed on a mutable class | requires `Mutable(false)` | correctness, checked at build time |
| Transactions required | fills only outside one | correctness: Torpor's autocommit reads have a fresh snapshot |
| Query and collection cache | none | see [Context](#what-nhibernate-does) |
| Stateless writes do not evict | they evict | correctness |
| Pluggable provider | process memory | no provider met the eviction rule |

### 8. Diagnostics

| Id | Severity | When |
|---|---|---|
| TORP0260 | Error | `Cache` on an entity that is not `Mutable(false)` |
| TORP0261 | Error | the `Cache` argument is not a constant, or `Cache` is called twice |
| TORP0262 | Error | a column is read as a type outside the 19 provider types |
| TORP0263 | Error | `Cache` on a `SubclassMapping`; it belongs to the root |
| TORP0264 to TORP0269 | | reserved |

### Later: mutable entities

Not proposed. These are the facts a future ADR must respect:

- **A stale hit makes a retry fail again.** The write throws `StaleObjectStateException`, the
  application opens a new session, reads the same stale entry, and fails again until it expires. So
  that exception must evict the key.
- **An entity without a version must be refused.** A stale read followed by a write would lose an
  update in silence.
- **`xmin` cannot order two entries.** NHibernate keeps the entry with the higher version. PostgreSQL
  defines only equality for `xid` (ADR-0016, Context), and a later write can have a lower id. The
  counters of Decision 5 do not compare versions, so they still work.
- **`Lock` and `LockMode.Force`** compare the tracked version with the row, so a stale entity is
  detected. They must evict too.
- **More nodes means more conflicts,** because each node is stale until its lifetime ends.

## Alternatives

1. **Nothing in Torpor, a guide page instead.** The page shows a DTO dictionary and `HybridCache` over
   a projection. It is the best value today, and slice 0 includes it.
2. **Cache entity instances.** Rejected: they are mutable, tracked, and hold loaders of a session.
3. **Serialize `<Entity>Snapshot`.** Rejected in Context.
4. **Generate a second `Hydrate` over a byte reader.** Faster by some virtual calls, but it doubles
   the generated code and the rules to test. Against a round trip the gain is not visible.
5. **`HybridCache` as the only store.** Rejected in Decision 6.
6. **`LISTEN`/`NOTIFY` between nodes.** It needs a dedicated connection and a trigger or a statement
   in each write, and a lost connection loses messages. It can shorten the stale time later, never
   replace the lifetime.

## Slices

Slice 0 can start now. The others wait for question 1.

0. **Measure, and write the guide page.** Take a real application and count, with the statement
   traces of ADR-0028: the share of statements that read `Mutable(false)` rows by key, the distinct
   keys, and the time they add to a request. *Exit:* a note in `docs/benchmarks/`. *Proposed trigger
   for slice 1 (a judgement, not a measurement):* these reads are at least 10% of the p50 time of an
   important request, a DTO cache cannot replace them, and at least 90% would hit.
1. **DSL, diagnostics and the row codec.** `Cache`, TORP0260 to TORP0263, the generated writer and
   `CachedRowReader`. *Exit:* a round trip of every provider type, NULL, `jsonb`, an enum, a component
   and a composite key equals a hydrated row; Native AOT publishes with no warning.
2. **Region, scope and `Get`.** The store, the counters, `CacheScope`, the options and `CacheMode`.
   *Exit:* the tenant tests pass; a hit opens no connection; entities without `Cache` allocate the same
   bytes as before.
3. **Eviction.** Every row of the Decision 5 table, for both session types, and the factory's `Evict`.
   *Exit:* the race and unknown-outcome tests pass. **Slices 2 and 3 ship in the same release**: a
   cache without eviction is wrong.
4. **References, hierarchies, schema check, hosting, metrics and guide.** Hit and miss counters go on
   the existing `Torpor` meter. *Exit:* a reference batch with some hits sends one statement with only
   the missing keys; a benchmark compares hit, miss and uncached.

**Conflicts with current work.** #93 (ADR-0034, slices 4 to 7) is splitting `PersistenceEmitter.cs`
into several writers, so slice 1 must wait for it to merge. Slice 4 needs its hierarchies. #94
(ADR-0035) changes `FlushOrder`, the write cursor and collection loading; slice 3 changes what happens
after a flush, so it should come after #94's slice 3.

## Test plan

- **The leak test: `ACachedRowIsNeverServedToAnotherTenant`.** It runs in
  `tests/Torpor.Npgsql.Scenarios/Tenancy`, for column tenancy, database routing and schema routing,
  sync and async. Tenants A and B have a row with the **same id** and different content. A warms the
  cache. B must read its own row, and `null` when it has none. The same for the explicit global session
  and for a reference load, and for a tenant whose route moves to another database. **To prove that the test works, remove the tenant from the key: the
  routing cases must fail.**
- **A global entity is shared:** tenant A deletes it, and tenant B no longer sees it.
- **Race:** hold a reader between its `SELECT` and its fill, delete and commit in another session, then
  release it. The next `Get` returns `null`. This is the case `HybridCache` failed.
- **Outcomes:** commit, rollback, failed commit, lost connection in an autocommit delete, supplied
  transaction. After each, no new session reads a wrong row, and fills are refused during the fence.
- **Transactions:** an insert followed by a `Get` in a transaction that rolls back leaves no entry; a
  repeatable-read transaction leaves no entry.
- **Bypass:** `LockMode`, `EntityRefresh`, criteria, stateless and supplied sessions send their
  statement on a warm cache.
- **Row-level security:** `ValidateSchemaAsync` reports the cached entity.
- **Allocations:** `Get` without `Cache` is unchanged; a hit does not box.

## Probe

A console application on an Apple M1 Pro, `net10.0`, `Microsoft.Extensions.Caching.Hybrid` 11.1.0, run
with `dotnet run -c Release` and as a Native AOT binary. The machine was busy (load about 41), so read
the times as sizes, not as a benchmark.

| Check | JIT | Native AOT |
|---|---|---|
| Seven columns through a `DbDataReader` over `byte[]`, one NULL | equal | equal |
| Dictionary lookup and six typed reads, no string | 43 to 51 ns, 0 B | 46 to 47 ns, 0 B |
| `HybridCache` hit of the same 105 B, from memory | 64 to 76 ns, 136 B, a new array | 69 to 72 ns, 136 B, a new array |
| `RemoveAsync` while a fill is in progress, then read | old value | old value |
| `RemoveByTagAsync` while a fill is in progress, then read | old value | old value |

**Not verified:** the round trip on a production network; `HybridCache` with a remote store; the cost
of a full hit with entity and tracking; how often a real application reads immutable rows by key; and
whether the 60-second fence suits real transactions.
