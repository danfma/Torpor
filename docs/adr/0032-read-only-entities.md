# ADR-0032: Read-only queries and read-only entities

- **Status:** Proposed (design only; nothing is implemented). Every decision below is the
  designer's recommended default and is open for the owner (see *Open questions for the owner*).
- **Date:** 2026-12-11
- **Issue:** [#88](https://github.com/danfma/torpor/issues/88) (milestone "MVP 2 — Session
  usability").
- **Depends on:** [#87](https://github.com/danfma/torpor/issues/87) (`Evict`, `Clear`, `Contains`,
  ADR-0031, on `feat/session-evict`). That branch was not on `origin` when this ADR was written, so
  ADR-0031's text was not read; Decision 9 states what this ADR needs from it. Both change
  `EntityEntryTable` and `EntityTracker`, so this ADR is implemented after #87 lands.
- **Builds on:** ADR-0006 (query runtime, flush policy), ADR-0007 (delete), ADR-0009, ADR-0017,
  ADR-0019 (collections, fetch, batch loading), ADR-0010, ADR-0016, ADR-0020 (versions and locks),
  ADR-0013 (tenancy), ADR-0022 (explicit references), ADR-0023 (repositories, `[Sql]`,
  `EntityRefresh`), ADR-0024 (owner guard), ADR-0025 (dirty check), ADR-0027 (`jsonb` snapshots),
  ADR-0028 (observability). ADR-0033 (stateless session) reuses Decision 3's materializer mode.
- **Evidence:** the code at `3f5fe01` (`origin/main`): `src/Torpor/Sessions/{ISession,Session,
  IEntityPersistence,EntityModel,EntityRefresh,EntityOrigin}.cs`,
  `src/Torpor/Sessions/Tracking/{EntityTracker,EntityEntryTable,EntryState,StagedEntities,
  OwnerGuards}.cs`, `src/Torpor/Sessions/Queries/{EntityRows,EntityRows.Ordered,ISQLQuery,
  ISQLQueryOfTResult}.cs`, `src/Torpor/Sessions/Queries/Criteria/ICriteria.cs`,
  `src/Torpor/Contexts/SqlAttribute.cs`, `src/Torpor/Mapping/ClassMapping.cs`,
  `src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs`; the measurements of
  `docs/benchmarks/0013-clean-flush.md` and `docs/benchmarks/0015-read-path-allocations.md`;
  `docs/specification.md` §8 item 5; the guide (`docs/guide/sessions.md`, `queries.md`).
  NHibernate's behaviour quoted below is from its documentation and Hibernate's (the read-only
  chapter, "Read-only entities"); each item marked **to pin** is asserted by a reference test
  against NHibernate 5.7.1 in slice 1 before the deviation it supports is built.

## Context

Every entity a session loads is tracked the same way. `EntityTracker.Materialize` reads the key,
hydrates the row, and appends an entry to `EntityEntryTable`: the entity, its identifier, its
state, and a snapshot that the generated `IEntityPersistence.Capture` copies from the entity
(a `readonly struct` with one member per mapped column, stored inline in the table's
`_snapshots` array). Every flush then walks every `Loaded` entry and calls the generated
`Changes(entity, in snapshot)` to find updates (`EntityTracker.NeedsWrite`). Under the default
`FlushMode.Auto` that walk also runs before each criteria and native query.

A listing screen reads many entities and changes none. It pays for:

1. **The snapshot copy at load**: `Capture` copies every mapped member. For a `jsonb` member it
   serializes the document to text (ADR-0027, Decision 6), an allocation per document per row.
2. **The snapshot's slot**: `sizeof(TSnapshot)` bytes per entry in `_snapshots`, and the growth
   of that array. Note 0015 attributes about 82 B of entry arrays per `OrderLine`, of which the
   snapshot is the largest part (about 55 B by the arithmetic of the other five arrays: entity 8,
   identifier 16, state 1, unseen 1, version-due 1); a wider entity has a wider snapshot
   (`Order`'s is about 110 B by the same count).
3. **The dirty check of every later flush**: note 0013 measures about 15 ns per `Order` for
   `Changes` and about 6 ns for its cascade visit, per flush, including the automatic flush before
   each query. A tenant-scoped session adds the ownership scan of each entry (ADR-0025, item 6).

Torpor already has an untracked read: a DTO projection (`AliasToBean`, a `[Sql]` method returning
a class) tracks nothing. What it lacks is NHibernate's middle ground: an **entity** with its
identity, references and lazy collections, that the session never writes and never compares.
NHibernate offers it at three levels:

- per query: `ICriteria.SetReadOnly(true)`, `IQuery.SetReadOnly(true)` (native SQL included);
- per session: `ISession.DefaultReadOnly`, the mode of every later load;
- per instance: `ISession.SetReadOnly(entity, bool)` and `IsReadOnly(entity)`;
- per mapping: `mutable="false"` (`Mutable(false)` in mapping-by-code, whose names Torpor's DSL
  follows): an immutable entity is always read-only.

NHibernate discards a read-only entity's loaded state (`EntityEntry.SetReadOnly` drops it) and
captures it again from the instance when the entity becomes modifiable. It does not dirty-check
or update a read-only entity's properties or references, but it still dirty-checks and writes its
collections (and increments its version for them), allows `Delete`, and keeps one instance per
identifier: a read-only query that meets a modifiable instance returns it unchanged, and vice
versa.

The issue asks for the query-level flag on criteria, native SQL and `[Sql]` and the mapping flag:
no snapshot captured, never dirty-checked, never written, proved by an allocation test and a cloud
benchmark against a tracked read.

## Decision 1: where read-only is said, and its names

**Recommended: NHibernate's three runtime levels plus the mapping flag, with NHibernate's names.**

```csharp
// ISession (three new required members; a breaking change for implementers, as ADR-0025's were)
bool DefaultReadOnly { get; set; }
bool IsReadOnly<TEntity>(TEntity entity) where TEntity : class;
void SetReadOnly<TEntity>(TEntity entity, bool readOnly) where TEntity : class;

// ICriteria<TEntity>
ICriteria<TEntity> SetReadOnly(bool readOnly);

// ISQLQuery<TResult> (the query AddEntity and SetResultTransformer return)
ISQLQuery<TResult> SetReadOnly(bool readOnly);

// Torpor.Contexts.SqlAttribute
public bool ReadOnly { get; set; }

// ClassMapping<TEntity> (the DSL; read by the generator, never run)
protected void Mutable(bool mutable);
```

- **`DefaultReadOnly`** (default `false`) is the mode of every load that does not say otherwise:
  `Get`, criteria, native `AddEntity`, `[Sql]` and signature queries, fetches, lazy and batched
  collection loads, `Initialize`. Changing it changes no entity already tracked (NHibernate). It
  can change at any time, like `FlushMode`; reading it never throws, setting it on a disposed or
  discarded session does.
- **`SetReadOnly(bool)` on a query** overrides the default for the entities that query loads, in
  both directions: `SetReadOnly(false)` loads writable entities in a `DefaultReadOnly` session. A
  criteria stays immutable: the call returns a new criteria, the last call wins, and `Count`
  ignores it. On a native query it is a modifier of the typed query and may come before or after
  `AddEntity`'s other modifiers; on a query read through `SetResultTransformer` it has no effect,
  since a DTO is never tracked (NHibernate: no effect on non-entities). It is refused only on a
  query already executed, like every other call.
- **`[Sql(..., ReadOnly = true)]`** makes the generated call `.SetReadOnly(true)`. `ReadOnly`
  absent (or `false`) means "the session's default", not "writable": an attribute property cannot
  carry three states (open question 4). `ReadOnly = true` on a method that returns no entity is
  refused at build time (Decision 8).
- **Signature queries** (ADR-0023's bodiless partial methods) follow `DefaultReadOnly` and get no
  flag of their own in this ADR (open question 5).
- **`Get`** gets no read-only overload: a session in `DefaultReadOnly` mode reads read-only, and
  `SetReadOnly(entity, true)` turns a writable instance read-only after the fact.
- **`IsReadOnly` and `SetReadOnly(entity, …)`** take an instance the session tracks; an untracked
  instance (never seen, or deleted by a flush) throws `InvalidOperationException` (NHibernate
  throws `TransientObjectException`; Torpor has no such type). An instance marked for deletion
  answers and accepts the call: its mode returns with it if the delete is cancelled.
- **`Mutable(false)`** is the mapping flag (Decision 7). NHibernate mapping-by-code's name is kept
  because the DSL follows mapping-by-code (`ClassMapping`, `ManyToOne`, `OneToMany`, `Component`);
  FluentNHibernate's `ReadOnly()` and Hibernate's `@Immutable` are the alternatives.

**Rejected:** a read-only *session type* (`IReadOnlySession`). The same session must be able to
read a listing read-only and then load one row to edit it, sharing one identity map and one
connection; a separate type forces two sessions and two connections. A stateless session
(ADR-0033) is the separate type for work that needs no identity map at all.

**Rejected:** an EF-style "no tracking" query inside a stateful session, returning entities that
are not in the identity map. Two instances of one identifier in one session break the rule
`ISession` documents ("within one session an identifier is always the same instance"), and an
untracked instance passed back to `Delete` or `Add` hits the identity checks of ADR-0007. A
read-only entity keeps the rule; the untracked reads are DTOs and the stateless session.

## Decision 2: what read-only means for one entry

A read-only entry is a tracked entry with no snapshot:

1. **No snapshot is captured.** `Capture` is not called when the row is materialized, published
   from a staging set, refreshed (`EntityRefresh.Full`) or accepted after a write. Its slot in
   `_snapshots` holds `default`.
2. **It is never dirty-checked.** `NeedsWrite(WriteKind.Update, …)` skips it, so do `HasWrite`
   (`IsDirty`, ADR-0025) and the owner guard (ADR-0024): a read-only owner is never given a
   version-only update.
3. **It is never updated.** A change made in memory to a read-only instance is **ignored without
   notice**: there is no snapshot to notice it with. This is the price of the feature and
   NHibernate's behaviour; the guide must say it in one sentence where it introduces the flag.
4. **It stays in the identity map** with its identifier, standing (`Loaded`, `Removed`) and owner
   links, so `Get` returns it, a later query of its row returns it, its lazy collections load,
   `Delete` finds it and `Contains` (ADR-0031) answers for it.
5. **The flush's tenant ownership scan skips it** (ADR-0013, ADR-0025 item 6): it binds no tenant
   because it writes nothing. Its row's tenant was verified when it was read (`VerifyRow`), as for
   every row. Becoming writable verifies its tenant first (Decision 5).

**Storage.** `EntityEntryTable`'s `_unseen` (`bool[]`) becomes a `byte[]` of flags (`Unseen = 1`,
`ReadOnly = 2`): the read-only mark costs no new array. The table counts its read-only entries, so
the paths that would consult the flag (an identity-map hit that promotes, Decision 5; the
ownership scan) read one integer when the type has none. `Forget` clears the flags, as it clears
`_unseen` today.

**The snapshot array is allocated lazily** (recommended): `_snapshots` stays empty until the
first entry that needs a snapshot (a writable load, a promotion, an insert accepted by a flush),
and is then allocated at the table's capacity; `Resize` grows it only once it exists. A type whose
entries are all read-only never allocates the array, which is the memory saving the issue asks
for (Decision 10). A type that mixes both modes pays for every slot, as today.

**Rejected: separate tables for read-only entries** (a second set of parallel arrays without a
snapshot, with the identity map encoding which table holds an index). It saves the slot also in a
mixed table, but every identity-map lookup (twelve in `EntityTracker` alone) would decode the
index, and a promotion would move an entry between tables and change its index, which the owner
links, the owner guards and the returned-version slots hold. The lazy array gets
the common case (a listing of one type) for a few lines.

**Rejected: a new `EntryState.ReadOnly`.** The states describe where an entry stands against the
database (`New`, `Loaded`, `Removed`, the three flush states, `Gone`); read-only is orthogonal to
them (a read-only entry can be `Loaded` or `Removed`). A state would double the switch arms and
lose the mode on `Delete`.

## Decision 3: the materializer takes a mode (shared with ADR-0033)

The read paths reach the tracker through `Materialize`, `MaterializeStaged`, `MaterializeLocked`,
`Load`, `LoadLocked` and the staging set's publication. Each takes the call's mode as an internal
value:

```csharp
internal enum EntityTracking : byte { Writable, ReadOnly, Untracked }
```

- `Writable` is today's path.
- `ReadOnly` appends the entry with the `ReadOnly` flag and no `Capture`; the staging set
  (`StagedEntities`) stores no snapshot for such a row and publishes it with the flag.
- `Untracked` is ADR-0033's: hydrate and attach loaders, append nothing. It is not reachable from
  `ISession`.

The mode is resolved once per call (the query's flag, else `DefaultReadOnly`) and passed as a
value, so a row costs one comparison. The generated code is not involved: `Capture` is simply not
called. No public type changes.

## Decision 4: collections, references and fetches of a read-only entity

**Loading is allowed.** A read-only entity's collections are lazy and load on first read, through
`Initialize` and through batch loading, exactly as a writable entity's; its references are
initialized by `Initialize` (ADR-0022). Read-only restricts writing, not reading.

**What a load through a read-only entity loads** — recommended **R1, NHibernate's rule: the mode
belongs to the call, not to the graph.**

- A read-only query, and its `Fetch` statements (ADR-0017), which are part of that call, load
  read-only entities (**to pin**: NHibernate's read-only query with a fetch join).
- A lazy collection load, a batched load, `Initialize` and `Get(id, association)` are calls of
  their own and take `DefaultReadOnly`, whatever the mode of the owner that triggered them.

Under R1 a listing whose lines should be read-only either fetches them in its read-only query or
sets `DefaultReadOnly`. Batch loading is unchanged: it gathers owners of both modes into one
statement.

**Alternative R2: a collection's members take their owner's mode.** It keeps an aggregate
uniformly read-only without `DefaultReadOnly`, but the batch loader would have to gather owners of
one mode only (one more filter in `ICollectionOwners.Collect`), a member reached from a read-only
and a writable owner would take the mode of whichever loaded it first, and references would need
their own rule. Not recommended for the first version (open question 2).

**Membership changes of a read-only owner's collection are refused at the flush** (recommended).
NHibernate still writes them, and increments the owner's version. Torpor's collection knows it was
modified without any snapshot (`PersistentBag`'s modified state, the queued members), so a change
can be refused loudly instead of written or ignored: the cascade pass, which today visits every
owner with collections, visits a read-only owner only to check its bags, and a modified one throws
`InvalidOperationException` naming the owner, the collection and the remedy
(`SetReadOnly(owner, false)` before the change). Following ADR-0025, item 6, `IsDirty()` answers
`true` for such a session, without throwing. A member's own changes are its own entry's business:
a writable line of a read-only order is updated as usual.

**Delete of a read-only owner cascades** as for a writable one (ADR-0007, ADR-0009): the delete
is the user's explicit request, and the children it loads and deletes are deleted whatever their
mode.

## Decision 5: identity map, promotion and `SetReadOnly`

One instance per identifier, always. What the mode of that instance becomes:

| Situation | NHibernate | Recommended |
| --- | --- | --- |
| A read-only query meets a writable tracked instance | returned unchanged, stays writable | the same |
| A writable load (`Get`, a query, a fetch) meets a read-only tracked instance | returned unchanged, stays read-only | **promoted**: it becomes writable, its snapshot captured from its current state |
| `SetReadOnly(entity, true)` | snapshot dropped | snapshot dropped (its slot set to `default`) |
| `SetReadOnly(entity, false)` | snapshot captured from the current state | the same, after verifying its tenant |
| A refresh (`EntityRefresh.Full`) of a read-only instance | stays read-only | the same: members overwritten, no snapshot |
| `Add` of a new instance under `DefaultReadOnly` | writable (the default applies to loads only) | the same |

**Why promotion (a deviation).** The common sequence is a read-only listing, then the user picks
a row and the application loads it to edit: `Get` hits the identity map and, under NHibernate's
rule, returns the read-only instance, whose edits are then silently lost. With promotion the edit
is written. The snapshot taken at promotion is the instance's current state: for an instance that
was not changed while read-only it is the row as read, and a versioned entity's update is still
checked against the version it was read with (ADR-0010), so a concurrent change since the listing
is caught. What a promotion cannot recover are changes made to the instance *while* it was
read-only: they become the baseline and are not written, as under NHibernate's
`SetReadOnly(false)`. A load whose mode is writable only because `DefaultReadOnly` is `false`
promotes too; a query that says `SetReadOnly(true)` never does.

The cost is one integer read on an identity-map hit of a type that has read-only entries, and one
`Capture` when it promotes. Promotion verifies the instance's tenant first (`Ensure` with
`TenantAssignment.Verify`), since the scan skipped it while it was read-only (Decision 2).

**Alternative: NHibernate's rule** (the first mode wins until `SetReadOnly`). Simpler to state,
and what a user coming from NHibernate expects; the cost is the silent loss above (open
question 1).

## Decision 6: `Delete`, `Add`, `Lock` and native writes of a read-only instance

- **`Delete` is allowed** (NHibernate). The `DELETE` binds the tracked identifier and, for a
  versioned entity, the instance's version (`BindVersion`), neither of which needs a snapshot; the
  0-row check applies (ADR-0019). The entry keeps its `ReadOnly` flag while `Removed`; an `Add`
  that cancels the delete returns it to read-only `Loaded`.
- **`Add` of the tracked read-only instance** is what it is today for a tracked instance: nothing,
  or the cancellation of its delete.
- **`Lock(entity, LockMode.Force)` is refused** with `InvalidOperationException` (it sends a
  version-only `UPDATE`, ADR-0020 Amendment 4): read-only means never updated. The row locks
  (`Upgrade`, `UpgradeNoWait`, `UpgradeNoKey`) are allowed; they compare the row's version with
  the instance's (`MatchesRowVersion`), which needs no snapshot. **To pin:** NHibernate's
  `Lock(readOnly, LockMode.Force)`.
- **A native write** (`ExecuteUpdate`, `UPDATE … RETURNING` read with `AddEntity`) is the user's
  SQL and is never refused; `EntityRefresh` applies to read-only instances as described in
  Decision 5.
- **A pessimistic read-only query** (`SetLockMode` with `SetReadOnly(true)`) is allowed: locking
  rows the application will not write through the session is a legitimate consistent read.

## Decision 7: the mapping flag `Mutable(false)`

An entity mapped `Mutable(false)` (reference data, a table fed by another system, a view) is read
only by its mapping:

- **Every loaded instance is read-only**, whatever `DefaultReadOnly` or a query says;
  `SetReadOnly(entity, false)` throws `InvalidOperationException` (Hibernate: "cannot make an
  immutable entity modifiable"); promotion never applies; `Lock(…, Force)` is refused.
- **`Add` and `Delete` stay allowed** (NHibernate's `mutable="false"` allows insert and delete; an
  append-only table, such as an audit log, is the typical immutable entity). Whether the owner
  wants them refused is open question 3.
- **The generated persistence changes** (the only generator change of this ADR): the
  `<Stem>Snapshot` struct is emitted empty, `Capture` returns `default`, `Changes` returns an empty
  `ColumnSet`, and `BindUpdate` throws `NotSupportedException` naming the entity. The update
  statements are never rendered (`EntityStatements.Update` is already lazy). A new static member
  of the contract tells the runtime, with a default so hand-written persistence keeps compiling:

  ```csharp
  // IEntityPersistence<TEntity, TId, TSnapshot>
  static virtual bool IsMutable => true;
  ```

  The tracker reads it once into a field and treats every loaded entry as read-only. An empty
  struct still takes one byte per slot, which the lazy array of Decision 2 never allocates for
  such a type.
- **The schema validation** (ADR-0029) is unchanged: an immutable entity over a view validates
  like a table.
- **Diagnostics** (Decision 8): a non-constant argument, and an orphan-deleting collection on an
  immutable owner.

**Rejected: an immutable mapping that also refuses loads as writable at run time by checking every
member** (Hibernate 6's "immutable entity update" checks). Without a snapshot there is nothing to
check against; with one the feature saves nothing.

## Decision 8: diagnostics (ids TORP0135 to TORP0139, reserved for this ADR)

| Id | Severity | Category | When | Message |
| --- | --- | --- | --- | --- |
| TORP0135 | Error | `Torpor.Mapping` | `Mutable(...)` cannot be read: its argument is not a constant `true` or `false` (as TORP0101 for `OptimisticLock`), or it is called more than once (the DSL has no general duplicate-call diagnostic) | "The Mutable call of '{0}' cannot be read: {1}" |
| TORP0136 | Warning | `Torpor.Mapping` | an entity mapped `Mutable(false)` owns a collection whose cascade includes `DeleteOrphans`: a loaded immutable owner's membership change is refused at the flush (Decision 4), so orphans can never be deleted | "'{0}' is immutable, so its collection '{1}' never deletes orphans" |
| — | Error | `Torpor.Context` | `[Sql(ReadOnly = true)]` on a method that returns no entity | **TORP0077 gains a reason** (recommended), as it did for `RefreshEntity` on a query that does not return entities (ADR-0023, Amendment 2) |

TORP0137 to TORP0139 are held free: TORP0137 for the `[Sql]` case should the owner prefer an id of
its own to a new reason of TORP0077, TORP0138 for a read-only flag on signature queries (open
question 5).

The runtime refusals (`SetReadOnly` of an untracked or immutable instance, `Lock(…, Force)` of a
read-only one, a modified collection of a read-only owner at the flush) are
`InvalidOperationException`s whose messages name the entity type, the identifier and the remedy.

## Decision 9: `Evict`, `Clear` and `Contains` (ADR-0031, #87)

ADR-0031 was not readable when this was written. What this ADR assumes, to be checked against it
when #87 lands:

- `Evict(entity)` forgets a read-only entry through the same `Forget` that clears the flags byte
  (Decision 2), so a later load of that identifier starts over in the mode of that load.
- `Clear()` forgets every entry; the read-only count and the lazily allocated snapshot array are
  reset with the table, or kept for reuse, by whatever rule ADR-0031 gives the other arrays.
- `Contains(entity)` answers `true` for a read-only instance: it is tracked.
- Evicting a read-only entity is the cheap way to drop it from a long-lived session; the
  identity-map entry and the entity reference are the only bytes left to free.

If ADR-0031 chose otherwise (for instance, refuse `Evict` of an entry with pending writes), a
read-only entry has none unless it is `Removed`, and follows the rule for that state.

## Decision 10: what it saves, and how it is proved

Estimated from the code and notes 0013 and 0015 (to be measured, not claimed):

| Cost of a tracked read | Read-only, type with only read-only entries | Read-only, type with mixed entries |
| --- | --- | --- |
| `Capture` at load (copy of every member) | saved | saved |
| `jsonb` member: serialized text in the snapshot (ADR-0027) | saved (one string per document per row) | saved |
| The snapshot slot (`sizeof(TSnapshot)`; ~55 B `OrderLine`, ~110 B `Order`) and its share of the array growth | saved | **not** saved (the array exists for the writable entries) |
| Identity-map entry (~36 B), entity reference, identifier, state, flags | kept (identity) | kept |
| Each later flush: `Changes` (~15 ns per `Order`), cascade visit (~6 ns), tenant scan | saved | saved |

At 100 owners × 100 lines (note 0015's fetch, 381 B per line) the expected saving is the snapshot
slot, about 55 B per line or about 14%, plus the flush work. The identity map is what a read-only
entity keeps and a DTO or a stateless read (ADR-0033) does not; the guide's table of query styles
gains the row "read-only entities: identity, lazy loading, no snapshot, no writes".

**Allocation tests** (`tests/Torpor.Allocations.Tests`, over the scripted driver of note 0015,
exact bytes, both target frameworks):

- `ReadOnlyAllocationTests.ReadOnlyListSavesTheSnapshotOfEachRow`: `Query<Order>().List()` of N
  orders, tracked and `SetReadOnly(true)`, each in a fresh session; the read-only call allocates
  less by at least `N × sizeof(OrderSnapshot)` (read through `Unsafe.SizeOf` of the generated
  struct) and is pinned to its exact bytes.
- `ReadOnlyAllocationTests.ReadOnlyFetchSavesTheSnapshotOfEachChild`: the same with
  `.Fetch(OrderAssociations.Lines)`, per line.
- `ReadOnlyAllocationTests.ReadOnlyJsonbReadSerializesNothing`: a `jsonb` entity read read-only
  allocates no snapshot text.
- `ReadOnlyAllocationTests.FlushAfterReadOnlyListAllocatesNothing`: the flush after a read-only
  list allocates 0 B, and its unit twin (a counting persistence in `Torpor.Tests`) shows `Changes`
  is never called.
- `ReadOnlyAllocationTests.PromotionCapturesOnce`: a promoted instance allocates the snapshot
  array once.

**Benchmarks** (the coordinator runs them; this ADR runs none): a new
`EndToEnd/ReadOnlyListBenchmarks` (criteria list of N = 10, 100, 1000 orders: tracked, read-only,
DTO projection, NHibernate's `SetReadOnly(true)`), and a `ReadOnly` parameter on
`UnitOfWork/CleanFlushMatrixBenchmarks` (the flush after N read-only entities against N tracked).
Filters to run: `*ReadOnlyList*`, `*CleanFlushMatrix*`; controls `*LoadManyById*`,
`*SqlEntityQuery*`, `*ChildrenOfMany*`.

## Decision 11: observability

Nothing changes (ADR-0028): a read-only query is a statement like any other, observed by the same
`QueryCommand` calls, logged, traced and measured the same way. No tag says read-only: the
activity is started where the mode is not known, and the statement is the same SQL.
`torpor.flush.tracked_entities` counts read-only entries, which are tracked (open question 7).

## Deviations from NHibernate

1. **Promotion** (Decision 5): a writable load of a read-only instance makes it writable.
   NHibernate keeps it read-only.
2. **A read-only owner's collection changes are refused** at the flush (Decision 4). NHibernate
   writes them and increments the owner's version.
3. **`Lock(…, LockMode.Force)` is refused** for a read-only instance (Decision 6), if NHibernate is
   found to allow it.
4. `IsReadOnly` and `SetReadOnly` of an untracked instance throw `InvalidOperationException`, not
   `TransientObjectException`.
5. `SetReadOnly` and `IsReadOnly` are generic, like `Add` and `Delete`.

## Consequences

- Three required members on `ISession`, one on `ICriteria<TEntity>`, one on `ISQLQuery<TResult>`:
  breaking for implementers and decorators, as ADR-0025's were. `IEntityPersistence` gains a static
  virtual member with a default, which breaks nothing.
- In-memory changes of a read-only instance are lost without notice. The guide says so where it
  introduces the flag; promotion removes the most common way of meeting it.
- A session that mixes modes for one type saves no snapshot memory, only CPU.
- The cascade pass must still visit read-only owners with collections, to refuse a change: a
  read-only listing of owners with collections pays that visit (about 6 ns each in note 0013), not
  the dirty check.
- The flags byte, the read-only count and the lazy snapshot array touch the same code as
  ADR-0031's `Evict` and `Clear`; the two must be merged with care, which is why this lands after
  #87.

## Open questions for the owner

1. **Identity map**: promotion on a writable load (recommended), or NHibernate's "first mode wins
   until `SetReadOnly`"?
2. **Graph**: R1, the mode belongs to the call and later loads take `DefaultReadOnly`
   (recommended, NHibernate), or R2, a collection's members take their owner's mode?
3. **`Mutable(false)` and writes**: allow `Add` and `Delete` (recommended, NHibernate), refuse
   both, or refuse `Delete` only?
4. **`[Sql]`'s flag**: a `bool ReadOnly` that only forces read-only (recommended), or a
   three-state property (an enum `Default`, `ReadOnly`, `Writable`) so a `[Sql]` method can force
   writable in a `DefaultReadOnly` session?
5. **Signature queries**: no flag of their own (recommended for this ADR; they follow
   `DefaultReadOnly`), or an attribute on the partial method (a name that does not collide with
   `System.ComponentModel.ReadOnlyAttribute`, such as `[ReadOnlyResult]`; TORP0138 held for it)?
6. **Names**: `DefaultReadOnly`, `IsReadOnly`, `SetReadOnly` (NHibernate) and `Mutable(false)`
   (mapping-by-code), or `ReadOnly()` (FluentNHibernate) for the mapping?
7. **Metrics**: keep `torpor.flush.tracked_entities` as the identity map's size (recommended), or
   split read-only entries out with a tag?
8. **Hosting**: no `TorporOptions.DefaultReadOnly` (recommended; a read side sets it on its
   session), or an option like `DefaultFlushMode`?
9. **Modified collections of a read-only owner**: refuse at the flush (recommended), ignore them,
   or write them like NHibernate?

## Test plan

- **NHibernate reference tests** (`tests/Torpor.Reference.NHibernate/ReadOnly/`, PostgreSQL
  Testcontainers, NHibernate 5.7.1), written first, each pinning one behaviour this ADR follows or
  deviates from: a read-only criteria and a read-only native query (no `UPDATE` after a change);
  `DefaultReadOnly` and a query that overrides it; one instance per identifier across modes in both
  orders; `SetReadOnly(false)` after a change (the change is not written); `Delete` of a read-only
  instance; a read-only owner's collection change (written, version incremented); a fetch join in
  a read-only query; `Lock(readOnly, LockMode.Force)`; `mutable="false"` with insert, delete and a
  change.
- **Unit tests** (`tests/Torpor.Tests/Sessions/ReadOnly/`, scripted driver), sync and async for
  every call: no `Capture` and no `Changes` for a read-only entry (a counting persistence); a
  change to a read-only instance writes nothing and `IsDirty()` is `false`; promotion by `Get`, by
  a writable query and by `SetReadOnly(false)`, and none by a read-only query; `SetReadOnly(true)`
  drops the snapshot; delete, cancelled delete, refreshes; `Lock(Force)` refused, row locks
  allowed; a modified collection of a read-only owner refused at the flush and dirty for
  `IsDirty()`; `DefaultReadOnly` applied to every load kind (`Get`, criteria, native, fetch, lazy,
  batch, `Initialize`); staged reads outside a transaction publish the flag atomically; a failed
  call leaves no read-only entry (ADR-0017, Decision 8); tenant: the scan skips read-only entries,
  promotion verifies; untracked and immutable instances refused; the lazy snapshot array is never
  allocated for a read-only-only type.
- **Generator tests** (`tests/Torpor.Generators.Tests`): `Mutable(false)` emits the empty snapshot,
  `Capture`, `Changes`, the throwing `BindUpdate` and `IsMutable => false`; TORP0135; TORP0136;
  TORP0077's new reason for `[Sql(ReadOnly = true)]` on a DTO, scalar and command; a `[Sql]` entity
  method with `ReadOnly = true` emits `.SetReadOnly(true)`.
- **PostgreSQL scenarios** (`tests/Torpor.Npgsql.Scenarios/ReadOnly/`), under JIT and as the Native
  AOT binary (`scripts/test-npgsql-aot.sh`): a read-only listing then an edit of one row (promotion,
  version check), a read-only fetch, a `[Sql]` read-only method, an immutable entity's insert,
  delete and ignored change.
- **Allocation tests and benchmarks** as in Decision 10.
- **Guide**: `sessions.md` (a section "Read-only entities"), `queries.md` (the table of styles and
  each query kind), `mapping.md` (`Mutable(false)`), `diagnostics-reference.md`.

## Slices

1. **Tracker and session.** The flags byte, the read-only count and the lazy snapshot array in
   `EntityEntryTable`; `EntityTracking` through every materialize path and the staging set;
   `NeedsWrite`, `HasWrite`, the owner guard, the ownership scan and the cascade pass's refusal;
   `ISession.DefaultReadOnly`, `IsReadOnly`, `SetReadOnly` and promotion; the NHibernate reference
   tests first, then the unit tests. After #87.
2. **Query kinds.** `ICriteria.SetReadOnly`, `ISQLQuery<TResult>.SetReadOnly`, the fetch mode,
   `SqlAttribute.ReadOnly` with the generator's call and TORP0077's reason; the PostgreSQL
   scenarios (JIT and AOT).
3. **The mapping flag.** `Mutable(false)` in the DSL and the generator, `IsMutable`, the runtime
   refusals, TORP0135 and TORP0136.
4. **Proof and documentation.** The allocation tests, the benchmark classes (measured later by the
   coordinator), the guide pages.
