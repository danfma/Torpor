# ADR-0011: Typed queries through generated criteria

- **Status:** Proposed
- **Date:** 2026-12-07
- **Scope:** Phase 5 of `plans/developer-journey-8020.md`, step A (ADR only).
- **Builds on** [ADR-0002](0002-mapping-dsl.md) (mapping names and components),
  [ADR-0003](0003-generator-placement.md) (mapping-assembly generation and invisible private
  fields), [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (typed binding and failure
  rules), [ADR-0006](0006-query-runtime-contract.md) (public SQL syntax, tracked/staged queries,
  flush policy and statement guard), [ADR-0007](0007-session-delete.md) (removed entities),
  [ADR-0008](0008-many-to-one.md) (foreign keys and lazy references) and
  [ADR-0009](0009-one-to-many.md) (lazy inverse bags and flush-time cascades).
- **Proposes amendments:** ADR-0004's internal-only generated surface gains deliberately public
  column metadata for public domain types; ADR-0006 Decision 1 gains predicate, ordering, paging
  and count nodes. Its native-SQL single-use lifecycle is unchanged.
- **Evidence:** inspected this worktree at `4be3533`: `EntityMap`, `GeneratedMemberNames`,
  `PersistenceEmitter`, both `AnalyzerReleases.Unshipped.md`, `SelectStatement`,
  `PostgreSqlDialect`, `EntityRows`, `EntityList`, `UniqueEntity`, `EntityQueryRun`, `QueryRun`,
  `FlushPolicy`, and `samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs` and
  `Ordering.App/OrderWalkthrough.cs`. NHibernate vocabulary is checked against its reference
  manual, [Criteria](https://nhibernate.info/doc/nhibernate-reference/querycriteria.html) and
  [QueryOver](https://nhibernate.info/doc/nhibernate-reference/queryqueryover.html), chapters
  16–17, consulted 2026-12-07. No new NHibernate behaviour probes or implementation tests were run
  for this ADR; proposed behaviour below is not a claim of measured parity or performance.

## Context

The session can get an entity by key and materialize tracked entities from native SQL. A real
worker now needs to list orders by status, order them and read a page without SQL strings or
runtime expression trees. The owner chose generated criteria before compiled LINQ (Phase 8).

The foundation already exists, but it imposes constraints:

- The mapping's declared generic types, column ordinals and converters are authoritative. The
  infrastructure generator cannot infer the declared type of a private class field from a
  referenced domain assembly; `Verify()` remains the startup safety net.
- Native SQL resolves conversions by domain type. Two column mappings may legitimately convert
  that same type differently, making the registry ambiguous. Criteria knows the column and must
  use its particular converter, including converters on provider types that the registry skips.
- `EntityList` keeps one list entry per database row, while the identity map and staging set
  deduplicate **instances**. A query is not a refresh and does not evaluate predicates on tracked
  objects. In `Commit`/`Manual`, the database may select a row whose tracked instance has changed.
- `QueryRun` already owns flush-with-statement transactions and completion; a second execution
  pipeline would duplicate the hardest correctness rules. Lazy bag loads intentionally do not
  auto-flush, unlike criteria result calls.
- Public syntax uses one sealed node and one required dialect overload per operator. Adding
  nodes breaks third-party dialects at compilation, intentionally (ADR-0006 Decision 1).

## Decision 1: generated, domain-typed column metadata in the mapping assembly

Emit a sibling `<Stem>Columns` type in the **mapping's namespace and assembly**, where `Stem` is
the existing mapping name minus `Mapping`: `OrderMapping` emits
`Ordering.Persistence.Orders.OrderColumns`. Use the same incremental mapping model and column
order as persistence emission. Emit a separate `<qualified mapping>.Columns.g.cs` source file;
no domain generator, module initializer, runtime discovery or application-side interceptor.

- The container is `public static` when the entity and every type exposed by its columns are
  publicly accessible (including containing types); otherwise it is `internal static`. A public
  entity with an internal scalar/component-leaf type gets internal metadata, not a generated
  inconsistent-accessibility compiler error. Internal converters do **not** make it internal:
  their types never occur in public signatures. `OrderPersistence`, snapshots and `TorporMappings`
  stay internal. This narrowly amends ADR-0004's internal-only generated API, because application
  code in another assembly must name columns.
- Each mapped single-column member has a get-only static property backed by a private static
  readonly descriptor, `Column<TEntity, TValue>` in `Torpor.Sessions.Queries`. A descriptor holds
  the mapping identity, shape ordinal, SQL column name, declared nullability, provider capabilities
  and typed binding operation. It holds no entity, session, connection or command.
- Names use `GeneratedMemberNames.Of`: `_status` becomes `Status`, `_placedAt` becomes `PlacedAt`,
  an auto-property uses its property name, and a `DeclaredOn` inherited member keeps its mapped
  name. `.Column(...)` changes the SQL name only. No attempt is made to discover a public property
  corresponding to a private field, and querying exposes no field accessors.
- A converted scalar keeps its **domain** type: `OrderColumns.Status` is
  `Column<Order, OrderStatus>`, not `Column<Order, string>`. Identifiers are columns too:
  `OrderColumns.Id` is `Column<Order, OrderId>`. Nullable scalar metadata keeps the mapping's `T?`.
- Components expose **leaf columns**, flattened with the existing component-accessor convention:
  `OrderColumns.TotalAmount` (`decimal`) and `OrderColumns.TotalCurrency` (`CurrencyCode`). There
  is no `OrderColumns.Total` criterion accepting `Money`: it would require multi-column equality
  and ordering semantics. Leaf types and converters come from the component mapping, not its
  property's inferred raw provider type. Collections emit no column.
- A many-to-one emits `<Member>Id`, e.g. `OrderColumns.CustomerId`, typed by the target identifier,
  **not** `Customer` or `LazyRef<Customer, CustomerId>`. A nullable association with a struct key
  exposes `CustomerId?`; a reference key uses its nullable annotation. It uses the target's id
  converter, exactly as FK writes do. Filtering/ordering the FK never loads a target or joins.
- Collision checks include normalized scalar names, flattened component leaves, `<Member>Id`,
  the enclosing generated type and reserved C# names. Report diagnostics rather than silently
  suffixing names: generated names are a public source contract (Decision 7).

**Registration and ownership.** Add an explicit public `MappingCatalog.AddCriteria<TEntity>(...)`
registration of an immutable `CriteriaMapping<TEntity>` containing the descriptors, emitted by
`TorporMappings.AddTo` beside its existing persistence registration. The runtime offers validating
factories for hand-written metadata too. The compiled catalog checks the registration against
the entity shape: column names and ordinals, complete coverage of physical columns, no duplicates,
and one metadata registration per entity. A descriptor must belong to the exact metadata registered
in that factory; same entity/column names from another mapping assembly are not interchangeable.
`Query<T>()` rejects absent criteria metadata or an unmapped entity with `InvalidOperationException`
naming it; manual catalogs can opt in explicitly. No new `IEntityPersistence` member is needed.

**Reason:** the mapping already contains all necessary facts, private access remains AOT-safe,
and typed ownership prevents accidentally mixing `CustomerColumns` into an order criterion.
Factory validation remains necessary for alternative mappings of the same entity in two factories.

## Decision 2: NHibernate criteria vocabulary, without pretending to be QueryOver or LINQ

Add `ICriteria<TEntity> Query<TEntity>() where TEntity : class` to `ISession`.
`ICriteria<TEntity>`, `Criterion<TEntity>` and columns live in `Torpor.Sessions.Queries` alongside
`ISQLQuery`. Query implementations and bound criterion implementations remain internal;
`Criterion<TEntity>` has no external subclassing seam. This is a Torpor addition, not NHibernate's
`IQueryable<T>` or an implementation of `IQueryOver<T,T>`.

The public surface is:

```csharp
public interface ICriteria<TEntity>
    where TEntity : class
{
    ICriteria<TEntity> Where(Criterion<TEntity> criterion);
    ICriteria<TEntity> OrderBy<TValue>(Column<TEntity, TValue> column);
    ICriteria<TEntity> Desc();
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

Columns manufacture `Eq(TValue)`, `Ne(TValue)`, `Lt(TValue)`, `Le(TValue)`, `Gt(TValue)`,
`Ge(TValue)`, `In(ReadOnlySpan<TValue>)`, `IsNull()`, `IsNotNull()` and `Like(string pattern)`
criteria. `Restrictions.And<TEntity>(ReadOnlySpan<Criterion<TEntity>>)`, `Or` with the same
signature, and `Not<TEntity>(Criterion<TEntity>)` compose them; generic arguments may be inferred.
No operator overloads, string member paths or lambda overloads ship here.

- `Eq`, `Lt`, `Le`, `Gt`, `Ge`, `In`, `IsNull`, `IsNotNull`, `Like`, `And`, `Or`, `Not`, `List`
  and `UniqueResult` follow NHibernate's Restrictions/Criteria vocabulary. `Ne` is the owner's
  chosen spelling; NHibernate expresses it as `Not(Eq(...))`. Descriptor receiver methods replace
  `Restrictions.Eq("Status", value)` without needing a second alias for every operator.
- `Where` follows QueryOver's criterion overload, not Criteria's `.Add`. Repeated `Where` calls
  **append with AND**; explicit `Restrictions.Or(...)` creates an OR group. Groups require at
  least two non-null terms; `Not` requires one. Preserve grouping, with no implicit flattening
  that can change semantics.
- `OrderBy(column)` appends an ascending sort key; another `OrderBy` is a secondary key, not a
  replacement. `.Desc()` returns a copy with the last key descending; it throws
  `InvalidOperationException` with no preceding sort key and is idempotent on a descending key.
  No separate `ThenBy` or `Asc` alias: ascending is the default.
- `Skip`/`Take` use zero-based offset/non-negative maximum, as NHibernate's
  `SetFirstResult`/`SetMaxResults` and QueryOver's paging vocabulary. Negative values throw
  `ArgumentOutOfRangeException`; repeated calls replace that slot, they do not add offsets.
  `Skip(0)` is equivalent to no offset. `Take(0)` still executes a zero-row query and its normal
  flush policy; it is not an early return that silently skips pending writes.
- Paging without ordering is allowed, but its order is unspecified. Deterministic pages require
  an explicit unique tie-breaker (the sample orders by `Number`, then `Id`). Never append a hidden
  key or require joins. PostgreSQL's default null placement and collation apply (ASC NULLS LAST,
  DESC NULLS FIRST); explicit null placement, match modes and collation APIs are deferred.
- `List` returns a new `IList<TEntity>` each execution. `UniqueResult` has ADR-0006's entity
  semantics: zero rows gives null; rows yielding one identical instance give it; a different
  instance throws the existing `NonUniqueResultException`. It respects explicit paging, but never
  silently adds `LIMIT 1` or converts the operation into `First`.
- `Count` returns PostgreSQL `COUNT(*)` as `long`: **all matching database rows, ignoring ordering,
  Skip and Take** (including `Take(0)`). It creates no entities and leaves the query unchanged.
  It is not `List().Count`, a distinct count, or a general projection API.

**Reason:** keep the owner's exact entry point and paging surface while using NHibernate's names
where their semantics fit. Calling this `QueryOver` would promise lambda parsing, joins and root/
current entity semantics that are deliberately absent. `Count` is a practical Torpor addition to
the subset, not a clone of NHibernate's projection API.

## Decision 3: immutable reusable query snapshots, typed values and bounded rendering

Every modifier returns a new immutable snapshot; the source is unchanged. A query belongs to
the session that created it and can be executed repeatedly, branching into several pages. Each
terminal call creates, binds and disposes its **own** command exactly once. Building a query
creates no command and performs no I/O or flush. Native `ISQLQuery` remains single-use.

- Copy criterion/order arrays at their public construction boundaries and expose read-only views.
  Reuse unchanged immutable branches. `In` copies its span when the criterion is made, so later
  caller-array mutation does not change a query. Values are captured when the criterion is made,
  not read from variables or delegates at execution. Reference-type values must themselves be
  immutable; mutable provider arrays are defensively copied. Arbitrary mutable class value
  objects cannot be cloned without reflection and are outside the immutability guarantee.
- Bound leaves are closed generic implementations storing `TValue`, not `object` or an
  `object[]` parameter bag. A generated static binding method (one cached delegate per descriptor,
  no captured closure) converts and calls `ParameterSink.Add<TProvider>`. Lifted values unwrap
  before conversion; converters never receive null, and the binder never receives `Nullable<T>`.
  This avoids the native SQL registry's ambiguous/domain-only lookup.
- Validate declared nullability and provider capabilities before any flush or I/O. Null arguments
  to comparisons, `Like` or elements of `In` are rejected with `ArgumentException`; use
  `IsNull`/`IsNotNull` explicitly. On a non-nullable column the null predicates are allowed and
  rendered as written (they normally match no/all rows); do not guess schema correctness.
- `In([])` becomes a false predicate with no value parameters, not invalid `IN ()`. `Not` of it
  is true through SQL NOT. For nonempty `In`, bind one parameter per element; no PostgreSQL array
  dependency, no `EnableArrays()` requirement, no interpolation of the values.
- `Like(string pattern)` is permitted only if the mapped provider type is `string`; otherwise it
  throws before I/O. The pattern is a **provider-text pattern** bound as `string`, not converted
  as a domain value object: `%`/`_` may violate that object's validation. All other value-taking
  operators accept the domain type and use its converter. LIKE is case-sensitive PostgreSQL LIKE,
  with its default escape semantics; ILIKE, MatchMode and an ESCAPE option are deferred.
- Comparisons and ordering use **database provider semantics**, not domain `IComparable`,
  `Equals` or client-side evaluation. A converter may change sort order. A provider/database
  unsupported operator fails normally through the query failure path; no reflection-based
  operator discovery. SQL three-valued null logic applies, including under `Not`.
- Resolve descriptors against the compiled catalog before execution. Render inside the core,
  through `SqlRenderer`, the factory dialect and the driver's placeholder style. Generated column
  code never constructs its own `SqlTextWriter` (ADR-0006 Decision 1).
- Cache at most the entity-select and count rendering per immutable query snapshot, including
  the parameter layout, on first use. `List` and `UniqueResult` share the select rendering.
  Predicate values never appear in text/cache keys; parameter indexes follow left-to-right depth-
  first predicate traversal, then LIMIT and OFFSET. Two pages with the same structure produce
  identical SQL text with different values, even if each snapshot renders once. There is no
  unbounded factory-global cache indexed by user-created trees or IN lengths.
- Allocation budget: static descriptors/binding delegates once; query snapshots, typed criterion
  leaves and copied arrays during composition; AST/writer/text on first rendering; command and
  typed provider parameters on every execution; result list/staging and only genuinely new
  entities during hydration. `Count` has no entity/list/staging allocation. This is **not** a
  zero-allocation-query claim. Reuse allocates no replacement criteria tree, and no per-row
  reflection, boxing or compiler expression tree. Measure allocation budgets in implementation.
- Check session usability both at `Query<T>()` and each terminal call. The current FlushMode and
  transaction are read at execution, not captured at composition. Usage errors throw synchronously
  from async methods; an already-cancelled token returns a cancelled `ValueTask` before command
  creation, binding or flush. Other execution failures fault the task. A query stays reusable
  after a failure **only if its session remains usable**.

**Reason:** immutable branching is safer than NHibernate's mutable criteria and avoids owning a
prepared command across reuse. Typed column-local bindings preserve AOT and correct conversions;
query-local caching bounds factory retention without inventing a global query compiler.

## Decision 4: the existing tracked/staged execution path is the only path

Compose a select of **all mapped physical columns** from the entity shape, with its predicates,
ordering and paging. Run entity results through `EntityQueryRun`, `EntityRows`, `EntityList`/
`UniqueEntity` and `QueryRun` with `StatementKind.Query`. Run count through `QueryRun` with a
scalar `long` materializer and the same statement kind; count uses no `EntityRows`.

| Mode | Before any criteria terminal call | At explicit transaction commit |
|---|---|---|
| Auto | Flush everything through existing FlushPolicy; explicit transaction joins it, otherwise pending writes and the query share one implicit transaction | Flush |
| Commit | No auto-flush, even with an explicit transaction | Flush |
| Manual | No auto-flush | No flush |

- No query-space optimization, per-query FlushMode or criteria-specific shortcut. The normal
  auto-flush includes ADR-0009's cascade pass: membership-only insert/orphan changes must be seen
  too. Count and zero-sized pages follow this rule. Do not use the latent stream-only
  `HasPendingWrites` shortcut to decide whether a criteria call should flush.
- Outside an explicit transaction, new entity rows are staged, deduplicated within the staging
  set, and published only after the whole call succeeds (reader closure and any implicit commit
  and accepted writes included). A failure discards the staged set. Inside the explicit
  transaction, entities join the identity map as read; no invented undo of already loaded entities.
- Identity-map hits return the existing instance without hydration, snapshot replacement or
  association reattachment. `List` preserves row order and duplicate entries pointing to that
  same instance; it is not a DISTINCT transformer. A count is database row count, not number of
  instances in the session.
- In `Commit` and `Manual`, a still-present database row whose entry is Removed returns that
  tracked instance, as ADR-0007 Decision 2 already requires of queries. `Get` still returns null.
  Under Auto the delete flushes first, so normally no row remains. Do not skip removed rows after
  paging or subtract them from Count: that would underfill pages and change SQL semantics.
- An added but unflushed entity is not merged into results under Commit/Manual. A changed tracked
  instance can fail the predicate in memory and still be returned when its stored row matches.
  Criteria is a database selection, not an in-memory filter or refresh.
- Hydrating a new entity attaches its existing lazy references and uninitialized bags. Reading
  an FK column loads nothing; listing orders loads no customers or lines. After the query closes,
  reference loads use `Get` and the identity map, and bags use their existing tracked FK query,
  with **no auto-flush** and removed children skipped (ADR-0009). Filtering root orders neither
  filters nor orders their bags; collection `OrderBy` remains deferred (Decision 8).
- Keep `OpenReaderGuard` checks before any flush and execution, and its full statement lifetime,
  including parameter binding/driver calls where already guarded. A converter trying a second
  criteria query or an unloaded association during hydration is refused before a second command
  executes; a permitted identity-map hit retains existing behaviour.
- Command/reader disposal, cancellation and failure classification stay with `QueryRun`/
  `QueryCommand`. Driver failures inside an explicit transaction make it rollback-only; rollback
  discards the session (ADR-0004). A failed implicit call restores pending writes and drops staged
  entities; failed commit/rollback with unknown outcome discards the session. Materialization and
  `NonUniqueResultException` are not newly classified as driver failures. No separate connection,
  hidden transaction or swallowed disposal error policy is added.

**Reason:** existing staging, guard and flush/failure semantics are more important than making
criteria look like an independent reader. Reusing the runner also preserves async cancellation
and transaction enlistment at execution.

## Decision 5: public SQL syntax, one operator per node

Retain `ColumnReference`, `ParameterReference`, `Equality`, `Conjunction` and the existing select
node. Add the following immutable public sealed nodes in `Torpor.Sql.Syntax`:

| Node | Structure / PostgreSQL rendering |
|---|---|
| Inequality | left `<>` right |
| LessThan, LessThanOrEqual, GreaterThan, GreaterThanOrEqual | binary comparison, one node per operator |
| InPredicate | expression `IN (` nonempty list of expressions `)` |
| IsNull, IsNotNull | operand `IS NULL` / `IS NOT NULL` |
| Like | value `LIKE` pattern |
| Disjunction | two or more terms joined by OR |
| Negation | `NOT (` operand `)` |
| FalsePredicate | `FALSE`, for an empty criteria In |
| AscendingOrder, DescendingOrder | column `ASC` / column `DESC` |
| OrderBy | nonempty list of order nodes, `ORDER BY ...` |
| Limit, Offset | `LIMIT` / `OFFSET` followed by a ParameterReference |
| CountStatement | `SELECT COUNT(*) FROM` table, optional WHERE; no order/paging |

Predicate nodes derive from `SqlExpression`; `CountStatement` derives from `SqlStatement`.
Introduce closed-base `SqlOrder` for the two order nodes and `SqlClause` for `OrderBy`, `Limit`,
`Offset` (public bases, internal constructors, as with existing syntax bases). No closed comparison
or sort-direction enum that replaces double dispatch, and no raw SQL or arbitrary literal node.

Add a `SelectStatement.From` factory overload taking optional `OrderBy`, `Limit`, `Offset`, and
corresponding read-only properties. Preserve the existing three-argument factory and its unchanged
SQL when all clauses are absent. OFFSET is legal without LIMIT. Count has its own validating
`CountStatement.From(table, where)` factory rather than generalizing the select list into arbitrary
projections during a phase that explicitly excludes projections.

Each new node has a private constructor, validating static factory, `Accept(SqlTextWriter)`, and
one new **required** `ISqlDialect.Write(Node, SqlTextWriter)` overload. Lists are copied from spans,
reject null elements, and enforce their cardinality. Limit/offset factories accept a parameter
reference only (negative page values are checked by criteria before binding). Descriptor ownership
and column/operator compatibility belong to criteria, not the generic syntax factories.

PostgreSQL writes SELECT, FROM, WHERE, ORDER BY, LIMIT, OFFSET in that order, quoting all table/
column names via `WriteIdentifier` and parameters via `WriteParameter`. `CountStatement` uses a
literal SQL `COUNT(*)` keyword shape, not an interpolated identifier or parameter. Recursion always
dispatches children with `Accept(writer)`, preserving dialect decorators.

**Precedence is part of this change.** Parenthesize OR groups used as AND terms, logical groups
under NOT, and non-atomic operands of comparisons. Conservative extra parentheses are acceptable;
rewriting `(a OR b) AND c` to `a OR b AND c` is not. Revisit existing Conjunction rendering for
the new Disjunction node and existing comparison operand handling; adding overloads alone does
not fix precedence (ADR-0006 Decision 1). Assert exact mixed-expression SQL and database results.

For example, this select binds status as `string` through `OrderStatusConverter`, then page sizes
as `int`:

```sql
SELECT <all quoted Order columns> FROM "orders" WHERE "status" = $1
ORDER BY "number" ASC, "id" DESC LIMIT $2 OFFSET $3
```

The select list marker above is explanatory, never actual generated SQL. Count for the same
criterion is `SELECT COUNT(*) FROM "orders" WHERE "status" = $1`, with no unused page parameters.

**Reason:** this is ADR-0006's public extension-point decision, not an internal dialect feature.
The implementation commit adding overloads must be marked `!` for every third-party dialect;
no default implementation silently throwing NotSupportedException is allowed. The docs-only commit
of this proposal has no public break and keeps the requested non-breaking subject.

## Decision 6: safety boundaries and future reuse

The compiler enforces entity/value types through `Column<TEntity, TValue>` and `Criterion<TEntity>`;
the compiled catalog enforces mapping identity. No reflection, expression compilation, dynamic
code or runtime parsing of a domain member path. Generated bindings explicitly close generic
converters and provider calls so Native AOT can reach them; mandatory implementation verification
is **zero IL warnings**, not suppressing warnings with trimming attributes.

Predicates contain values, never SQL fragments. Names come from registered mapping descriptors,
are verified and quoted, and cannot be changed by a caller's value. LIKE wildcard text and every
IN element stay parameters. Large IN lists remain subject to the driver's/database's parameter
limit; no silent chunking that changes a page or transaction. Document that limit and return a
clear pre-execution error where the adapter exposes it; do not invent a universal numerical limit.

Keep public metadata and criteria composition usable as Phase 8's lowering target. That phase
may add intercepted lambdas to `Query<T>()`, but this phase emits neither interceptors nor LINQ
overloads. No typed native-SQL identifier holes or entity accessor API is implicitly approved.

**Reason:** the same typed criteria and syntax can support a later compiler without making a
runtime expression-tree provider the current implementation or expanding the owner's approval.

## Decision 7: generator diagnostics

Checked **both** release files in this worktree: infrastructure ids end at **TORP0037**, domain
ids at **TORP0032**. TORP0027 is reserved by the earlier typed-accessor discussion. Reserve the
next id for Phase 5; do not modify either release file in this ADR-only step. Recheck the high-water
mark when implementing (Phase 4 may allocate ids before this proposal is accepted).

| Id | Category / severity | Rule |
|---|---|---|
| TORP0038 | Torpor.Mapping / Error | Generated column member names collide after normalization/flattening/FK Id suffix, or conflict with the generated column container/reserved names; name both sources |

Extend TORP0012's existing generated-type collision check to `<Stem>Columns`. Reuse TORP0002
(constant mapping names), TORP0014 (invalid member name), TORP0017 (inaccessible types to sibling
generated code), TORP0020 (unknown mapping nullability), TORP0025 (nullable provider converter),
and existing association/component diagnostics; do not mint duplicate rules. Losing public
visibility through an internal domain type is documented, not a new error.

Do **not** diagnose private-field mismatches by pretending the mapping generator can see them:
existing startup `Verify()` checks those. Wrong-entity criteria fail C# type checking; wrong-factory
metadata, non-text Like, null values and invalid paging fail runtime validation before I/O. These
are not analyzer diagnostics in this phase. `Torpor.Domain` and its diagnostics are unchanged.

**Reason:** one new name-collision rule covers what this feature uniquely introduces; the rest
already has a compiler, mapping diagnostic or validated runtime boundary.

## Decision 8: explicit exclusions (80/20)

Lambdas/LINQ/expression trees (Phase 8), joins/aliases/subqueries, eager fetch, projections/DTOs,
GROUP BY/HAVING and general aggregates other than Count, DISTINCT transforms, keyset pagination,
streams, detached/cross-session criteria, query-space auto-flush optimization, per-query FlushMode,
collection ordering/filters, explicit NULLS FIRST/LAST, ILIKE/MatchMode/ESCAPE customization,
column-to-column comparisons and multi-column component predicates. Metadata does not make bags
ordered: ADR-0009's open collection OrderBy remains a separate mapping/API decision.

The phase plan asks for a same-run paged-query benchmark against Dapper, EF Core and NHibernate,
JIT and AOT. It is not run in this step, and the ground rules forbid the cloud benchmark script.
Recommendation: retain the later measurement requirement and record it as pending, not invent a
performance result or use it to block this proposal.

## Decision 9: tests and sample the implementation must have

Tests first: write each test, run it and retain its **actual** failing name/message, then implement.
The names below are proposed acceptance tests, **not executed red evidence**. Fake ADO.NET
first; real PostgreSQL for predicate, parameter, paging and transaction semantics; Native AOT for
the cross-assembly generated surface and typed conversions. Repeat terminal/execution cases sync
and async, with cancellation-specific async cases.

| Area | Required acceptance tests (suggested names) |
|---|---|
| Metadata / consumer compilation | `EmitsPublicDomainTypedColumnsInMappingNamespace`, `InternalDomainTypesKeepColumnsInternal`, `PrivateFieldsUseDeclaredMappingTypes`, `EmitsFlattenedComponentLeaves`, `EmitsNullableForeignKeyUsingTargetIdConverter`, `DoesNotEmitCollectionOrWholeComponentColumn`, `ColumnEmissionIsIncrementallyCached`, `ColumnsCompileInSeparateApplicationWithWarningsAsErrors` |
| Diagnostics / ownership | `ReportsTORP0038ForFlattenedOrForeignKeyNameCollision`, `ReportsTORP0012ForColumnsTypeCollision`, `WrongEntityColumnDoesNotCompile`, `RejectsAnotherFactoryMappingBeforeIo`, `QueryRequiresMappedEntityAndCriteriaRegistration`, `HandWrittenMetadataMustMatchEntityShape`, existing Verify mismatch tests remain green |
| Every predicate | `EqFiltersRows`, `NeFiltersRows`, `LtFiltersRows`, `LeIncludesBoundary`, `GtFiltersRows`, `GeIncludesBoundary`, `InBindsEveryElement`, `EmptyInMatchesNothing`, `IsNullFiltersRows`, `IsNotNullFiltersRows`, `LikeBindsPatternRatherThanSql`, `AndRequiresAllTerms`, `OrAllowsEitherTerm`, `NotPreservesSqlNullLogic`, `MixedGroupsPreservePrecedence`, `NullComparisonAndInElementAreRejectedBeforeIo`, `LikeRejectsNonTextProviderBeforeIo` |
| Column-local conversion | `CriteriaUsesColumnConverterWhenNativeRegistryIsAmbiguous`, `CriteriaHonoursProviderTypeConverter`, `NullableValueObjectUnwrapsWithoutPassingNullToConverter`, `ComponentLeafUsesItsOwnConverter`, `ForeignKeyPredicateDoesNotLoadTarget`, `LikeOnTextConvertedValueObjectBindsRawPattern`, binder observes typed provider parameters/no object bag |
| Ordering / paging | `OrderByAppendsKeysAndDescChangesOnlyLast`, `DescWithoutOrderThrows`, `SkipAndTakeReplaceTheirSlots`, `NegativePagingIsRejected`, `PagingValuesAreParametersAndSqlTextIsStable`, `OffsetWorksWithoutLimit`, `TakeZeroStillAutoFlushes`, `UniqueTieBreakerProducesDisjointPages`, `NullOrderingFollowsPostgreSqlDefaults` |
| Reuse / results | `BranchesDoNotMutateBaseQuery`, `RepeatedListUsesFreshCommandAndList`, `InSnapshotsCallerArray`, `MutableProviderArrayIsCopied`, `ExecutionUsesCurrentFlushModeAndTransaction`, `QueryRechecksDisposedAndDiscardedSession`, `UniqueResultReturnsNullForNoRows`, `UniqueResultAllowsSameInstanceRows`, `UniqueResultThrowsForDifferentInstances`, `CountIgnoresOrderAndPagingAndHydratesNothing`, `CountReturnsInt64`, `CountDoesNotChangeLaterList` |
| Tracking / associations | `CriteriaReturnsTrackedInstanceWithoutOverwritingChanges`, `DuplicateRowsShareStagedInstanceButKeepListEntries`, `RemovedRowIsReturnedInCommitAndManual`, `AutoFlushRemovesDeletedRow`, `UnflushedNewEntityIsNotMergedInManual`, `CriteriaLeavesReferencesAndBagsUninitialized`, `LaterLazyLoadsReuseIdentityMapAndKeepNoFlushPolicy`, `BagLoadsStillSkipRemovedChildren` |
| Flush / failures | `AutoFlushBeforeEachTerminalCall`, `CommitAndManualDoNotFlushBeforeCriteria`, `MembershipOnlyCascadeIsFlushedBeforeCriteriaAndCount`, `FailedImplicitCriteriaRestoresWritesAndDropsStagedRows`, `LateReadOrReaderCloseFailureDropsStagedRows`, `ImplicitCommitFailureDiscardsSessionAndPublishesNothing`, `ExplicitDriverFailureMarksRollbackOnly`, `ExplicitMaterializationKeepsAlreadyTrackedRows`, `NonUniqueResultIsNotClassifiedAsDriverFailure`, `ReentrantCriteriaOrLazyMissIsGuardedBeforeIo`, `EveryExecutionDisposesItsCommandExactlyOnce`, `CancelledCallCreatesNoCommandAndQueryCanBeReused` |
| SQL syntax / dialect | one factory-validation and golden-rendering test per new node; old select text unchanged; named and positional placeholders; quoted/escaped identifiers; mixed AND/OR/NOT precedence; ORDER/LIMIT/OFFSET order; count has no unused page parameters; `DialectDecoratorSeesEveryNewChildNode`; external dialect compile fixture requires all new Write overloads |

**Mutation check (phase's main rule).** Seed stored rows A (Draft, matching number), B (Placed,
same number) and C (Draft, different number). Query
`Where(Status.Eq(Draft)).Where(Number.Eq(number))` must return only A. Proposed tests
`RepeatedWhereKeepsEveryTerm` and `RepeatedWhereKeepsEveryTermAsync` assert exact identifiers
against PostgreSQL, not merely fake SQL text. Mutate composition or rendering to drop the **second**
Where term: C must appear and those tests must fail. Also dropping the first term should expose B.
Retain the concrete failing test name/message in the implementation report. Per `tasks/lessons.md`,
assert the source changed, assert the mutated build succeeded with zero errors before testing,
restore only that mutation and rebuild/re-run the passing tests. A compiler failure or stale
`--no-build` binary is not a successful mutation result.

**Sample change, implementation only.** In `Ordering.App/OrderWalkthrough.cs`, add a self-checking
scenario seeding several Draft orders and at least one Placed order, then listing Draft orders
in two pages and counting all matching orders in a fresh session. Import the generated
`Ordering.Persistence.Orders` namespace; use the existing `OrderStatusConverter` (`string`) and
`OrderNumberConverter`, with no raw status string or reflection:

```csharp
var drafts = session.Query<Order>().Where(OrderColumns.Status.Eq(OrderStatus.Draft));

var page = await drafts
    .OrderBy(OrderColumns.Number)
    .OrderBy(OrderColumns.Id)
    .Skip(0)
    .Take(2)
    .ListAsync(cancellationToken);

var total = await drafts.CountAsync(cancellationToken);
```

Verify exact expected ids/statuses/order, disjoint pages, total unaffected by paging, a `Get` hit
returning the same instance, and no eager customer/line reads; clean up seeded rows through
`Delete`/flush. Exercise a descending page too. The sample's AOT script must execute the scenario,
not just publish code containing an unused method. No sample code or schema changes in step A.

**Implementation verification:** format check exit 0; Release no-incremental solution build with
0 warnings/0 errors; all solution tests with exact totals; pack exit 0; Npgsql AOT script exit 0
and 0 IL warnings. These gates are specified for implementation, explicitly skipped for this
docs-only task. No fabricated red evidence or mutation outcome.

## Deviations from NHibernate

NHibernate API names below come from the reference manual; no new executable parity observations
are claimed. Inherited Torpor transaction/removal behaviour remains governed by the linked ADRs.

| Behaviour | NHibernate | Torpor proposal | Reason |
|---|---|---|---|
| Entry point / query type | CreateCriteria / ICriteria; QueryOver / IQueryOver; Query is the LINQ surface | Query<T>() / ICriteria<T>, no IQueryable | Owner's Phase 5 entry point; Phase 8 later lowers lambdas into this base |
| Member selection | String property paths or parsed QueryOver lambdas | Generated domain-typed Column receivers | Private mapped fields and Native AOT, no runtime expressions |
| Inequality | Not(Eq(...)) in Restrictions | Ne(value) | Owner's requested spelling, same SQL inequality |
| Restriction append | Criteria Add; QueryOver Where/And | Repeated Where with AND; explicit Restrictions groups | Familiar Where, one append name |
| Ordering | AddOrder(Order.Asc/Desc); QueryOver OrderBy(...).Asc/.Desc | OrderBy(column), default ascending; Desc() changes last key | No lambda/order-builder allocation; explicit secondary keys |
| Modification / reuse | Mutable criteria; detached variants available | Immutable session-bound snapshots, repeated terminal calls | Safe branch/reuse; no prepared command ownership on query object |
| Count | Projections.RowCount / QueryOver row-count operations | Count/CountAsync return long, ignore paging/order | Practical total for pages; PostgreSQL bigint and no projection API |
| Empty IN / null arguments | Provider/version-sensitive restriction translation, to probe if parity is required | Empty IN is FALSE; null comparison/IN elements rejected, explicit null predicates | Unambiguous structural SQL and explicit SQL null semantics |
| LIKE on converted values | Restrictions with mapped value/type semantics; MatchMode options | Raw string pattern on text-provider column only | Wildcards need not be valid domain values; mapping still determines text capability |
| Auto-flush | Query-space optimization, no automatic flush outside transaction (ADR-0006 observed behaviour) | Flush everything under Auto; pending writes and read share implicit transaction outside explicit one | Inherited ADR-0006 freshness and failed-call atomicity |
| Removed/stale tracked instances | Persistence-context entity resolution | Commit/Manual may return Removed instance whose stored row matches; no refresh | ADR-0007 plus existing entity materializer; never underfill SQL pages by client filtering |
| Association querying / fetching | Joins, aliases and fetch choices | FK columns only; lazy refs/bags unchanged | 80/20 excludes joins/eager fetch |
| SQL extension point | NHibernate's dialect machinery | Public sealed AST with mandatory Write overload per node | Owner-approved ADR-0006 compile-time dialect completeness |

## Consequences

- Applications now depend on the mapping assembly's intentionally public column names and domain
  types. Renaming a mapped member/stem breaks that generated surface even if `.Column` keeps SQL
  names unchanged; treat it as a public source change. Domain dependencies stay unchanged.
- The implementation adding `ISession.Query<T>()` breaks external session implementers/decorators,
  which must forward it; new AST overloads break every third-party dialect. Both require `!` commits
  and explicit breaking-change notes. `IEntityPersistence` and native SQL lifecycle need not change.
- The criteria subset is useful without runtime compilation and preserves tracked identity and
  flush semantics, but composition/rendering allocate and large offsets/IN lists can be costly.
  Immutable queries do not make their originating session thread-safe or detach its lifetime.
- Column-local conversion solves legitimate ambiguous native-SQL registries without changing that
  registry's rules; generated binding code and registration must be tested across assemblies/AOT.
- A total count and a page are separate statements and need not see the same snapshot under
  concurrent writes. Explicit transactions alone do not promise repeatable snapshots at PostgreSQL's
  default isolation. Isolation APIs are outside this phase; document the consistency limit.
- Associations remain lazy and bags unordered. Root criteria cannot be reused as bag filters or
  fetch plans. The phase's benchmark and future implementation verification remain pending.

## Open questions

1. **Public metadata visibility policy.** Recommendation: the all-exposed-types-public rule of
   Decision 1, with a clear generated comment when metadata is internal; avoid failing a valid
   internal domain model just to force an application-facing API.
2. **Collection mapping OrderBy carried from ADR-0009.** Recommendation: defer to a small separate
   mapping decision using these descriptors. Do not accept a raw SQL fragment or silently order
   every bag because root queries gained OrderBy.
3. **Cache across separately composed identical queries.** Recommendation: query-local bounded
   caching first. Add a bounded per-entity structural cache only after measured rendering cost;
   never retain arbitrary value objects in factory-global keys.
4. **Text-pattern API ergonomics for value objects.** Recommendation: keep Like(string) with a
   validated text-provider capability, not a wildcard value-object constructor or reflection. If
   compile-time text capability is needed later, add a specialized descriptor without changing Eq.
5. **Detached criteria and query-space optimization.** Recommendation: defer. They need ownership/
   factory rebinding and association/cascade query-space rules, respectively; forwarding a query
   to another session is not a safe shortcut.
6. **Diagnostic allocation after concurrent Phase 4 work.** Recommendation: TORP0038 is the current
   next id, rechecked in both release files at implementation. If taken, reserve the next free id
   and amend this Proposed ADR; never reuse an existing id for a different rule.
7. **Benchmark execution under the current prohibition.** Recommendation: leave the planned
   same-run Dapper/EF Core/NHibernate JIT/AOT measurement pending for a separately authorized run.
   This ADR makes no latency/allocation superiority claim.
