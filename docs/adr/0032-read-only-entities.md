# ADR-0032: Read-only queries and read-only entities

- **Status:** Accepted and implemented in
  [#118](https://github.com/danfma/torpor/pull/118), all four slices. On 2026-12-11 the owner
  decided every open question, 1 to 13, with the recommended default of each (see *Open questions
  for the owner*), so every decision below is that default. NHibernate's behaviour is pinned by the
  reference tests at `0eb28fd` (see *Evidence*). Where the implementation departs from the text, an
  *Implementation note* says so.
- **Date:** 2026-12-11
- **Amended by** [ADR-0035, Decision 2](0035-many-to-many-collections.md#decision-2-runtime-collection-joinkeystatettargetid-and-queue-lifecycle) (2026-12-23): a promotion is refused while an owning many-to-many holds a list Torpor wrapped whose join rows the session does not know (confirmed by the owner on 2026-12-23).
- **Issue:** [#88](https://github.com/danfma/torpor/issues/88) (milestone "MVP 2 — Session
  usability").
- **Depends on:** [#87](https://github.com/danfma/torpor/issues/87) (`Evict`, `Clear`, `Contains`,
  ADR-0031). ADR-0031 and its implementation were read on `origin/feat/session-evict` (the ADR at
  `41aba5a`, the code at `6c0c0f0`); Decision 2's storage and Decision 9 are written against them.
  Both change `EntityEntryTable` and `EntityTracker`, so this ADR is implemented after #87 lands.
- **Builds on:** ADR-0006 (query runtime, flush policy), ADR-0007 (delete), ADR-0009, ADR-0017,
  ADR-0019 (collections, fetch, batch loading), ADR-0010, ADR-0016, ADR-0020 (versions and locks),
  ADR-0013 (tenancy), ADR-0022 (explicit references), ADR-0023 (repositories, `[Sql]`,
  `EntityRefresh`), ADR-0024 (owner guard), ADR-0025 (dirty check), ADR-0027 (`jsonb` snapshots),
  ADR-0028 (observability). ADR-0033 (stateless session) does not use this ADR's tracker mode: its
  untracked reads come through the rows seam that ADR-0033 describes (see Decision 3).
- **Evidence:** the code at `3f5fe01` (`origin/main`): `src/Torpor/Sessions/{ISession,Session,
  IEntityPersistence,EntityModel,EntityRefresh,EntityOrigin}.cs`,
  `src/Torpor/Sessions/Tracking/{EntityTracker,EntityEntryTable,EntryState,StagedEntities,
  OwnerGuards}.cs`, `src/Torpor/Sessions/Queries/{EntityRows,EntityRows.Ordered,ISQLQuery,
  ISQLQueryOfTResult}.cs`, `src/Torpor/Sessions/Queries/Criteria/ICriteria.cs`,
  `src/Torpor/Contexts/SqlAttribute.cs`, `src/Torpor/Mapping/ClassMapping.cs`,
  `src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs`, `src/Torpor/Sql/EntityShape.cs`,
  `src/Torpor/Sessions/Loading/{ReferenceFetch,ReferenceResolution}.cs`,
  `src/Torpor.Generators/Contexts/Queries/Sql/SqlQueryEmitter.cs`; on `origin/feat/session-evict`
  (`6c0c0f0`): `src/Torpor/Sessions/Tracking/{EntityEntryTable,EntityTracker,EntityTrackers}.cs`
  and `src/Torpor/Sessions/Session.cs`; the measurements of `docs/benchmarks/0013-clean-flush.md`
  and `docs/benchmarks/0015-read-path-allocations.md`; issue #88's text (specification §8 has no
  read-only item; its item 5 is the stateless session of ADR-0033); the guide
  (`docs/guide/sessions.md`, `queries.md`).
  NHibernate's behaviour quoted below is pinned by the reference tests against NHibernate 5.7.1 in
  `tests/Torpor.Reference.NHibernate/ReadOnly/` at `0eb28fd` (branch `ro`): `ReadOnlyQueries`,
  `DefaultReadOnlySessions`, `InstanceReadOnlyMode`, `ReadOnlyIdentity`, `ReadOnlyFetches`,
  `ReadOnlyCollections`, `ReadOnlyDeletes`, `ReadOnlyLocks` and `ImmutableEntities` (the native
  queries through `ReadOnlyParcelQueries`); each claim names the test class that pins it, and the
  method where one test does. What no test pins is from NHibernate's and Hibernate's documentation
  (the read-only chapter, "Read-only entities").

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
   each query. A tenant-scoped session adds the flush's ownership scan of each entry (ADR-0013,
   Decisions 4 and 6), which `IsDirty()` also runs in full (ADR-0025, Consequences).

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
captures it again from the instance when the entity becomes modifiable (`InstanceReadOnlyMode`).
It does not dirty-check or update a read-only entity's properties or references
(`ReadOnlyQueries`), but it still dirty-checks and writes its collections, and for them increments
its version in the database with a version-only `UPDATE` that writes none of the entity's own
changes, while the instance keeps the version it was read with (`ReadOnlyCollections`). It allows
`Delete` (`ReadOnlyDeletes`), refuses `Lock` with `Force` or `Upgrade` as if the instance were
deleted (`ReadOnlyLocks`), and keeps one instance per identifier: a read-only query that meets a
modifiable instance returns it unchanged, and vice versa (`ReadOnlyIdentity`).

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

// ISQLQuery (the untyped query CreateSQLQuery returns; the placement decided in question 10)
ISQLQuery SetReadOnly(bool readOnly);

// Torpor.Contexts.SqlAttribute
public bool ReadOnly { get; set; }

// ClassMapping<TEntity> (the DSL; read by the generator, never run)
protected void Mutable(bool mutable);
```

- **`DefaultReadOnly`** (default `false`) is the mode of every load that does not say otherwise:
  `Get`, criteria, native `AddEntity`, `[Sql]` and signature queries, fetches, lazy and batched
  collection loads, `Initialize`. Changing it changes no entity already tracked (NHibernate,
  `DefaultReadOnlySessions.ChangingTheDefaultLeavesTheEntitiesAlreadyLoadedInTheirMode`). It
  can change at any time, like `FlushMode`; reading it never throws, setting it on a disposed or
  discarded session does.
- **`SetReadOnly(bool)` on a query** overrides the default for the entities that query loads, in
  both directions: `SetReadOnly(false)` loads writable entities in a `DefaultReadOnly` session
  (NHibernate,
  `DefaultReadOnlySessions.UnderDefaultReadOnlyACriteriaThatSetsReadOnlyFalseLoadsAWritableEntity`
  and its native twin, `…ANativeQueryThatSetsReadOnlyFalseLoadsAWritableEntity`). A criteria stays
  immutable: the call returns a new criteria, the last call wins, and `Count` ignores it.
- **On a native query it is a modifier of the untyped `ISQLQuery`**, called before the call that
  says what the rows are: `CreateSQLQuery($"...").SetReadOnly(true).AddEntity<Order>()`. Today
  `ISQLQuery` has no modifier at all (its holes are bound by the handler; it has `AddEntity`,
  `SetResultTransformer`, `List<T>`, `UniqueResult<T>` and `ExecuteUpdate`), and the typed
  `ISQLQuery<TResult>` has only `List` and `UniqueResult` (`ISQLQueryOfTResult.cs:38-86`), so this
  is the first modifier of either. The untyped query is the one place where the flag can apply to
  entities only: the query remembers it and returns itself, `AddEntity` reads it, and
  `SetResultTransformer`, `List<T>`, `UniqueResult<T>` and `ExecuteUpdate` ignore it, since they
  track nothing (NHibernate: no effect on non-entities). It is refused, like every other call, on a
  query already executed or consumed by `AddEntity` or `SetResultTransformer`. Putting it on
  `ISQLQuery<TResult>` instead would make it a member of the projection query too, where it can
  only be a no-op. The order is Torpor's, not NHibernate's: NHibernate's `IQuery.SetReadOnly`
  returns `IQuery`, not `ISQLQuery`, so NHibernate calls it after `AddEntity`
  (`ReadOnlyParcelQueries.ByNativeSql`), while Torpor's `AddEntity` consumes the untyped query, so
  the flag comes before it. The alternative was a typed entity query,
  `ISQLEntityQuery<TEntity> : ISQLQuery<TEntity>`, returned by `AddEntity` and carrying
  `SetReadOnly` (question 10, decided: the untyped query).
- **`[Sql(..., ReadOnly = true)]`** makes the generated call `.SetReadOnly(true)`, emitted before
  the `.AddEntity<T>(...)` that `SqlQueryEmitter` writes for an entity result
  (`src/Torpor.Generators/Contexts/Queries/Sql/SqlQueryEmitter.cs:103`). `ReadOnly`
  absent (or `false`) means "the session's default", not "writable": an attribute property cannot
  carry three states (question 4, decided: the `bool`). `ReadOnly = true` on a method that returns
  no entity is refused at build time (Decision 8).
- **Signature queries** (ADR-0023's bodiless partial methods) follow `DefaultReadOnly` and get no
  flag of their own in this ADR (question 5, decided).
- **`Get`** gets no read-only overload: a session in `DefaultReadOnly` mode reads read-only, and
  `SetReadOnly(entity, true)` turns a writable instance read-only after the fact.
- **`IsReadOnly` and `SetReadOnly(entity, …)`** take an instance the session tracks; an untracked
  instance (never seen, or deleted by a flush) throws `InvalidOperationException` (NHibernate
  throws `TransientObjectException`,
  `InstanceReadOnlyMode.IsReadOnlyOfAnInstanceTheSessionDoesNotHoldThrowsTransientObjectException`;
  Torpor has no such type). An instance marked for deletion answers and accepts the call: its mode
  returns with it if the delete is cancelled. NHibernate refuses both calls for such an instance
  with `HibernateException` ("instance was not in a valid state",
  `ReadOnlyDeletes.TheModeOfAReadOnlyInstanceMarkedForDeletionCannotBeReadOrSet`); Torpor answers
  because the mode is kept with the entry while it is `Removed` (Decision 6), a deviation.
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
   `_snapshots` holds `default`, when the type has a snapshot array at all (see *Storage*).
2. **It is never dirty-checked.** `FindUpdate` (via `NextWrite` for `WriteKind.Update`) skips it,
   so do `HasWrite` (`IsDirty`, ADR-0025) and the owner guard (ADR-0024): a read-only owner is never
   given a version-only update.
3. **It is never updated.** A change made in memory to a read-only instance is **ignored without
   notice**: there is no snapshot to notice it with. This is the price of the feature and
   NHibernate's behaviour (`ReadOnlyQueries.AChangeToAnEntityOfAReadOnlyCriteriaIsNotWritten`, and
   `IsDirty()` answers `false`); the guide must say it in one sentence where it introduces the flag.
4. **It stays in the identity map** with its identifier, standing (`Loaded`, `Removed`) and owner
   links, so `Get` returns it, a later query of its row returns it, its lazy collections load and
   `Delete` finds it. `Contains` (ADR-0031) answers for it as for any entry: `true` while it is
   `Loaded`, `false` once it is marked for deletion (ADR-0031, Decision 4 and its open question 1;
   `EntityTracker.Contains`, `EntityTracker.cs:1151-1153` on `feat/session-evict`, which tests the
   standing, not the mode).
5. **The flush's tenant ownership scan skips it** (ADR-0013, Decisions 4 and 6; `IsDirty()` runs the
   same scan, ADR-0025 Consequences): it binds no tenant because it writes nothing. Its row's tenant
   was verified when it was read (`VerifyRow`), as for every row. Becoming writable verifies its
   tenant first (Decision 5).

   *Implementation note.* A read-only instance marked for deletion is not skipped: its `DELETE` is
   a write, so the scan verifies its tenant as for any entry marked for deletion.

**Storage, against ADR-0031's table.** On `feat/session-evict` the entry table keeps six parallel
arrays (`_entities`, `_snapshots`, `_states`, `_ids`, `_unseen`, `_versionDue`). `Forget` empties an
entry in place and is idempotent (`EntityEntryTable.cs:142-158`). The table is sparse when at least
16 slots and at least half the entries are forgotten (`MinimumForgottenToCompact`, `IsSparse`,
`:24`, `:62-63`); `Compact` then moves the live entries down in order, rewrites the identity map and
returns an old-to-new index map (`:169-197`), through which the tracker remaps the owner links, the
returned versions and the association loaders' batch marks (`CompactIfSparse`,
`EntityTracker.cs:1197-1209`: `OwnerLinks.Remap`, `RemapReturnedVersions`,
`AssociationLoaders.RemapMarks`). Compaction runs at the end of `Evict` and after a flush whose
writes were accepted when no statement is executing (`Session.cs:472`, `:1178-1182`), never inside a
flush or a statement. `Clear` forgets every entry and keeps the capacity (`:203-212`). This ADR adds
three things to that table:

- **The flags byte.** `_unseen` (`bool[]`) becomes a `byte[]` of flags (`Unseen = 1`,
  `ReadOnly = 2`), so the read-only mark costs no new array. Every place ADR-0031 touches `_unseen`
  touches the byte: `Append` sets it (`ReadOnly` for a read-only load), `Forget` and `ClearSlots`
  clear it, `MoveEntry` moves it with the entry during `Compact`, and `MarkLoaded` clears `Unseen`
  only.
- **The read-only count.** The table counts its read-only entries, so the paths that would consult
  the flag (an identity-map hit that may promote, Decision 5; the ownership scan; the dirty check)
  read one integer when the type has none. The count changes where the flag does: up at a read-only
  append and at `SetReadOnly(entity, true)`; down at a promotion, at `SetReadOnly(entity, false)`
  and at `Forget` of a read-only entry, which is how `Evict`, `Clear`'s cascade and a flushed delete
  keep it right (a second `Forget` does nothing, as today). `Compact` moves only live entries, each
  with its flags, so it leaves the count as it is; `Clear` sets it to 0 with the other counts.
- **The snapshot array is allocated lazily** (recommended): `_snapshots` stays empty (length 0)
  until the first entry that needs a snapshot (a writable load, a promotion, an insert of a mutable
  type accepted by a flush), and is then allocated at the table's capacity; `Resize` grows it only
  once it exists. Each member that touches it today skips it while it is not allocated: `Forget`,
  `MarkLoaded` and `ReplaceSnapshot` write a slot, `MoveEntry` copies one during `Compact`, and
  `ClearSlots` (the tail of `Compact`, and `Clear`) clears a range, which on the empty array would
  throw. `Clear` keeps the array once it exists, as it keeps the capacity of the others (ADR-0031,
  Decision 4), so a loop that clears between pages reuses it. A type whose entries are all read-only
  never allocates it, which is the memory saving the issue asks for (Decision 10). A type that mixes
  both modes pays for every slot, as today.

  *Implementation note.* The array is allocated when an entry becomes `New` (`Add`, and an `Add`
  that cancels the delete of an instance the session never saw), not when the flush accepts the
  insert. The flush then allocates no array of its own, so the allocation pins stay as they were.

**Rejected: separate tables for read-only entries** (a second set of parallel arrays without a
snapshot, with the identity map encoding which table holds an index). It would save the slot in a
mixed table too. An earlier draft rejected it because a promotion changes the entry's index; ADR-0031
already remaps indices at compaction, so that alone is no longer the reason. It is rejected because:

- **A promotion happens where indices may not move.** It happens at an identity-map hit: a query row
  read while the statement's reader is open (`Materialize`), a `Get`, a staged call whose staging
  and batch marks hold indices. ADR-0031 changes indices only outside a flush and outside a statement
  (Decision 6), so the move would wait for the next compaction point while the promoted entry
  already needs a snapshot slot that its table does not have.
- **Every lookup and walk would pay.** Every identity-map lookup (twelve `TryFindIndex` sites in
  `EntityTracker` on `main`) would decode which table an index names, and every walk (the flush, the
  ownership scan, the cascade pass, `Clear`'s cascade, `Compact`) would walk two tables and remap two
  sets of indices into one identity map.

The lazy array gets the common case (a listing of one type) for a few guarded lines.

**Rejected: a new `EntryState.ReadOnly`.** The states describe where an entry stands against the
database (`New`, `Loaded`, `Removed`, the three flush states, `Gone`); read-only is orthogonal to
them (a read-only entry can be `Loaded` or `Removed`). A state would double the switch arms and
lose the mode on `Delete`.

## Decision 3: the tracker takes a two-valued mode

The read paths reach the tracker through `Materialize`, `MaterializeStaged`, `MaterializeLocked`,
`Load`, `LoadLocked` and the staging set's publication. Each takes the call's mode as an internal
value (a `bool` would do as well; the enum names the call sites):

```csharp
internal enum EntityTracking : byte { Writable, ReadOnly }
```

- `Writable` is today's path.
- `ReadOnly` appends the entry with the `ReadOnly` flag and no `Capture`; the staging set
  (`StagedEntities`) stores no snapshot for such a row and publishes it with the flag.
  *Implementation note:* the staged row skips `Capture`; its record keeps a snapshot slot, left at
  `default` and never read.

Beside the mode, each call says whether an identity-map hit may promote (Decision 5). Both are
resolved once per call (the query's flag, else `DefaultReadOnly`) and passed as values, so a row
costs one comparison. The generated code is not involved: `Capture` is simply not called. No public
type changes.

*Implementation notes.* The query origin (`IQueryOrigin`, via `ITrackedQueryOrigin` and
`IReadModeSource`) is the one resolver of a call's mode: an explicit read takes
`ExplicitReadMode(the query's flag)`, an implicit one `ImplicitReadMode`.
`IEntityRowsSource.EntityQueryOf<TEntity>` takes `(command, refresh, readOnly)` and constructs
`SqlEntityQuery<TEntity, EntityRows<TEntity>>` with `this` as `IReadModeSource` and
`ReadMode.NoPromotion` as its initial placeholder (since `ReadMode` is never `default`). When the
native query executes, `ISqlEntityRows<TEntity>.Prepare(staged, readOnly)` resolves the mode
through the `IReadModeSource` passed at construction against the session's current
`DefaultReadOnly`.

`SetReadOnly` comes before `AddEntity`, so the flag is known when the query is built. The mode is
not: without an explicit flag it is the session's `DefaultReadOnly` as it is when the query runs,
not when `AddEntity` is called. For that reason `EntityRows` keeps the `IReadModeSource` until
execution rather than resolving the mode in `EntityQueryOf`.

One call never stages a type in two trackings, because its fetches read in its mode (Decision 4)
and no lazy load runs while it reads; the staging set refuses a second tracking as a broken
invariant.

**Untracked is not a tracker mode** (changed after review; an earlier draft had a third value,
`Untracked`, for ADR-0033). An untracked read appends nothing, so it needs nothing the tracker holds:
no entry table, no staging, no identity map, no owner links. ADR-0033 supplies untracked rows at the
rows seam instead: the code that consumes rows is already generic over the rows type
(`EntityList<TEntity, TRows>`, `UniqueEntity<TEntity, TRows>`, `EntityRowList`, each with
`TRows : struct, IEntityRows<TEntity>`), and `IEntityRowsSource.EntityQueryOf<TEntity>`
(`IEntityRowsSource.cs:15`, `Session.cs:804`) is where a session chooses how native rows become
entities (`EntityRows<TEntity>` vs `UntrackedRows<TEntity>`). The six tracker paths stay at two
modes, and a stateless session never builds a tracker (ADR-0033, Decisions 1 and 5).

## Decision 4: collections, references and fetches of a read-only entity

**Loading is allowed.** A read-only entity's collections are lazy and load on first read, through
`Initialize` and through batch loading, exactly as a writable entity's; its references are
initialized by `Initialize` (ADR-0022). Read-only restricts writing, not reading.

**What a load through a read-only entity loads** — decided (question 2), **R1: the mode belongs to
the call, not to the graph.** It is NHibernate's rule for collections, not for lazy references.

- A read-only query, and its `Fetch` statements (ADR-0017), which are part of that call, load
  read-only entities. NHibernate does the same for a fetch join
  (`ReadOnlyFetches.AFetchJoinOfAReadOnlyCriteriaLoadsReadOnlyMembers`).
- A lazy collection load, a batched load, `Initialize` and `Get(id, association)` are calls of
  their own and take `DefaultReadOnly` for the rows they add, whatever the mode of the owner that
  triggered them. The implicit ones (lazy, batched, `Initialize`, and the association that
  `Get(id, association)` initializes) never promote an instance they meet (Decision 5). NHibernate
  does the same for a lazy collection, in both directions
  (`ReadOnlyFetches.ALazyCollectionOfAReadOnlyOwnerLoadsWritableMembersByDefault` and
  `…ALazyCollectionOfAWritableOwnerLoadsReadOnlyMembersUnderDefaultReadOnly`).
- **A lazy reference differs in NHibernate.** Its read-only query creates the proxy of each
  reference it does not fetch, read-only like the query's rows, and the proxy stays read-only when
  it is initialized later, even with `DefaultReadOnly` `false` (`ReadOnlyFetches`:
  `ALazyReferenceOfAReadOnlyEntityIsAReadOnlyProxyThatStaysReadOnlyWhenInitialized`).
  A Torpor reference that was not fetched holds only its key (`Unloaded<TId>`, ADR-0022), no
  instance, so its target is first loaded by `Initialize`, a call of its own that takes
  `DefaultReadOnly` under R1. This is a deviation (*Deviations from NHibernate*).

Under R1 a listing whose lines or references should be read-only either fetches them in its
read-only query or sets `DefaultReadOnly`. Batch loading is unchanged: it gathers owners of both
modes into one statement.

**Alternative R2: a collection's members take their owner's mode.** It keeps an aggregate
uniformly read-only without `DefaultReadOnly`, but the batch loader would have to gather owners of
one mode only (one more filter in `ICollectionOwners.Collect`), a member reached from a read-only
and a writable owner would take the mode of whichever loaded it first, and references would need
their own rule. Not taken (question 2, decided: R1).

**Membership changes of a read-only owner's collection are refused at the flush** (decided,
question 9). NHibernate still writes them: it inserts or deletes the members and increments the
owner's version in the database with a version-only `UPDATE` that writes none of the owner's own
changes, but leaves the in-memory instance at the version it was read with
(`ReadOnlyCollections`:
`AddingToTheCollectionOfAReadOnlyOwnerInsertsTheMemberAndIncrementsTheStoredVersion`,
`RemovingFromTheCollectionOfAReadOnlyOwnerIncrementsTheStoredVersion` and
`AChangeOfAReadOnlyOwnerBesideACollectionChangeIsNotWritten`). Torpor's collection knows it was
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

| Situation | NHibernate | Torpor (decided) |
| --- | --- | --- |
| A read-only query meets a writable tracked instance | returned unchanged, stays writable | the same |
| A writable explicit read (`Get`, a query the application runs, that query's fetches) meets a read-only tracked instance | returned unchanged, stays read-only | **promoted**: it becomes writable, its snapshot captured from its current state |
| A writable implicit load (a lazy or batched collection load, `Initialize`) meets a read-only tracked instance | returned unchanged, stays read-only | the same: **not promoted** |
| `SetReadOnly(entity, true)` | snapshot dropped | snapshot dropped (its slot set to `default`) |
| `SetReadOnly(entity, false)` | snapshot captured from the current state | the same, after verifying its tenant |
| A refresh (`EntityRefresh.Full`) of a read-only instance | stays read-only | the same: members overwritten, no snapshot |
| `Add` of a new instance under `DefaultReadOnly` | writable (the default applies to loads only) | the same |

The NHibernate column is pinned at `0eb28fd`, row by row: `ReadOnlyIdentity`'s
`AReadOnlyQueryReturnsTheWritableInstanceAlreadyLoadedAndLeavesItWritable` (row 1),
`AWritableGetReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly` and
`AWritableQueryReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly` (row 2) and
`ARefreshOverwritesAReadOnlyInstanceAndKeepsItReadOnly` (row 6); `InstanceReadOnlyMode`'s
`SetReadOnlyTrueDropsAChangeMadeWhileTheInstanceWasWritable` (row 4),
`SetReadOnlyFalseAfterAChangeDoesNotWriteThatChange` and
`AChangeMadeAfterSetReadOnlyFalseIsWritten` (row 5); and
`DefaultReadOnlySessions.UnderDefaultReadOnlyASavedEntityIsWritable` (row 7). Row 3 is from the
documentation: no test meets a read-only instance through a writable lazy load.

**Why promotion (a deviation).** The common sequence is a read-only listing, then the user picks
a row and the application loads it to edit: `Get` hits the identity map and, under NHibernate's
rule, returns the read-only instance, whose edits are then silently lost. With promotion the edit
is written. The snapshot taken at promotion is the instance's current state: for an instance that
was not changed while read-only it is the row as read, and a versioned entity's update is still
checked against the version it was read with (ADR-0010), so a concurrent change since the listing
is caught. What a promotion cannot recover are changes made to the instance *while* it was
read-only: they become the baseline and are not written, as under NHibernate's
`SetReadOnly(false)`. A read whose mode is writable only because `DefaultReadOnly` is `false`
promotes too; a query that says `SetReadOnly(true)` never does.

**Where a hit promotes** (decided: explicit reads only). Each identity-map hit of a writable
call is listed, with whether it promotes:

| Hit point (on `main`) | Promotes |
| --- | --- |
| `Get`, `GetAsync`, `Get(id, association)` for the root (`Session.cs:164`, `:183`, `:199`, `:246`) | yes; a hit marked for deletion answers `null` and promotes nothing |
| `Get(id, lockMode)` (`PessimisticLocks.cs:74`, `:109`; `ExplicitVersionIncrement.cs:329`) | yes, once the lock has verified the row (*Implementation notes* below): so `Get(id, LockMode.Force)` of a read-only instance increments its version and then promotes it, while `Lock(entity, Force)` does not promote and is refused (Decision 6) |
| a row of a criteria, native, `[Sql]` or signature query (`Materialize`, `MaterializeStaged`, `MaterializeLocked`, `EntityTracker.cs:886`, `:937`, `:911`) | yes, for the root rows and for the rows of the query's own `Fetch` statements |
| a reference fetch's tracked target (`ReferenceFetch.Resolve`, `ReferenceFetch.cs:97`) | yes when the fetch belongs to a query the application runs; no when it belongs to `Initialize` |
| a lazy collection load, a batched load, `Initialize` (their rows go through `Materialize` too) | **no** |

An implicit load does not promote because the application did not ask for the instance: with
`DefaultReadOnly` `false` (the default), a writable lazy load would otherwise silently promote the
children an earlier read-only fetch had read, and with them undo the memory and the flush work the
read-only query saved. The tracker learns which kind of call it serves from the value Decision 3
passes beside the mode. Promoting on `Get` and on root rows only, or on every writable load, was
weighed and not taken (question 11, decided).

**The order at a promoting hit** is fixed, so the snapshot always describes the instance as the call
returns it:

1. The tenant is verified (`Ensure` with `TenantAssignment.Verify`), since the scan skipped the
   entry while it was read-only (Decision 2). A refusal fails the call and leaves the entry
   read-only.
2. The refresh the call asks for is applied, as `RefreshTracked` applies it at a hit today:
   `EntityRefresh.Full` overwrites the members from the row, `Version` takes the row's version,
   `None` changes nothing.
3. `Capture` copies the resulting state into the entry's slot (allocating the snapshot array if this
   is the type's first snapshot, Decision 2).
4. The flag is cleared and the read-only count decremented.

A promotion is applied at the hit, also in a staged call outside a transaction, and is not undone
when that call fails (recommended): it changes nothing the database is compared with except the
baseline, which becomes the instance's current state, exactly what `SetReadOnly(entity, false)`
would make it. Deferring it to the staging set's publication would keep a staged call atomic for
modes too, at the cost of a list of indices to promote in `StagedEntities`.

The cost is one integer read on an identity-map hit of a type that has read-only entries, and one
`Capture` when it promotes.

*Implementation notes.*

- A promotion (a hit or `SetReadOnly(entity, false)`) also makes the owner's collections take
  their current membership as their baseline. A bag changed while the owner was read-only becomes
  unmodified, and its members become its snapshot, so that change is not written, as for the
  owner's own members. A change made after the promotion is compared with that membership. The
  flush's refusal of a changed collection of a read-only owner says so.
- *Amended by [ADR-0035, Decision 2](0035-many-to-many-collections.md#decision-2-runtime-collection-joinkeystatettargetid-and-queue-lifecycle):*
  a promotion is refused, before it changes anything, while an owning many-to-many holds a list
  Torpor wrapped whose join rows the session does not know. A plain list put in such a field is not
  refused, and the next flush writes it as a replacement.
- `SetReadOnly(entity, true)` on a new entity is allowed: the flush inserts it, and it is read-only
  afterwards.
- A member added to a collection while its owner was read-only, that no row holds, is not cascaded
  to after a promotion: the promotion records it as **unwritten**, so a later flush neither
  inserts it by cascade nor counts it as a change of the owner, and removing it changes nothing.
  A member added after the promotion is written as usual.
  - **Which members are unwritten.** The promotion splits the bag by what holds a row. A member is
    *seen* when the snapshot held it already, or when the session tracks it as loaded or marked
    for deletion. Any other member has no row: the session does not track it, or tracks it as
    new. An evicted member with a row stays seen if the snapshot held it. A member tracked as new
    is unwritten too, but the session inserts it by itself, so its insert stands whether the bag
    is loaded or not, and removing it from the bag changes no version.
  - **The bag stores the state.** Its snapshot is the seen members, then the unwritten ones at its
    tail, and a count says how many. `Snapshot()` gives the first part, which orphan detection
    reads, and nothing else knows the layout. The count takes the place of a flag, so the bag
    keeps its size.
  - **It stays unwritten for as long as the bag holds its instance.** Replacing it with itself by
    index, or replacing or removing one of two occurrences, does not make the flush insert it. It
    leaves the baseline when the last occurrence goes, and adding it again is then a change that
    is written. Replacing a member with itself by index still marks the bag modified, as for any
    member (NHibernate's indexer does the same). `Remove(item)` finds the index of the first
    member equal to `item` and takes the instance at that index as the one that left, since an
    entity may override `Equals`.
  - **What the last occurrence leaving means** depends on what the session did with the member. If
    it is untracked, or tracked as new, no row holds it: nothing is written for the removal, and a
    pending insert stands. So `session.Add(member)` and the removal give the same result in either
    order: one insert, no change of the owner's version, no orphan delete. If a flush inserted it,
    it is a seen member: removing it is a change of the membership, and with `DeleteOrphans` its
    row is deleted.
  - **`session.Add(member)` on an unwritten member.** In an inverse collection the flush inserts
    it with the key its own reference to the owner holds. In a key-owning collection (ADR-0019)
    the flush links it to the owner whose collection holds it, as the cascade links a member it
    admits. A flush settles a bag that holds unwritten members, modified or not, whether its owner
    is writable or was made read-only again: a member the session wrote leaves the unwritten ones
    and the queue of an unloaded bag, so deleting it, evicting it or moving it to another owner is
    not undone by a load, and removing it afterwards is a change. Settling the bag of a read-only
    owner is no change of it: nothing is cascaded, linked or refused, and `IsDirty()` does not
    change. When the bag loads and its rows hold the member, it is no longer unwritten.
    A read-only owner links nothing, so a member of its key-owning collection that is added to the
    session while the owner is read-only stays refused at the flush, before any SQL, as a member
    that is in no owner's collection; the application makes the owner writable first.
  - **Tenant ownership.** In a collection that cascades Persist, an unwritten member the session
    does not track is not verified by the flush or by `IsDirty()`: no row holds it and the cascade
    neither admits nor writes it. One the session tracks, and every other member of the bag, is
    verified as usual.
  - **Bags that keep no snapshot, and unloaded ones.** A bag without `DeleteOrphans` holds only its
    unwritten members in the snapshot, and so does an unloaded one. An initialized bag without
    `DeleteOrphans` cannot tell an evicted member that has a row from one never written: if the
    member was evicted before the promotion and the bag had changed, removing it does not move the
    owner's version. Unloaded bags remove `WithRow` entries immediately on `Evict` (ADR-0031,
    Decision 3). A test flushes an unloaded bag twice, and `Accepted` asserts the layout in Debug
    builds.
- `SetReadOnly` is refused (`InvalidOperationException`) for an entry a flush is writing, the
  version-only update the flush sends for the owner of a changed collection (ADR-0024) included.
  `SetReadOnly(entity, true)` drops the pending changes, and with them an owner's version-only
  update that is due and not yet being written, for example when code the flush calls makes the
  owner read-only before the guards are sent.
- A reference fetch promotes its tracked targets while it resolves the keys, before the call's
  staging is published and before `Fill` writes any reference. A target that another tenant owns
  fails the call with no reference written; a target promoted before it stays writable, as above.
  `Fill` itself neither promotes nor verifies a tenant.
- A locked read promotes only a row its lock verified, as a refused tenant leaves the entry
  read-only (step 1): a stale row fails the call and leaves the entry read-only, with no snapshot
  captured. A writable locked query's row that is stale against its read-only entity is not
  promoted (`MaterializeLocked`), and neither is the instance of a locked `Get` whose row the
  lock's verification finds stale (`Upgrade` and its kin), or whose version-only `UPDATE` affects
  no row (`Force`): `Get(id, lockMode)` finds the instance without promoting it and promotes it
  after the statement. `Force` verifies the tenant of the instance it will promote before it sends
  the `UPDATE`, so it never writes for an instance that stays read-only.
- `Get(id, LockMode.Force)` under `DefaultReadOnly` is a read-only call, so it does not promote:
  it is refused like `Lock(entity, Force)` (Decision 6).

**Alternative: NHibernate's rule** (the first mode wins until `SetReadOnly`). Simpler to state,
and what a user coming from NHibernate expects; the cost is the silent loss above. Not taken
(question 1, decided: promotion).

## Decision 6: `Delete`, `Add`, `Lock` and native writes of a read-only instance

- **`Delete` is allowed** (NHibernate: `ReadOnlyDeletes.DeletingAReadOnlyInstanceDeletesItsRow`;
  a versioned delete checks the version read, `DeletingAReadOnlyVersionedInstanceChecksItsVersion`).
  The `DELETE` binds the tracked identifier and, for a versioned entity, the instance's version
  (`BindVersion`), neither of which needs a snapshot; the 0-row check applies (ADR-0019). The entry
  keeps its `ReadOnly` flag while `Removed`; an `Add` that cancels the delete returns it to
  read-only `Loaded`.
- **`Add` of the tracked read-only instance** is what it is today for a tracked instance: nothing,
  or the cancellation of its delete.
- **`Lock(entity, LockMode.Force)` is refused** with `InvalidOperationException` (it sends a
  version-only `UPDATE`, ADR-0020 Amendment 4): read-only means never updated. The row locks
  (`Upgrade`, `UpgradeNoWait`, `UpgradeNoKey`) are allowed; they compare the row's version with
  the instance's (`MatchesRowVersion`), which needs no snapshot, and write nothing. NHibernate
  refuses both kinds: `Lock(readOnly, Force)` and `Lock(readOnly, Upgrade)` throw
  `ObjectDeletedException` ("attempted to lock a deleted instance"), send nothing and leave the
  instance read-only (`ReadOnlyLocks.LockingAReadOnlyInstanceWithForceThrowsObjectDeletedException`
  and `…WithUpgradeThrowsObjectDeletedException`). Torpor's refusal of `Force` names the read-only
  mode, not a deletion, and allowing the row locks is a deviation (*Deviations from NHibernate*):
  a row lock writes nothing, and a pessimistic read-only query (below) locks the same rows.
- **A native write** (`ExecuteUpdate`, `UPDATE … RETURNING` read with `AddEntity`) is the user's
  SQL and is never refused; `EntityRefresh` applies to read-only instances as described in
  Decision 5.
- **A pessimistic read-only query** (`SetLockMode` with `SetReadOnly(true)`) is allowed: locking
  rows the application will not write through the session is a legitimate consistent read.

## Decision 7: the mapping flag `Mutable(false)`

An entity mapped `Mutable(false)` (reference data, a table fed by another system, a view) is read
only by its mapping:

- **Every instance is read-only**, loaded or added, whatever `DefaultReadOnly` or a query says;
  `SetReadOnly(entity, false)` throws `InvalidOperationException` (NHibernate throws the same type,
  "Cannot make an immutable entity modifiable."); promotion never applies; `Lock(…, Force)` is
  refused.
- **`Add` and `Delete` stay allowed** (decided, question 3; NHibernate's `mutable="false"` allows
  insert and delete; an append-only table, such as an audit log, is the typical immutable entity).
- **NHibernate pins all of it** (`ImmutableEntities`): `AnImmutableEntityIsInserted`,
  `AnImmutableEntityIsDeleted`, `ALoadedImmutableEntityIsReadOnlyWhateverTheModeAsked` (`Get` and
  a criteria with `SetReadOnly(false)`), `AChangeToALoadedImmutableEntityIsNotWritten` (and
  `IsDirty()` answers `false`) and
  `SetReadOnlyFalseOfAnImmutableEntityThrowsInvalidOperationException`.
  **A saved instance is read-only at once**: after `Save` and `Flush`, `IsReadOnly` answers `true`
  and a later change is not written
  (`ASavedImmutableEntityIsReadOnlyAndItsLaterChangeIsNotWritten`). Torpor matches: `Append` sets
  the flag for every entry of an immutable type, a new one included, so the instance is read-only
  from its `Add` on; its `INSERT` is bound from the instance as usual, the flush that accepts it
  captures no snapshot, and a later change is never written.
- **The generated persistence changes** (the mapping flag's generator change; the other is the
  `[Sql]` call of Decision 1): the
  `<Stem>Snapshot` struct is emitted empty, `Capture` returns `default`, `Changes` returns an empty
  `ColumnSet`, and `BindUpdate` throws `NotSupportedException` naming the entity. The update
  statements are never rendered (`EntityStatements.Update` is already lazy). The runtime learns it
  from the entity's shape, next to the other table-level facts it already reads there
  (`EntityShape.IsVersioned`, `IsVersionGenerated`, `IsTenantScoped`,
  `src/Torpor/Sql/EntityShape.cs:63-79`):

  ```csharp
  // EntityShape (public sealed); set by a new EntityShape.Create overload with a `mutable`
  // argument, which the generated Shape passes; the existing overloads keep `true`.
  public bool IsMutable { get; }
  ```

  The tracker reads `TPersistence.Shape.IsMutable` once into a field, as it reads
  `IsVersioned` today, and treats every entry, loaded or added, as read-only.

  *Implementation note.* Neither the tracker nor the entry table holds the flag in a field: either
  field grew its object by 8 bytes and moved the pinned bytes of an unobserved async read
  (`ObservabilityAllocationTests`, 9,232 B). The tracker reads `TPersistence.Shape.IsMutable`, a
  static readonly field of the generated persistence, where it decides, and appends every entry of
  an immutable type read-only itself: a loaded or staged row with `AddReadOnly`, an added one with
  `AddNewReadOnly` (no snapshot array), and the delete of an instance the session never saw marked
  read-only, so an `Add` that cancels it inserts a read-only entry. The table's `Append` sets no flag
  of its own, and its `MarkNew` allocates the array only for a writable entry. A shape is data the
  generator already emits, so hand-written persistence keeps compiling with no new contract member.
  An empty struct still takes one byte per slot, which the lazy array of Decision 2 never allocates
  for such a type.
- **The schema validation** (ADR-0029) is unchanged: an immutable entity over a view validates
  like a table.
- **Diagnostics** (Decision 8): a non-constant argument, and an orphan-deleting collection on an
  immutable owner.

  *Implementation note.* TORP0136 does not block the mapping: the entity is generated and the
  warning stays a warning (a pipeline diagnostic carries the non-blocking tag).

**Rejected: an immutable mapping that also refuses loads as writable at run time by checking every
member** (Hibernate 6's "immutable entity update" checks). Without a snapshot there is nothing to
check against; with one the feature saves nothing.

## Decision 8: diagnostics (ids TORP0135 to TORP0139, reserved for this ADR)

| Id | Severity | Category | When | Message |
| --- | --- | --- | --- | --- |
| TORP0135 | Error | `Torpor.Mapping` | `Mutable(...)` cannot be read: its argument is not a constant `true` or `false` (as TORP0101 for `OptimisticLock`), or it is called more than once (as TORP0044 refuses a second `Schema` and TORP0039 a second `Version`, the class-level duplicate-call precedents) | "The Mutable call of '{0}' cannot be read: {1}" |
| TORP0136 | Warning | `Torpor.Mapping` | an entity mapped `Mutable(false)` owns a collection whose cascade includes `DeleteOrphans`: a loaded immutable owner's membership change is refused at the flush (Decision 4), so orphans can never be deleted | "'{0}' is immutable, so its collection '{1}' never deletes orphans" |
| — | Error | `Torpor.Context` | `[Sql(ReadOnly = true)]` on a method that returns no entity | **TORP0077 gains a reason** (recommended), as it did for `RefreshEntity` on a query that does not return entities (ADR-0023, Amendment 2) |

TORP0137 to TORP0139 are held free: TORP0137 for the `[Sql]` case should the owner prefer an id of
its own to a new reason of TORP0077, TORP0138 for a read-only flag on signature queries, should
one be added later (question 5 decided none for this ADR).

The runtime refusals (`SetReadOnly` of an untracked or immutable instance, `Lock(…, Force)` of a
read-only one, a modified collection of a read-only owner at the flush) are
`InvalidOperationException`s whose messages name the entity type, the identifier and the remedy.

## Decision 9: `Evict`, `Clear` and `Contains` (ADR-0031, #87)

Written against ADR-0031 and its implementation on `feat/session-evict` (`6c0c0f0`). Nothing in
ADR-0031 changes for read-only entries; what each of its operations does to the state this ADR adds:

- **`Evict(entity)`** forgets a read-only entry through the same `Forget` as a writable one
  (`EntityTracker.cs:1155-1171`), which clears the flags byte and decrements the read-only count
  (Decision 2); a later load of that identifier starts over in the mode of that load. `Forget` is
  idempotent, so the cascade meeting the entry twice changes nothing. A read-only entry has no
  pending update; if it is `Removed`, its pending delete is discarded like any other pending change
  (ADR-0031, Decision 2, item 2, owner-confirmed).
- **The evict cascade ignores the mode.** It follows the collections whose cascade includes both
  `Persist` and `Remove` (`Cascade.All`), over the members in memory and the orphans kept in the
  bag's own member snapshot (ADR-0031, Decision 2, item 4; `EntityEviction`). A read-only owner's
  bags load and keep that member snapshot as a writable owner's do (Decision 4), so evicting a
  read-only aggregate root evicts the same members, read-only or not.
- **`Clear()`** forgets every entry and keeps the table's capacity (ADR-0031, Decision 4;
  `EntityEntryTable.Clear`, `:203-212`). The read-only count goes to 0 with the other counts; the
  snapshot array, once allocated, is kept like the other arrays (Decision 2), and one never
  allocated stays unallocated.
- **Compaction** (ADR-0031, Decision 6) moves the flags byte with each live entry and leaves the
  read-only count unchanged; it copies snapshot slots only when the array exists (Decision 2).
  The tracker resets its ownership scan cursor after a compaction (`_verifiedEntries = 0`,
  `EntityTracker.cs:1208`); the scan then skips read-only entries as before.
- **`Contains(entity)`** answers by the entry's standing, not its mode: `true` for a read-only
  `Loaded` instance, `false` once it is marked for deletion, like any entry (ADR-0031, Decision 4
  and its open question 1; `EntityTracker.Contains`, `:1151-1153`). Should the owner answer that
  open question with `true` until the flush, the same holds for read-only entries.
- Evicting a read-only entity is the cheap way to drop it from a long-lived session: it has no
  snapshot to clear, and the identity-map entry and the entity reference are the only bytes left to
  free.

## Decision 10: what it saves, and how it is proved

Estimated from the code and notes 0013 and 0015 (to be measured, not claimed):

| Cost of a tracked read | Read-only, type with only read-only entries | Read-only, type with mixed entries |
| --- | --- | --- |
| `Capture` at load (copy of every member) | saved | saved |
| `jsonb` member: serialized UTF-8 bytes in the snapshot (ADR-0027) | saved (one `byte[]` per document per row) | saved |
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
  allocates no UTF-8 snapshot `byte[]`.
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

*Implementation notes.*

- **Measured** (`ReadOnlyAllocationTests`, Release, tiered compilation off, the smallest of three
  runs after four warm-ups, the same on net10.0 and net11.0 unless noted). Only the call that reads
  is measured; the criteria and its mode are built before it.

  | Test | Read-only | Tracked | Saved |
  | --- | --- | --- | --- |
  | list of 100 orders | 72,928 B | 84,152 B | 11,224 B, the snapshot array (100 × 112 B + 24 B) |
  | fetch of 10 orders and 1,000 lines | 350,056 B (net11.0: 350,048 B) | about 399,200 B | about 49 B per line |
  | `jsonb` read of 100 rows | 44,528 B | 57,352 B | 12,824 B: 104 B of text and a 24 B slot per row |
  | flush after the read-only list | 0 B | | |
  | promotion of the 100 listed orders | 11,224 B for the first, 0 B for the other 99 | | |

  The estimate above (about 55 B per line) holds: the generated `OrderLineSnapshot` is 48 B.
- The bound reads `Unsafe.SizeOf` of the generated structs, which are internal: the Ordering
  persistence lets `Torpor.Allocations.Tests` see them, as it lets the benchmarks. The `jsonb` test
  uses an entity of its own (`Memo`) over a scripted world of its own, so the factory whose reads
  the other tests pin keeps its mappings.
- The unit twin of the flush test is
  `ReadOnlyQueriesTests.AReadOnlyCriteriaInAWritableSessionReadsItsRowsAndFetchesReadOnlyAndWritesNoChange`,
  whose counting persistence logs no `Capture` and no `Changes`.
- `ReadOnlyListBenchmarks` reads the 1,000 childless seeded orders; its DTO projection is native
  SQL with `Transformers.AliasToBean<OrderSummary>()`, so the benchmark project enables the
  generator's interceptors. `CleanFlushMatrixBenchmarks.ReadOnly` loads through `DefaultReadOnly`.

## Decision 11: observability

Nothing changes (ADR-0028): a read-only query is a statement like any other, observed by the same
`QueryCommand` calls, logged, traced and measured the same way. No tag says read-only: the
activity is started where the mode is not known, and the statement is the same SQL.
`torpor.flush.tracked_entities` counts read-only entries, which are tracked (question 7, decided).

## Deviations from NHibernate

Each NHibernate behaviour below is pinned by the reference tests at `0eb28fd`. The first two are
the owner's decisions (questions 1 and 9) and come first in the guide's "Coming from NHibernate"
note (*Test plan*).

1. **Promotion** (Decision 5): a writable explicit read (`Get`, a query the application runs) of a
   read-only instance makes it writable. NHibernate keeps the first mode: the instance stays
   read-only (`ReadOnlyIdentity`:
   `AWritableGetReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly` and
   `AWritableQueryReturnsTheReadOnlyInstanceAlreadyLoadedAndLeavesItReadOnly`).
2. **A read-only owner's collection changes are refused** at the flush (Decision 4). NHibernate
   writes them and increments the owner's version in the database with a version-only `UPDATE`
   that writes none of the owner's own changes, leaving the in-memory instance at the version it
   was read with (`ReadOnlyCollections`).
3. **Row locks of a read-only instance are allowed** (`Upgrade`, `UpgradeNoWait`, `UpgradeNoKey`;
   Decision 6), and `Lock(…, Force)` is refused with `InvalidOperationException`. NHibernate
   refuses `Force` and `Upgrade` alike with `ObjectDeletedException` ("attempted to lock a deleted
   instance") and sends nothing (`ReadOnlyLocks`).
4. **A lazy reference of a read-only entity** is loaded, when `Initialize` loads it, in the
   session's default mode (R1, Decision 4). NHibernate's read-only query creates the reference's
   proxy read-only, and it stays read-only when initialized, even with `DefaultReadOnly` `false`
   (`ReadOnlyFetches`:
   `ALazyReferenceOfAReadOnlyEntityIsAReadOnlyProxyThatStaysReadOnlyWhenInitialized`). Lazy
   collections follow R1 in both.
5. **`IsReadOnly` and `SetReadOnly` of an instance marked for deletion** answer and accept the
   call (Decision 1). NHibernate throws `HibernateException` ("instance was not in a valid state")
   for both (`ReadOnlyDeletes.TheModeOfAReadOnlyInstanceMarkedForDeletionCannotBeReadOrSet`).
6. `IsReadOnly` and `SetReadOnly` of an untracked instance throw `InvalidOperationException`, not
   `TransientObjectException` (`InstanceReadOnlyMode`:
   `IsReadOnlyOfAnInstanceTheSessionDoesNotHoldThrowsTransientObjectException`).
7. The native flag is set before `AddEntity` (`ISQLQuery.SetReadOnly`, Decision 1); NHibernate's
   `IQuery.SetReadOnly` is set after it (`ReadOnlyParcelQueries.ByNativeSql`).
8. `SetReadOnly` and `IsReadOnly` are generic, like `Add` and `Delete`.

## Consequences

- Three required members on `ISession`, one on `ICriteria<TEntity>`, one on the untyped
  `ISQLQuery`: breaking for implementers and decorators, as ADR-0025's were. `EntityShape` gains
  `IsMutable` and a `Create` overload; the existing overloads keep their meaning, which breaks
  nothing. `IEntityPersistence` does not change.
- In-memory changes of a read-only instance are lost without notice. The guide says so where it
  introduces the flag; promotion removes the most common way of meeting it.
- A session that mixes modes for one type saves no snapshot memory, only CPU.
- The cascade pass must still visit read-only owners with collections, to refuse a change: a
  read-only listing of owners with collections pays that visit (about 6 ns each in note 0013), not
  the dirty check.
- The flags byte, the read-only count and the lazy snapshot array touch the same members as
  ADR-0031's `Forget`, `Compact` and `Clear` (`MoveEntry`, `ClearSlots`, the counts); each is listed
  in Decision 2, and this lands after #87 so it is written over that code, not merged with it.
- The read-only mode stays inside the tracker (two values); untracked reads are ADR-0033's rows
  seam, so nothing here is built for a stateless session.

## Open questions for the owner

1. **Identity map**: promotion on a writable load (recommended), or NHibernate's "first mode wins
   until `SetReadOnly`"?
   **Decided** by the owner on 2026-12-11: the recommended default.
2. **Graph**: R1, the mode belongs to the call and later loads take `DefaultReadOnly`
   (recommended; NHibernate's rule for collections, not for lazy references, `ReadOnlyFetches`),
   or R2, a collection's members take their owner's mode?
   **Decided** by the owner on 2026-12-11: the recommended default.
3. **`Mutable(false)` and writes**: allow `Add` and `Delete` (recommended, NHibernate), refuse
   both, or refuse `Delete` only?
   **Decided** by the owner on 2026-12-11: the recommended default.
4. **`[Sql]`'s flag**: a `bool ReadOnly` that only forces read-only (recommended), or a
   three-state property (an enum `Default`, `ReadOnly`, `Writable`) so a `[Sql]` method can force
   writable in a `DefaultReadOnly` session?
   **Decided** by the owner on 2026-12-11: the recommended default.
5. **Signature queries**: no flag of their own (recommended for this ADR; they follow
   `DefaultReadOnly`), or an attribute on the partial method (a name that does not collide with
   `System.ComponentModel.ReadOnlyAttribute`, such as `[ReadOnlyResult]`; TORP0138 held for it)?
   **Decided** by the owner on 2026-12-11: the recommended default.
6. **Names**: `DefaultReadOnly`, `IsReadOnly`, `SetReadOnly` (NHibernate) and `Mutable(false)`
   (mapping-by-code), or `ReadOnly()` (FluentNHibernate) for the mapping?
   **Decided** by the owner on 2026-12-11: the recommended default.
7. **Metrics**: keep `torpor.flush.tracked_entities` as the identity map's size (recommended), or
   split read-only entries out with a tag?
   **Decided** by the owner on 2026-12-11: the recommended default.
8. **Hosting**: no `TorporOptions.DefaultReadOnly` (recommended; a read side sets it on its
   session), or an option like `DefaultFlushMode`?
   **Decided** by the owner on 2026-12-11: the recommended default.
9. **Modified collections of a read-only owner**: refuse at the flush (recommended), ignore them,
   or write them like NHibernate?
   **Decided** by the owner on 2026-12-11: the recommended default.
10. **Where the native flag lives**: `ISQLQuery.SetReadOnly`, on the untyped query before
    `AddEntity` (recommended: the one placement that applies to entities only, and the first
    modifier `ISQLQuery` gets; NHibernate calls its `IQuery.SetReadOnly` after `AddEntity`, since
    it returns `IQuery`), or a typed entity query `ISQLEntityQuery<TEntity> : ISQLQuery<TEntity>`
    returned by `AddEntity` and carrying `SetReadOnly`, which changes `AddEntity`'s return type for
    implementers?
    **Decided** by the owner on 2026-12-11: the recommended default.
11. **Which hits promote** (Decision 5): explicit reads only, `Get` and every row of a query the
    application runs, its fetches included (recommended); `Get` and a query's root rows only; or
    every writable load, lazy and batched loads and `Initialize` included, which promotes silently
    what a read-only fetch read?
    **Decided** by the owner on 2026-12-11: the recommended default.
12. **A promotion in a failed staged call**: applied at the hit and kept (recommended), or deferred
    to the staging set's publication so a failed call leaves every mode as it was?
    **Decided** by the owner on 2026-12-11: the recommended default.
13. **Storage defaults** (Decision 2): a lazily allocated snapshot array that `Clear` keeps once
    allocated (recommended), or one that `Clear` releases when the table holds no writable entry, so
    a long read-only loop that once loaded a writable entity frees it again?
    **Decided** by the owner on 2026-12-11: the recommended default.

## Test plan

- **NHibernate reference tests** (`tests/Torpor.Reference.NHibernate/ReadOnly/`, PostgreSQL
  Testcontainers, NHibernate 5.7.1), written first and present at `0eb28fd` (branch `ro`), each
  pinning one behaviour this ADR follows or deviates from: a read-only criteria and a read-only
  native query, no `UPDATE` after a change (`ReadOnlyQueries`); `DefaultReadOnly`, a query that
  overrides it and a saved entity that stays writable (`DefaultReadOnlySessions`); one instance per
  identifier across modes in both orders, and a refresh (`ReadOnlyIdentity`); `SetReadOnly` both
  ways and of an untracked instance (`InstanceReadOnlyMode`); `Delete` of a read-only instance and
  the mode of one marked for deletion (`ReadOnlyDeletes`); a read-only owner's collection change,
  written with a version-only `UPDATE` that leaves the instance's version (`ReadOnlyCollections`);
  a fetch join, lazy collections both ways and a lazy reference (`ReadOnlyFetches`);
  `Lock(readOnly, Force)` and `Lock(readOnly, Upgrade)` (`ReadOnlyLocks`); `mutable="false"` with
  insert, delete, a loaded and a saved instance's change and `SetReadOnly(false)`
  (`ImmutableEntities`). Slice 1 keeps them as the baseline its deviations are measured against.
- **Unit tests** (`tests/Torpor.Tests/Sessions/ReadOnly/`, scripted driver), sync and async for
  every call: no `Capture` and no `Changes` for a read-only entry (a counting persistence); a
  change to a read-only instance writes nothing and `IsDirty()` is `false`; promotion by `Get`, by
  a locked `Get`, by a writable query's root and fetched rows and by `SetReadOnly(false)`, and none
  by a read-only query, a lazy or batched load or `Initialize` (one test per hit point of Decision
  5's table); the promotion order (tenant, refresh, then `Capture`: a refreshing query's promotion
  snapshots the row); a promotion in a staged call that fails is kept; `SetReadOnly(true)`
  drops the snapshot; delete, cancelled delete, refreshes; `Lock(Force)` refused, row locks
  allowed; a modified collection of a read-only owner refused at the flush and dirty for
  `IsDirty()`; `DefaultReadOnly` applied to every load kind (`Get`, criteria, native, fetch, lazy,
  batch, `Initialize`); staged reads outside a transaction publish the flag atomically; a failed
  call leaves no read-only entry (ADR-0017, Decision 8); tenant: the scan skips read-only entries,
  promotion verifies; untracked and immutable instances refused; `IsReadOnly` and `SetReadOnly` of
  an instance marked for deletion answered and accepted; an added immutable instance read-only from
  its `Add` on, its later change not written; a reference initialized after a read-only query takes
  `DefaultReadOnly`; row locks of a read-only instance allowed; the lazy snapshot array is never
  allocated for a read-only-only type. Against ADR-0031: `Evict` of a read-only entry, loaded and
  marked for deletion (its delete discarded), and a reload in another mode; the evict cascade of a
  read-only owner; `Clear` resetting the read-only count and keeping an allocated snapshot array;
  a compaction of a mixed table (flags and snapshots moved with their entries, the count unchanged,
  the unallocated array untouched); `Contains` of a read-only instance before and after `Delete`.
- **Generator tests** (`tests/Torpor.Generators.Tests`): `Mutable(false)` emits the empty snapshot,
  `Capture`, `Changes`, the throwing `BindUpdate` and a shape created with `mutable: false`;
  TORP0135; TORP0136; TORP0077's new reason for `[Sql(ReadOnly = true)]` on a DTO, scalar and
  command; a `[Sql]` entity method with `ReadOnly = true` emits `.SetReadOnly(true)`.
- **PostgreSQL scenarios** (`tests/Torpor.Npgsql.Scenarios/ReadOnly/`), under JIT and as the Native
  AOT binary (`scripts/test-npgsql-aot.sh`): a read-only listing then an edit of one row (promotion,
  version check), a read-only fetch, a `[Sql]` read-only method, an immutable entity's insert,
  delete and ignored change.
- **Allocation tests and benchmarks** as in Decision 10.
- **Guide**: `sessions.md` (a section "Read-only entities", with a "Coming from NHibernate" note
  that lists every deviation of *Deviations from NHibernate*, first the two the owner decided on
  purpose: a writable load promotes a read-only instance where NHibernate keeps the first mode
  (question 1), and a modified collection of a read-only owner is refused at the flush where
  NHibernate writes it (question 9)), `queries.md` (the table of styles and each query kind),
  `mapping.md` (`Mutable(false)`), `diagnostics-reference.md`.

## Slices

1. **Tracker and session.** The flags byte, the read-only count and the lazy snapshot array in
   `EntityEntryTable`, written over ADR-0031's `Forget`, `Compact` and `Clear`; the two-valued
   `EntityTracking` and the promotion flag through every materialize path and the staging set;
   `NeedsWrite`, `HasWrite`, the owner guard, the ownership scan and the cascade pass's refusal;
   `ISession.DefaultReadOnly`, `IsReadOnly`, `SetReadOnly` and promotion; the NHibernate reference
   tests first, then the unit tests. After #87.
2. **Query kinds.** `ICriteria.SetReadOnly`, `ISQLQuery.SetReadOnly`, the fetch mode,
   `SqlAttribute.ReadOnly` with the generator's call and TORP0077's reason; the PostgreSQL
   scenarios (JIT and AOT).
3. **The mapping flag.** `Mutable(false)` in the DSL and the generator, `EntityShape.IsMutable`, the
   runtime refusals, TORP0135 and TORP0136.
4. **Proof and documentation.** The allocation tests, the benchmark classes (measured later by the
   coordinator), the guide pages.
