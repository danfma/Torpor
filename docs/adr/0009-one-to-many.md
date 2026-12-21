# ADR-0009: One-to-many collections

- **Status:** Accepted (2026-12-07), implemented in Phase 3 of `plans/developer-journey-8020.md`. The NHibernate rows of "Deviations" marked **observed** were run against NHibernate 5.7.1 (`tests/Torpor.Reference.NHibernate/Associations/OneToManyReference.cs`, 17 tests, all passing).
- **Date:** 2026-12-07
- **Amended by** [ADR-0022](0022-explicit-reference-state.md) (2026-12-10): Decision 4's "set both sides" check reads the child's reference through its public shape (its written key, or the field of a key-only member); a child read through its owner's collection now holds the owner as loaded.
- **Amended by** [ADR-0026](0026-composite-keys.md) (2026-12-11): `OneToManyEdge.ForeignKey` (a `KeyColumns`) replaces `ForeignKeyColumn`; an inverse collection of a composite owner loads by every column of the child's reference.
- **Amended by** [ADR-0019](0019-unidirectional-one-to-many.md): `OneToMany` without `.Inverse` is valid when it names `.Key("column")` (the collection owns the key, the child has no reference to its owner); the inverse form below is unchanged.
- **Builds on** [ADR-0001](0001-aot-member-access.md) (replacing a private `IList<T>` field works under Native AOT), [ADR-0002](0002-mapping-dsl.md) (the mapping DSL), [ADR-0003](0003-generator-placement.md) (what each generator can see), [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (flush and failure rules), [ADR-0006](0006-query-runtime-contract.md) (staged entity rows, `FlushMode`, the statement guard), [ADR-0007](0007-session-delete.md) (`Delete`, `FlushRank`) and [ADR-0008](0008-many-to-one.md) (`EntityAssociations`, `AssociationLoaders`, `FlushRanks`).
- **Amends** [ADR-0008](0008-many-to-one.md): `EntityAssociations` gains collection edges, `AssociationLoaders` gains a collection loader (both left open by ADR-0008, Decision 3), and `IEntityPersistence.AttachLoaders` gains an `EntityOrigin` parameter, because a collection must be wrapped for an added entity and left uninitialized for a loaded one (Decision 2). `ManyToOneEdge` (ADR-0008) gains the `Column` that holds its key, so the factory can check a collection against the child's reference (Decision 6); `EntityOrigin` has a third value, `Unseen` (Decision 2). `IEntityPersistence` also gains one `static abstract` member, `CascadeCollections` (Decision 5). Every implementer, generated or hand-written, changes, so the commits are marked `!`.
- **Risks addressed:** specification §7 risk 13 (sync I/O in lazy members), for collections.
- **Evidence:** the code at `7727ec2`: `src/Torpor/Sessions/Associations/EntityAssociations.cs`, `src/Torpor/Sessions/Loading/AssociationLoaders.cs`, `src/Torpor/Sessions/IEntityPersistence.cs`, `src/Torpor/Sessions/Session.cs` (`Get`, `Load`, `Flush`, `WriteAll`, `FailFlush`), `src/Torpor/Sessions/Tracking/EntityTracker.cs` (`Materialize`, staging), `src/Torpor/Sessions/Tracking/FlushRanks.cs`, `src/Torpor/Sessions/EntityStatements.cs`, `src/Torpor/Mapping/ClassMapping.cs`, `ReferenceMapping.cs`, `src/Torpor.Generators/Mapping/Emission/IAssociationWriter.cs`, `ReferenceMemberWriter.cs`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0032), `samples/Ordering/*`, `tests/Torpor.Spikes.AotAccess/OrderAccessTests.cs` (`ReplacesCollectionField`) and `tasks/lessons.md`. Specification §2.3 (line 50), §5.5 (line 219) and risk 13 (line 339). NHibernate behaviour was observed with `tests/Torpor.Reference.NHibernate` (`Baskets/*`, a bag mapped by field access, PostgreSQL in a container, statements recorded through an `IInterceptor`); rows not marked **observed** are NHibernate's documented behaviour.

## Context

A session can load, add, update and delete one entity and navigate to one parent (ADR-0008). The next thing a real model needs is the other direction: `Order.Lines`. The pieces exist on paper only (spec §2.3: a private `IList<Item>` field that Torpor swaps for a persistent collection through `[UnsafeAccessor]`).

Facts that shape the design:

- **A collection field has a BCL type.** `IList<T>` is not a domain-assembly struct like `LazyRef`, so the persistent collection can live in the `Torpor` runtime package. The domain keeps referencing nothing of Torpor and `Torpor.Domain` does not change. ADR-0001's spike writes such a field through an accessor under Native AOT (`ReplacesCollectionField`).
- **The infrastructure generator cannot see private fields** (ADR-0003). It cannot tell whether `_lines` is `readonly` or what its declared type is; only `Verify()` at startup can.
- **The flush walks trackers, not the object graph** (`Session.WriteAll`, `PendingWrites`). Cascade needs a step that turns collection membership into `Add` and `Delete` calls before that walk, and a delete cascade may have to read.
- **`Delete` performs no I/O** (ADR-0007, Decision 1) and a lazy load while a statement executes is refused by the guard (ADR-0008, Decision 3).
- **A rank orders types** (ADR-0008, Decision 6). The child's `ManyToOne` back-reference already ranks the child above the parent, so the collection adds no ranking edge.

## Decision 1: the mapping DSL

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        // ...
        OneToMany<OrderLine>("_lines")
            .Inverse("_order")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class OrderLineMapping : ClassMapping<OrderLine>
{
    public OrderLineMapping()
    {
        // ...
        ManyToOne<Order, OrderId>("_order");      // the foreign key, order_id
    }
}
```

- **Name: `OneToMany<TChild>(string field)`**, parallel to `ManyToOne` (the relation's name in NHibernate's mapping-by-code, `r.OneToMany()`), returning `OneToManyMapping<TChild>` (modifiers only). NHibernate's `Bag(...)` names the collection kind; Torpor ships one kind, a bag (unordered, duplicates not prevented, no index column), so the relation name is enough and `Bag` stays free for a later `Set`/`List` split. One name, no alias.
- **The field is named, not selected**, like `Field<T>` and `ManyToOne` (ADR-0002, ADR-0008): the generator cannot see it. Its declared type must be exactly `IList<TChild>` (non-nullable); `Verify()` probes the accessor and fails naming the field. `ICollection<T>`, `IEnumerable<T>` and `List<T>` are not accepted in this phase (Open question 3). The field may be `readonly`: the collection is swapped by reference, and writing a `readonly` field through an accessor is supported (ADR-0001, `WritesReadonlyField`; spec risk 8). This differs from `LazyRef`, whose struct cache is lost on a defensive copy.
- **`.Inverse(string childField)` names the child's `ManyToOne` field that holds the key.** NHibernate's `inverse` is a boolean next to a `Key` column; Torpor takes the key from the child's own mapping instead, so the column cannot disagree with the child's `ManyToOne` and the generator can check the pair at build time (Decision 8). The column is never repeated in two places.
- **Only the inverse side ships (Decision 4).** `OneToMany` without `.Inverse(...)` is **TORP0034** today; the day the non-inverse side ships, the same call without `.Inverse` becomes valid and nothing else changes.
- **`.Cascade(Cascade styles)`**, a flags enum in `Torpor.Mapping` after mapping-by-code's `Cascade`: `None = 0` (the default, NHibernate's default), `Persist = 1`, `Remove = 2`, `DeleteOrphans = 4`, `All = Persist | Remove`. NHibernate's `Merge`, `Refresh`, `Detach`, `ReAttach` have no operation in Torpor to cascade. `Persist` is what NHibernate calls `save-update` for Torpor's `Add`. `all-delete-orphan` is `Cascade.All | Cascade.DeleteOrphans`. The value must be a compile-time constant (**TORP0036**); the generator reads it from the semantic model, never by running the mapping.
- **No `OrderBy` in this phase.** NHibernate's `order-by` is a SQL fragment; Torpor has no safe fragment composition (ADR-0006, Decision 3). The load is unordered, so the order is whatever PostgreSQL returns, and the domain must not depend on it. A typed `OrderBy("_lineNumber")` (a mapped field, ascending/descending) follows the criteria metadata of Phase 5 (Open question 5).
- **Always lazy.** There is no `Lazy(false)` and no `Fetch(Join)` (Decision 9).
- **Target rules (build time):** the child must be mapped in the same compilation (**TORP0033**, as TORP0028 for a `ManyToOne`); the child's `Inverse` field must be a `ManyToOne` whose target is this entity (**TORP0035**); child and parent accessibility as TORP0017 extends.

## Decision 2: the domain-side type and how Torpor swaps it in

**There is no domain-side generated type.** The user declares a plain field and the exposure it likes:

```csharp
private readonly IList<OrderLine> _lines = new List<OrderLine>();

public IEnumerable<OrderLine> Lines => _lines;

public void AddLine(OrderLine line)
{
    _lines.Add(line);
    line.PlaceIn(this);          // the other side: the key (Decision 4)
}
```

- **Expose the field itself, as `IEnumerable<OrderLine>` (or `IList<OrderLine>`), not a wrapper.** `ISession.Initialize(Async)` accepts only the persistent collection Torpor manages (the field or a property that returns it), so `_lines.AsReadOnly()`, which makes a new `ReadOnlyCollection<T>` over it, is rejected with `ArgumentException`. The trade-off: a caller can cast `Lines` back to `IList<OrderLine>` and mutate the collection around the domain's methods (which also bypasses `line.PlaceIn(this)`, so the "set both sides" check of Decision 4 catches it at the flush). A domain that needs a read-only view and also wants `InitializeAsync` keeps the wrapper for callers and passes the field's own type to the session from inside the domain, or leaves the collection to load lazily.
- **The persistent collection is `PersistentBag<T>`**, internal sealed in `Torpor.Sessions.Collections`, implementing `IList<T>` (generated code never names it: it calls the public `CollectionAttachment.Attach` and `CollectionCascade.Visit`, and the domain asks `LazyCollections.IsInitialized`; changed from public during the review). `EntityOrigin` lives in `Torpor.Sessions`, next to `IEntityPersistence`, so `Collections` does not depend on `Loading`. NHibernate's name is `PersistentGenericBag`; the spec and ADR-0001 say `PersistentList<T>`, which suggests index semantics Torpor does not offer (Contradictions).
- **The generated persistence swaps the field through an `[UnsafeAccessor]`** declared in `Accessors` (`public static extern ref IList<OrderLine> Lines(Order entity)`), exactly the shape ADR-0001 spiked, `Verify()` probing it. Because every type involved is a BCL type, the cross-assembly limits of ADR-0001 do not apply.
- **When it is swapped (`AttachLoaders(entity, loaders, EntityOrigin origin)`, ADR-0008 Decision 3 amended):**
  - `EntityOrigin.Loaded` (hydration): the field gets an **uninitialized** `PersistentBag<T>` holding the session's collection loader and the owner's key. The list the domain's constructor created is discarded (an allocation the domain pays, once per hydrated entity).
  - `EntityOrigin.Added` (`Add`): the field gets an **initialized** `PersistentBag<T>` that **wraps the list the domain already holds** (the same instance, as NHibernate's wrapper does), so elements added before `Add` are kept and no load happens. A `null` field is replaced by an empty initialized bag. The invariant: *a tracked entity's collection field is never `null` and is always a `PersistentBag<T>` of that entity*.
  - `EntityOrigin.Unseen` (`Delete` of an instance the session never saw): the field gets an **uninitialized** `PersistentBag<T>` of this session whatever the domain's list holds, so the delete cascade loads the children the database holds by the owner's key (a `null` or empty list must not mean "no children": the foreign key would refuse the parent's `DELETE`). The members the domain's list held are queued, and are never deleted, because the session tracks none of them as loaded (Decision 5). If the delete is then cancelled by `Add`, the bag becomes the initialized wrapper of those queued members again (`EntityOrigin.Added`), as if `Add` had met the list directly. A bag of another session is taken over the same way: an initialized one is queued as the list would be, an uninitialized one keeps its state.
  - Attaching happens **before** the entity is registered with the tracker, because it can refuse the entity (a list shared with another owner): `Add` or `Delete` that throws leaves nothing tracked and sends nothing. Generated `AttachLoaders` checks every collection (`CollectionAttachment.EnsureAdoptable`) before it assigns any, so a refusal also leaves every field of the entity as it was (ADR-0013, Decision 4).
  - An entity with no collection is untouched; `AttachLoaders` stays an inlinable empty body for it (ADR-0008).
- **What the domain may do** with the field: every `IList<T>` member. Reads (`Count`, enumeration, indexer get, `Contains`, `IndexOf`, `CopyTo`) initialize an uninitialized collection first (Decision 3). Writes (`Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`, indexer set) mark it modified (Decision 6); only `Add` is special-cased: on an uninitialized collection it is **queued without loading** (observed in NHibernate for an inverse bag: `IsInitialized` stays false after `Add`, the row is inserted). Without it, appending a line to a loaded order would run a `SELECT` of all its lines inside a domain method (risk 13). Every other write initializes first. The queued additions stay in the bag until the collection loads or a flush settles them: with `Persist`, an accepted flush drops the queue save unwritten additions from a read-only promotion (ADR-0032), while without `Persist` an accepted flush drops the members the session tracks as having a row or deletes in that flush and keeps only untracked additions queued so the next load still holds them.

  A member queued on an unloaded bag while it had a row (`Loaded` or `Removed`) is removed from
  the queue immediately when `Evict` runs (regardless of its standing at eviction; ADR-0031,
  Decision 3) or when an accepted flush deletes it (`EntryState.Deleting`). `AdoptUnseen` wrapping
  a plain list or initialized bag keeps `_holdsDomainMembers` without marking `WithRow`, whereas
  `Rebound` of an uninitialized non-domain bag with queued entries recomputes `WithRow` against
  the target session and registers it when any entry has `WithRow`. Outside `AdoptAdded` (which
  clears snapshot and unwritten count for foreign bags), `Rebound` drops any queued member promoted
  to `WithRow` from the unwritten tail. `Rebaseline` (when modified) refreshes flags (clearing
  `PostBaseline` and recomputing `WithRow`) and tracks or untracks the bag accordingly. Because
  `QueuedRowRegistry` holds weak handles, no separate owner-untracking on delete, owner-tracking
  check, or post-hoc reconciliation is needed. When removal leaves no `PostBaseline` entry and `!_holdsDomainMembers`,
  `modified` returns to `false`; an explicit `Add` of the same instance after eviction queues it
  normally as an untracked addition. On flush settlement without `Persist`, `KeepOnlyUntracked`
  drops `null` entries uniformly with `StillUnwritten` and `WithoutRow`.
- **A bag belongs to the session that loaded it.** Its loader is the session's. When a session meets an entity whose field holds a bag of another session (`Add` of an instance another session loaded, `Delete` of an instance it never saw, `Delete` then `Add`), it replaces the bag with one of its own over the same members: an initialized bag stays initialized, an uninitialized one stays uninitialized and loads through this session. A disposed first session is therefore never asked to load. `ISession.Initialize`/`InitializeAsync` of a collection of another session throws `ArgumentException`; of a disposed session's uninitialized collection, `LazyInitializationException` (the same as reading it), and `InitializeAsync` returns that as a faulted task; a session that must be discarded also faults the task of `InitializeAsync` (as `LoadAsync` does), where `Initialize` throws.
- **Replacing the whole field** (`_lines = new List<OrderLine>()`) is detected by the flush, which finds a field that is not the entity's own bag (Decision 6): with `DeleteOrphans` it is an error for an owner loaded from the database (the old rows would be unreferenced), but not for a new owner, which has no old rows and whose new list is simply wrapped; otherwise the new list is wrapped and its elements cascade as members (observed in NHibernate: plain cascade accepts it and leaves the old rows). A bag owned by **another** entity (a list shared by two parents) throws `InvalidOperationException` at flush (NHibernate: "Found shared references to a collection").
- **Equality.** `Contains` and `Remove` use the element's `EqualityComparer<T>.Default`, as a `List<T>` does. Orphan detection and snapshots compare by **reference**, because the identity map keeps one instance per key (ADR-0007).

## Decision 3: lazy initialization

- **On first read, load the children by foreign key through a tracked query.** The loader runs `SELECT <child columns> FROM <child table> WHERE <fk column> = $1`, rendered once per collection edge when the factory is built (`EntityStatements`, next to `SelectById`), with the owner's key bound by the owner's generated `BindId` (the same converter as the child's FK, ADR-0008 Decision 1). It executes through `QueryCommand` and the tracked row path of Phase 5 slice B: each row goes through the child tracker's `Materialize`, so a child already in the identity map is **returned as the tracked instance and not overwritten** (a loaded entity is never refreshed by a query), and a new one is hydrated and tracked as loaded. Outside an explicit transaction the rows are **staged** and published only when the call succeeded, so a failed load tracks nothing (ADR-0006, Decision 9); inside one they join the identity map as read. **It never auto-flushes**, like `Get` (a lazy load is a session call that flushes nothing, ADR-0008). Consequence, as in NHibernate: a child `Add`ed but not yet flushed is not in the result.
- **Removed children are skipped.** A query returns a removed entity (ADR-0007, Decision 2, `FlushMode.Manual` and tracked rows), but a collection of loaded children must not hold an entity the session deleted: the loader omits entries in the removed state.
- **Sync read, async by pre-initializing (risk 13, mirroring ADR-0008).** Reading the collection loads synchronously. The async path needs a way to fill it, which `GetAsync` cannot give (there is no key for "the lines of an order"), so a session method does it: `ISession.InitializeAsync<T>(IEnumerable<T> collection, CancellationToken)` and its sync twin `Initialize<T>`. They accept only a collection Torpor manages (the field itself or a property that returns it, not a wrapper such as `AsReadOnly()`; `ArgumentException` otherwise) and run the same loader through `ReadAsync`. After it, the next read is a memory read. The check "is it loaded" is a static on `Torpor.Sessions.LazyCollections.IsInitialized(object)`, true for anything that is not a lazy Torpor collection. There is no `TorporUtil` (a `Util` name is forbidden by the repository's naming rules); NHibernate's `NHibernateUtil.Initialize`/`IsInitialized` (**observed** by `IsInitialized`) is the model for the behaviour only. A throw-on-unloaded mode stays open (ADR-0008, Open question 2).
- **Disposed session:** reading an **uninitialized** collection throws `LazyInitializationException` (ADR-0008's type, message naming the owner and the collection) before any command; an **initialized** one keeps working (**observed** for both in NHibernate). A queued `Add` after dispose is also refused, since the collection is no longer connected to a session.
- **A session that must be discarded:** the loader lets the session's own `InvalidOperationException` through (ADR-0008, Decision 4).
- **A load while a statement executes** (a converter reading a collection during a flush or hydration) hits the guard, as ADR-0008 verified for `LazyRef.Value` (`OpenReaderGuard`).
- **A new parent's collection** (`Add`ed, wrapped) is initialized: no query, ever, even after the flush (**observed**: `IsInitialized` is true after `Save`, and no collection `SELECT` is sent).
- **`AssociationLoaders` grows the collection loader** the way ADR-0008 left room for: `Collection<TChild, TParentId>(int index)` hands out the session's one loader object for that edge (created on first use, shared by every owner of that type; it has sync and async methods, so it is a small sealed class and not a `Func`). Hydrating an entity with a collection allocates one `PersistentBag<T>` (and, on first read, its list); an entity with no collection allocates nothing more than today.

## Decision 4: `inverse`: the child's `ManyToOne` owns the key

- **Adding a child to the collection writes no key.** The foreign key is written by the child's `ManyToOne` (ADR-0008, Decision 5), exactly as NHibernate's inverse side behaves (**observed**: a child added only to an inverse collection with `cascade="all"` is inserted with `basket_id` NULL; a child that sets its own reference gets the key; a child that only points at a saved parent and is neither saved nor in the collection is not inserted).
- **What the user must do: set both sides.** `AddLine` above does `_lines.Add(line)` and `line.PlaceIn(this)`. The domain owns that invariant.
- **Torpor refuses the silent mistake NHibernate allows.** When the flush finds a modified collection (Decision 6) with a member whose back-reference is empty or names another parent, whatever the collection cascades (`None` included: the check protects the domain's invariant, not the cascade), it throws `InvalidOperationException` naming the child, the collection and both keys, **before any SQL**: "set both sides". NHibernate stores a NULL (or violates a NOT NULL) silently. The check reads the child's key through an accessor the parent's persistence declares for the child's `Inverse` field (the same `LazyRef` state accessors as ADR-0008, probed by `Verify()`), costs a comparison per member of a modified collection (an unmodified one is not scanned), and is the reason `.Inverse` names a field. A NOT NULL back-reference would already fail at the child's write (ADR-0008, Decision 1); this fails earlier, with the collection in the message.
- **Non-inverse (the collection owns the key) is deferred.** It needs the child inserted with a NULL key and an extra `UPDATE` (NHibernate sends exactly that: **observed**, `insert into own_all_items` followed by `update own_all_items set basket_id`), so a nullable key column, a second ordering pass and unidirectional models without a back-reference. 80/20 does not need them: the bidirectional inverse model covers `Order.Lines`. Recommendation in Open question 1.

## Decision 5: cascade

Shipped styles: `None` (default), `Persist`, `Remove`, `DeleteOrphans`, and their combinations. **Cascade runs at flush, not at `Add` or `Delete`** (see the deviation table: NHibernate cascades `Delete` immediately and loads the collection to do it, **observed**), because `Delete` performs no I/O (ADR-0007), `Add` then `Delete` of a new parent must leave nothing to undo, and a delete cascade through an uninitialized collection must read.

**Where it runs.** A **cascade pass** at the start of every flush (`Flush`, `FlushAsync`, `Commit`, and the auto-flush before a query), **before the statement guard is entered and before any write is marked**. It may query (loads for the delete cascade, below), through the same path as a `Get` miss, in the transaction in force (the explicit one, or none: the implicit transaction begins with the first write, so the reads precede it). It repeats until a round changes nothing, because a cascaded child can own collections of its own. Only the trackers of types with collection edges are scanned, and only to read each entity's field and the bag's modified flag: a type without collections pays nothing, and an unchanged flush of a type with collections pays one field read per entity (to be measured, Decision 9).

| Style | Exact semantics |
|---|---|
| `Persist` | For each element of a **modified** collection (or one wrapped by `Add`/replacement): an untracked element is `Add`ed (INSERT at this flush); an element the session already tracks is left alone. **No existence probe**: NHibernate selects each element by its assigned id first to tell new from detached (**observed**: one `select ... where item_.id=?` per element); Torpor has no such probe, so an untracked element that already has a row fails with a key violation, loudly (Deviations). Duplicate instances are added once. |
| `Remove` | `Delete(parent)` queues the parent. At the next flush, for each queued parent still removed (an `Add` that cancelled the delete un-queues it): the collection is initialized, **loading it if needed** (**observed** in NHibernate: `SELECT` of the children by FK, then the child `DELETE`s, then the parent's), minus children already removed, and each element is `Delete`d (each child's own `Remove` collections follow in the next round). The children are deleted before the parent by ranks (ADR-0008, Decision 6). A parent that was new (its insert cancelled by `Delete`) is the one case that cascades **at the `Delete` call**, because a forgotten entity is never visited by a flush: its elements the session tracks as **new** are forgotten (their inserts cancelled, and their own collections the same way); every other element is left alone, a **loaded** one included, because the domain may have moved a row into the new parent and the row is not the new parent's to delete; nothing is loaded (its collection is in memory). **The remove path deletes a member only when the session tracks it** (loaded by a query, or inserted by a flush), whether the collection was read or not: an untracked member did not come from a load or a flush, so no row of this session's knowledge exists (a new member added to a loaded collection, or queued on an unloaded one, sends no `DELETE`). The delete also covers the **orphans**: the members the collection held when it was loaded or last flushed and that the domain removed since (the snapshot of `DeleteOrphans`) are deleted with the owner, and this holds when the collection cascades `Persist | DeleteOrphans` without `Remove` too (the orphans are deleted, the remaining members are not). **Observed** in NHibernate for `all-delete-orphan`: an item removed from the collection and then the parent deleted is deleted too (`DeletingAParentWithOrphanDeleteAlsoDeletesTheItemsRemovedFromItsCollectionBefore`). An orphan left behind would keep a foreign key to the deleted parent. Not by `DELETE ... WHERE fk = ?`: that would skip children tracked in this session, their own cascades and the identity map. |
| `DeleteOrphans` | (Also at a removed owner's flush, see `Remove`.) After a successful load or flush the collection keeps a **snapshot** of its members. At the flush, every snapshot member no longer in the collection is `Delete`d (**observed**: `RemovingFromAnInverseCollectionWithOrphanDeleteDeletesTheRow` deletes only the removed row; without the flag the row stays, with its key, **observed**). `Clear()` orphans everything. An uninitialized collection has no snapshot and no orphans. Replacing the field of an owner loaded from the database with another instance throws `InvalidOperationException` (**observed**: NHibernate's `HibernateException`, "no longer referenced"). It is independent of `Persist`/`Remove`. |
| `None` | Nothing cascades: the user `Add`s and `Delete`s children by hand, and membership alone persists nothing (**observed**: with `cascade="none"` a child only in the collection of an inverse side is not inserted and nothing throws). |

- **Column-tenancy amendment (ADR-0013):** the no-throw `None` behavior above describes global
  children. A new untracked tenant-scoped child with an empty tenant in a non-Persist collection
  fails closed with `TenantMismatchException` during membership verification. The message tells the
  caller to `session.Add(child)` first: only an explicit admission of the child (Add, or Delete of
  an instance the session never saw) or a valid modified-bag Persist admission may assign
  ownership. Non-Persist, queued-before-load and removed/forgotten membership traversal verifies
  without filling/tracking the child. A matching already owned member is not auto-persisted.
  This stricter ownership contract is intentional; it does not broaden cascade or probe existence.

- **The row a delete cascades for is the one the entity was tracked with.** An entity marked for deletion whose identifier was altered throws at the flush before its collections are read or any child is deleted (the owner's key would otherwise select, and delete, the children of another owner). A loaded entity is checked when it is written, as before. The collections of a removed owner get the checks a flush gives them (a replaced field under `DeleteOrphans`, a list shared by two owners) before they are read.
- **A deleted child that a modified cascading collection still holds is an error** (**observed**: NHibernate's `ObjectDeletedException`, "deleted object would be re-saved by cascade"): the pass throws `InvalidOperationException` naming the child and the collection, instead of silently undoing the `Delete` (`Add` of a removed instance would cancel it, ADR-0007). Torpor checks only **modified** collections; NHibernate checks every initialized one at every flush, and Torpor does not pay a scan of unmodified collections (Deviations). An unmodified collection holding a deleted child is left alone and the delete stands.
- **Moving a child between parents** (removed from `A.Lines`, added to `B.Lines`) with `DeleteOrphans` on `A` deletes it as an orphan and then fails on `B` as a re-saved deleted child. Same as NHibernate's documented limit; supporting moves needs the back-reference check of Decision 4 to skip an orphan that now names another parent (Open question 4). **The delete cascade of a removed owner does that check:** a member (or orphan) whose back-reference no longer names the owner being removed is left alone, because the domain moved it to another parent in memory and the load by the old owner's key returns the same tracked instance. The limit stands for a move out of a parent that is not being removed.
- **Generated code stays thin.** `static abstract void CascadeCollections(TEntity entity, CollectionCascade cascade)` reads each collection field and hands `cascade`, a value that says how the owner stands, the field, the owner's key, and the child's key reader; every rule above lives in `CollectionCascadePass` (`Torpor.Sessions.Collections`), testable without a generator.
- **Known limit: `Add(owner)` after a failed cascaded delete.** The failed flush leaves the children the pass deleted in the removed state; `Add(owner)` cancels the owner's delete only, so a later flush finds them deleted and, if their collection was modified meanwhile, reports `DeletedMember`. Re-add the children too, or discard the session as after any failed flush.
- **Known limit: an orphan the pass deleted cannot be put back after a failed flush.** The pass marks an orphan removed, and the removed state outlives the failed flush. Putting the child back into a `Persist` collection then fails the retry with `DeletedMember`: the pass cannot tell an orphan it deleted from a child the user deleted (which must stay an error, above), and cancelling every removed member that reappears would silently undo a user's `Delete`. Re-add the child with `session.Add` (it cancels the delete, ADR-0007) as well as to the collection, or discard the session.

## Decision 6: membership tracking, flush and ranks

- **Per bag:** a `modified` flag (set by every write, including a queued `Add`, and by wrapping;
  cleared if `Evict` or an accepted delete removes the last `PostBaseline` queued entry of an
  unloaded bag with `!_holdsDomainMembers`), the queued additions of an uninitialized collection
  (composed in `QueuedItems`, a read-only `IList<T>` view carrying per-entry `WithRow` and
  `PostBaseline` flags so `PersistentBag<T>` keeps its size when nothing is queued), and a
  snapshot array taken when the load completes and after each successful flush for writable
  `DeleteOrphans` bags (read-only `DeleteOrphans` bags store no snapshot) or for `Rebaseline`
  unwritten members (ADR-0032, Decision 5, stored as the tail counted by `_unwrittenCount`).
  Otherwise, other collections store no seen-member snapshot: they need no removal information
  (`Persist` scans the current members; an unmodified collection is not scanned). Orphans are the
  snapshot members not in the current set, by reference.
- **The flush:** the cascade pass (Decision 5) turns membership into `Add` and `Delete` calls on the trackers; the rest of the flush is unchanged (ADR-0007's walk: inserts, updates, then deletes in reverse rank). Ranks need nothing new: the child's `ManyToOne` back-reference (a requirement, TORP0035) makes the child rank above the parent, so cascaded inserts follow the parent and cascaded deletes precede it, and a child created by the pass (a type the session had not touched) is ranked because ranks are per type, precomputed at factory build. The factory guard verifies every collection edge names a registered child that has a many-to-one reference to the owner **on exactly the column the collection loads by** (the child's `ManyToOneEdge` carries its column; with two references to the same owner, the collection must name one of them), and that no two collections of one owner name the same child and column (the runtime equivalent of TORP0037), as `FlushRanks` does with `InvalidOperationException`, because a hand-registered catalog skips the build-time diagnostics.
- **After a successful flush** (`AcceptWrites`): the session calls `_cascade?.Accepted()` before
  `_trackers.AcceptWrites(_queuedRows)`, so each bag the pass visited clears `modified`, settles
  its queue while entries deleted in that flush still report `EntityStanding.Removed` (Decision 2),
  and re-captures its snapshot; any entry accepted as `EntryState.Deleting` also calls
  `RemoveEvicted` on `_queuedRows` before `_entries.Forget(index)`, removing it from any live
  unloaded bag the cascade pass did not settle (such as a bag on a deleted owner or a replaced
  bag). A flush that wrote nothing (an auto-flush before a statement over a clean session) settles
  visited bags too, so a bag is never left modified by a pass that had nothing to write. **After a
  failed one** (`RejectWrites`) nothing of the bags changes (Decision 7).
- **A collection of a self-referencing type** (`Category.Children` with `Category.Parent`) is the self-reference ADR-0008 rejects (TORP0031 on the child's `ManyToOne`); it stays unsupported until ADR-0008's Open question 1.

## Decision 7: failure and rollback

- **A failed flush keeps the cascaded writes pending** (ADR-0004's failure rules): the entries the pass added or removed live in the trackers, `RejectWrites` returns the written ones to pending, and the pass is **idempotent**, so a retry re-runs it: `Add` of a tracked instance and `Delete` of a removed one do nothing, orphans come out of the same unchanged snapshot, and a user who fixes the membership between attempts (removes or adds members, changes the back-references) gets the new membership, except that a child the failed pass deleted as an orphan and the user puts back must also be re-added with `session.Add` (Decision 5, known limits). The bags' flags and snapshots change only on success.
- **A failing pass** (a duplicate key from `Add`, the back-reference check, a removed child in the collection, the replacement error) throws before any write; the entries it had already produced stay pending, the session stays usable, and inside an explicit transaction nothing is marked rollback-only because no statement reached the database.

  Back-reference validation precedes **every admission in that modified bag**, including tenant fill
  (ADR-0013). If it fails, removing the invalid member before retry leaves no child insert behind.
  Pending entries from other already-validated bags may remain; this is not whole-pass rollback.
  Persist never scans an unmodified bag to admit children, so an explicit child delete stands across
  successive flushes even when the domain retains that member. This preserves the intentional
  modified-only deviation from NHibernate's initialized-collection cascade described in Decision 5;
  tenant-only membership verification is not a save-update cascade or existence probe.
- **A failing load** (driver I/O) follows `Get`: inside an explicit transaction it makes the transaction rollback-only (ADR-0006, Decision 10); the collection stays uninitialized and a staged load tracks nothing, so it can be asked again.
- **After a rollback** the session is discarded (ADR-0004): initialized collections remain readable, uninitialized ones throw the session's discard error. **Mutating a collection from inside a converter while a flush writes** is outside the contract (the guard refuses session calls, not collection writes; the modification would be cleared by the accept).

## Decision 8: diagnostics

Existing ids end at TORP0032 (`src/Torpor.Generators/AnalyzerReleases.Unshipped.md` TORP0031, `src/Torpor.Domain/AnalyzerReleases.Unshipped.md` TORP0032), so this ADR starts at TORP0033. All are errors, category `Torpor.Mapping`, reported by the infrastructure generator (it sees the mappings; the domain-side analyzer cannot know which fields a mapping uses).

| Id | Rule |
|---|---|
| TORP0033 | The `OneToMany` child is not mapped in this compilation (a child whose own mapping is rejected is mapped, so it is not reported here) |
| TORP0034 | `OneToMany` has no `.Inverse(...)` (only the inverse side ships) |
| TORP0035 | `.Inverse(...)` names no `ManyToOne` of the child, or one whose target is not this entity |
| TORP0036 | `.Cascade(...)` is not a compile-time constant of `Cascade`, or holds undefined bits |
| TORP0037 | Two collections of one entity name the same child back-reference (they would load the same rows) |

TORP0002 (name must be a constant), TORP0017 (accessibility), TORP0008 (duplicate member name) and TORP0031 (the child's self-reference) apply as they do to a `ManyToOne`. **Not diagnostics, because a private field is invisible at build time** (ADR-0003): a field not declared `IList<TChild>`, or missing, fails `Verify()` at startup naming the field, as every field does. A `readonly` field is valid.

## Decision 9: out of scope (80/20)

Eager fetch of a collection (spec §5.5's `DbBatch` stitching is the later answer, together with batch fetching of lazy collections), sets, lists with an index column and maps, many-to-many, element collections of value objects, the non-inverse side and unidirectional collections, `OrderBy`, `where` filters on a collection, extra-lazy `Count`/`Contains` (any read loads all children), `ICollection<T>`/`IEnumerable<T>` fields, moving orphans between parents, cross-assembly children, cascade `Merge`/`Refresh`/`Detach` (Torpor has no such operations), a per-collection throw-on-unloaded mode. N+1 across many parents is real and visible; the answer is a fetch setting later, recorded in `docs/benchmarks/` if it matters.

## Decision 10: tests the implementation must have

Fake database first, then PostgreSQL integration with real `FOREIGN KEY` constraints (`order_lines.order_id REFERENCES orders(id)`, NOT NULL), then the Native AOT suite (`scripts/test-npgsql-aot.sh`, exit 0, 0 IL warnings; BCL accessor types, but the whole sample path).

- **Generator:** one test per TORP0033 to TORP0037; the emitted code compiles; the incremental pipeline caches; a `readonly` field is accepted.
- **Loading:** first read runs one `SELECT` by the foreign key and tracks the children; a second read runs none; a child already tracked is returned as the same instance and not overwritten; removed children are skipped; a failed load tracks nothing and can be repeated; reading after dispose throws `LazyInitializationException` for an uninitialized collection and not for an initialized one; `InitializeAsync` makes the next read free; a new parent's collection is initialized and sends no `SELECT`; a load during a flush hits the guard; `Add` on an uninitialized collection loads nothing and its element is inserted.
- **Inverse:** a child added to the collection with its back-reference set stores the key; one with an empty or foreign back-reference fails the flush before SQL naming the collection; nothing writes the key from the collection.
- **Cascade `Persist`:** an element added to a loaded parent is inserted; a new parent and new children flush in one flush, parent first, either `Add` order; a child with a collection of its own cascades in the next round; a replaced field is wrapped; `None` inserts nothing.
- **Cascade `Remove`:** deleting a parent whose collection is uninitialized loads it, deletes children then the parent (PostgreSQL FK would fail the other way); an initialized collection loads nothing; a new parent deleted before the flush cancels its children's inserts; `Add` after `Delete` of the parent cancels the cascade; a grandchild chain cascades.
- **`DeleteOrphans`:** removing an element deletes its row and keeps the others; `Clear` deletes all; re-adding a removed element keeps it; replacing the field throws; without the flag the row stays.
- **Ownership and queues:** an entity another session loaded, deleted or added here, gets a bag of this session, loaded through it, whether the first session is disposed or open; `Initialize` of another session's collection throws `ArgumentException`, of a disposed session's `LazyInitializationException` (faulted task for `InitializeAsync`); a member queued on an uninitialized collection that does not cascade `Persist` is there when it loads; a queued member of a removed parent that was never tracked sends no `DELETE`; a new parent deleted with children the user added by hand cancels their inserts, grandchildren included; an altered identifier of a removed owner throws before the cascade reads or deletes anything; a replaced or shared field of a removed owner throws; a member of a `None` collection must point back; a remove and re-add that wrote nothing leaves no stale `modified` flag.
- **Delete cascade rules:** deleting a parent also deletes the orphans removed from its collection before (with `Remove`, and with `Persist | DeleteOrphans` alone), fake and PostgreSQL FK; a new untracked member of a loaded collection sends no `DELETE`, as for an unloaded one; a loaded member moved into a new parent that is then deleted keeps its row; a never-seen instance with an empty or `null` list loads and deletes the children the database holds (fake and PostgreSQL FK); a new parent whose field was replaced under `DeleteOrphans` flushes; an `Add` or `Delete` refused by a shared list leaves nothing tracked; a hand-built catalog whose collection column is not the child's reference column, or with two collections on one back-reference, fails the factory.
- **Errors:** a deleted child still in a modified cascading collection throws naming it; a list shared by two parents throws; the cascade pass failing leaves the session usable; a failed flush leaves cascaded inserts and deletes pending and a retry writes each once; a rolled-back session is discarded.
- **Sample:** `Order.Lines` (`OrderLine` with a NOT NULL `_order`, `Cascade.All | Cascade.DeleteOrphans`): add lines, flush, reload in a new session, read the lines, remove one, delete the order, all under Native AOT.
- **Benchmark (hot path: hydration changes).** `scripts/run-benchmarks-cloud.sh --compare main --rounds 3 -- ... --launchCount 3`: get-by-id and load-modify-flush of an entity **with no collection** must not regress; the sample's `Order` now carries one, so its rows pay one `PersistentBag<T>` per hydrated order, and that cost is recorded in `docs/benchmarks/`, not blocking.
- **Mutation checks** (`tasks/lessons.md`: assert the mutated text changed **and** that the mutated build has 0 errors before running tests, rebuild after restoring): (1) disable orphan delete (the pass skips `DeleteOrphans`): the orphan-delete tests must fail; (2) delete the children after the parent (drop the `Remove` cascade, or flip the order): the PostgreSQL FK test must fail; (3) drop the back-reference check: the "set both sides" test must fail.

## Deviations from NHibernate

Rows marked **observed** are executable in `tests/Torpor.Reference.NHibernate/Associations/OneToManyReference.cs`.

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Mapping | `<bag inverse>` plus `<key column>` and `<one-to-many>` | `OneToMany<T>(field).Inverse(childField).Cascade(...)` | The key comes from the child's own `ManyToOne`: one source of truth, checkable at build time |
| Collection type | `PersistentGenericBag` over the field | `PersistentBag<T>` over `IList<T>` (spec says `PersistentList<T>`) | Parity of name and semantics |
| Cascade styles | `none`, `save-update`, `persist`, `delete`, `all`, `all-delete-orphan`, `merge`... | `None`, `Persist`, `Remove`, `DeleteOrphans`, `All` | No Update/Merge/Evict operations in Torpor |
| When cascade runs | At the call: `Delete(parent)` loads the collection and marks the children before any flush (**observed**: a `SELECT` and no `DELETE` between `Delete` and commit) | At the next flush | `Delete` performs no I/O (ADR-0007); an `Add` then `Delete` of a new parent leaves nothing to undo. A `Get` of a child between the parent's `Delete` and the flush still finds it |
| Existence check of cascaded children with assigned keys | One `SELECT` by id per element to tell new from detached (**observed**) | None: an untracked element is inserted; one that already has a row fails with a key violation | One query per child is too costly; assigned keys are the norm (ADR-0007, `Delete` of an untracked instance makes the same trade) |
| Child added to an inverse collection with no back-reference | Inserted with a NULL key (**observed**) | Flush throws before SQL | A silent orphan row is the most common inverse bug |
| `Add` on an uninitialized inverse bag | Queued, not loaded (**observed**) | Same | Parity; avoids a hidden `SELECT` |
| Removed child still in a cascading collection | `ObjectDeletedException` at flush, any initialized collection (**observed**) | `InvalidOperationException`, only for modified collections | No scan of unmodified collections at every flush |
| Replacing the collection | With orphan delete: `HibernateException` (**observed**); otherwise accepted, old rows stay (**observed**) | Same behaviour, `InvalidOperationException` | Parity |
| Orphans of a deleted parent | With `all-delete-orphan`, an item removed from the collection before the parent's `Delete` is deleted with it (**observed**) | Same, at the flush; also when the collection cascades `Persist | DeleteOrphans` without `Remove` | Parity; an orphan would keep a foreign key to the deleted parent |
| Orphan delete without the flag | Row stays, key unchanged (**observed**) | Same | Parity |
| Lazy read after the session closed | `LazyInitializationException` for uninitialized, works for initialized (**observed**) | Same names | Parity |
| `NHibernateUtil.Initialize`/`IsInitialized` | Static on any proxy or collection | `ISession.Initialize`/`InitializeAsync` and `LazyCollections.IsInitialized` | Async pre-loading (risk 13) |
| Version of the owner when its collection changes | `optimistic-lock="true"`, the default of a collection, bumps the owner's version (**not observed** by a test here) | The owner's version never changes with its collection (the children carry their own) | Phase 4 decides collection versioning with optimistic concurrency (Open question 9) |
| `order-by`, `where`, `fetch`, `lazy="extra"`, `batch-size` | Available | Not in this phase | Decision 9 |

## Consequences

- **Breaking:** `IEntityPersistence` gains `CascadeCollections` and `AttachLoaders` gains `EntityOrigin`; `EntityAssociations` and `AssociationLoaders` gain collection members; the generated `TorporMappings.AddTo` contract changes. `ClassMapping<T>` gains `OneToMany`; the new `Cascade` enum and `OneToManyMapping<TChild>` are public. The commits are marked `!`.
- **A hand-registered catalog must register every child** and the back-reference it names, or the factory build fails (guard, Decision 6).
- **A list the domain handed out before `Add` stays the same instance** (the bag wraps it), so writes through it bypass membership tracking, as in NHibernate; hydration replaces the field of a loaded entity, so a list handed out from the constructor is not the field afterwards.
- Hydrating an entity with a collection allocates one bag; the sample's `Order` gains that cost, and the benchmark fixtures reading `Order` change baseline (Decision 10).
- `Delete(parent)` now has flush-time side effects on children, and a flush may read (the delete cascade's loads). An auto-flush before a query can therefore issue `SELECT`s of its own before the query; they join the same transaction rules as `Get`.
- **Known limit: `IFlushTarget.HasPendingWrites` ignores membership-only changes.** It reads the trackers' pending writes and runs no cascade pass, so a new child in a `Persist` collection of a loaded owner, or an orphan under `DeleteOrphans`, is not "pending" until a flush turns it into writes. The one caller that depends on it, `RejectPendingThenExecute` (`StatementKind.Stream`, ADR-0006 Decision 9), therefore lets a stream start with such a change unflushed. No `Stream` statement calls it today, so the limit is latent; the fix is to run the CPU cascade pass first, then ask the trackers.
- `Torpor.Domain` is unchanged by this phase.

## Open questions

1. **Non-inverse collections and unidirectional one-to-many.** Deferred. Recommendation: do not build them until a real model has a child with no back-reference; then ship the `UPDATE`-after-insert ordering as its own ADR, because it needs a nullable key and a per-entity pass.
2. **Failing on a missing back-reference.** Stricter than NHibernate (Decision 4). Recommendation: keep it; it turns the commonest silent inverse bug into an error naming the collection. If the owner prefers parity, the alternative is to fill the empty reference with `SetId(parentKey)` at the flush, which writes domain state behind the domain's back; not recommended.
3. **Field types other than `IList<T>`.** `ICollection<T>` and `IEnumerable<T>` fields (NHibernate accepts both). The accessor's `ref` type must match the field exactly, so supporting them needs the declared type in the DSL (`OneToMany<ICollection<OrderLine>, OrderLine>(...)`). Recommendation: defer until a domain needs it; `IList<T>` plus a read-only property is the pattern the spec shows.
4. **Moving an orphan-cascaded child between parents.** Recommendation: defer, and consider skipping an orphan whose back-reference now names another parent when a domain needs moves (the check of Decision 4 already reads that key).
5. **`OrderBy`.** Recommendation: ship `OrderBy("_field")` with Phase 5's column metadata so it is typed and renders through the SQL AST; until then document that the order is unspecified.
6. **Scan cost of the cascade pass.** One field read per entity of a type with collections at every flush, plus a bag flag. Recommendation: ship it, measure with the benchmark gate, and if it shows, register a bag with the session when it is first modified (O(modified) instead of O(entities)) and detect replacement only for `DeleteOrphans` types.
7. **Detached existing children** inserted by cascade fail with a key violation (Deviations). Recommendation: keep; offer an opt-in existence probe only if a domain assigns keys before `Add` and cannot track.
8. **Where initialization lives.** Decided: `ISession.Initialize(Async)` and `LazyCollections.IsInitialized` (no `TorporUtil`). Whether `InitializeAsync` should also accept a `LazyRef` (it would then replace ADR-0008's `GetAsync` advice) stays open. Recommendation: collections only for now.

9. **Does a change of a collection bump the owner's version?** Not in this phase (Deviations). Recommendation: decide with Phase 4's optimistic concurrency; the default most domains want is no, because the children carry their own rows and versions.

## Contradictions found in the specification and earlier ADRs

- Spec §2.3 and ADR-0001 call the persistent collection `PersistentList<T>`; NHibernate's equivalent of an unordered, unindexed collection is a bag. This ADR names it `PersistentBag<T>`; the spec line (§2.3, line 53) and ADR-0001's table row should follow.
- Spec §5.5 (line 219) makes `DbBatch` stitching the way 1:N collections load. That is eager fetching, out of scope here; this ADR loads lazily, one `SELECT` per collection.
- Spec §8 item 3 (line 396) still says "Still to come: writes, lazy references and collections"; writes and references now exist, collections arrive here.
- `plans/developer-journey-8020.md` Phase 3 lists "an inverse collection writes through the child's FK" as a test. An inverse collection by definition writes nothing; the child's `ManyToOne` writes the key. The test of this ADR is "the child's back-reference writes the key; the collection alone does not, and the flush says so".
- ADR-0007 Decision 1 ("`Delete` performs no I/O") and NHibernate's immediate cascade on `Delete` cannot both hold; the cascade moves to the flush (Decision 5, Deviations).
- ADR-0008 says `AttachLoaders` is called when an entity is hydrated and when `Add` tracks it, with one body for both; a collection needs the two cases told apart, which this ADR adds (`EntityOrigin`).
- **Found while implementing:** `Add` of an instance the session had never seen after a `Delete` of it (ADR-0007: the delete is cancelled and the entry becomes new) must wrap the instance's collections as `Add` does, or the flush would see a plain list under a collection that deletes orphans. `CancelDelete` attaches the loaders with `EntityOrigin.Added` in that case (turning the uninitialized bag that `Delete` gave the instance, `EntityOrigin.Unseen`, back into the initialized wrapper of its members).
- The spec lines named above were corrected with this ADR (`docs/specification.md` §2.3 and §8 item 3, `docs/adr/0001-aot-member-access.md` table row).
- ADR-0008 Decision 4 notes that deleting a parent that a loaded child still points at is rejected by the database "(no cascade; Phase 3)". With `Cascade.Remove` it no longer is, and without it the database still decides.
