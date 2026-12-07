# ADR-0008: Many-to-one associations

- **Status:** Proposed (2026-12-07), Phase 2 of `plans/developer-journey-8020.md`.
- **Date:** 2026-12-07
- **Builds on** [ADR-0001](0001-aot-member-access.md) (option B: `LazyRef<T, TId>` is generated into
  each domain assembly; the loader is a BCL delegate), [ADR-0002](0002-mapping-dsl.md) (the mapping
  DSL), [ADR-0003](0003-generator-placement.md) (what each generator can see) and
  [ADR-0007](0007-session-delete.md) (`FlushRank`).
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md): `IEntityPersistence` and
  `EntityShape` learn about references (Decision 3). `EntityShape.Create` takes an optional
  `references` argument and `AttachLoaders` has a default, so existing code keeps compiling; the
  generated `TorporMappings.AddTo` contract still changes, so the commit is marked `!`.
- **Risks addressed:** specification §7 risk 13 (sync I/O in lazy getters) in part, and the ordering
  limits ADR-0007 carried to this phase.
- **Evidence:** the code at `0606c2c`: `src/Torpor/Mapping/ClassMapping.cs`,
  `src/Torpor/Sessions/EntityModel.cs` (`flushRank: 0`, line 88),
  `src/Torpor/Sessions/Tracking/FlushOrder.cs`, `src/Torpor/Sessions/Session.cs` (`Dispose`,
  `ThrowIfUnusable`), `samples/Ordering/*`, and `tests/Torpor.Spikes.AotAccess` (the `LazyRef`
  spike). NHibernate behaviour is stated from its documented defaults and was **not** re-observed
  for this ADR; `tests/Torpor.Reference.NHibernate` should confirm the rows marked in
  "Deviations" before the ADR is accepted.

## Context

A session can add, update and delete one entity at a time (ADR-0007), but an entity cannot point to
another. `Order.Customer` is the first thing a real model needs. The pieces exist on paper only: spec
§2.3 describes `LazyRef<T, TId>` and §5.5 a join, and no `Torpor.Domain` project exists yet
(`src/` holds `Torpor`, `Torpor.Generators`, `Torpor.Npgsql`). The `Ordering` domain has no Torpor
reference at all. This phase builds the whole path: the domain-side type, the mapping, the load, the
write and the flush order.

Two facts shape everything:

- The infrastructure generator cannot see private fields of the domain (ADR-0003), so it cannot tell
  that `_customer` is a `LazyRef` or whether it is `readonly`. The domain-side generator can.
- Hydration and get-by-id are hot paths (spec §4). Entities without references must pay nothing.

## Decision 1: the mapping DSL, the FK column and nullability

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        Table("orders");
        Id<OrderId>("_id").ConvertedBy<OrderIdConverter, Guid>();
        // ...
        ManyToOne<Customer, CustomerId>("_customer");                 // NOT NULL
        ManyToOne<Customer?, CustomerId>("_preferredCustomer")       // nullable
            .Column("preferred_customer_id");
    }
}
```

- **Name: `ManyToOne<TTarget, TId>(string field)`**, the mapping-by-code vocabulary of NHibernate
  (`ManyToOne`), not Fluent NHibernate's `References`. One name, no alias. `ReferenceMapping<,>`
  (the modifier type) exposes only `.Column(name)`.
- **The field is named, with its declared type**, like `Field<T>` (ADR-0002): the generator cannot
  see it, `Verify()` checks it at startup. Property selectors are not supported for references: a
  `LazyRef` is a field, never an auto-property.
- **FK column default: the member name in snake_case plus `_id`** (`_customer` -> `customer_id`).
  Deviation: NHibernate defaults to the property name. A column named `customer` that holds a key is
  a poor schema, and ADR-0002's convention is already Torpor's own. Like that convention, this is a
  schema contract: changing it later breaks existing tables. `.Column(...)` overrides it, and
  TORP0006/TORP0019/TORP0026 apply to the column as to any other.
- **Nullability is NRT-driven**, with the same source as `Field<string?>`: the annotation of the
  `TTarget` written in the mapping (`Customer` vs `Customer?`). The DSL constraint is `class?` so the
  annotated form compiles. An oblivious `TTarget` (a `#nullable disable` mapping) is **TORP0020**,
  extended to this argument: oblivious is a diagnostic, never a guess (memory: nullable reference
  types). The domain's property type should agree, but nothing can compare them (private field).
  - NOT NULL: hydration of a NULL FK throws `InvalidOperationException` naming the column and the
    field; a write of an empty reference throws the same before any SQL is sent, as ADR-0002 does for
    non-annotated reference fields.
  - nullable: NULL is an empty `LazyRef` (`HasValue == false`), and an empty reference writes NULL.
- **The FK is converted by the target's identifier mapping**, so the FK type composes with
  value-object ids for free: `CustomerId` is read and written through the converter of
  `Customer`'s `Id<CustomerId>(...)`. A `ManyToOne` has no `.ConvertedBy`: one source of truth keeps
  the FK and the key from drifting. For a nullable reference the existing lifted read is reused
  (`IsDBNull ? default : FromProvider(...)`; converters never see NULL, ADR-0004 Decision 2).
- **Target rules (build time):**
  - the target must be mapped in the same compilation (**TORP0028**). The generator sees one
    compilation's mappings; cross-assembly targets need a way to read another assembly's mappings,
    deferred;
  - `TId` must be the target's `Id<T>` type, compared by CLR identity ignoring nullability
    (**TORP0029**);
  - the target class and `TId` must be accessible to the generated sibling class (TORP0017 extended).
- A `ManyToOne` is one column: it takes one slot in the shape's ordinals, in declaration order.

## Decision 2: the domain-side type and how the user declares it

`LazyRef<T, TId>` is generated by a new analyzer-only package, **`Torpor.Domain`** (spec §6), into
`<RootNamespace>.LazyLoading`, public and `[EditorBrowsable(Never)]` (ADR-0001, option B). This phase
creates the package with `LazyRef<T, TId>` only: `LazyValue<T>` (heavy columns) and the
`DiagnosticSuppressor` stay as they are (the sample keeps its `NoWarn`). The generator reads
`RootNamespace` through `CompilerVisibleProperty` and falls back to the assembly name.

The struct (`where T : class`, `where TId : notnull, IEquatable<TId>`), private layout
`T? _value`, `TId _id`, `bool _hasId`, `Func<TId, T?>? _loader`:

| Member | Meaning |
|---|---|
| `bool HasValue` | the reference is set (the FK is not NULL). `readonly`. |
| `TId Id` | the FK, readable **without loading**. Throws `InvalidOperationException` when `!HasValue`. `readonly`. |
| `bool IsLoaded` | the target instance is held. `readonly`. |
| `T? Value` | `null` when `!HasValue`; otherwise the target, loaded on first access and cached. Not `readonly`: it caches. |
| `void Set(T entity, TId id)` | points at an entity; loaded, no loader call. |
| `void SetId(TId id)` | points at a key without an instance; the next `Value` loads it. |
| `void Clear()` | NULL. |

`default(LazyRef<,>)` is the empty reference, so a freshly constructed entity needs no
initialization. `Set`, `SetId` and `Clear` mutate in place and **keep the loader**: replacing the whole
struct (`_customer = new(...)`) would drop it and leave a tracked entity with a reference that cannot
load. That is why the struct has no public constructor or whole-value factory.

The user declares a plain, non-`readonly` field and a hand-written property:

```csharp
private LazyRef<Customer, CustomerId> _customer;

public Customer Customer => _customer.Value!;                  // NOT NULL reference
public CustomerId CustomerId => _customer.Id;                  // no load
public void PlaceFor(Customer customer) => _customer.Set(customer, customer.Id);
```

- The domain keeps the guards, the setter logic and the shape of its API. Torpor writes only the field.
- The infrastructure writes `_id`, `_hasId` and `_loader` through `[UnsafeAccessor]` on the struct's
  private fields (the shape ADR-0001 spiked, `OptionBLoadsOnFirstAccessOnly`) and reads the FK with
  the public `HasValue`/`Id`. The domain exposes no public mutation API for the infrastructure.
  **Implementation finding:** `[UnsafeAccessor]` matches a field whose type is a type parameter of
  the struct (`_id`, `_loader`) only through the accessor's own type parameters; an accessor closed
  over `LazyRef<Customer, CustomerId>` reports the field as missing (found by the first run of
  `Verify()`). The generated code therefore declares the three accessors once per persistence class
  in a generic holder (`Accessors.LazyRefState<T, TId>`), as the spike did, and `Verify()` probes each
  field by name.
- **No `field` keyword and no `partial` property in this phase.** The `field` backing is typed as
  the property type, so it cannot be a `LazyRef`. The `partial`-property sugar (spec §2.3, ADR-0001
  option E) needs the domain generator to read property syntax; it is deferred and would change the
  mapping only by naming the generated field.
- The infrastructure generator finds the struct by metadata in the entity's assembly (a type
  `LazyRef`2` in a namespace named `LazyLoading`; none, or more than one, is **TORP0030**) and checks
  the private struct fields it will write against the expected layout (struct fields survive in
  reference assemblies, ADR-0003 finding 2). An unknown layout is also **TORP0030**, the build-time
  detection ADR-0001 promised for a domain built with another analyzer version.

## Decision 3: loading

- **The loader is `Func<TId, T?>`**, created once per session and reference (not per entity) and
  shared by every hydrated entity (ADR-0001). The session's loader is
  `id => (session.Get<TTarget, TId>(id)) ?? throw ObjectNotFound`: `Get` already checks the
  identity map first, then runs a get-by-id, and tracks the result. The loader is a closure over
  the session, so a hydrated entity keeps its session alive (ADR-0001, Consequences).
- **Attach points:** the loader is written when an entity is hydrated and when `Add` tracks it (a
  new entity may hold `SetId` references). An entity built with `Set(entity, id)` needs none. Entities
  with no references do no extra work: the persistence contract gains `AttachLoaders(entity,
  loaders)`, a **static virtual** member with an empty default (so hand-written implementers keep
  compiling), which generated code overrides for every entity: an empty body when it has no
  references, which the JIT inlines away. The `loaders` argument is a public `ReferenceLoaders`
  (`Torpor.Sessions`) that hands out the session's one delegate per reference by declaration index. The constraints held: no allocation per hydrated entity, one delegate per session and reference, and
  get-by-id keeps reading constant ordinals (ADR-0006, Decision 8). `EntityShape.References` exposes
  the entity's references (`EntityReference`: target type, column ordinal, nullable), which Decision 6
  uses.
- **Sync `Value`, async by pre-loading (risk 13).** `Value` loads synchronously, as NHibernate's
  proxy does. The asynchronous path adds **no new API**: `await session.GetAsync<Customer,
  CustomerId>(order.CustomerId)` loads (or finds) the target, tracks it and makes the next
  `order.Customer` an identity-map hit with no I/O (and no allocation, ADR-0004 Decision 6). The
  FK is readable without loading exactly for this. A throwing-on-unloaded mode and a
  `session.LoadAsync(owner, selector)` that fills the cache are left open (Open questions).
- **No `session.Load<T>(id)`.** NHibernate's `Load` returns an uninitialized proxy; Torpor has no
  proxies (sealed domain classes, Native AOT), and an id-only reference is `SetId` on the field.
- A lazy load is a session call: it flushes nothing, and while a statement is reading it throws like
  every other call that needs the connection (ADR-0006, Decision 11; `OpenReaderGuard`).

## Decision 4: null, missing rows, a disposed session, a deleted target

| Situation | Behaviour |
|---|---|
| NULL FK (nullable) | `HasValue == false`, `Value == null`, `Id` throws. Nothing is loaded. |
| NULL FK on a NOT NULL mapping | `InvalidOperationException` at hydration naming column and field (Decision 1). |
| FK points to a row that does not exist | `Value` throws **`ObjectNotFoundException`** (new, in `Torpor.Sessions`, NHibernate's name; message names the target type and key). It is not cached, so a later access asks again. |
| `Value` of an unloaded reference after the session is disposed | **`LazyInitializationException`** (new, NHibernate's name, derives from `InvalidOperationException`): "Could not load Customer '<id>' for Order: the session that read it is disposed. Load references before disposing the session." The loader checks the disposed flag itself, so the message is ours, not `ObjectDisposedException`'s generic one. A **loaded** reference keeps working after disposal. |
| A session that must be discarded | The loader lets the session's own `InvalidOperationException` through. |
| Target deleted, reference **loaded** | Stays loaded (the instance is held), like any held entity. If the flush then deletes the parent while the child still points at it, the database rejects it (no cascade; Phase 3). |
| Target deleted (marked `Removed` or gone), reference **unloaded** | `Value` throws `ObjectNotFoundException`: `Get` returns `null` for a removed entity (ADR-0007), and after the flush the row is gone. |

**Not-found is an exception only.** NHibernate's `not-found="ignore"` turns a dangling FK into a
`null` and hides the corruption; it ships later if a legacy schema needs it.

## Decision 5: writing

- **The snapshot stores the FK key, not the entity**: a nullable key in the snapshot struct
  (`CustomerId?`; for a reference-type id an annotated one), captured from `HasValue`/`Id`. Dirty
  checking is the existing mechanism: `Changes` compares it with `EqualityComparer<TId?>.Default`
  and sets the FK's ordinal. Assigning a reference, an instance (`Set`) or a key (`SetId`), changes
  the key and so marks the column dirty; loading the target does not (the key is unchanged), and
  neither does touching the target's own state.
- The FK is updated like any column: one changed column, one `UPDATE`.
- **A new, unflushed parent:** `Add(customer)` and `Add(order)` in any order; the flush orders them
  (Decision 6). A parent that is neither tracked nor in the database is not detected by Torpor: with
  a database foreign key the insert fails loudly (PostgreSQL 23503); without one the dangling key is
  stored, which is the schema's choice. A flush-time check is an open question.
- Assigning a reference of an entity that holds an altered key is as undefined as an altered
  identifier is elsewhere (ADR-0007).

## Decision 6: flush ordering

- **Ranks come from the mapping graph.** When the factory builds its compiled catalog (which today
  creates every tracker with `flushRank: 0`, `EntityModel.cs:88`), it reads each entity's references
  from `EntityShape` and gives each type `rank = 0` when it references nothing, otherwise
  `1 + max(rank of its targets)`. The model passes the rank to its tracker. `FlushOrder` already
  inserts and updates in ascending rank and deletes in descending rank (ADR-0007, Decision 4), so
  parents are inserted before children and deleted after them, with no change to the walk. Updates
  run after every insert, so a child re-pointed to a new parent is safe.
- **Self-references and cycles are rejected in this phase**, because a rank orders types and these
  need per-entity ordering or a post-insert FK `UPDATE` (ADR-0007). A self-reference
  (`Category.Parent`) or a cycle of references is reported at build time on the `ManyToOne` calls of
  the cycle (**TORP0031**), since every edge lives in one compilation (Decision 1), and the catalog
  keeps the same check at factory build as a guard (`InvalidOperationException` naming the types).
  Nothing is written wrongly or silently: the mapping does not build.
  - **Workaround:** map the key as a plain `Field<CategoryId?>("_parentId")`, which today orders
    nothing, so a parent and its child need a flush between them (ADR-0007's documented limit).
  - **Deferred, with a recommendation:** per-entity ordering of one type's pending inserts and
    deletes by FK for self-references (a topological sort inside the tracker, an exception for a
    cycle of instances), as the next step once a tree is needed. A cycle between types needs the
    post-insert `UPDATE`, which has no case yet.
- Rank is per type, not per entity, so ties keep the creation-order rules of ADR-0007.

## Decision 7: diagnostics

Existing ids end at TORP0026 (`src/Torpor.Generators/AnalyzerReleases.Unshipped.md`). Spec §8 item 8
reserves TORP0027 "today" for the typed-accessor safety net, so this ADR starts at TORP0028. All are
errors, category `Torpor.Mapping` unless noted.

| Id | Reported by | Rule |
|---|---|---|
| TORP0028 | infrastructure generator | The `ManyToOne` target is not mapped in this compilation |
| TORP0029 | infrastructure generator | `TId` differs from the target's `Id<T>` type |
| TORP0030 | infrastructure generator | The domain assembly has no generated `LazyRef` (reference `Torpor.Domain`), has several, or its layout is not the one this generator writes |
| TORP0031 | infrastructure generator | A self-reference or a cycle of `ManyToOne` edges (Decision 6) |
| TORP0032 | `Torpor.Domain` analyzer (category `Torpor.Domain`) | A `LazyRef<,>` field is `readonly`: its `Value` would run on a defensive copy and reload on every access, a silent N+1 (ADR-0001). It lives in the domain-side analyzer because only it sees private fields |

TORP0020 (oblivious nullability) and TORP0017 (accessibility) are extended, not duplicated.

## Decision 8: eager fetch is out of this phase

No `JOIN` fetch (spec §5.5). Every reference loads lazily, one `Get` per distinct target per
session thanks to the identity map. N+1 is real and visible; the answer is a fetch setting (a join
feeding `LazyRef` through its own `Set`) and batching, in a later phase, recorded in
`docs/benchmarks/` if it matters. The struct already accepts an eagerly set value, so nothing here
blocks it.

## Decision 9: tests the implementation must have

Fake database (ADO.NET fakes), then PostgreSQL integration and the Native AOT suite
(`scripts/test-npgsql-aot.sh`, exit 0, 0 IL warnings; the struct crosses assemblies, spec risk 1).

- Generated `LazyRef`: emitted into `<RootNamespace>.LazyLoading`; `default` is empty; `Id` readable
  unloaded; `Set` keeps the loader; a `readonly` field is TORP0032.
- Generator: one test per diagnostic TORP0028 to TORP0032; the emitted code compiles; hydration of
  NULL on nullable and NOT NULL; incremental caching.
- Loading: identity-map hit (no SQL) and miss (one `SELECT`); one load per distinct target; FK read
  without any query; a missing row throws `ObjectNotFoundException` and is not cached; a disposed
  session throws `LazyInitializationException` for an unloaded reference and not for a loaded one; a
  deleted target (marked, and after the flush).
- Writing: `Set` and `SetId` update only the FK column; a changed target does not dirty the child; a
  NOT NULL empty reference throws before SQL; `Add` of a new child attaches the loader to an id-only
  reference.
- Ordering: a new parent and a new child flushed parent first (one flush, either `Add` order); a
  three-level chain; deletes reverse; a child re-pointed to a new parent; a cycle and a
  self-reference fail at factory build.
- PostgreSQL: the same scenarios with real `FOREIGN KEY` constraints, where wrong order fails.
- Sample: `Customer` plus `Order.Customer` (the sample gains `Torpor.Domain`). **Implemented as a
  nullable reference** (`ManyToOne<Customer?, CustomerId>`): a NOT NULL one would break every
  `new Order(...)` of the benchmark baselines and the shared fixtures; the NOT NULL paths are tested
  on `tests/Torpor.Testing.Publishing` (Publisher, Imprint, Book).
- Benchmark: get-by-id and load-modify-flush of an entity with no references, `--compare main`, no
  regression (hydration changed).
- **Mutation check:** change the rank rule so children flush before parents (for example, force every
  `flushRank` to 0 with the creation order child-first, or reverse the sign). The FK-ordering test
  must fail. Per `tasks/lessons.md`: assert the mutated source text changed **and** that the mutated
  build has 0 errors before running tests, and rebuild after restoring.

## Deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Lazy reference | Proxy subclass | `LazyRef<T, TId>` struct field | No proxies under Native AOT (ADR-0001) |
| `session.Load<T>(id)` | Uninitialized proxy | None; `SetId` on the field | Same |
| Default FK column | Property name | Member snake_case plus `_id` | Schema quality; consistent with ADR-0002's naming |
| Missing row | `ObjectNotFoundException`; `not-found="ignore"` available | Exception only | Dangling keys should not become `null` silently |
| Use after dispose | `LazyInitializationException` | Same name; a loaded reference keeps working | Parity |
| Many-to-one default fetch | Lazy proxy; `fetch="join"` available | Lazy only in this phase | Decision 8 |
| Transient parent check at flush | `TransientObjectException` | None; the database's FK constraint decides | 80/20; open question |
| Self-reference, cycles | Ordered by NHibernate's action queue and extra updates | Rejected (build and factory) | Decision 6 |
| FK conversion | Per property | The target's `Id` mapping, not overridable | One source of truth |

## Consequences

- **Breaking:** `IEntityPersistence`, `EntityShape` and the generated `TorporMappings.AddTo`
  contract change (references, rank). The sample domain references `Torpor.Domain`.
- Every domain with a reference now references `Torpor.Domain` (analyzer only, no runtime DLL);
  the spec's "domain never references Torpor at runtime" still holds.
- A hydrated entity keeps its session alive through the loader; code that reads references after the
  session ends must load them first.
- Sync `Value` can block a thread on a server (risk 13 remains open for `LazyValue<T>` and for a
  `throw-on-unloaded` option).
- Cascade (Phase 3) will need the same graph; the reference edges on `EntityShape` are the shared
  base.

## Open questions

1. **Self-reference.** Rejected for now. Recommendation: implement per-entity ordering inside the
   tracker (insert parents first, delete children first, throw on a cycle of instances) right after
   this phase, before the first tree-shaped model. Cheaper than the post-insert `UPDATE`, which only
   cycles between types need.
2. **Unloaded access: load or throw.** Recommendation: load (NHibernate parity, one behaviour);
   add an opt-in throwing mode only if the owner's worker/AOT app shows a real N+1 problem.
3. **`session.LoadAsync(owner, selector)`** that fills the field cache. Recommendation: not now;
   `GetAsync(order.CustomerId)` achieves the same result with the identity map.
4. **Transient-parent check at flush** (an `Add`ed child pointing at an unknown loaded instance).
   Recommendation: add it when the diagnostics around `Delete`/cascade are done; a per-changed-FK
   identity-map lookup is cheap, but it must not touch the unchanged-flush path.
5. **Cross-assembly targets** (a mapping in assembly B referencing an entity mapped in A).
   Recommendation: defer until a real multi-assembly model exists.
6. **Default FK column `<member>_id`** vs NHibernate's bare property name. Recommendation: keep
   `_id`; trivial to flip now, a schema break later.
7. **Non-null ergonomics**: `_customer.Value!` in the domain. Recommendation: keep; a
   `Required`-style accessor can be added to the generated struct without breaking anything.
8. **`Torpor.Domain`'s `DiagnosticSuppressor`** for CS0649/IDE0044 is not part of this phase
   (the sample keeps `NoWarn`). Recommendation: ship it with `LazyValue<T>`.
9. **Spec inconsistencies to fix when this is accepted:** §2.3/§6 should say `Torpor.Domain` is created
   in this phase; spec line ~471 reserves TORP0027 "today", which this ADR avoids.
