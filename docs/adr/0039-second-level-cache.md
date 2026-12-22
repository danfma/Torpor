# ADR-0039: Second-level cache: deferred, with the rules any design must meet

- **Status:** Proposed
- **Date:** 2026-12-22
- **Issue:** [#100](https://github.com/danfma/torpor/issues/100)
- **Diagnostics:** TORP0260 to TORP0269 stay reserved. None is assigned.
- **Builds on:** [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (unknown outcome, ambient
  transactions), [ADR-0013](0013-multi-tenancy.md) (tenancy),
  [ADR-0017](0017-fetch-strategies.md) (batched loads),
  [ADR-0018](0018-supplied-connection.md) (supplied transaction),
  [ADR-0032](0032-read-only-entities.md) (`Mutable(false)`),
  [ADR-0033](0033-stateless-session.md) (stateless session).
- **Evidence:** Torpor code at `875e020e`. NHibernate source and manual at tag `5.7.1`.
  [HybridCache documentation](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid)
  updated 2026-12-03, and package `Microsoft.Extensions.Caching.Hybrid` 11.1.0. A throwaway probe on
  .NET 10 (see [Probe](#probe)). Nothing here is built, and nothing was run against PostgreSQL.

## Decisions for the owner

| # | Question | Options | Recommendation and cost |
|---|---|---|---|
| 1 | Defer the second-level cache? | (a) defer; (b) approve a design now | **(a)**. Cost: users cache reference data themselves. (b) is not ready: the sketch below is not proven. |
| 2 | What reopens it? | (a) a measurement from a real application; (b) any user request | **(a)**, with the numbers in [Trigger](#trigger). Cost: a user who asks must measure first. |
| 3 | The README and the specification promise this cache. Correct them? | (a) yes, all five places in [The public promise](#the-public-promise); (b) keep them | **(a)**. Cost: a small documentation change in its own commit. |

**Why defer.** No user asked for it (issue #100 says so). It saves one round trip for each read by
primary key, and only for rows that never change. In exchange it adds ways to read stale data and,
with tenants, a way to leak data. The first pilot would gain nothing: it runs in its own transaction
and sets `app.tenant_id` for row-level security (ADR-0018, "Why now"). Rules 1, 3 and 5 below refuse
the cache in each of those cases.

## Context

### What it is worth today

| Read of one row by key | Time | Source |
|---|---:|---|
| Torpor, Docker on a Mac | 324 µs | `docs/benchmarks/0001-walking-skeleton.md:110` |
| Torpor, Linux sandbox | 98 to 129 µs | `docs/benchmarks/0009-developer-journey-audit.md:114` |
| Lookup plus typed reads of a cached row | about 0.05 µs | the probe; no entity, no tracking, no strings |

A hit saves about 100 to 330 µs in these setups. A production network was not measured. The real
saving is often smaller:

- **`Initialize` and `Fetch` already batch.** One statement reads all missing targets of a call
  (`src/Torpor/Sessions/Queries/ReferenceTargetsReader.cs`), so the cache saves one round trip per
  call, and only when every key hits. Lazy access batches only with `BatchSize(n)`, n > 1
  (ADR-0017, Decision 4). Without it, each lazy reference is one round trip. That is the best case
  for a cache, and `BatchSize` or `Fetch` already reduces it.
- **Lists do not use it,** and a remote cache does not remove the network: Redis is a round trip too.

**What a user can do now:** keep reference rows in a dictionary of immutable DTOs, or put
`HybridCache` in front of a projection. The application knows its own rules for stale data. The one
thing it cannot do is fill a mapped reference with a tracked entity without a statement.

### What NHibernate does

- Each class or collection picks a region and `read-only`, `nonstrict-read-write` or `read-write`
  (`doc/reference/modules/performance.xml:719-741`). The key holds entity name, id and tenant
  (`Cache/CacheKey.cs:67`).
- `read-write` locks the key before the `UPDATE` and releases it after the transaction
  (`Action/EntityUpdateAction.cs:77`, `:149`, `:158`). The built-in providers have no distributed
  locks (`performance.xml:788-790`).
- Explicit transactions are required (`performance.xml:669-671`).
- The query cache goes stale when any of its tables is written
  (`Cache/UpdateTimestampsCache.cs:94-101`). The manual says most queries do not benefit
  (`performance.xml:971`).
- Only `read-only` avoids the locks. The manual calls it the simplest, and safe in a cluster
  (`performance.xml:767-772`).

## Decision

1. **Torpor does not build a second-level cache now.**
2. **The public promise is corrected** in the five places below.
3. **Whoever reopens it starts here:** the trigger, then the rules, then a new design in an amendment
   of this ADR. The sketch at the end is input, not a decision.

### Trigger

A real application shows all three, with the statement traces of ADR-0028:

- reads of `Mutable(false)` rows by key take at least 10% of the p50 time of an important request;
- at least 90% of them would hit, **after** removing the reads that the rules refuse (inside a
  transaction, after native SQL, over row-level security);
- `Fetch`, `BatchSize` or a DTO cache cannot remove them.

The numbers are a judgement, not a measurement.

### The public promise

| Place | It says today | Proposed |
|---|---|---|
| `README.md:10` | the NHibernate feature set includes "second-level cache" | remove the words |
| `docs/specification.md:191-192` | direct binary serialisation of `<Entity>Snapshot`, generated at build time | "**Second-level (L2) cache.** Deferred. See ADR-0039." |
| `docs/specification.md:250` | "Planned, not implemented: ... and the L2 cache" | remove it from the list |
| `docs/specification.md:556` | the core contains an "L2 cache store" port | remove it: no such port exists |
| `docs/specification.md:631-633` | open item 7, snapshot versioning | close it: "Deferred with the cache. See ADR-0039." |

Line 191 is also wrong as a design. A `Mutable(false)` entity has an empty snapshot: `Capture` returns
`default` (`src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs:595-604`).

## Rules any design must meet

These rules are the lasting part of this ADR. An "eviction" makes every entry of a key, and every fill
already in progress for it, unusable. A "closed" region gives no hits and accepts no fills.

**When in doubt, refuse.** A refused read costs one round trip. A wrong hit costs correct data.

### Rule 1: no read and no fill inside any transaction

- **Hazard.** A row read in a transaction may be uncommitted, or come from an old snapshot. A hit is
  not in the transaction's snapshot, and under `Serializable` it takes no predicate lock, so
  PostgreSQL cannot see the conflict.
- **Rule.** Refuse in an owned, implicit or supplied transaction. Refuse also under an ambient
  `TransactionScope`, which the session does not see: `InTransaction` is false there. Check
  `Transaction.Current` at the statement **and** when the connection opened, because the connection
  stays enlisted.
- **Source.** ADR-0004, "An ambient `System.Transactions.TransactionScope`" (lines 981-996);
  `docs/specification.md:683-688`.
- **Test.** For each kind of transaction: insert, `Get`, roll back; a new session reads `null`. Delete
  in an open scope, `Get` in another session, complete the scope; a new session reads `null`. On a
  warm cache, a `Get` in a transaction sends its statement.
- **Cost.** An application with one transaction per request gets nothing. NHibernate requires explicit
  transactions for its cache, so this is a large deviation.

### Rule 2: a write evicts whatever its outcome, and an outcome Torpor cannot see closes the region

- **Hazard.** The server may commit after the client sees a failure. A read between the two stores the
  old row again.
- **Rule.** Every delete, and every native `ExecuteUpdate`, that was **sent** evicts when its outcome
  is known. If the outcome is unknown, or if it belongs to someone else (supplied transaction,
  ambient scope), the region closes for one entry lifetime. `ExecuteUpdate` acts on every region of
  the factory, because Torpor does not parse the SQL.
- **All the paths, not only `TransactionOutcome.Unknown`:**
  - the commit of an implicit transaction discards the session and reports no outcome
    (`src/Torpor/Sessions/Transactions/ImplicitTransaction.cs:105-151`);
  - an autocommit flush (`src/Torpor/Sessions/Writes/AutocommitOutcome.cs:45-58`);
  - an autocommit `ExecuteUpdate`: its failure reaction does nothing outside the user's transaction
    (`src/Torpor/Sessions/Transactions/UserTransactionOnFailure.cs`), so no code reports it today.
- **Test.** Break the connection after the statement is sent, once per path, and let the server commit
  late. No new session reads the old row from the cache.
- **Limit.** A server transaction that lives longer than the closed time can still leave a stale
  entry, until the entry's lifetime ends.

### Rule 3: a session that ran native SQL no longer reads or fills

- **Hazard.** `SET search_path`, `SET ROLE` or `set_config` changes what the same generated SQL
  returns. The change lasts until the connection is released (ADR-0013, line 108).
- **Rule.** After any native SQL, the session neither reads nor fills until it ends. A supplied
  connection never does: Torpor does not know its state.
- **Test.** Run a native `SET search_path` to tenant B, then `Get`. The row is not stored for tenant A,
  and a warm entry of A is not returned.

### Rule 4: the key holds the route, and never comes from the entity

- **Hazard.** `IEntityOwnership.TenantGuid` is `null` for an entity with no tenant column
  (`src/Torpor/Sessions/Tracking/EntityOwnership.cs:36`). With database or schema routing that is
  usually every entity, so a key built from it **mixes tenants**. `VerifyRow` (`:84-95`) does not help,
  because the row has no tenant either.
- **Rule.** The scope comes from the session's opening
  (`src/Torpor/Sessions/MultiTenancy/SessionOpening.cs:11-15`): the tenant, and the
  `DatabaseProvider` instance under routing. It has no default value. A global entity is shared by
  all tenants **only under column tenancy**. ADR-0013 (Decision 8) already asks for catalog, tenant,
  entity and route generation. The provider is held weakly, as ADR-0013 (lines 267-268) does for its
  own memo; each route must keep one provider instance, or nothing hits.
- **Test.** `ACachedRowIsNeverServedToAnotherTenant`, for column, database and schema tenancy. Two
  tenants have the same id with different content; one warms the cache, and the other reads its own
  row, or `null`. The same for the explicit global session, and for a tenant moved to another
  database. **Mutation check:** without the tenant **and** the provider in the key, the routing cases
  must fail. Removing only the tenant proves nothing when each tenant has its own provider.

### Rule 5: only plain tables whose rows do not depend on the role or on a setting

- **Hazard.** Row-level security, or a view over `current_setting` or `current_user`, returns different
  rows for the same key. A check of `relrowsecurity` alone misses the views, and ADR-0032 names a view
  as a normal case for `Mutable(false)`.
- **Rule.** Refuse row-level security and every view. The check must run when the factory opts in,
  not only in `ValidateSchemaAsync`, which an application may never call.
- **Test.** A table with a policy and a view over `current_setting` are both refused.

### Rule 6: one eviction reaches every scope

- **Hazard.** One physical row can be in several scopes: tenants that share a provider (ADR-0013,
  lines 279-281), an entity with `Schema(...)`, which routing does not route (lines 298-301), or a
  global session on a tenant's database.
- **Rule.** An eviction is by entity and id, in all scopes. With counters, the counter is chosen by the
  hash of the id **alone**. The public `Evict` of one row does the same and takes no tenant.
- **Test.** Two tenants share one `Schema(...)` table and both have the row cached. One deletes it. The
  other reads `null`.

### Rule 7: a fill that started before an eviction, or while closed, is never used

- **Hazard.** A slow reader has the old row, an eviction runs, and then the reader stores the row.
  Closing adds a second race: a reader starts while the region is closed and stores after it opens.
- **Rule.** The reader takes the counter and the closed state **together, before** the `SELECT`. If
  closed, it never stores. An entry is valid only while its counter is current. The counter increases
  when the region closes and again when it opens.
- **Test.** Hold a reader between its `SELECT` and its fill. Evict, then release it: the next `Get`
  sends a statement. Repeat with the reader starting before the region closes, and while it is closed.
- **`HybridCache` fails this rule.** In the probe, `RemoveAsync` and `RemoveByTagAsync` ran during a
  fill, and the next read returned the **old** value both times. Its documentation also says that the
  memory of other servers is not invalidated.

### Rule 8: a stale entity must not survive its own error

- **Hazard.** A delete of 0 rows throws `StaleObjectStateException`, also for a `Mutable(false)` entity
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:748-756`). If the entry stays, every retry reads it
  and fails again.
- **Rule.** That exception evicts the key. Rule 2 covers it only if "sent" is what counts, not "rows
  affected".
- **Test.** Cache a row, delete it with another client, delete it through a session: it throws. A new
  session reads `null`.

### Rule 9: turning the cache off turns off reads and fills, never evictions

- **Hazard.** A session with `CacheMode.Ignore`, or a stateless session, deletes a row that others still
  read from the cache. NHibernate's stateless `Delete` makes no cache call
  (`Impl/StatelessSessionImpl.cs:547-554`).
- **Rule.** Every write path evicts, whatever the session's mode or type.
- **Test.** Delete through each session type and mode on a warm cache. A new session reads `null`.

### Stale data that no rule removes

Other nodes, other systems, `ON DELETE CASCADE`, and SQL that writes inside a query
(`INSERT ... RETURNING` through `List`) do not evict. This is about **changed** rows too, not only
deleted ones: ADR-0032 names "a table fed by another system", and our own error message recommends a
native `ExecuteUpdate` for an immutable row (`src/Torpor/Sessions/Tracking/EntityTracker.ReadOnly.cs:109`).
On another node that change is invisible until the entry's lifetime ends. The lifetime must be
absolute, not sliding, and its default needs the owner's approval.

## Sketch (not accepted, not proven)

The smallest design that seems able to meet the rules. Only the reader over bytes was tried.

- **Scope.** `Cache(CacheUsage.ReadOnly)` on a `Mutable(false)` root entity, plus an explicit opt-in on
  the factory. Names follow NHibernate: `Cache`, `CacheUsage`, `CacheMode`, `Evict` on the factory.
  No query cache, no collection cache, no mutable entity.
- **Reads and fills.** `Get` and reference loads, lazy ones included, outside every transaction.
  Locks, `Refresh`, criteria, native SQL and stateless sessions go to the database. A missing row is
  never stored, or a later insert would stay invisible.
- **Entry.** The row as `byte[]`, in the driver's values before any converter. An internal
  `DbDataReader` over it feeds the generated code: `Hydrate` and `ReadId` take any `DbDataReader`
  (`src/Torpor/Sessions/IEntityPersistence.cs:75-101`), and `EntityTracker.Load` does too
  (`src/Torpor/Sessions/Tracking/EntityTracker.cs:837`). No reflection, and no second hydration.
- **Store.** Memory of the process, with a hard entry limit and the counters of rule 7. Entries belong
  to one factory, so one compiled mapping. A store shared by processes would also need a hash of the
  mapping in the key.
- **Not decided:** the closed time, the lifetime, the limit, and how the opt-in check of rule 5 runs.

## Alternatives

1. **Approve the design now.** Rejected: a review of its first version found cases that broke most of
   these rules, before any code existed.
2. **Cache entity instances.** Rejected: they are mutable, tracked, and hold loaders of a session.
3. **`HybridCache` as the store.** Rejected: it fails rule 7, and has no synchronous methods.
4. **`IDistributedCache` as the store.** Rejected: no compare-and-set, so it cannot meet rule 7 alone,
   and each hit is a round trip.
5. **Mutable entities.** Rejected even for the sketch. A stale hit makes writes fail, an entity without a
   version would lose updates, and `xmin` cannot order two entries
   ([ADR-0016](0016-database-generated-version.md)).

## Slices

Only slice 0 may start before the trigger.

0. **Correct the public promise.** *Exit:* no public document promises this cache. Optional: a guide page
   with the DTO dictionary and `HybridCache` over a projection.
1. **After the trigger: amend this ADR** with a proven design. *Exit:* a prototype passes the tests of
   rules 1 to 9 under JIT and Native AOT, and the owner accepts the lifetime.
2. **Row codec and mapping.** *Exit:* every provider type, NULL and `jsonb` round-trip equal to a hydrated
   row.
3. **`Get` with every eviction path,** in one release. *Exit:* the tests of all rules pass, and `Get`
   without `Cache` allocates the same bytes as before.
4. **Reference loads.** *Exit:* a batch with some hits asks only for the missing keys.

**Conflicts.** Deferring has none. If it is reopened, slice 2 touches `PersistenceEmitter.cs`, which #93
(ADR-0034, slices 4 to 7) is splitting, and slice 3 touches what follows a flush, which #94 (ADR-0035)
changes. Both should merge first.

## Test plan

Slice 0 needs only a search of the public documents. Later, each rule names its test. Tests run sync and
async, in `tests/Torpor.Npgsql.Scenarios`, so they also run under Native AOT.

## Probe

A console application on an Apple M1 Pro, `net10.0`, under JIT and as a Native AOT binary. The machine
was busy (load about 41), so read the times as sizes, not as a benchmark.

| Check | JIT | Native AOT |
|---|---|---|
| Seven columns through a `DbDataReader` over `byte[]`, one NULL | equal | equal |
| Dictionary lookup and six typed reads, no string | 43 to 51 ns, 0 B | 46 to 47 ns, 0 B |
| `HybridCache` hit from memory, 105 B | 64 to 76 ns, 136 B | 69 to 72 ns, 136 B |
| `RemoveAsync` during a fill, then read | old value | old value |
| `RemoveByTagAsync` during a fill, then read | old value | old value |

**Not verified:** every rule's test; a production network; `HybridCache` with a remote store; the cost of
a full hit with entity and tracking; how often a real application reads immutable rows by key.
