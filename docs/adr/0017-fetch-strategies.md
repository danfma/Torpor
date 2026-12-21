# ADR-0017: Fetch strategies: batched lazy loading and query-level fetch

- **Status:** Accepted (2026-12-08), after the architecture review of this draft; **partially
  implemented**: batched lazy loading of collections (Decision 3) shipped (Amendment 1);
  query-level fetch of collections (Decision 5: descriptors, `ICriteria.Fetch`, `Get` with a fetch)
  shipped with the deviations of Amendment 2; the reference half of Decision 5 shipped via
  [ADR-0022](0022-explicit-reference-state.md), and issue #96 (2026-12-21) lifted the refusal of
  full references to composite-key targets; Decision 4's reference half was withdrawn by ADR-0022.
- **Date:** 2026-12-08
- **Amended by** [ADR-0022](0022-explicit-reference-state.md) (2026-12-10): Decision 4's reference half is withdrawn (no loader to amend; the target's class-level `BatchSize` is not built and TORP0060 stays unallocated); Decision 5's reference half is built with the fields written and a dangling key throwing; Decision 6's `ReferenceKeyReader` is replaced by `ReferenceField`, `ManyToOneEdge(Type, string, ReferenceKeyReader)` by `ManyToOneEdge.Reference` and `ManyToOneEdge.KeyOnly`, and `Create`'s null-reader rule by `KeyOnly`; the "readable after dispose" deviation and Amendment 2's unconfirmed point dissolve (reading a reference never touches the session).
- **Amended by** [ADR-0026](0026-composite-keys.md) (2026-12-11): a batch of composite keys binds
  one array per key column and selects by `(k1, k2) IN (SELECT * FROM unnest($1, $2))`; `KeyBatch`
  is the strategy of one or several columns (Decision 5 there). Issue #96 (2026-12-21) lifted the
  refusal of full references to composite-key targets and added casts for database-typed composite
  key leaves (such as native PostgreSQL enums) in `SelectByKeys`.
- **Builds on** [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (`IParameterBinder`, `ParameterSink`), [ADR-0006](0006-query-runtime-contract.md) (public AST, staging, `QueryCommand`, `OpenReaderGuard`), [ADR-0008](0008-many-to-one.md) (`LazyRef`, `ManyToOneEdge`, `AssociationLoaders`), [ADR-0009](0009-one-to-many.md) (`PersistentBag`, `OneToManyEdge`, the collection loader, cascade), [ADR-0011](0011-criteria-queries.md) (`ICriteria<T>`, generated descriptors), [ADR-0013](0013-multi-tenancy.md) (tenant predicates and ownership).
- **Amends**
  - ADR-0006 Decision 9 ("Scope"): staging becomes per call across trackers (`CallStaging`, Decision 8), the extension path ADR-0006 named;
  - ADR-0006 Decision 1: one more required `ISqlDialect` overload (`InArrayPredicate`);
  - ADR-0004: `IParameterBinder` gains a required member (`AddArray`), `ParameterSink` an internal constructor;
  - ADR-0008 Decision 3 (the loader is `id => session.Get(id)`) and Decision 4 (an unloaded reference after dispose throws): the loader reads the identity map first, also after dispose, and batches for a target with a batch size (Decision 4);
  - ADR-0008 Decision 8 and ADR-0009 Decision 9: eager fetch and `batch-size` were out of scope; batch fetching and query-level fetch now ship;
  - ADR-0009 Decision 5: a bag may be initialized by a batch triggered from another owner; the checks that precede reading a removed owner's collection are preserved by the candidate rules (Decision 3);
  - ADR-0011 Decision 2 (`ICriteria<T>` gains `Fetch`), Decision 4 ("hydrated associations remain lazy", "later lazy references use Get") and "Exclusions" (eager fetch);
  - the generated contract of ADR-0008/0009: `ManyToOneEdge` and `OneToManyEdge` gain members, `IEntityPersistence` gains `static abstract BatchSize BatchSize`.
  Every one is a public break: the commits are marked `!`.
- **Evidence:**
  - `docs/benchmarks/0011-loading-parents-and-children.md` (step 1, same sandbox): counted round trips and statements of Torpor today and of hand-written Npgsql (`NpgsqlLazy`, `NpgsqlJoin`, `NpgsqlBatch`, `NpgsqlAny`).
  - The code at `b8f4c3b` (this branch after merging `origin/main`): `src/Torpor/Sessions/Loading/*`, `Collections/PersistentBag.cs`, `Collections/CollectionAttachment.cs`, `Queries/CollectionChildrenReader.cs`, `EntityStatements.cs`, `Sql/Syntax/EntityStatementSyntax.cs`, `Tracking/EntityEntryTable.cs` (entries in contiguous arrays, an index never reused), `Queries/Criteria/SessionCriteria.cs`, `Sql/Binding/*`, `Torpor.Npgsql/Binding/NpgsqlParameterBinder.cs`, the generated `OrderMapping.g.cs` of the sample.
  - **NHibernate 5.7.1, observed** (a throwaway console probe, PostgreSQL 18, statements recorded through `IInterceptor.OnPrepareStatement`, hbm mapping with `Basket` 1-N `Item`, 12 baskets of 3 items; not committed, see "How the NHibernate facts were obtained"). Rows marked **observed** come from it; rows marked **documented** come from NHibernate's reference documentation and were not run.
  - **Npgsql 11.0.0, observed** (a throwaway console probe published with Native AOT on linux-arm64, 0 IL warnings, PostgreSQL 18): see Decision 7.

## Context

Every association loads one by one today: a collection runs one `SELECT` per owner (ADR-0009), a many-to-one one `Get` per distinct target (ADR-0008). Step 1 counted it: listing M parents and touching their children costs 1 + M round trips; listing M children and reading K distinct parents, 1 + K. Torpor's lazy path costs the same time as the same statements written by hand (0.80 to 1.32 times), so the work to win is the number of statements.

What step 1 measured on loopback (means; the note has the spread):

| Case | Torpor today | Best hand-written | Its shape |
|---|---:|---:|---|
| a. `Get` 1 parent, N=10 | 258 µs, 2 RT | 177 µs, 1 RT | `DbBatch`: parent `= $1`, children `= $1` |
| a. `Get` 1 parent, N=100 | 302 µs, 2 RT | 246 µs, 1 RT | same |
| b. list M=100, N=10 | 8.61 ms, 101 RT | 0.99 ms, 2 RT | second statement `fk = ANY($1)` |
| b. list M=100, N=100 | 20.83 ms, 101 RT | 5.04 ms, 2 RT | same (`JOIN`: 11.19 ms, row repetition) |
| c. M=100 children, K=100 parents | 8.00 ms, 101 RT | 0.47 ms (`JOIN`), 0.53 ms (`ANY`) | both within 13% |
| c. M=100 children, K=10 parents | 1.42 ms, 11 RT | 0.44 ms (`ANY`), 0.46 ms (`JOIN`) | within noise |

Three facts from it drive the mechanics: a second statement keyed by `= ANY($1)` is the fastest or within noise of the fastest wherever there is more than one parent; a `JOIN` loses once the children grow (it repeats the parent's columns on every child row); and a one-element `= ANY($1)` was about 100 µs **slower** than `= $1` in case (a), so a single key keeps the scalar form. The one-round-trip `DbBatch` whose second statement repeats the parents' predicate as a subquery was slower than two round trips in every multi-parent case on loopback; it won only in case (a), where both statements are keyed by the same id.

NHibernate offers three mapping-level knobs and a query-level one (names verified by reflection on the 5.7.1 assembly, **observed**):

| Level | NHibernate | Values |
|---|---|---|
| Collection mapping (`ICollectionPropertiesMapper`) | `BatchSize(int)`, `Fetch(CollectionFetchMode)`, `Lazy(CollectionLazy)` | `CollectionFetchMode.Select/Join/Subselect`; `CollectionLazy.Lazy/NoLazy/Extra` |
| Many-to-one mapping (`IManyToOneMapper`) | `Fetch(FetchKind)`, `Lazy(LazyRelation)` | `FetchKind.Select/Join`; `LazyRelation.Proxy/NoProxy/NoLazy` |
| Class mapping (`IClassAttributesMapper`) | `BatchSize(int)`, `Lazy(bool)` | the batch size of lazy references (proxies) **to** that class |
| Criteria | `ICriteria.Fetch(SelectMode, string path)` (an extension method; `SetFetchMode(string, FetchMode)` is `[Obsolete("Use Fetch instead")]`) | `SelectMode.Fetch/JoinOnly/Skip/ChildFetch/...` |
| QueryOver / LINQ | `IQueryOver.Fetch(Expression)`; `Fetch`, `FetchMany`, `ThenFetch`, `ThenFetchMany` | |

What NHibernate does with them (**observed**, statement counts from the probe):

| Setting | Observed behaviour |
|---|---|
| bag `batch-size="5"`, list 12 baskets, touch each bag | 1 + 3 statements: `WHERE basket_id in (?, ?, ?, ?, ?)` twice, then `in (?, ?)`: one parameter per key, a text per batch length |
| same, touch only the 7th bag | 2 statements; afterwards the bags of baskets 7, 8, 9, 10, 11 are initialized: **the touched bag, then the following uninitialized ones** in the order the session met them |
| class `batch-size="5"` on the parent, list 36 items, touch each item's parent | 1 + 3 statements `WHERE basket0_.Id in (?, ?, ?, ?, ?)`: references batch by the **target class's** setting |
| bag `lazy="false"` | `Get` sends 2 statements (the bag's `SELECT` follows at once); with `batch-size="5"` a list of 12 sends 1 + 3 |
| bag `fetch="subselect"`, criteria with `SetMaxResults(4)` | the children's statement is `basket_id in (select this_.Id FROM pb_basket this_ WHERE this_.No <= ?)`: the parents' predicate **without the LIMIT**, so it loads the children of all 12 baskets for the 4 listed |
| bag `fetch="join"`, `Get` | one `LEFT OUTER JOIN` statement, bag initialized |
| bag `fetch="join"`, criteria list of 2 baskets | the criteria honours the mapping's join: 1 statement, **6 roots returned** (one per joined row) |
| criteria `.Fetch(SelectMode.Fetch, "Items")`, 2 baskets | 1 `LEFT OUTER JOIN` statement, 6 roots returned, 2 distinct |
| same with `.SetMaxResults(2)`, ordered | `... ORDER BY this_.No asc limit ?`: the LIMIT cuts **joined rows**: 2 roots (the same basket twice) and that basket's bag holds **2 of its 3 items** |
| many-to-one `fetch="join"`, `Get` of an item | 1 statement, `left outer join pb_basket`, reference initialized |
| criteria `.Fetch(SelectMode.Fetch, "Basket")` on items | 1 `LEFT OUTER JOIN` statement |

## Decision 1: what enters the 80/20

| Setting | Verdict | Torpor spelling |
|---|---|---|
| Batch fetching of lazy collections | **In** | `OneToMany<TChild>(...).BatchSize(int size)` (NHibernate's name and place) |
| Batch fetching of lazy references | **In** | `ClassMapping<T>.BatchSize(int size)` on the **target**'s mapping (NHibernate's name and place) |
| Query-level fetch of a collection or a reference, criteria | **In** | `ICriteria<T>.Fetch(Association<T> association)` with generated `<Stem>Associations.<Member>` descriptors |
| Query-level fetch for `Get` | **In** | `ISession.Get/GetAsync(TId id, Association<TEntity> fetch)` |
| Mapping-level `Fetch(Join)`, `Fetch(Subselect)` | Out | Decision 9 |
| Mapping-level `Lazy(NoLazy)` (collections and references) | Out | Decision 9 |
| Many-to-one fetch by `JOIN` | Out | Decision 9 |
| Nested fetch (parent → children → grandchildren) | Out | Decision 9 |

Each knob is independent. A `Fetch` of an association loads it whatever its `BatchSize`; `BatchSize` only changes what a **lazy** load selects. Nothing changes for a mapping that uses neither: no new statement, no new allocation on `Get`, hydration or flush (Decision 10 gives the gate).

## Decision 2: the mapping DSL

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        // ...
        ManyToOne<Customer?, CustomerId>("_customer");
        OneToMany<OrderLine>("_lines")
            .Inverse("_order")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(25);                      // lazy loads of Lines select up to 25 bags at once
    }
}

public sealed class CustomerMapping : ClassMapping<Customer>
{
    public CustomerMapping()
    {
        Table("customers");
        Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, Guid>();
        BatchSize(25);                            // lazy references TO Customer load up to 25 at once
        // ...
    }
}
```

- **`OneToManyMapping<TChild>.BatchSize(int size)`** returns the same `OneToManyMapping<TChild>` (chaining as `Inverse`/`Cascade`). **`ClassMapping<T>.BatchSize(int size)`** is a protected method like `Table(...)` and `Schema(...)`. Like every DSL member they throw `MappingIsCompiled` when run: the generator reads them. Default for both: 1 (no batching, NHibernate's default). `1` is valid and means "no batching". There is no upper bound: the size only bounds the length of one array parameter.
- **The DSL argument is an `int` that must be a compile-time constant ≥ 1** (**TORP0059**), read by the generator from the semantic model, never by running the mapping, as `Cascade` is (TORP0036). Declaring it twice on one class or on one collection is **TORP0060**.
- **In the runtime contract the size is a value object**, `public readonly record struct BatchSize` in `Torpor.Sessions.Loading`: private constructor, `static BatchSize From(int value)` (throws `ArgumentOutOfRangeException` below 1), `static BatchSize One` (no batching), `int Value`, `bool Batches` (`Value > 1`), implicit conversion to `int` only. `default(BatchSize)` is invalid: the factory build rejects it (Decision 6). Generated code writes `BatchSize.From(25)` or `BatchSize.One`.
- **No global default** (NHibernate's `default_batch_fetch_size`): Open question 9.

## Decision 3: batched lazy loading of a collection (`OneToMany(...).BatchSize(n)`, n > 1)

**Trigger.** Every path that initializes a bag of this edge: the first read, `ISession.Initialize`/`InitializeAsync`, and the delete cascade's load of a removed owner's bag (ADR-0009 Decision 5). The session must be usable and the statement guard free: `LazyInitializationException` (disposed), the session's discard exception, or the guard's refusal are thrown **before any scan**, as today. An initialized bag, a new owner's wrapped bag and a bag of another session are never loaded by this.

**The touched bag** loads with the batch only when its owner is found as itself: `TryFindIndex(IdOf(owner))` succeeds **and** the entry at that index is the same instance (`ReferenceEquals`). Otherwise (an altered identifier, an owner the session no longer tracks) the touched bag loads **alone through today's path**, unchanged, so ADR-0009's checks (altered identifier, replaced or shared field of a removed owner) keep their order and messages.

**The other bags (candidates).** Up to n − 1, taken in **tracking order from the edge's low-water mark**, a per-(session, edge) entry index kept by the session's loader of that edge (initially 0). An entry is a candidate when all hold:
- it is not forgotten (ADR-0007: `Gone`) and is not the touched owner's entry;
- its identifier is unaltered: `IdOf(entity)` equals the identifier the entry was tracked with (ADR-0009 Decision 5's rule, applied without throwing);
- its field, read through the edge's `CollectionFieldReader` (Decision 6), holds an **uninitialized `PersistentBag<TChild>` of this session's loader for this edge whose `Owner` is that same entity** (`ReferenceEquals`), which excludes a list shared by two owners and a replaced field;
- its tenant ownership verifies, through a new internal **`bool IsOwned(TEntity entity)`** on `IEntityOwnership<TEntity>` (implemented by the core's ownership types from the entity's tenant value; `true` for global entities; no generated change), the non-throwing twin of the `Ensure` that `ICollectionOwnerKey.Bind` makes.

An entry failing any condition is **skipped, never an error**: a candidate cannot fail the load of the touched bag. Removed owners that pass are candidates (their delete cascade would load them anyway). The scan reads the arrays the owner tracker already keeps (`EntityEntryTable`, contiguous, an index never reused) and **only trackers that already exist** (it never calls `EntityTrackers.For`, which creates one). No registration happens at hydration, so an entity whose mapping has no batch size, and every `Get`, pays nothing.
- **The mark advances only after the batch succeeded**, past every entry the scan examined (to the first index it did not examine). An entry skipped for a reason that may change later (an altered identifier, a failed ownership check) is not revisited by later batches: it loads alone when touched. A failed batch leaves the mark where it was, so a retry forms the same batch. The total scan over a session is O(entries) per edge.
- **Deviation:** NHibernate takes the touched bag and the bags that **follow** it (**observed**: touching the 7th of 12 loaded 7 to 11). Torpor takes the touched bag and the **earliest** pending ones (touching the 7th of 12 with n = 5 loads 7, 1, 2, 3, 4). For the usual loop over a result (touch the first, then the next...) both load the same batches; the mark is what makes the scan amortized.

**The statement.** One owner (no candidate): the scalar `SELECT ... WHERE fk = $1 [AND tenant = $2]` of today, unchanged. Two or more: `SELECT <child columns> FROM <child table> WHERE fk = ANY($1) [AND tenant = $2]`, one array parameter holding the owners' keys in their provider type (Decision 7), **one SQL text per edge whatever the batch length**. Both texts are rendered when the factory is built. The touched owner's key is bound through its `ICollectionOwnerKey.Bind` (its ownership check throws as today); the candidates' keys through the same binding, already verified.

**Queued members.** Each bag of the batch runs its `EnsurePending` (ADR-0013) before the statement (a failure there, for the touched bag, fails the load before any command; for a candidate, drops that candidate from the batch), and merges its queued additions after it, as `Fill` does today.

**Where the code lives.** The session's loader of the edge (`SessionCollectionLoader<TChild>`) holds the edge's mark (`int`) and, when its edge batches, calls `ICollectionSource.ReadChildrenBatch<TChild>(CollectionBatchRequest request)` instead of `ReadChildren`. `CollectionBatchRequest` (internal) carries the touched bag, the owner type's tracker slot, the edge index, the scalar and array texts, the owner key binder, the batch size and the mark **by reference** (a small mutable holder the loader owns), so the session updates the mark only at step 6. The candidate scan is a new method of the owner's typed tracker, `EntityTracker<TEntity, TId, ...>.CollectBatchOwners(CollectionFieldReader field, object loader, int mark, int limit, List<object> owners)`, returning the first index it did not examine; it reads `EntityEntryTable` and applies the candidate conditions above. The reference side mirrors it: `ReferenceBatchLoader<T, TId>` holds one mark per referencing edge and calls `EntityTracker<...>.CollectReferenceKeys(ReferenceKeyReader key, int mark, ...)` on each existing owner tracker.

**Sequence** (one call, `ICollectionSource.ReadChildrenBatch`, Decision 8):
1. Scan, collect keys (`KeyCollector`, Decision 7), prepare one command inside the guard.
2. Execute through the tracked entity path of `CollectionChildrenReader` (identity map first, a tracked instance never overwritten, no flush, staging outside an explicit transaction). **Each row goes to the slot of its foreign-key value as read from the row** (`reader.GetFieldValue<TProvider>(fkOrdinal)`, the provider type the keys were bound with): a buffer per slot. A row whose value matches no slot throws `InvalidOperationException` (it cannot happen with `= ANY($1)`; a guard against a wrong dialect). Never the child's in-memory back-reference: a tracked child the domain moved to another parent in memory still appears in the collection of the parent its row names, exactly as the single-owner load returns it today.
3. Drop the children the session removed (`WithoutRemoved`, per slot).
4. Publish the staging (Decision 8).
5. Fill each bag through an internal `PersistentBag<T>.FillLoaded(IList<T> rows)` (today's private `Fill`, made internal): rows in database order, queued members merged, snapshot taken under `DeleteOrphans`. **A slot with no row gets an initialized, empty bag.**
6. Advance the mark.

**Failure.** Any failure in steps 1–4 initializes **no** bag, publishes nothing, leaves the mark, and leaves every bag loadable again; inside an explicit transaction the driver-failure rule (rollback-only) applies as for a single load.

## Decision 4: batched lazy loading of a reference (`ClassMapping<T>.BatchSize(n)` on the target, n > 1)

**Trigger.** Only the lazy reference loader: `LazyRef<T, TId>.Value` of an unloaded reference whose target type `T` has a batch size above 1. **An explicit `session.Get<T, TId>(id)` stays a single-row select** (NHibernate's `Get` also batch-loads pending proxies, **documented**; deviation, Open question 10): `Get` is the hot path, and the step-1 gate is that it does not change.

**The loader, amended (ADR-0008 Decisions 3 and 4).** For every reference, batched or not, the loader first lets a session that **must be discarded** throw its own exception (ADR-0008 Decision 4's row, unchanged: its tracked state may hold rolled-back data). Then it looks the key up in the target tracker's identity map **without the disposed check** (`IReferenceSource.TryFindTracked<T, TId>(TId id, out T)`, which reads memory only and works after dispose); a tracked, not removed instance is returned, **even after the session was disposed**. Only a miss checks disposal (`LazyInitializationException`), usability, and then loads: unbatched, through `Get` as today; batched, through the session's **`ReferenceBatchLoader<T, TId>`** (`Torpor.Sessions.Loading`, one per target type per session, created on first use by the session, owning the marks below). So a reference whose target was loaded by a fetch, a batch or any `Get` stays readable after dispose, as a fetched bag does.

**Which keys.** The asked key, then up to n − 1 other keys of unloaded references to `T`: for each **referencing edge** (every `ManyToOneEdge` whose `Target` is `T`, in catalog registration order of the owners, then edge declaration order; the list is precomputed when the factory builds), the edge's owner tracker, **if it exists**, is scanned from that edge's low-water mark in tracking order. Each entry's reference is read through the edge's `ReferenceKeyReader` (Decision 6), which yields a key only when the reference holds a key and **no loaded instance**. A key is skipped when the target tracker already holds it (any state, removed included) or it is already collected. The scan stops at n keys. **Marks advance only after the batch succeeded**, past every examined entry. A reference re-pointed with `SetId` behind a mark is not batched: it loads alone. Forgotten entries are skipped. Cost when unused: none.

**The statement.** Two or more keys: `SELECT <columns> FROM <table> WHERE id = ANY($1) [AND tenant = $2]`, keys in their provider type (bound through the target persistence's `BindId` into the `KeyCollector`, Decision 7). Rows go through the tracked entity path (identity map first, a tracked instance never overwritten, tenant rows checked before admission, **staged** outside an explicit transaction and published when the call succeeded, no flush). One key (no other pending): the loader calls `Get` exactly as today (its row is tracked as `Get` tracks it, unstaged). The difference is deliberate: the one-key path must stay today's `Get`.

**Result.** The loader returns the asked key's instance from the identity map. A missing asked key throws `ObjectNotFoundException`, not cached, as today. A missing **other** key is simply not loaded: its own later access selects it alone and throws then. The `LazyRef` structs of the other entities are not written: their next `Value` is an identity-map hit with no I/O and no allocation.

**Failure:** as Decision 3: nothing published, marks unchanged, rollback-only inside an explicit transaction on a driver failure.

## Decision 5: query-level fetch

### The descriptors

The infrastructure generator emits, beside `<Stem>Columns`, a static class **`<Stem>Associations`** in the mapping namespace and assembly (file `<qualified mapping>.Associations.g.cs`), for every entity with at least one association, with one member per association, named by the rule that names the `<Stem>Columns` members (the generator's member name of the mapped field: `_lines` → `Lines`, `_customer` → `Customer`):

```csharp
public static class OrderAssociations
{
    public static readonly OneToManyAssociation<Order, OrderLine> Lines = ...;
    public static readonly ManyToOneAssociation<Order, Customer> Customer = ...;
}
```

- **Public types** (`Torpor.Sessions.Associations`, next to the edges, because `ISession` uses them too, not only criteria): `public abstract class Association<TEntity> where TEntity : class` with a `private protected` constructor and one public member, `string Name` (the mapped member name, for messages). Sealed subclasses `OneToManyAssociation<TEntity, TChild>` and `ManyToOneAssociation<TEntity, TTarget>`. Each holds the owner persistence's cached `EntityShape` reference (as `Column` does, ADR-0011 Decision 1) and the edge's index among the owner's one-to-many or many-to-one edges. Generated code creates them through `[EditorBrowsable(Never)]` public static factories `OneToManyAssociation<TEntity, TChild>.Generated(EntityShape shape, int index, string name)` and `ManyToOneAssociation<TEntity, TTarget>.Generated(EntityShape shape, int index, string name)`. No registration, no discovery.
- **Validation** where a descriptor is used, before any flush or command: `ReferenceEquals(descriptor.Shape, compiled.Shape)`, an index in range, and an edge whose `Child`/`Target` is `TChild`/`TTarget`; otherwise `ArgumentException` naming the association and the entity. `ICriteria.Fetch` validates at composition (as `Where` validates a criterion); `Get` validates before its identity-map lookup.
- **Visibility** follows ADR-0011's rule for `<Stem>Columns`: public when the entity and every associated entity type (with their containing types) are public, internal otherwise. A type-name collision of `<Stem>Associations` is TORP0012, extended. Member names are unique because they derive from distinct mapped fields (TORP0008 already rejects duplicates).

### `ICriteria<T>.Fetch`

```csharp
var page = await session.Query<Order>()
    .Where(OrderColumns.Status.Eq(OrderStatus.Placed))
    .OrderBy(OrderColumns.Number)
    .Take(20)
    .Fetch(OrderAssociations.Lines)
    .Fetch(OrderAssociations.Customer)
    .ListAsync(cancellationToken);
```

- `ICriteria<TEntity> Fetch(Association<TEntity> association)`; immutable like every modifier (a new definition, ADR-0011 Decision 3). The fetches are kept in call order; fetching the same association twice is one fetch. No `SelectMode` argument: Torpor has one mode (Open question 1).
- **Mechanics: two round trips, never a join.** The parents' statement is the criteria's own select, unchanged (its text, paging and parameters do not depend on the fetches). After its reader closes, **one statement per fetched association**, in call order:
  - **collection:** the owners are the returned parents (distinct, in result order) whose field holds an uninitialized bag of this session for the edge, owned by that parent (an initialized bag is never refreshed, an added owner's wrapped bag is never loaded). Every owner's ownership is verified with the throwing check (these are the parents the caller asked for, not candidates). Zero owners: no statement. One: the scalar `fk = $1`. More: `fk = ANY($1)`. Stitching, empty bags, queued members and removed children follow Decision 3's sequence; `BatchSize` and marks are not involved (every owner of the result loads in that one statement).
  - **reference:** the keys are the distinct keys of unloaded references of the returned parents (the edge's key reader) not already held by the target tracker or by this call's staging. Zero keys: no statement. One: `SelectById`. More: `id = ANY($1)`. Rows join the identity map (Decision 4); `LazyRef` fields are not written; the amended loader (Decision 4) finds them, also after dispose.
- **Why not the one-round-trip `DbBatch`** that repeats the parents' predicate as a subquery (spec §5.5, the supervisor's hypothesis): step 1 measured it slower than two round trips on loopback in every multi-parent case, and it is not exact. With paging, a subquery repeating `ORDER BY ... LIMIT ... OFFSET` re-evaluates the page: paging without a unique order is nondeterministic (ADR-0011), so the second evaluation may select other parents, and a parent of the result whose children the subquery missed would get an **empty initialized collection**, silently wrong; NHibernate's subselect drops the LIMIT instead and over-fetches (**observed**). Keyed by the ids the first statement returned, the second statement loads exactly the children of exactly the returned parents. The round trip it costs is the price of exactness; Open question 5 keeps the batch for a later, measured case.
- **Paging is exact.** `Take`/`Skip` apply to the parents' statement only, so a page of 20 orders carries all the lines of those 20 orders. NHibernate's join fetch applies the LIMIT to joined rows and returns a truncated collection and duplicate roots (**observed**); Torpor returns each parent once (the criteria never joins).
- **Ordering.** The parents keep the criteria's `OrderBy`. The members of a fetched bag are in the order the database returned them, unspecified as for every bag (ADR-0009 Open question 5).
- **`UniqueResult`** fetches for its one result (scalar statements). **`Count`** ignores fetches, as it ignores ordering and paging (no hydration). **`Take(0)`** or an empty result sends no fetch statement.
- **Execution: one composite statement in `QueryRun`.** A criteria with fetches runs as one `IQueryStatement<TResult>`, **`FetchingEntityQuery<TResult, TMaterializer>`** (`Torpor.Sessions.Queries`), handed to `QueryRun.Run/RunAsync` with the parents' prepared command, exactly as a criteria without fetch hands its materializer today. Its `Execute(QueryCommand)` reads the parents into the call's staging (or the identity map in an explicit transaction), closes that reader, then, for each fetch, prepares a command inside the guard on the same origin and connection (it enlists in whatever transaction is current, the implicit one included) and runs it through a new `QueryCommand` with the same failure reaction. Its `Complete(result)` publishes the call's staging (Decision 8) and then fills the fetched bags. `QueryRun`, `QueryExecution` and `FlushPolicy` do not change, so:
  - `FlushMode.Auto` flushes **once**, before the parents' statement; the fetch statements never flush (no second cascade pass);
  - an implicit transaction begun by that flush commits after `Execute` returns, i.e. after the **last** fetch statement; any failure rolls it back and restores the flushed writes to pending (ADR-0006 Decision 9, unchanged), and discards the call's staging, so nothing is tracked and no bag is initialized;
  - inside an explicit transaction rows are tracked as they arrive (ADR-0006); a failed fetch statement leaves the parents and the rows of earlier fetches tracked, but **no bag of the call is initialized** (bags are filled only in `Complete`, which runs only when `Execute` succeeded; `FetchingEntityQuery.CompletesOnSuccess` is always `true`, in or out of an explicit transaction), and the driver-failure rule makes the transaction rollback-only;
  - the guard covers each statement's preparation and execution; a converter that reads a lazy member while any of them hydrates is refused (ADR-0008 Decision 3).
  A criteria **without** fetches keeps today's statement type and path unchanged.

### `Get` with a fetch

```csharp
var order = await session.GetAsync(orderId, OrderAssociations.Lines, cancellationToken);
```

- `TEntity? Get<TEntity, TId>(TId id, Association<TEntity> fetch)` and `ValueTask<TEntity?> GetAsync<TEntity, TId>(TId id, Association<TEntity> fetch, CancellationToken cancellationToken = default)` on `ISession`; both type arguments are inferred from the arguments. One association per call (several: a criteria by id). NHibernate has no such overload (Open question 3). The rule in one line: **`Get` with a fetch = `Get`, then what the first lazy access of that association would do, done eagerly and asynchronously**, except the one case below where one round trip is possible.
- **Identity-map hit** (tracked, not removed): no parent statement. A collection fetch initializes the owner's bag if it is uninitialized, exactly as `Initialize` does (so its `BatchSize` applies); a reference fetch loads its target exactly as the amended loader would (Decision 4: identity map, then batched if the target has a batch size, else `Get`). A removed entity returns `null` and fetches nothing, as `Get` does.
- **Miss, collection fetch: one round trip.** One `DbBatch` of two commands: the entity's `SelectById` (`= $1 [AND tenant]`) and the edge's scalar children select (`fk = $1 [AND tenant]`), **both bound by the requested id through the owner persistence's `BindId`** (there is no owner instance yet, so `ICollectionOwnerKey.Bind` is not used; the parent row's tenant is checked at admission as `Get` checks it, and the children's statement carries the tenant predicate). This is case (a)'s fastest shape (177 µs against 258 µs today, N = 10). The parent row is read with the same constant-ordinal hydration as `Get`, through a new staging variant `EntityTracker<TEntity, TId>.LoadStaged(reader, requestedId, CallStaging staging)` beside today's `Load` (which plain `Get` keeps using, unchanged); outside an explicit transaction it stages, inside one it tracks as `Load` does. If the row is absent, the second result is not read and nothing is tracked. Otherwise the children are read into the call's staging and stitched into the parent's new bag as a one-owner batch (an empty result gives an empty initialized bag). **Unlike a plain `Get`, the parent is staged too** (outside an explicit transaction) and published with its children after the reader closed: a parent is never tracked with a fetched bag that failed. When the connection cannot create a batch (`DbConnection.CanCreateBatch` false, already probed by the factory for writes), the same two statements go as two commands.
- **The batch boundary** is a new internal `QueryBatch` (`Torpor.Sessions.Queries`, readonly struct beside `QueryCommand`): it owns the `DbBatch` and its commands from construction, executes the reader, advances results, and applies the same failure reaction (rollback-only inside an explicit transaction) to each driver call; the reader is disposed once, the batch once (which disposes its commands). `Abandon()` disposes them when preparation fails.
- **Miss, reference fetch: two round trips.** The target's key is known only from the row: plain `Get`, then the reference as on a hit. It saves no round trip over lazy access; its value is async loading (spec risk 13): `GetAsync(id, OrderAssociations.Customer)` never blocks a thread on `order.Customer`.
- `Get` with a fetch never flushes, as `Get` does not. A pre-cancelled token returns a cancelled task before any command.

## Decision 6: the generated contract

Public types the generated code names change shape; every hand-written catalog changes with them (`!`):

```csharp
public readonly record struct ManyToOneEdge(Type Target, string Column, ReferenceKeyReader Key);

public readonly record struct OneToManyEdge(
    Type Child, string ForeignKeyColumn, Cascade Cascade, string Collection,
    BatchSize BatchSize, CollectionFieldReader Field);

// IEntityPersistence<TEntity, TId, TSnapshot> gains:
static abstract BatchSize BatchSize { get; }     // Decision 4: lazy references TO this type
```

- `EntityAssociations.Create(ReadOnlySpan<ManyToOneEdge>, ReadOnlySpan<OneToManyEdge> = default)` keeps its signature; it rejects an edge with a `null` reader or a `default` `BatchSize` with `ArgumentException`, as it already validates edges. The class-level size is **not** on `EntityAssociations` (it describes the edges leaving the entity; the size is a policy for references arriving at it): it is the new `static abstract BatchSize BatchSize` of the persistence contract, read once by the factory into the compiled entity. Generated code always implements it (`BatchSize.One` without a mapping call).
- **`ReferenceKeyReader`** and **`CollectionFieldReader`** are public abstract classes in `Torpor.Sessions.Associations`, `[EditorBrowsable(Never)]`, `private protected` constructors, created by `ReferenceKeyReader.For<TEntity, TId>(ReferenceKey<TEntity, TId> read)` and `CollectionFieldReader.For<TEntity, TChild>(Func<TEntity, IList<TChild>> read)`, where `public delegate bool ReferenceKey<in TEntity, TId>(TEntity entity, [MaybeNullWhen(false)] out TId key)` returns `true` with the key when the reference holds a key and no loaded instance. Generated code passes `static` lambdas over its existing accessors: `ref var r = ref Accessors.Customer(entity); if (r.HasValue && !r.IsLoaded) { key = r.Id; return true; } key = default!; return false;` reads the **public** `HasValue`, `IsLoaded` and `Id` of `LazyRef` (part of the layout contract already, ADR-0008 Decision 2), so no new `LazyRefState` accessor and no layout change; the field reader is `static e => Accessors.Lines(e)`. No delegate is allocated per call, nothing is reflected. These readers are the only way the core reads an entity's references or collection fields outside the cascade.
- **Factory guard** (a hand-written catalog skips the build-time diagnostics): a reader created for another entity, identifier, target or child type than the edge says throws `InvalidOperationException` naming the entity and the edge when the factory builds, as `FlushRanks` does.
- **Single-column keys only**, as designed here; ADR-0026 (Decision 5) since binds a composite key as one array per key column. The array form binds one provider value per key. The `KeyCollector` (Decision 7) throws `InvalidOperationException` if a key binds anything but one non-null value per key column; this is a guard, not a diagnostic.
- `AttachLoaders`, `CascadeCollections`, `CollectionAttachment.Attach` and `Torpor.Domain` do not change.

## Decision 7: SQL syntax, dialect and binding

- **New public AST node `InArrayPredicate`** (`Torpor.Sql.Syntax`): sealed, private constructor, `static InArrayPredicate Of(SqlExpression operand, ParameterReference values)` (null operands rejected), `Operand`, `Values`, `Accept`. Semantics: true when the operand equals an element of the one array parameter. **New required overload `ISqlDialect.Write(InArrayPredicate expression, SqlTextWriter writer)`**, no default (ADR-0006 Decision 1); PostgreSQL writes `<operand> = ANY(<parameter>)`, the operand parenthesized under the same rule as other comparison operands. Every test dialect and decorator gains the overload; `PublicSyntaxContractTests` lists it. A dialect without arrays (SQL Server, later) can render it otherwise (a table-valued parameter or `OPENJSON`); that is why it is a node and not a string. **It is used only by Torpor's internal statements** (Decisions 3–5); the criteria `Column.In` keeps one parameter per value and needs no array support (ADR-0011 Decision 3 unchanged).
- `EntityStatementSyntax` gains `SelectByColumnsIn(KeyColumns columns)`
  (`column = ANY($0) [AND tenant = $1]` for one column, or `InKeysPredicate` for several) and
  `SelectByKeys()` (`key = ANY($0) [AND tenant = $1]` for a single-column key); `EntityStatements`
  renders, at factory build, the array select of each collection edge next to today's
  `CollectionSelects`, while `SelectByKeys` is rendered on first access for both single-column and
  composite keys (calling `_syntax.SelectByKeys(_columnDefinitions)`).
- **New required member `IParameterBinder.AddArray<T>(DbParameterCollection parameters, T[] values) where T : notnull`** (a break for binder implementers): appends **one** parameter holding the array of provider values; the binder owns the array afterwards. `NpgsqlParameterBinder.AddArray` appends `new NpgsqlParameter<T[]> { TypedValue = values }` (no boxing per element). The test fakes record it as one parameter. `ParameterSink` gains an **internal** `AddArray<T>(T[] values)` forwarding to it (generated code never binds arrays); its fields and its `Add<T>`/`AddNull<T>` do not change, so the binding hot path is untouched.
- **`KeyCollector`** (internal, `Torpor.Sessions.Loading`): collects the provider values of a list of keys. It is an internal `IParameterBinder` (its `Placeholders` are the real binder's) used only through `new ParameterSink(KeyCollector.NoParameters, collector)`, where `NoParameters` is a static empty `DbParameterCollection` the collector never writes to: its `Add<T>` ignores the collection and collects the value, its `AddNull<T>` throws the single-column message. This confines the atypical use of the port to one internal type and leaves `ParameterSink` (the hot binding path of inserts, updates and gets) unchanged. The generated `BindId` and `ICollectionOwnerKey.Bind` of each key write into that sink unchanged. The collector's generic `Add<T>` appends to a `KeyBatch<T>` created on the first call (so `T` is the converter's provider type, a value-object id included, with no generated change), counting one value per key (Decision 6 guard). `KeyBatch<T>` binds itself with `AddArray<T>` and, for collections, maps a row's foreign key read as `T` back to its slot (`Dictionary<T, int>`; provider equality, which for `string` keys is ordinal: a nondeterministic database collation on a key column is out of contract). Two keys with the same provider value cannot occur (one entry per identifier, and candidates are checked unaltered); the collector throws `InvalidOperationException` if they do.
- **Npgsql facts (observed, Npgsql 11.0.0, Native AOT, linux-arm64, PostgreSQL 18):**
  - On a data source built with `NpgsqlSlimDataSourceBuilder` **plus `EnableArrays()`**, `NpgsqlParameter<T[]>` with `= ANY($1)` works for `Guid[]`, `int[]`, `long[]` and `string[]`, an empty array works (matches nothing), and the array parameter works inside an `NpgsqlBatch`. The publish reported 0 IL warnings. `NpgsqlDataSource.Create` (not slim) works the same without the opt-in.
  - **Without `EnableArrays()`** every one fails at execution with `InvalidCastException: Writing values of type 'System.Guid[]' is not supported for parameters having no NpgsqlDbType or DataTypeName`, a message that does not name the fix; setting `DataTypeName = "uuid[]"` fails the same way ("... having DataTypeName 'uuid[]'").
  - Not verified: other provider key types (`short`, `decimal`, date and time types), and the Torpor path end to end under Native AOT (the generic chain `BindId` → `KeyCollector.Add<T>` → `AddArray<T>` → `NpgsqlParameter<T[]>` must be instantiated by the AOT compiler; slice 2 adds the AOT scenarios that prove it for a `Guid` value-object id and a plain `Guid`).
- **Requirement and its failure.** Batch and fetch loading of more than one key need a data source that binds arrays. A single key never binds an array, so a data source without arrays keeps working for every one-key load.
  - **Core, provider-neutral (collection batches only):** when executing a command in
    `CollectionBatchQuery` that binds a key array throws `InvalidCastException` or
    `NotSupportedException` before the reader starts (`!progress.Reading`), the core rethrows
    `InvalidOperationException` ("Binding the keys of a batch or fetch load as one array parameter
    failed: the data source must bind array parameters; see the database provider's documentation.")
    with the original as inner exception. Only that call: an exception from `Read*`,
    `GetFieldValue` or a converter is never translated. Reference `SelectByKeys`
    (`ReferenceTargetsReader` and `StatelessReferenceTargets`) does not wrap either exception and
    propagates the driver's raw failure (for Npgsql without `EnableArrays()`, `InvalidCastException`
    for both single-column and composite keys). The I/O boundary's reaction has already run (inside
    an explicit transaction it is rollback-only), as for any execution failure. The core names no
    driver.
  - **Adapter:** `NpgsqlProvider`'s remarks list `EnableArrays()` among the opt-ins ("required when a mapping declares `BatchSize` or a query uses `Fetch`"), and **`NpgsqlTenantSchema.CreateDataSource` calls `EnableArrays()` on its builder before the caller's `configure`**, because Torpor builds that data source itself. The sample and the test data sources enable it. A fail-fast check is Open question 8.

## Decision 8: interactions

**Staging across trackers (amends ADR-0006 Decision 9, "Scope").** ADR-0006 stages per tracker, one set opened and published by a call of one entity type, and names "a per-call set owned by the session and indexed by tracker" as the extension path. This ADR builds it: **`CallStaging`** (internal, `Torpor.Sessions.Tracking`), created per call by the batched loaders, the criteria with fetches and `Get` with a fetch, outside an explicit transaction only.
- It opens a tracker's staging set on that tracker's first row in the call and **reuses it** for later statements of the same call (two fetches of the same child type stage into one set; `OpenStaging` is never called twice).
- Publication is all or nothing across trackers: `IEntityStaging` is split into **`ThrowIfUnpublishable()`** (every check `PublishStaged` makes today: a set is open, no staged key is tracked already, and each staged entity's tenant ownership, `_ownership.Ensure(entity, TenantAssignment.Verify, TenantOperations.Publish)`) and an infallible **`PublishValidated()`**; `CallStaging.Publish` validates every tracker of the call first, in order of first use, then publishes them all, then the caller fills the bags. A validation failure publishes nothing and drops every set. Any failure before publication drops every set.
- Lookups during the call (a reference fetch skipping keys already held, the identity-map-first rule) consult the tracker **and** its open set, as staged rows are already consulted today.
- A call that stages only one tracker (every existing query) keeps today's path; `PublishStaged` remains, implemented as validate-then-publish.

| Interaction | Rule |
|---|---|
| Identity map | A row whose key is tracked returns the tracked instance, never overwritten (ADR-0009 Decision 3). An initialized bag is never reloaded by a batch or a fetch. A reference whose target is tracked costs no statement. |
| `Initialize`/`IsInitialized` | A bag filled by a batch or a fetch is initialized (`LazyCollections.IsInitialized` true; `Initialize` is a no-op). `Initialize(Async)` of a batched edge loads the batch. |
| Pagination | Exact: paging applies to the parents only (Decision 5). |
| Ordering | Parents ordered by the criteria; bag members unspecified. |
| Tenancy (column) | Every array select carries the tenant predicate of the child or target shape and binds the session tenant; the touched owner and fetched parents are verified with the throwing check, candidates with `IsOwned` (skipped when false); target rows are checked before admission. Global → tenant associations stay rejected (TORP0043). |
| Tenancy (routing) | Statements use the session's routed connection, nothing else changes; `NpgsqlTenantSchema.CreateDataSource` enables arrays (Decision 7). A route built by the caller (`TenantRoutes` over their own data sources) must enable arrays itself: documented, and each scenario route of the tests enables it. |
| Versioned entities | Loading never touches versions: children and targets hydrate with their stored version; the owner's version is unchanged (ADR-0009 deviation stands). |
| Flush before query | Criteria with fetch: one auto-flush before the parents (`Auto` only); batched lazy loads and `Get` with fetch never flush. A child `Add`ed and not flushed is not in a loaded bag, as today. |
| `OpenReaderGuard` | Every new statement is a session statement: refused while another reads, checked before any scan; preparation inside the guard as today. |
| Cascade and orphans | A fetched or batch-loaded bag is in exactly the state of a lazily loaded one: unmodified, snapshot taken under `DeleteOrphans`, queued members merged. The delete cascade of a removed owner whose bag was fetched loads nothing. A batch triggered by the delete cascade takes only candidates that pass Decision 3's checks, so ADR-0009's altered-identifier and shared- or replaced-field checks still run, for each removed owner, before its own collection is read. |
| Disposed session | A batch never starts after dispose (`LazyInitializationException` first). A fetched bag stays readable after dispose (initialized); a fetched or batch-loaded reference too (the amended loader reads the identity map first, Decision 4). |
| Native SQL `AddEntity` | Unchanged: no fetch; its bags load lazily (batched when the edge has a batch size). |

## Decision 9: what stays out, and why

- **Mapping-level `Fetch(Join)` and `Fetch(Subselect)`.** Join multiplies rows and, when honoured by queries as NHibernate's criteria honour it, returns duplicate roots and breaks paging (**observed**); subselect re-runs the predicate without the page (**observed**). `ICriteria.Fetch` gives the same result exactly, where the caller asks for it.
- **Mapping-level `Lazy(NoLazy)`** for collections and references. It turns every load of the owner (every `Get`, every criteria row, every native entity row, every lazy reference to it, every cascade load) into a load of its children (**observed**: `Get` sends 2 statements), a hidden cost on the hot paths step 1 and the `Get` gate protect. An explicit `Fetch` where needed, and `BatchSize` for what is forgotten, cover the need. Open question 4.
- **Many-to-one `JOIN` fetch.** Step 1: within 13% of the `ANY` form at best on loopback, worse or within noise elsewhere; it would need joins and aliases in the public AST and a two-entity row reader, and it cannot skip targets already tracked, which the `ANY` form does. Open question 6.
- **Nested fetch** (`Fetch(Lines).ThenFetch(...)`, a reference of the children). Each level would be one more `ANY` statement over the previous level's results, plus a path descriptor API. 80/20: `BatchSize` on the nested collection or the nested target class turns its N+1 into 1 + ⌈N/n⌉ with no API. Open question 7.
- Sets, lists with an index and maps; many-to-many; `lazy="extra"`; collection `where` filters and NHibernate filters; `order-by`; fetch in native SQL; batch loading of explicit `Get`; a global default batch size. As ADR-0009 Decision 9, except the items this ADR now ships.
- **The allocation per loaded row** (step 1's second target, 1.4 to 4.6 times the hand-written allocations) is not addressed here; it is a hydration change with its own benchmark gate (Open question 11).

## Decision 10: implementation slices, in order, with their tests

Write each test first, run it, and keep the failing name and message (red evidence) before implementing. Every rule below has a fake-database test that **counts commands and round trips** (one `DbCommand` execution or one `DbBatch` execution = one round trip; the statements of a batch counted separately) and asserts the SQL text and parameters; sync and async variants for every public entry point. Each slice ends green and pushed. Mutation checks follow `tasks/lessons.md`: assert the source text changed and the mutated build has 0 errors before running tests; restore and rebuild after.

### Slice 1: syntax, dialect, binder, key collector (`feat(sql)!`)
- `InArrayPredicate`: factory validation (null operand, null parameter), golden PostgreSQL text `"customer_id" = ANY($1)` in both placeholder styles, parenthesized operand rule, decorator dispatch, `PublicSyntaxContractTests` updated, an external dialect missing the overload does not compile (existing contract test pattern).
- `EntityStatementSyntax.SelectByColumnIn` and `SelectByKeys`: golden SQL with and without a tenant column, with a schema-qualified table.
- `IParameterBinder.AddArray`: `NpgsqlParameterBinder` adds one `NpgsqlParameter<Guid[]>` (type and value asserted); the fakes record one array parameter.
- `KeyCollector` (through a `ParameterSink` over `KeyCollector.NoParameters`): one value per key collected into the provider type of a value-object id (`OrderId` → `Guid[]`); a key binding two values or a null throws the single-column message; duplicate provider values throw; slot lookup by provider value; a normal `ParameterSink` binds exactly as before (existing binding tests green).
- PostgreSQL scenarios (in the shared scenario set, so JIT and AOT suites run them): a raw command built from `SelectByKeys` and bound with `NpgsqlParameterBinder.AddArray<Guid>` returns exactly the rows; an empty array returns none. (The session path under AOT is proven in slice 2.)
- Mutation: render `InArrayPredicate` as `= <parameter>` → the golden test and the PostgreSQL scenario fail.

### Slice 2: `BatchSize` (mapping, generator, runtime) (`feat(loading)!`)
- Generator: `BatchSize` on a class emitted as the persistence's `static BatchSize BatchSize => BatchSize.From(n)` (`BatchSize.One` without the call); on a collection into `OneToManyEdge(..., BatchSize, Field)`; `ManyToOneEdge(..., Key)` and `CollectionFieldReader` readers emitted for every edge; TORP0059 (non-constant, 0, negative) and TORP0060 (twice on a class, twice on a collection) with one test each; incremental caching unchanged; emitted code compiles; the sample's generated code changes only by the new members.
- `BatchSize` value object: `From(0)` throws, `One.Batches` false, `default` rejected by `EntityAssociations.Create` and by the factory; a hand-written catalog with a reader of another type fails the factory naming the edge; a `null` reader is rejected by `Create`.
- Collections (fake database, edge `BatchSize(3)`, 7 owners listed by one criteria): touching owner 1 sends **one** statement `fk = ANY($1)` with keys of owners 1, 2, 3 and initializes exactly those three; then 4 loads 4, 5, 6; then 7 loads 7 alone **with the scalar `fk = $1`**; touching owner 5 first loads 5, 1, 2 (earliest pending); an owner without rows gets an empty initialized bag; a child moved in memory to another owner is stitched by its row's FK; a child removed in the session is left out; an initialized bag, an added owner's bag and another session's bag are never in a batch; a forgotten owner, an owner with an altered identifier, an owner whose field holds another owner's bag, and an owner whose tenant check fails are skipped (each its own test), and the touched load succeeds; the touched owner with an altered identifier loads alone through today's path; queued members of each bag are merged; a failed statement initializes none, tracks nothing outside a transaction, and **a retry forms the same batch** (mark unchanged); inside an explicit transaction the failure makes it rollback-only; `Initialize` and `InitializeAsync` trigger the batch; the delete cascade of a removed owner batches and the altered-identifier check of another removed owner still throws its own message at the flush; a disposed session throws `LazyInitializationException` before any command; a load during hydration is refused by the guard before any scan; no `BatchSize` → one statement per owner as today (unchanged tests stay green).
- References (target `BatchSize(3)`): 7 children pointing at 5 distinct parents, 2 already tracked → the first `Value` sends one `id = ANY($1)` with 3 untracked keys; tracked targets never appear in a key array; keys come from two referencing owner types in catalog then edge order (a fixture with two owner types); a missing other key does not throw until its own access; a missing asked key throws `ObjectNotFoundException`; one remaining key uses `Get` (`= $1`); an explicit `Get` of a batched type sends one `= $1` select; keys of loaded references are not collected; a reference re-pointed by `SetId` loads; a failure outside a transaction tracks nothing and leaves the marks (retry forms the same batch); inside an explicit transaction rollback-only; **a reference whose target is tracked reads after dispose** (amended loader), an untracked one throws `LazyInitializationException`; in a session that must be discarded (after a failed flush's rollback) a tracked target still throws the discard exception.
- Array failure translation: a fake whose `ExecuteReader` throws `InvalidCastException` for a command with an array parameter gives the `InvalidOperationException` of Decision 7 (inner preserved); an `InvalidCastException` thrown by `GetFieldValue` during the rows is **not** translated.
- Tenancy: tenant-scoped children and targets: the array select carries `AND tenant_id = $2` bound to the session tenant (fake: text and parameters; PostgreSQL: two tenants with equal keys, each session sees only its own rows).
- PostgreSQL scenarios (JIT and AOT): batched collection and reference loads over the sample-like fixtures with a `Guid` value-object id and a plain `Guid` id, counted with the statement log; this proves the AOT generic chain of Decision 7.
- Mutations: (1) the candidate scan returns nothing → the "one statement for owners 1, 2, 3" test fails; (2) the single-key path uses the array form → the scalar-text test fails; (3) stitch by back-reference instead of the row's FK → the "moved in memory" test fails; (4) leave owners without rows uninitialized → the empty-bag test fails; (5) drop the tenant term from `SelectByColumnIn` → the two-tenant scenario fails; (6) advance the mark before the statement → the retry test fails; (7) drop the unaltered-identifier condition → the altered-identifier candidate test fails.

### Slice 3: query-level fetch (`feat(queries)!`)
- Generator: `<Stem>Associations` with one member per association, public/internal rule, TORP0012 for a colliding type name, no class for an entity without associations, cross-assembly consumer compiles with warnings as errors.
- `Association<TEntity>` validation: a descriptor of another compiled shape, or an index out of range, throws `ArgumentException` from `Fetch` (composition) and from `Get` before any flush or command.
- `CallStaging`: two trackers staged in one call publish together; a validation failure in the second (a staged key already tracked; an entity of another tenant) publishes neither; two statements of one call into the same tracker open its set once.
- Criteria fetch (fake database): `Fetch(Lines)` on 3 parents sends **2 round trips**: the unchanged parents' text, then `fk = ANY($1)` with the 3 keys in result order; with 1 parent the scalar form; with 0 parents (and with `Take(0)`) **1 round trip**; `Fetch(Lines).Fetch(Customer)` sends 3 in call order; the same association twice sends 2; `Count` with a fetch sends 1 `COUNT`; a parent already tracked with an initialized bag is not in the keys; references already tracked are not in the keys; tenant-scoped children carry the tenant term; `FlushMode.Auto` with a pending write flushes once before the parents and the fetch statement runs in the same implicit transaction (command and transaction order asserted); a failure of the fetch statement outside a transaction leaves nothing tracked, rolls back the implicit transaction and restores the flushed write to pending; inside an explicit transaction it leaves the parents tracked, no bag initialized, and the transaction rollback-only; a fetched reference reads after dispose.
- PostgreSQL: `Take(2)` over parents with 3 children each returns 2 parents with 3 children each (no truncation).
- `Get` with fetch (fake database): a miss with `Lines` executes **one `DbBatch` of 2 commands** (`= $1` each); absent row → `null`, nothing tracked; the second command failing → the parent is not tracked outside a transaction, the transaction is rollback-only inside one, and the reader, the batch and its commands are each disposed once; a hit with an uninitialized bag sends one statement (the batch path when mapped), with an initialized bag none; a removed entity returns `null` with no command; a connection that cannot batch sends 2 commands; `Get(id, Customer)` on a miss sends 2 round trips, on a tracked target 1; async variants; a pre-cancelled token returns a cancelled task with no command.
- Mutations: (1) skip the fetch statement → criteria round-trip test fails; (2) send the `Get` fetch as two commands when batching is possible → the one-`DbBatch` test fails; (3) apply `Take` to the children statement → the no-truncation scenario fails; (4) publish the parents' staging before the fetch statement → the failure test fails.

### Slice 4: (none) mapping-level eager loading is not built (Decision 9).

### Slice 5: PostgreSQL, Native AOT, sample, benchmarks, docs
- PostgreSQL scenarios under JIT and Native AOT (`scripts/test-npgsql-aot.sh`, exit 0, 0 IL warnings): criteria fetch with paging, `Get` with fetch, tenant-scoped children with two tenants (column model), a schema-per-tenant route built by `NpgsqlTenantSchema.CreateDataSource` loading a batch, versioned children (a new fixture child with `Version<int>`: fetched with its stored version, then updated once with the version predicate), schema-qualified tables.
- The test and sample data sources call `EnableArrays()`; one Npgsql scenario on a slim data source **without** it asserts the `InvalidOperationException` of Decision 7 (inner `InvalidCastException`) on a batched load, and that a single-key load still works there.
- Sample: `OrderMapping` gets `.BatchSize(25)` on `Lines`, `CustomerMapping` gets `BatchSize(25)`. The walkthrough adds steps (keeping every existing check): list orders with `Fetch(OrderAssociations.Lines)` and assert `LazyCollections.IsInitialized` on each before any read; `GetAsync(id, OrderAssociations.Lines)` and assert initialized lines with the expected count; list orders without fetch, read the first order's lines and assert the second order's lines are initialized (the batch).
- Benchmarks: add Torpor contenders, do not change the "today" one: `TorporFetch` (`GetAsync(id, Lines)` for a; `Fetch(Lines)` for b; `Fetch(Customer)` for c). The existing `Torpor` contender now runs against the sample's `BatchSize(25)` mapping, so its after column is the batched lazy path. Re-run on the same sandbox with the command in `~/HANDOVER.md`, add the after columns, the counted round trips (expected: a 1 with fetch; b 2 with fetch and 1 + ⌈M/25⌉ batched; c 2 with fetch and 1 + ⌈K/25⌉ batched), and the `GetByIdBenchmarks.Torpor` and `LoadManyByIdBenchmarks.Torpor` no-regression gate against the baselines in the handover. Say plainly where a number is worse.
- Docs: spec §5.5 rewritten to this ADR (Contradictions), ADR-0006 Decision 9, ADR-0008 Decisions 3, 4 and 8, ADR-0009 Decision 9 and ADR-0011 Decision 4 each get a one-line "amended by ADR-0017" pointer; `docs/benchmarks/0011` gets the after columns.

## Amendment 1 (2026-12-08, implementation): what slice 2 shipped and the smallest deviations

Slice 2 shipped the **collection** half only. Evidence: the tests named in the commit, `CollectionBatchLoadingTests` (fake database) and `AlbumScenarios.FourAlbumsListedInOneSessionLoadTheirGuestsInABatchOfThreeAndALoneOwner` (PostgreSQL, JIT), and the existing PostgreSQL delete scenarios, which now show one `order_id = ANY($1)` statement.

- **Not built yet (deferred, nothing in the repository depends on it):** `ClassMapping<T>.BatchSize`, `IEntityPersistence.BatchSize`, `ManyToOneEdge(..., Key)`/`ReferenceKeyReader`, `ReferenceBatchLoader`, the amended reference loader (identity map first, also after dispose), `Association<T>` descriptors, `ICriteria.Fetch`, `Get` with a fetch, `CallStaging`, `QueryBatch`. The ADR's design for them stands. Slices 3 and 4's items and the reference half of slice 2 are open work.
- **TORP0060 is not allocated.** TORP0059 (non-constant or below 1) shipped. A second `BatchSize` on one collection is already reported by the existing repeated-setting diagnostic (`ReportRepeatedSettings`); the class-level duplicate would have been TORP0060 and the class-level call does not exist yet, so the id stays free.
- **The tracker binds itself to the loaders** instead of the loader holding "the owner type's tracker slot": `EntityTracker` implements an internal `ICollectionOwners` (`Tracks`, `Collect`) and hands itself to `AssociationLoaders.BindOwners` in its constructor, so the loader of an edge, which belongs to that owner's tracker, scans exactly that tracker and no registry lookup exists. The scan signature differs from the ADR's text (`Collect<TChild>(field, loader, touched, mark, limit, owners)`), its rules are the ADR's. The mark lives in the loader (`int`), as decided.
- **`IEntityOwnership.IsOwned` is the throwing check wrapped:** `ColumnOwnership.IsOwned` calls the same `EnsureTenant(..., Verify, CollectionLoad)` and turns `TenantMismatchException` into `false` (the persistence contract has no non-throwing probe; adding one to the generated contract was not worth it). A candidate whose queued members fail `EnsureChild` is dropped the same way.
- **Array failure translation** is in `CollectionChildrenReader`: an `InvalidCastException` or `NotSupportedException` thrown before the first row of the batch statement (tracked by an `ExecutionProgress` flag the materializer sets in `Begin`) becomes the `InvalidOperationException` of Decision 7 with the original as inner exception.
- **Rows are grouped by the row's foreign key** through `KeyBatch.SlotOf(DbDataReader, ordinal)` (a virtual call per row, so the provider type stays out of the non-generic reader code); `GroupedEntityList` is the materializer.
- **Effect on existing statement counts (expected by Decision 3, listed so nobody is surprised):** with `BatchSize(25)` on the sample's `Lines`, the delete cascade of several removed orders loads their lines with one array statement, and it also loads the bags of other tracked, uninitialized orders (candidates). Fake and PostgreSQL tests that counted one scalar `SELECT` per deleted order now expect the array text (`SelectOrderLinesOfOrders`).
- **Test data sources:** `NpgsqlScenario` and `NpgsqlTenantSchema.CreateDataSource` call `EnableArrays()`; the sample's data sources too.

## Amendment 2 (2026-12-08, implementation): what slice 3 shipped (collections) and the smallest deviations

Slice 3 shipped query-level fetch of **one-to-many collections** only. Evidence: `AssociationDescriptorTests` (generator), `CriteriaFetchTests` and `GetFetchTests` (fake database, sync and async), `CallStagingTests`, `TenantBatchLoadingTests.ACriteriaFetchBindsTheTenantAfterTheKeysOfTheReturnedParents`, and the PostgreSQL scenarios `AlbumScenarios.APageOfTwoAlbumsFetchesAllThreeTracksOfEachInOneMoreStatement` and `GetWithAFetchedCollectionReadsTheAlbumAndItsTracksInTwoStatements` under JIT and Native AOT; the Ordering walkthrough step "Listed the two orders with their lines fetched".

- **Built as decided:** `Association<TEntity>` and `OneToManyAssociation<TEntity, TChild>` (`Torpor.Sessions.Associations`, `Generated(shape, index, name)`), the generated `<Stem>Associations` (one member per collection; public/internal by the entity and child types; TORP0012 extended to the name, reported only for an entity with a collection, because no class is generated without one); `ICriteria<T>.Fetch` (validated at composition, immutable, kept in call order, the same association twice is one fetch); `FetchingEntityQuery` as one statement of `QueryRun` (one auto-flush before the parents, the implicit transaction commits after the last fetch statement, `Complete` publishes then fills, `CompletesOnSuccess` always true); `CallStaging` with `IEntityStaging.ThrowIfUnpublishable`/`PublishValidated` (`PublishStaged` is validate-then-publish); one statement per fetched collection, scalar `fk = $1` for one owner and `fk = ANY($1)` for more, through the collection batch loader's `KeyCollector`, `CollectionChildrenReader` and `GroupedEntityList` (no second reader); `UniqueResult` fetches for its one result; `Count` ignores fetches; zero owners send nothing.
- **`Get` with a fetch: a miss is two round trips, not one `DbBatch` (deviation).** The one-round-trip `DbBatch`/`QueryBatch` path was out of this branch's scope. A miss runs as one call through `QueryRun` with the never-flushing origin: the row by identifier (the persistence's `SelectById` text and binding, read through the query row path, not a new `LoadStaged`), then the edge's scalar children select bound through the owner key; outside an explicit transaction both stage in one `CallStaging` and are published together, so a failed children statement tracks not even the parent (as decided); inside one the failure makes the transaction rollback-only. Case (a) therefore keeps two round trips with a fetch; its value today is asynchronous, eager loading in one call. The hit path is as decided (the owner's bag is initialized exactly as `Initialize`, its `BatchSize` applies).
- **`CallStaging` was needed by `ICriteria.Fetch`**, not only by the `DbBatch` path: without it the parents would be published before the fetch statement and a failure of that statement would leave them tracked, against Decision 5's failure rule (mutation: no call staging → `AFailedFetchStatementTracksNothingAndRestoresTheFlushedWrite` fails, sync and async).
- **Not built (updated 2026-12-21):** the reference half of Decision 5 shipped via
  [ADR-0022](0022-explicit-reference-state.md) (using `ReferenceField` instead of
  `ReferenceKeyReader`), and issue #96 lifted the refusal of full references to composite-key
  targets. Still not built: Decision 4 (withdrawn by ADR-0022), `QueryBatch` and the `Get` miss
  `DbBatch`, `LoadStaged`, nested fetch, and mapping-level eager loading. TORP0060 stays free (no
  new diagnostic was needed).
- **The guard:** the fetch statements are prepared after the parents' reader closed and executed through `QueryCommand`, which enters the session's statement guard; no new guard rule.
- **Measured:** `docs/benchmarks/0011` gains the after columns for cases (a) and (b) with `TorporFetch` and the batched lazy `Torpor`.

### Slice 3 review fixes

- **Descriptor boundary:** an internal `IAssociationVisitor<TEntity, TResult>` port lives in `Associations`; `Association.Accept` double-dispatches the closed child type to visitors in `Loading`. Fetch creation and tracked-owner initialization belong to those visitors, not to the descriptor. Descriptors depend only on shapes and edges, with no dependency on loading, queries, tracking or the session interface. `SameEdge` owns descriptor identity. This removes the `Associations ↔ Loading` cycle without reflection or a new public contract.
- **Execution cohesion:** `FetchingQueryRun` selects plain or call-wide staging for criteria and fetched gets. The materializer explicitly supplies the returned parents, so an unsupported runtime result shape cannot silently disable fetching. Grouped children use one execution/array-failure pipeline; the request chooses scalar versus array and documents the fetch reuse of its owner slots.
- **Owner bags:** a query fetch skips a bag belonging to another loader or owner and does not initialize it. An auto-flush may still reject a shared collection before query execution under ADR-0009; skipping it during fetch is not permission to flush a shared collection. Added, already-initialized bags keep their members and issue no fetch statement. Removed children are excluded for both scalar and array fetches; database-generated child versions hydrate unchanged.
- **Identity keys:** the fetched miss still reads the identifier from the row, while plain `Get` tracks under the requested identifier. The existing Guid regression proves that a fetched miss followed by plain `Get` is an identity-map hit with no extra command. This review did not establish a mismatch in a supported fixture; no identifier semantics were changed.
- **Future source break to announce:** today `<Stem>Associations` is generated only for an entity with a collection. When reference fetch arrives, an entity with only many-to-one edges gains the generated class; a user type of that name starts reporting TORP0012. Announce that source break with the reference-fetch release.
- **Performance limitation:** the fetch at 100 owners × 100 children measured slower and heavier than batched lazy loading (9.55 ms against 9.14 ms, and 8.9 MB against 6.3 MB allocated; `docs/benchmarks/0011-loading-parents-and-children.md`). The cause was the staging set's doubling growth (a list and a dictionary holding 10,000 children, against four small sets that lazy loading reuses), not atomicity itself: the set still holds every child until the call succeeds. After `docs/benchmarks/0015-read-path-allocations.md` the fetch allocates 3,742 KB against 3,986 KB for batched lazy loading at 100 × 100 (the scripted probe: 381 B and 406 B per child), and a test keeps a fetch within 16 B per child of lazy loading; time was not shown to improve. These review fixes themselves do not claim a performance improvement.

## Deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Batch statement shape | `IN (?, ?, ...)`, one parameter per key, one text per batch length (**observed**) | `= ANY($1)`, one array parameter, one text per edge; `= $1` for one key | One cached text; the single key keeps the faster scalar form (step 1) |
| Which bags a batch takes | The touched one and the following uninitialized ones (**observed**) | The touched one and the earliest pending ones in tracking order, from a mark | Amortized scan with no registration at hydration; the same batches for a loop over a result |
| Explicit `Get` of a batched class | Batch-loads pending proxies (**documented**) | Single row | `Get` is the hot path; the gate forbids a change |
| Query fetch spelling | `Fetch(SelectMode.Fetch, "Items")` (**observed**), LINQ `Fetch`/`FetchMany` | `Fetch(OrderAssociations.Lines)` | No strings, no expressions (AOT); one mode |
| Query fetch mechanics | `LEFT OUTER JOIN`; duplicate roots; LIMIT cuts joined rows, truncated collection (**observed**) | Second statement keyed by the returned ids; one entry per parent; exact pages | Exactness, step-1 numbers |
| `Get` with fetch | None (mapping `fetch="join"`, or a query) | `Get(id, association)`; a miss is two round trips in one call today, the one-`DbBatch` form is planned (Amendment 2) | Case (a): one call, and one round trip once the `DbBatch` form is built |
| Unloaded reference after the session closed | `LazyInitializationException` for an uninitialized proxy (**observed**, ADR-0008) | Returns the target when the closed session tracks it; throws otherwise | A fetched reference must stay readable, as a fetched bag does |
| Mapping `fetch="join"`/`"subselect"`, `lazy="false"` | Available (**observed**) | Not offered | Decision 9 |
| Many-to-one fetch | `JOIN` (**observed**) | Second statement `id = ANY($1)`, tracked targets skipped | Decision 9 |
| `batch-size` where | On the collection and on the target class (**observed** both) | Same places, same name | Parity |

## Consequences

- **Shipped so far (Amendment 1)**, breaking (`!`): `ISqlDialect` gains `Write(InArrayPredicate, ...)`; `IParameterBinder` gains `AddArray<T>`; `OneToManyEdge` gains `BatchSize` and `Field`; new public types `InArrayPredicate`, `BatchSize` (in `Torpor.Sessions.Associations`, moved there at integration to avoid a namespace cycle), `CollectionFieldReader`; new mapping member `OneToManyMapping<TChild>.BatchSize`. Internal: `IEntityOwnership.IsOwned`, `CollectionBatchRequest`, `ICollectionOwners`, `KeyCollector`, `KeyBatch<T>`, `PersistentBag<T>.FillLoaded`, `ICollectionSource.ReadChildrenBatch`. Everything else in the next item is **planned, not on `main`**.
- **Planned for the full design**, breaking (`!`): `ISqlDialect` gains `Write(InArrayPredicate, ...)`; `IParameterBinder` gains `AddArray<T>`; `ManyToOneEdge` and `OneToManyEdge` gain members and `IEntityPersistence` gains `static abstract BatchSize BatchSize` (every generated and hand-written catalog); `ISession` gains two overloads; `ICriteria<T>` gains `Fetch`; `IEntityStaging` is split (internal). New public types: `InArrayPredicate`, `BatchSize`, `Association<TEntity>`, `OneToManyAssociation<,>`, `ManyToOneAssociation<,>`, `ReferenceKeyReader`, `CollectionFieldReader`, `ReferenceKey<,>`; new mapping members `ClassMapping<T>.BatchSize`, `OneToManyMapping<TChild>.BatchSize`; generated `<Stem>Associations` classes are a source contract like `<Stem>Columns`. Internal: `IEntityOwnership.IsOwned`, `CollectionBatchRequest`, `EntityTracker.CollectBatchOwners`/`CollectReferenceKeys`/`LoadStaged`, `KeyCollector`, `KeyBatch<T>`, `ReferenceBatchLoader<T, TId>`, `CallStaging`, `QueryBatch`, `FetchingEntityQuery<,>`, `PersistentBag<T>.FillLoaded`, `ICollectionSource.ReadChildrenBatch`, `IReferenceSource.TryFindTracked`.
- A data source used with `BatchSize` or `Fetch` must bind arrays (Npgsql slim: `EnableArrays()`), found at the first multi-key load otherwise (Decision 7).
- Entities whose mappings use neither feature pay nothing: no registration at hydration, no new statement; the scans read existing tracker arrays only when a batched load happens.
- A batched or fetched load tracks more entities in one call than a single load did, so a session's identity map grows faster; this is the point, and it is bounded by the batch size or the query's result.
- `Torpor.Domain` and the domain model do not change.

## Open questions for the owner (each with a recommendation)

Naming choices that are not plain NHibernate names come first; the NHibernate-shaped default is what step 3 implements.

1. **`Fetch(association)` without NHibernate's `SelectMode` argument.** Recommendation: keep it; Torpor has one mode, and `SelectMode.JoinOnly/Skip/ChildFetch` describe joins Torpor does not do. If parity of spelling matters more, add `Fetch(SelectMode.Fetch, association)` as the only overload later.
2. **`<Stem>Associations` as its own generated class** rather than members of `<Stem>Columns`. Recommendation: keep it separate; an association is not a column (no `Eq`), and a separate class keeps `OrderColumns.` completions to filterable members.
3. **`Get(id, association)`**, which NHibernate does not have. Recommendation: keep; it is the one-round-trip "load the aggregate with its children" path of case (a), and the async way to load a reference.
4. **Mapping-level `Lazy(NoLazy)` / `Fetch(Join|Subselect)`.** Recommendation: do not build; revisit only if a real model needs an association that is always loaded with its owner on every path.
5. **One-round-trip `DbBatch` for criteria fetch** (spec §5.5). Recommendation: measure over a real network first (step 1 is loopback only); if it wins, offer it only when the criteria is unpaged or ordered by a unique key, where re-evaluating the predicate is exact.
6. **Many-to-one `JOIN` fetch.** Recommendation: no, unless network numbers show a gap the `ANY` form cannot close.
7. **Nested fetch (`ThenFetch`).** Recommendation: defer; `BatchSize` on the nested association covers the 80/20.
8. **Fail-fast array check** (a data source without `EnableArrays()`). Recommendation: keep the wrap-on-first-use of Decision 7; add a one-time verification per data source in `Torpor.Npgsql` (as `SchemaRouteVerification` does for schemas) only if users hit it in practice.
9. **A global default batch size** (NHibernate's `default_batch_fetch_size`). Recommendation: not now; a per-mapping constant is visible where the association is declared.
10. **Batch loading on explicit `Get`** (NHibernate parity). Recommendation: no; it would change the cost of the hottest call with state it cannot see.
11. **Allocation per loaded row** (step 1: Torpor allocates 1.4 to 4.6 times the hand-written code). Recommendation: a separate performance phase with the hydration benchmark gate.

## Contradictions found in the specification and earlier ADRs

- **Spec §5.5** says N:1 uses a direct `JOIN` and 1:N a `DbBatch` stitched through the identity map. This ADR uses a second statement keyed by `= ANY($1)` for both, after the first in a separate round trip, except `Get` of a collection, which is one `DbBatch`. Reasons: Decision 5 (exactness under paging, step-1 numbers) and Decision 9 (the join). The spec line is rewritten in slice 5.
- **The phase's starting hypothesis** ("when the parents' statement is known up front, both statements go in one `DbBatch`") holds for `Get` and is rejected for criteria (Decision 5).
- **ADR-0009 Decision 9** names "spec §5.5's `DbBatch` stitching" as the later answer for eager collections; this ADR is that answer and chooses otherwise for criteria.
- **ADR-0011 Decision 4** says "Hydrated associations remain lazy"; with `Fetch` they are loaded by the same call, and without it they still are lazy.
- **ADR-0011 Decision 4** also says "Later lazy references use Get"; a reference to a batched target now loads through `ReferenceBatchLoader` (Decision 4), and every reference reads the identity map first even after dispose.
- **ADR-0006 Decision 9** stages one tracker per call; a fetch or a batch of children stages several, published together (Decision 8).
- **ADR-0008 Decision 4** ("`Value` of an unloaded reference after the session is disposed" throws): it now returns a target the disposed session tracks (Decision 4).

## How the NHibernate facts were obtained

A throwaway console program (not committed; the reference suite `tests/Torpor.Reference.NHibernate` is where step 3 may add executable versions if the owner wants them kept) referencing NHibernate 5.7.1 and Npgsql 11.0.0, with an hbm mapping of `Basket` (bag `Items`, inverse, key `basket_id`) and `Item` (many-to-one `Basket`), seeded with 12 baskets of 3 items in PostgreSQL 18, a session factory per variant (`batch-size`, `fetch`, `lazy` on the bag, `batch-size` on the class, `fetch` on the many-to-one), and an `IInterceptor` that records every prepared statement. API names were read by reflection on the loaded `NHibernate` assembly (enum values of `CollectionFetchMode`, `FetchKind`, `CollectionLazy`, `LazyRelation`, `SelectMode`, `FetchMode`; methods `BatchSize`, `Fetch`, `Lazy` of `ICollectionPropertiesMapper`, `IManyToOneMapper`, `IClassAttributesMapper`; the LINQ `EagerFetchingExtensionMethods`).
