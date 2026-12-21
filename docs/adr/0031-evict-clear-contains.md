# ADR-0031: Detach entities from a session: `Evict`, `Clear` and `Contains`

- **Status:** Proposed; implemented with the recommended defaults (2026-12-11).
- **Date:** 2026-12-11
- **Issue:** #87 (milestone "MVP 2 — Session usability").
- **Authority.** One decision is **owner-confirmed** (2026-12-11): `Evict` **discards the entity's
  pending changes**, as NHibernate does (Decision 2, marked). Every other decision is the
  implementer's recommended default and is open for the owner (see *Open for the owner*).
- **Builds on:** ADR-0007 (delete), ADR-0009 (collections), ADR-0013 (tenancy), ADR-0016 (a
  session that must be discarded), ADR-0017 (batched lazy loading marks), ADR-0019 (key-owning
  collections), ADR-0020 (pessimistic locks), ADR-0022 (`Reference<T, TId>`), ADR-0024 (owner
  version guards), ADR-0025 (`State`, `IsDirty`).
- **Evidence:** the code at `3f5fe01` (`origin/main`): `src/Torpor/Sessions/{ISession,Session}.cs`,
  `src/Torpor/Sessions/Tracking/{EntityTracker,EntityTrackers,EntityEntryTable,OwnerGuards,OwnerLinks}.cs`,
  `src/Torpor/Sessions/Collections/{PersistentBag,CollectionCascadePass,CollectionField}.cs`,
  `src/Torpor/Sessions/Loading/{SessionCollectionLoader,AssociationLoaders,InitializationOwners}.cs`,
  `src/Shared/CascadeFlags.cs`. NHibernate 5.7.1 facts are **documented** (its reference
  documentation and source: `DefaultEvictEventListener`, `EvictVisitor`, `CascadingAction.Evict`,
  `SessionImpl.Contains`, `StatefulPersistenceContext.Clear`), not observed with a probe.

## Context

A session's identity map only grows: every `Get`, query row, `Add` and lazy load tracks an entity
until the session is disposed, and a flushed `DELETE` leaves an empty slot in the entry table
(`EntityEntryTable`: "an entry is never removed from the arrays"). A long job (an import, a batch
that walks a million rows in pages) therefore holds every entity it ever touched, with its snapshot,
and its flush scans all of them. There is also no way to take one entity out of the unit of work:
to drop a change that turned out stale, or to stop the flush from writing an instance the code
hands to someone else.

NHibernate's answer is `ISession.Evict(object)`, `Clear()` and `Contains(object)`. This ADR adds
the three, defines how they meet every piece of per-entity state the session keeps, and makes the
memory they release actually released.

## Decision 1: the API

```csharp
bool Contains<TEntity>(TEntity entity) where TEntity : class;
void Evict<TEntity>(TEntity entity) where TEntity : class;
void Clear();
```

- NHibernate's names. Generic, like `Add` and `Delete`, so the session finds the entity's tracker
  without reflection; the static type must be the mapped entity (an unmapped type throws
  `InvalidOperationException`, as `Add` does).
- **No asynchronous variants:** none of the three performs I/O, so, like `Delete`, they have no
  `Async` form.
- They are required members of `ISession`: a breaking change for implementers (a decorator
  forwards them). `SessionContext` (ADR-0023) does not forward them; `context.Session` reaches
  them.
- None of them sends a statement, opens the connection or begins a transaction.

## Decision 2: what `Evict` does to the entity

**Owner-confirmed (2026-12-11): `Evict` discards the entity's pending changes, as NHibernate does.**

The rest of this decision is the recommended default.

`Evict(entity)` finds the instance by reference: by its identifier, and, when the identifier was
altered in memory, by a scan of the entries of its type (as `Lock` and `Delete` of an untracked
instance do). An instance the session does not track is ignored (NHibernate: a no-op too).
Otherwise:

1. **It leaves the identity map and the entry table.** The identifier, the instance, its snapshot,
   its "deleted unseen" mark, its owner-guard flag and its owner link are cleared, so the session
   keeps no reference to it (Decision 6).
2. **Its pending write is discarded**, whatever it is: the insert of an added entity, the update of
   a changed loaded one, the delete of one marked for deletion (also a delete by identifier of an
   instance the session never saw). The next flush writes nothing for it. Its row is untouched.
3. **Its collections are detached.** Every persistent bag of this session that the entity holds is
   marked evicted. An **uninitialized** one never loads through the session again: reading it, or
   queuing an `Add` on it, throws `LazyInitializationException` (NHibernate throws the same, because
   evict unsets the collection's session). An **initialized** one keeps its members as an
   ordinary list. `session.Initialize(bag)` refuses it with `ArgumentException`. A detached bag that
   the entity carries into a later `Add` or `Delete` is treated as another session's bag: a new
   bag of this session is made over the same members (ADR-0009, Decision 2).
4. **Eviction cascades along `Cascade.All`.** NHibernate cascades evict along `cascade="all"` and
   `"all-delete-orphan"` (the evict cascade style is part of `all`), never along `save-update` or
   `delete` alone. Torpor has no evict flag (`CascadeFlags`: `Persist`, `Remove`, `DeleteOrphans`),
   so a collection whose cascade includes **both `Persist` and `Remove`** (`Cascade.All`, with or
   without `DeleteOrphans`; therefore every key-owning collection, ADR-0019 Decision 4) evicts its
   members **that are in memory**: the members of an initialized bag, or the additions queued on an
   uninitialized one, and the members the bag was read with that were removed from it since (its
   orphans, kept in the bag's snapshot; amended after review: a pending orphan delete is a change
   of the evicted aggregate, and its link to the evicted owner would refuse the owner read again).
   An uninitialized collection is **not loaded** to find more members, as in
   NHibernate (it cascades over loaded elements only). Members the session does not track are
   skipped. The cascade recurses through the members' own collections. A collection with any
   other cascade leaves its members tracked: they are entities of their own.
5. **References are not cascaded, and not changed** (ADR-0022). The evicted entity's
   `Reference<T, TId>` fields keep what they hold. A tracked entity whose reference holds the
   evicted instance as its loaded target keeps it: the flush of that entity writes the target's
   identifier, which the evicted instance still carries, so nothing is wrong to write. A reference
   that holds only the evicted entity's key loads, through `Initialize`, a new instance read from
   the database.
6. **Owner version guards (ADR-0024).** A guard lives only between a flush's cascade pass and its
   writes; `Evict` is refused in that window (Decision 5), so no guard is due when it runs. Evicting
   a member makes no owner version guard due (removing a `WithRow` entry from an unloaded bag's
   queue can only clear `modified`, never set it). The evicted entry's flag is cleared with the
   rest.
7. **Owner links (ADR-0019).** The evicted entry's link is cleared. A key-owned child that stays
   tracked while its owner is evicted (a child loaded by a query; children in the bag, and
   orphans removed from it, are evicted by item 4) keeps its link to the evicted owner,
   because its row still belongs to that owner: moving it to another owner is refused as before.
   That link keeps the evicted owner reachable until the child is evicted too, or `Clear` runs.
8. **Batched lazy loading (ADR-0017).** An evicted entry is skipped by the candidate scan like a
   forgotten one, and never loads (item 3). The marks stay valid when the table is compacted
   (Decision 6).
9. **Tenancy (ADR-0013).** `Evict` verifies no tenant and fills none: it writes nothing.
10. **Pessimistic locks (ADR-0020).** `Evict` releases nothing in the database: a row locked by
    `Get(id, LockMode.Upgrade…)` or `Lock` stays locked until the transaction ends, and a version
    already incremented by `LockMode.Force` stays incremented. Only the session forgets the entity.
11. **Session state (ADR-0025).** `State` does not change. `IsDirty()` no longer counts the
    evicted entity's changes, so evicting the only dirty entity makes the session clean.

## Decision 3: an evicted instance used later

There is no re-attach yet (no `Merge`, `Update` or lock-to-attach). The session keeps no record of
the instances it evicted (that record is exactly the memory `Evict` must release), so an evicted
instance is **an instance the session does not track**, indistinguishable from one it never saw:

| Call with the evicted instance | What happens |
|---|---|
| `Get(id)` of its identifier | reads the row: a **new** instance, tracked; the evicted one is never returned again |
| a query whose result holds its row | a new instance, as above |
| `Contains` | `false` |
| `Evict` again | nothing |
| `Delete` | a delete by identifier of an untracked instance (ADR-0007): the flush sends the `DELETE`, version-checked when the entity is versioned; a delete cascade loads the children by the owner's key |
| `Add` | a new entity: the flush sends an `INSERT`, which fails on the primary key while the row exists |
| `Lock` (any mode but `None`), `Initialize(entity, association)` | refused: not tracked (unchanged behaviour) |
| `Initialize(bag)` of one of its bags | refused with `ArgumentException` (Decision 2, item 3) |
| reading an uninitialized bag of it | `LazyInitializationException` |
| a member of a tracked owner's collection | as any untracked member: a modified `Persist` collection adds it as new (an `INSERT` that fails on the key while the row exists), and it is never deleted as an orphan, having no tracked row; exception: `Evict` removes from an unloaded bag's queue any entry marked `WithRow` (having `EntityStanding.Loaded` or `EntityStanding.Removed` when queued, when `Rebaseline` ran while modified, or when `Rebound` evaluated `_items is null && !_holdsDomainMembers`), clearing `modified` if no `PostBaseline` entry remains and `!_holdsDomainMembers`; explicitly re-adding the instance after eviction queues it as an untracked addition as above |

Refusals are kept where the session must know the instance (locks, initialization); everywhere
else the documented untracked rules apply unchanged. The last row is a trap of evicting a member
of an aggregate alone: evict the aggregate's root instead, which cascades (Decision 2, item 4).

## Decision 4: `Clear` and `Contains`

**`Clear()`** evicts every entity the session tracks, of every type, with every consequence of
Decision 2: all pending inserts, updates and deletes are discarded, every bag of this session that
a tracked entity holds is detached, the batch marks start again from the beginning, and what a
failed flush's cascade pass left behind is dropped. The trackers themselves stay (one per entity
type, a bounded set), and so does the capacity of their tables, as `List<T>.Clear` keeps its
capacity, so a loop of "load a page, process it, `Clear`" reuses the same arrays.

- **Inside an explicit transaction it is allowed** (NHibernate allows it). Writes already flushed
  stay in the transaction, which `Clear` neither commits nor rolls back; locks stay held; the
  commit's flush finds nothing to write for the cleared entities. A transaction that a failed
  flush made rollback-only stays rollback-only.
- It does not change `FlushMode`, the transaction, the connection or `State`.

**`Contains(entity)`** answers whether this session tracks **this instance**, by reference, not
by identifier: another instance with the same identifier answers `false`. It is `true` for an
entity that is new or loaded and `false` for one marked for deletion, as NHibernate's `Contains`
answers for a deleted entry and as `Get` answers `null` for it. An instance whose identifier was
altered in memory is still found (by a scan). Cost: one identity-map lookup when the instance is
tracked under its identifier; a scan of its type's entries otherwise (the answer `false` included),
as `Lock` and the untracked `Delete` already do.

## Decision 5: when they are refused

| Situation | `Evict` | `Clear` | `Contains` |
|---|---|---|---|
| disposed | `ObjectDisposedException` | same | same |
| faulted (must be discarded, ADR-0016/0025) | `InvalidOperationException` | same: `Clear` does not revive a faulted session, whose connection or transaction outcome is unknown | same |
| during a flush (its cascade pass, its writes, and, for an automatic flush before a native statement, until that statement's implicit transaction commits or rolls back), or during `IsDirty()` | `InvalidOperationException` | same | same |
| while a statement executes (a converter or a logger calling back, ADR-0006 Decision 11) | `InvalidOperationException` (the statement guard) | same | allowed: it reads memory only |
| after a failed flush that left the session `Open` (the database refused a write, a stale row) | allowed | allowed | allowed |
| inside an explicit transaction, rollback-only included | allowed | allowed | allowed |

A flush walks the entry tables by index and holds entries in writing states; a re-entrant `Evict`
from code the flush calls (a converter, a collection type of the domain, a value object's
`Equals`, a logger) would change the tables under it, so the session refuses it with "the session
is flushing" until the flush returns. After a failed flush that kept the session usable, `Evict`
is the way to drop the entity whose write failed (a `StaleObjectStateException`) and go on: its
pending change is discarded, a `Get` reads the current row, and the next flush writes the others.

## Decision 6: memory is released, and stays bounded

- `Evict` clears the entry's references (instance, snapshot, identifier, owner link) at once,
  detaches every registered unloaded bag owned by the entity (including replaced fields) and
  removes the evicted instance from every live registered unloaded bag queue of its type via
  `QueuedRowRegistry`, and takes the evicted bags out of the cascade pass's leftovers of a failed
  flush. `QueuedRowRegistry` holds weak handles (`_handles` as a `ConditionalWeakTable` mapping
  each bag to one canonical `WeakReference<IQueuedRowBag>`, `_byChildType` mapping child `Type` to
  weak-handle sets, and `_byOwner` as a `ConditionalWeakTable` mapping owners to `OwnerBucket`
  entries with a `Handles` weak-handle set and adaptive `PruneThreshold`),
  giving O(1) untrack and amortized O(1) track (each owner bucket starts pruning at 8 handles and
  updates its threshold to `max(8, live * 2)` after pruning), with amortized dead-handle sweeping
  and zero strong retention of owners or replaced bags. Bags unregister on `Fill`, `Accepted`,
  `Detach`, `AdoptAdded`
  (domain-held), `Rebaseline` clearing the last `WithRow` (returning early when `_detached` so a
  detached bag never re-registers), `RemoveEvictedWithRow` removing the
  last `WithRow`, `DetachOwnedBy` (called by `Evict` to detach live registered bags), and `Clear`
  (which detaches all live registered bags and empties every bucket directly before
  `_trackers.Clear()`). `RemoveEvicted` also runs on accepted `EntryState.Deleting` before
  `_entries.Forget(index)`, so a flush-deleted member is removed from any live unloaded bag the
  cascade pass did not settle. No separate owner-untracking on delete, owner-tracking check, or
  post-hoc reconciliation is needed. Nothing else in the session refers to an entity: the loaders
  hold no per-entity state, the owner-guard list is emptied at the end of every flush, and
  `CollectionCascadePass.Rejected()` leaves `_touched` leftovers until `Accepted()`, `Clear()`,
  or the next `Begin()`.
- **The entry table compacts.** An index used to be valid for the whole session; it is now valid
  until the table compacts, which happens only outside a flush and outside a statement: at the end
  of an `Evict`, when `Delete` cancels a pending add (outside an entry walk or statement), and at
  the end of a flush that accepted its writes (a flushed delete leaves an empty slot too). It
  compacts when the empty slots are at least 16 and at least half of the entries. Compaction keeps
  the order of the entries (the order of inserts within a type stays the
  order of `Add`), rewrites the identity map's indices, and remaps the parallel owner links and
  every batch mark of the type's collection loaders to the same entries. Its cost is O(entries),
  amortized O(1) per removed entry; a flush pays one O(1) test per tracker and nothing per entry.
- `Clear` empties every table in O(entries) and keeps their capacity.

A long job is therefore bounded by its largest working set: evicting what it processed, or
clearing between pages, keeps the map and the flush scan at the size of one page.

## NHibernate parity and deviations

| Area | NHibernate 5.7.1 (documented) | Torpor | Why |
|---|---|---|---|
| Pending changes of an evicted entity | discarded | discarded | owner decision |
| Evict cascade | along cascade styles that include evict (`all`, `all-delete-orphan`, `evict`) | along `Cascade.All` (`Persist` and `Remove`); no evict-only flag | no new mapping surface; `All` is NHibernate's `all` |
| Uninitialized collection of an evicted entity | `LazyInitializationException` when read | same | |
| `Contains` of a deleted entity | `false` | `false` | parity with `Get` |
| `Contains` | by reference | by reference | |
| `Clear` in a transaction | allowed | allowed | |
| Re-attach (`Update`, `Merge`, `Lock(None)` of a detached instance) | available | not available: an evicted instance is untracked | out of scope (#87) |
| `Evict` from an interceptor during a flush | undefined, can corrupt the action queue | refused | the tables are walked by index |
| Faulted session | must be discarded | refused, including `Clear` | ADR-0016, ADR-0025 |

## Consequences

- Three required `ISession` members: decorators must forward them (`!` commit).
- `EntityEntryTable` loses the "an index is valid for the session" invariant; indices are valid
  until the next compaction, which runs only where no index is held (Decision 6).
- `PersistentBag` gains an evicted state; `LazyInitializationException` gains an internal message
  for it (its public shape does not change).
- The evicted-member trap of Decision 3's last row is documented in the guide.

## Open for the owner

1. **`Contains` of an entity marked for deletion answers `false`** (NHibernate parity). The
   alternative is `true` until the flush (the entity is still in the unit of work and `Add`
   cancels its delete).
2. **The evict cascade follows `Cascade.All`.** Alternatives: follow `Persist` alone; add a
   mapping flag (`Cascade.Evict`).
3. **`Clear` is allowed inside an explicit transaction** (NHibernate parity) and refused on a
   faulted session.
4. **No re-attach.** `Update`/`Merge`/lock-to-attach would let an evicted or detached instance
   return to a session; each needs its own ADR.
5. **`SessionContext` does not forward the three**; it forwards only flush and transactions today.
6. **A cascade along one flag only is not retracted.** Evicting an owner whose delete cascaded
   along a `Remove`-only collection leaves those children marked for deletion, and evicting an
   added owner leaves the members a `Persist`-only collection queued for insert (whose foreign key
   then names a row that is not written). Retracting them needs the cascade to know which pending
   change came from which owner; the alternative is to cascade the evict along `Persist` or
   `Remove` when the owner's own pending change took that path.
7. **`Lock` binding window.** `Lock`/`LockAsync` bind their parameters (converters) before the
   statement guard is entered; a converter that evicts the entity being locked there is not
   refused. Closing it means entering the guard before binding.

## Tests

- Fake database (sync and async): evicting a dirty loaded entity, then flushing, writes nothing
  for it while another entity's update is written; evicting an added entity cancels its insert;
  evicting a deleted one cancels its delete; `Get` after `Evict` sends a `SELECT` and returns a
  new instance; `Contains` before and after, for another instance with the same identifier and for
  a deleted one; the evict cascade along `Cascade.All` (members evicted, uninitialized bag not
  loaded, a later read of it throws `LazyInitializationException`); `Delete` and `Add` of an
  evicted instance; refusals during a flush (from a converter), during `IsDirty`, while a
  statement reads, on a faulted and on a disposed session; `Evict` after a stale flush and
  continuing; `Clear` discarding all pending work, inside a transaction; batch loading after an
  eviction; the entry table's compaction (order, identity map, owner links, marks) and its reuse in
  a long loop; a `WeakReference` to an evicted entity, and to a cleared one, is collected.
- PostgreSQL scenarios under JIT and Native AOT: evict a dirty entity and flush (the row keeps its
  value); evict then `Get` reads a new instance with the database's state; `Clear` in a long loop
  keeps the tracked count bounded; the evict cascade over an order and its lines.
