# ADR-0011: Typed queries through generated criteria

- **Status:** Accepted for implementation after architecture review (2026-12-07).
- **Scope:** Phase 5 of `plans/developer-journey-8020.md`.
- **Amended by [ADR-0041](0041-projections-in-criteria.md) (2026-12-23):** criteria project DTOs and columns, and have `DISTINCT`, which the exclusions here left out.
- **Amended by [ADR-0020](0020-pessimistic-locking.md), Decision 5 (2026-12-08):** Decision 2:
  `ICriteria<T>` gains `SetLockMode(LockMode)`; a criteria with a lock is its own implementation,
  which needs the user's transaction and compares the version of rows already tracked.
- **Amended by** [ADR-0026](0026-composite-keys.md) (2026-12-11): a composite identifier adds a generated `IdEq(TKey)` to the columns class, and its leaves keep ordinary descriptors (Decision 6 there).
- **Amended by** [ADR-0038](0038-compiled-linq-queries.md) (2026-12-22), Decision 2: `Criterion<TEntity>` gains the operators `&`, `|` and `!`, and `true` and `false` so that `&&` and `||` work, which Decision 2 here excluded.
- **Amended by** [ADR-0023](0023-session-context-and-repositories.md) (2026-12-23), Decision 9: criteria gain functions over columns, in `Functions`, and conditions over text, in `Restrictions`.
- **Builds on:** ADR-0002/0003 (mapping generation), ADR-0004 (typed binding), ADR-0006
  (syntax, QueryRun, tracked/staged results), ADR-0007/0008/0009 (deletion and associations),
  ADR-0010 (optimistic concurrency).
- **Amends:** ADR-0004's internal-only generated surface with public column metadata;
  ADR-0006 Decision 1 with required dialect overloads and statement-owned ordering/paging;
  ADR-0007 Decision 2 and assumptions: its claim that queries flush in modes other than Manual
  is false for Commit. Only Auto auto-flushes; Commit uses ExecuteOnly, just like Manual.

## Context

A PostgreSQL worker needs typed, paged selections without runtime expression trees or SQL strings.
Mapping declarations, converters and physical column order are authoritative. Private class fields
in referenced assemblies remain invisible to the mapping generator; startup Verify remains required.
Criteria composition belongs in the persistence adapter (a repository), not the application layer.
The domain remains independent of Torpor runtime types.

## Decision 1: generated column descriptors, no second registration

Emit `<Stem>Columns` beside `<Stem>Persistence` in the mapping namespace/assembly, in a separate
`<qualified mapping>.Columns.g.cs` file. Names follow GeneratedMemberNames: `_status` becomes Status,
component leaves flatten (TotalAmount/TotalCurrency), and references expose CustomerId using the
target identifier converter. Collections and whole components have no descriptor. Column overrides
affect SQL names, not member names. No domain accessor, module initializer or runtime discovery.

Version members also get a non-nullable `Column<TEntity, int|long>` descriptor at their physical
ordinal, using the mapped member name (`Version` or, for example, `Revision`), not the overridden SQL
column name. Versions are queryable/orderable scalar columns, like NHibernate's mapped version
property; a descriptor grants no entity mutation API. The descriptor shares the exact cached shape
with its version ordinal intact. Criteria SELECT includes the version for hydration; predicates and
Count bind the requested counter without advancing it. ADR-0010 still exclusively owns dirty-check
exclusion, checked UPDATE/DELETE, and advancement after accepted writes. No separate criteria shape
or version registration is introduced.

The container is public static only when the entity and all exposed domain types (including containing
types) are public; otherwise internal static. Internal converter types do not reduce visibility.
Generated persistence, snapshots and TorporMappings remain internal.

Each immutable `Column<TEntity,TValue>` holds the persistence's **cached static readonly EntityShape
reference**, its physical ordinal and a cached static typed binding delegate. It holds no
session, command or entity. An internal persistence property exposes that same cached reference to
generated descriptors. There is **no AddCriteria registration, CriteriaMapping or validating factory
for hand-written metadata**. Constructors are private protected (Column) or private (sealed TextColumn);
external construction and subclassing are not extension points. Generated code calls public
`[EditorBrowsable(EditorBrowsableState.Never)] Generated(shape, ordinal, memberName, bind, read)` factories
(the member name and the reader are [ADR-0041](0041-projections-in-criteria.md), slice 1), matching the
generated-only contract pattern of ADR-0006. There is no positional nullability flag or unused public
Nullable property. Query<T>() resolves the compiled entity; composition/execution validates
ReferenceEquals(descriptor.Shape, compiled.Shape). Equal names do not make another mapping compatible.
Manual persistence registrations need no second registration; Query<T>() rejects unmapped entities.

Value operators accept **non-nullable TValue**, including on nullable scalar/FK descriptors. Strip
Nullable<T>/reference annotations from the operator's domain type. IsNull/IsNotNull always exist,
even on non-nullable columns; nullability remains mapping metadata, not descriptor state. Eq(null) must not compile in a
warnings-as-errors consumer. Defensive runtime guards still reject oblivious callers and null IN
elements. Converters never receive null; ParameterSink never receives Nullable<T>.

Emit `TextColumn<TEntity,TValue> : Column<TEntity,TValue>` exactly when the provider type is string.
Only TextColumn exposes Like(string). There is no runtime "not text" error path. Like binds a raw
provider pattern rather than converting a domain value object, whose validation may reject wildcards.

## Decision 2: public API and NHibernate vocabulary

All public criteria types live in `Torpor.Sessions.Queries.Criteria`, separate from native ISQLQuery.
Add Query<TEntity>() to ISession. Public criteria and order bases have no external subclassing seam.

```csharp
public interface ICriteria<TEntity> where TEntity : class
{
    ICriteria<TEntity> Where(Criterion<TEntity> criterion);
    ICriteria<TEntity> OrderBy<TValue>(Column<TEntity, TValue> column) where TValue : notnull;
    ICriteria<TEntity> OrderBy(Order<TEntity> order);
    ICriteria<TEntity> Skip(int count);
    ICriteria<TEntity> Take(int count);
    IList<TEntity> List();
    ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default);
    TEntity? UniqueResult();
    ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default);
    long Count();
    ValueTask<long> CountAsync(CancellationToken cancellationToken = default);
}
```

Columns expose Eq/Ne/Lt/Le/Gt/Ge(TValue), In(params ReadOnlySpan<TValue>), IsNull/IsNotNull, and
Asc()/Desc() returning Order<TEntity>. OrderBy(order) appends; OrderBy(column) is ascending shorthand.
No positional Desc() on criteria. Restrictions.And/Or take params ReadOnlySpan<Criterion<TEntity>>
(at least two non-null terms); Not takes one. Repeated Where appends with AND. Preserve grouping.
No lambda, operator overload or string member-path API.

Skip/Take reject negatives and replace their own slot. Skip(0) omits offset; Take(0) executes normally,
including auto-flush. Paging without ordering is permitted but **nondeterministic**; it does not promise
stable or disjoint pages. Ordering is optional, with unspecified page order unless callers supply a unique
tie-breaker. PostgreSQL collation and default null placement apply. UniqueResult returns null for no
rows, permits multiple rows of the same instance, and throws NonUniqueResultException for distinct
instances; it never silently adds LIMIT 1. Count returns long and ignores order/Skip/Take, including
Take(0). It counts database rows, not identity-map instances, and hydrates nothing.

## Decision 3: immutable definition separated from session binding

Internally split the **session-free immutable definition** (predicates, order, paging, cacheable
rendering) from the session binding. Public API remains session.Query<T>(). Every modifier returns
a new definition/binding; unchanged branches are shared. Terminal calls are reusable and each creates,
binds and disposes its own command. Composition creates no command, connection or flush.

Copy arrays at construction boundaries, including IN values. Mutable provider arrays are defensively
copied; arbitrary mutable class value objects must themselves be immutable. Leaves are closed generic
types storing TValue and calling the column-local typed delegate, not object/object[] parameter bags.
This honours converters on provider types and ambiguous native-SQL conversion registries.

Empty IN renders FALSE with no parameters; nonempty IN binds one parameter per element, no provider
array feature required. Values never enter SQL text. Provider/database comparison semantics apply,
including SQL three-valued null logic. LIKE is case-sensitive PostgreSQL LIKE with default escaping;
ILIKE, match modes and custom ESCAPE are deferred.

Render through the core SqlRenderer, factory dialect and driver placeholder style. Cache at most select
and count rendering per immutable definition/render context, including parameter layout. List and
UniqueResult share select text. Traverse predicates left-to-right depth-first, then LIMIT and OFFSET.
Count binds no page values. Identical page structures yield identical text with different values.
`SelectShape` and `CountShape` own statement construction, their trailing parameter order and their
cache entry. `CriteriaRenderContext` (dialect identity and placeholder style) is the one cache key;
no threaded count boolean chooses command semantics. `MemberMap.CriteriaNameOf` and the model's
physical ordinals are shared by conflict detection, descriptors and persistence emission. The reader
computes emitted-value visibility from `Conversion?.Domain ?? ReadType` and text-provider capability
from Roslyn `SpecialType.System_String`, never display-string comparisons in the emitter.
No global unbounded query-tree cache or per-row reflection/boxing/expression compilation.

Phase 6 injects a **mandatory predicate at render time**, not a removable user Where. Rendering and
parameter layout must accommodate that predicate before paging. Cache identity includes the filter
render context; tenant values are bound per execution, never captured in shared cached bindings.
No fixed tenant parameter index is reserved.

Check session usability at Query and each terminal. Read current FlushMode/transaction at execution.
Async usage errors throw synchronously; pre-cancelled tokens return cancelled ValueTasks before command
creation/binding/flush, leaving the query reusable. Failures permit reuse only while the session is usable.

## Decision 4: existing execution and ordered materialization

Select every mapped physical column in shape order. Materialize with **OrderedColumns through an
EntityRows variant generic over IColumnMap**, not the text-keyed global EntityColumnMapCache (64 entries).
Use EntityQueryRun, EntityList/UniqueEntity and QueryRun with StatementKind.Query. Count uses QueryRun
and a scalar long materializer without EntityRows/staging. Reuse QueryCommand and FlushPolicy.
Both native and ordered row-source structs implement `IEntityRows<TEntity>` and feed the same generic
`EntityList<TEntity, TRows>` and `UniqueEntity<TEntity, TRows>`; no duplicated cardinality algorithms.
NonUniqueResultException retains the entity name. CountRows lives with shared query materializers and
uses invariant `Convert.ToInt64(reader.GetValue(0))`, accommodating SQL Server's Int32 COUNT as well
as PostgreSQL's Int64. Command preparation enters the guard before command creation; every owned
command is disposed if binding/rendering fails and the guard always exits.

| Mode | Before every terminal (including Count and Take(0)) | Explicit commit |
|---|---|---|
| Auto | Flush all; pending writes/read share an implicit transaction outside a user transaction | Flush |
| Commit | ExecuteOnly, no auto-flush | Flush |
| Manual | ExecuteOnly, no auto-flush | No flush |

Include membership-only cascades by the existing cascade pass, never the latent HasPendingWrites stream
shortcut. Outside explicit transactions, stage new entities and publish only after reader closure,
implicit commit and accepted writes. Discard staging on failure. Inside explicit transactions, track
as rows arrive without an invented undo. Identity-map hits preserve changes/snapshots/associations;
duplicate rows keep list entries but share instances. Commit/Manual may return removed/stale instances
whose stored row matches; Get still returns null for removed entries. Do not client-filter rows after
paging or merge unflushed new entities into results.

Hydrated associations remain lazy. FK predicates load no target. Later lazy references use Get; bags
retain their existing no-auto-flush tracked FK query and skip removed children. Root ordering does not
order bags. OpenReaderGuard spans binding and execution. Reentrant queries/lazy misses are rejected
before another command executes. Disposal, cancellation, implicit rollback/restored writes, discard
on unknown outcome, and explicit rollback-only driver failures remain QueryRun/QueryCommand rules.
NonUniqueResult/materialization errors are not newly classified as driver errors.

## Decision 5: public AST, statement-owned order/paging

Retain ColumnReference, ParameterReference, Equality, Conjunction and existing statements. Add sealed
public expression nodes: Inequality, LessThan, LessThanOrEqual, GreaterThan, GreaterThanOrEqual,
InPredicate, IsNull, IsNotNull, Like, Disjunction, Negation, FalsePredicate. Add closed SqlOrder with
AscendingOrder/DescendingOrder, and CountStatement (SELECT COUNT(*) FROM table, optional WHERE).
Every node has a private constructor, validating static factory, Accept and a **required** dialect Write
overload, with no default implementation. SqlOrder has an internal constructor like the existing bases.

SelectStatement gains OrderBy (a copied list of SqlOrder) and optional Limit/Offset ParameterReferences.
Preserve its three-argument factory and unchanged SQL with no new clauses. OFFSET alone is valid.
**No standalone Limit/Offset/OrderBy nodes and no SqlClause base.** Write(SelectStatement) decides
layout so another dialect can render TOP/FETCH. PostgreSQL writes SELECT/FROM/WHERE/ORDER BY/LIMIT/OFFSET.
Identifiers and placeholders use writer methods; recursive children use Accept, preserving decorators.

Binary factories reject null operands; IN requires nonempty values; logical groups require two terms;
copied lists reject null elements. Criteria validates negative page values and descriptor ownership.
Parenthesize OR under AND and non-atomic comparison operands; NOT preserves its operand grouping.
Extra parentheses are acceptable, semantic regrouping is not. Count has no order/page parameters.
Update PublicSyntaxContractTests and every test dialect for the required overloads. Dialect and ISession
breaks require feat(...)! commits; no compatibility shims before release.

**Breaking dialect contract:** existing `ISqlDialect` implementations must add these 15 required
`Write(node, SqlTextWriter)` overloads, with no defaults: `Inequality`, `LessThan`, `LessThanOrEqual`,
`GreaterThan`, `GreaterThanOrEqual`, `InPredicate`, `IsNull`, `IsNotNull`, `Like`, `Disjunction`,
`Negation`, `FalsePredicate`, `AscendingOrder`, `DescendingOrder`, and `CountStatement`.
The extended SelectStatement remains statement-owned paging; it adds no sixteenth overload.

## Decision 6: diagnostics and safety

Phase 4 owns TORP0038/0039. Phase 5 starts at **TORP0040**: Torpor.Mapping/Error for normalized,
flattened, FK-suffixed or container/reserved column-member name collisions (name both sources).
Extend TORP0012 to Columns type collisions. Reuse existing name/nullability/accessibility/converter/
association diagnostics. Internal visibility is not an error. Do not pretend private-field types are
visible. Wrong entities/non-text LIKE/null values are consumer compile failures; wrong shape and invalid
paging are pre-I/O runtime errors. No Torpor.Domain change. Native AOT: no reflection or suppression,
zero IL warnings. Large IN lists retain database parameter limits; no silent semantic chunking.

## Decision 7: required tests and sample

Write each test first; run it and retain actual failing name/message before implementation. Fake
ADO.NET tests per operator; real PostgreSQL scenarios shared by JIT/AOT for data semantics. Repeat
terminal cases sync/async and cover cancellation. Required coverage:

- Metadata: public/internal visibility, private mapping types, flattened leaves, nullable FK with
  target converter, no collection/whole-component descriptors, incremental cache, cross-assembly
  warnings-as-errors consumer, TORP0040/TORP0012, wrong entity/null/non-text LIKE compile failures,
  another mapping rejected before I/O and unmapped Query rejected.
- Predicates: Eq/Ne/Lt/Le/Gt/Ge, IN parameters/empty IN/snapshot, IsNull/IsNotNull, raw LIKE pattern,
  AND/OR/NOT and mixed precedence. Column-local converters when native registry is ambiguous,
  provider-type converters, nullable value objects, component/FK converter and no target load.
- Ordering/paging: append independent Asc/Desc orders, replace slots, reject negatives, stable text
  and typed parameters, offset without limit, Take(0) flush, deterministic disjoint pages/null ordering.
- Reuse/results: immutable branching, fresh commands/lists, provider-array copy, current flush mode/
  transaction, disposed/discarded recheck, UniqueResult zero/same/different instances, long Count
  ignoring paging/order without hydration, unchanged later List, ordered-map cache bypass.
- Tracking/flush/failure: tracked changes preserved, duplicate staged rows, removed rows under
  Commit/Manual, Auto deletion, unflushed Manual additions excluded, lazy associations, membership-only
  cascade before query/count, staged rows discarded on late read/close/implicit failure, restored writes,
  explicit driver rollback-only, explicit materialization preserving tracked rows, NonUniqueResult
  classification, reentrant guard, command disposal exactly once and pre-cancelled reusable queries.
- Syntax: validation/golden SQL per new node, old select unchanged, both placeholder styles, escaped
  identifiers, mixed precedence, statement clause order, count parameters, decorator child dispatch,
  exhaustive PublicSyntaxContractTests and external dialect compile contract.

Mutation: seed A (Draft, number N), B (Placed, N), C (Draft, other number). Tests
RepeatedWhereKeepsEveryTerm/Async query Status.Eq(Draft) AND Number.Eq(N) and assert only A's id.
Drop the second Where term: C appears and tests fail. Assert mutation changed source, mutated build
succeeded before testing, then restore only the mutation and rebuild/retest. Never count compiler errors
or stale binaries as a killed mutation.

Add a self-checking paged Draft-order scenario through the domain port `IDraftOrders`, implemented by
the persistence adapter `DraftOrders` (since ADR-0023 slice 1, by `OrderingSession.OrderRepository`,
which replaced it) and called by the Ordering walkthrough. Application code consumes
the port, not criteria; the walkthrough's composition chooses the adapter. Adapter example:

```csharp
var drafts = session.Query<Order>().Where(OrderColumns.Status.Eq(OrderStatus.Draft));
var page = await drafts.OrderBy(OrderColumns.Number).OrderBy(OrderColumns.Id.Desc())
    .Skip(0).Take(2).ListAsync(cancellationToken);
var total = await drafts.CountAsync(cancellationToken);
```

Assert ids/status/order, disjoint pages, paging-independent total, same Get instance and lazy associations;
exercise descending and clean up via Delete/flush. The AOT script must execute it, not merely publish.
Final verification: format exit 0, Release no-incremental build 0 warnings/errors, exact solution test
totals, pack exit 0, Npgsql AOT exit 0/zero IL warnings. No benchmark script under this authorization.

## Deviations from NHibernate

Reference vocabulary: NHibernate manual chapters 16–17; no new executable parity claim here.

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Entry | CreateCriteria/QueryOver; Query is LINQ | Query<T>()/ICriteria<T> | Owner's entry, compiled LINQ later |
| Members | Strings/parsed lambdas | Generated domain-typed descriptors | Private fields/AOT |
| Inequality | Not(Eq(...)) | Ne | Owner spelling |
| Append | Add or Where/And | Repeated Where AND | Familiar explicit composition |
| Ordering | Order.Asc/Desc or lambda builder | column.Asc/Desc; OrderBy(column) shorthand | No positional state |
| Reuse | Mutable/detached criteria | Immutable definition, session binding | Safe branching/lifetime |
| Count | RowCount()/RowCountInt64() projections/query operations | Count()/CountAsync(), long, ignores paging | Owner's name, PostgreSQL bigint, no projections |
| Null/empty IN | Version/provider-sensitive | Null operator arguments disallowed; empty IN FALSE | Explicit SQL null semantics |
| LIKE | Mapped values/match modes | Raw pattern only on TextColumn | Wildcards need not be domain values |
| Flush | Query-space optimization | Auto flushes all; Commit/Manual do not | Existing freshness/atomicity |
| Removed instances | Persistence-context resolution | Stored matching rows resolve existing instance | Never underfill pages/client-filter |
| Associations | Joins/fetch options | FK predicates, lazy only | 80/20 |
| Dialect extension | Dialect machinery | Public closed AST, mandatory overloads | Compile-time completeness |

## Exclusions and consequences

No lambdas/LINQ, joins/aliases/subqueries, eager fetch, DTO projections, general aggregates, DISTINCT,
keyset paging, streams, public detached criteria, query-space/per-query flush policy, bag order/filter,
explicit NULL placement/collation, ILIKE/match modes, column comparisons or whole-component criteria.
Phase 8 resolves lambda-to-column through MappingReader's mapped-field model; descriptors are named
by the mapped field, not its overridden physical SQL column name. It must reuse that authority rather
than introducing an independent naming/resolution path.
Public column names are a source contract; renaming mapping members/stems breaks consumers. Immutable
criteria do not make sessions thread-safe. Count/page are separate statements and default PostgreSQL
isolation does not promise a shared snapshot. Composition/rendering allocate; no performance superiority
claim. The requested same-run Dapper/EF Core/NHibernate JIT/AOT benchmark remains pending because the
ground rules prohibit its script. Future structural caches require measurement, never unbounded retention.
