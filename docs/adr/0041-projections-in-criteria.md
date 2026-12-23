# ADR-0041: Projections in criteria and in `[Query]`

- **Status:** Proposed
- **Date:** 2026-12-22
- **Issue:** #99
- **Diagnostics:** TORP0290 to TORP0309 (reserved; TORP0290 to TORP0292 are assigned below, none is
  in code)
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md) (SQL AST, projections),
  [ADR-0011](0011-criteria-queries.md) (criteria), [ADR-0013](0013-multi-tenancy.md) (tenancy),
  [ADR-0015](0015-dto-projection-runtime-shape.md) (DTO reader),
  [ADR-0023](0023-session-context-and-repositories.md) (repositories, `[Query]`),
  [ADR-0034](0034-table-per-hierarchy-inheritance.md) (hierarchies),
  [ADR-0038](0038-compiled-linq-queries.md), Decision 6
- **Amends** (when accepted): ADR-0011, which leaves out DTO projections and `DISTINCT`; ADR-0023,
  Decision 4, so that `[Query]` may return a DTO or a column value
- **Evidence:** code read at `b8d1388`; pull request #178 (`feat/99-query-text`, open) read at
  `2d34bd3`; NHibernate 5.7.1 source; throwaway probes ([Probes](#probes))

## Decisions for the owner

**What it is worth today.** A user can already read a DTO with `[Sql]` (ADR-0023 slice 2) or
`CreateSQLQuery`. Or they can load read-only entities (ADR-0032), which reads every column. A
projection in criteria adds three things: names checked by the compiler, the tenant predicate added
by Torpor (`[Sql]` adds none), and conditions that compose. It adds nothing for grouping or joins.

| # | Question | Options | Recommendation and cost |
|---|---|---|---|
| 1 | Build it now? | (a) Slices 1 to 5. (b) Criteria only, slices 1 to 4. (c) **Not now**: keep `[Sql]` | **(a)**, after #178 merges. Cost: five PRs, two breaking changes (generated columns, dialect interface). (c) is honest: it costs a user with column tenancy a hand-written tenant predicate. Triggers to leave (c): such a user asks for a narrow read; a measured hot path pays for columns it does not use; the join ADR starts |
| 2 | How is a projected value converted? | (a) By the column's own conversion. (b) By CLR type, as `AliasToBean` does today. (c) (b), and refuse the columns where it is wrong | **(a)** (Decision 2). (b) silently returns the stored value for some columns. Cost of (a): one reader delegate per generated column, and a change to the DTO reader. (c) is smaller and leaves those columns unprojectable |
| 3 | A single nullable column | (a) `.OrNull()`. (b) Generate a nullable column type. (c) Only through a DTO | **(a)**. Cost: the caller must remember it, and a NULL throws at run time if they do not. (b) changes the type of every column and filter. (c) makes `IList<string?>` need a record |
| 4 | `SetLockMode` with a projection | (a) Refuse. (b) Lock the rows and check no version | **(a)**. Cost: a locked read of two columns needs the entity or `[Sql]`. (b) reads a row that the session holds at another version without a word |
| 5 | Signature queries that return a DTO or a value | (a) No. (b) Match DTO members to columns by name | **(a)**. Cost: one `[Query]` line per such method. (b) is a second matching rule, and a component (`TotalAmount`, `Total.Amount`) makes it guess |
| 6 | `DISTINCT` in `[Query]` | (a) Not yet. (b) `[Query("...", Distinct = true)]` | **(a)**: C# query syntax has no `distinct`. Cost: distinct lists are criteria or `[Sql]` |
| 7 | Aggregates | (a) Later, own ADR. (b) Here | **(a)** (Decision 8). Cost: `Sum`, `Max` and grouping stay in `[Sql]` |

## Context

- Criteria always select every column of the entity (`SelectShape.cs:25-38` under
  `src/Torpor/Sessions/Queries/Criteria/`). Only `ISQLQuery` has `SetResultTransformer`
  (`src/Torpor/Sessions/Queries/ISQLQuery.cs:152`).
- `Transformers.AliasToBean<T>()` is replaced at build time by a reader of `T`
  (`Transformers.cs:42`). The reader matches result columns to members by name or snake_case
  (ADR-0006, Decision 8).
- A generator does not see generated code, so a generated method cannot call `AliasToBean`. The
  context generator writes its own copy of the reader for `[Sql]` DTOs
  (`src/Torpor.Generators/Contexts/Emission/ContextEmitter.cs:87`).
- That reader converts a member **by its CLR type** (`ProjectionEmitter.cs:141`, `248`). A converter
  whose domain type is a provider type (`string` to `string`, for example) is not registered by
  type: it "applies to its mapped column only" (`src/Torpor.Generators/Mapping/EntityMap.cs:896-901`).
  **Probed:** with such a converter, `Get` returned `abc`, and both an `AliasToBean` DTO and
  `List<string>()` returned the stored `cba`, with no error. This is how native SQL works today, and
  native SQL cannot know which column it reads. A criteria projection can.

## Decision 1: NHibernate's names, with the result in the type

```csharp
IList<OrderNumber> numbers = await session.Query<Order>()
    .Where(OrderColumns.Status.Eq(OrderStatus.Placed))
    .SetProjection(Projections.Property(OrderColumns.Number))
    .ListAsync(cancellationToken);

IList<OrderSummary> summaries = await session.Query<Order>()
    .OrderBy(OrderColumns.Number)
    .SetProjection(Projections.ProjectionList<Order>()
        .Add(Projections.Property(OrderColumns.Number))
        .Add(Projections.Property(OrderColumns.Status))
        .Add(Projections.Property(OrderColumns.Notes))
        .Add(Projections.Property(OrderColumns.TotalAmount)))     // o.Total.Amount
    .SetResultTransformer(Transformers.AliasToBean<OrderSummary>())
    .ListAsync(cancellationToken);
```

The public shape, in `Torpor.Sessions.Queries.Criteria`:

```csharp
// added to ICriteria<TEntity>
IProjectedCriteria<TRow> SetProjection<TRow>(Projection<TEntity, TRow> projection);
IProjectionListCriteria SetProjection(ProjectionList<TEntity> projections);

public interface IProjectionListCriteria
{
    IProjectedCriteria<TResult> SetResultTransformer<TResult>(ResultTransformer<TResult> transformer)
        where TResult : class;
}

public interface IProjectedCriteria<TRow>
{
    // List, ListAsync, UniqueResult, UniqueResultAsync, Count, CountAsync
}
```

- `Projections.Property(column)` is a `Projection<TEntity, TValue>` of one column.
  `Projections.Distinct(...)` takes one column or a list. `ProjectionList.Add(projection, alias)`
  names the member, as in NHibernate.
- **The default alias is the generated column's name** (`Number`, `TotalAmount`, `CustomerId`). So
  generated columns must carry that name. A DTO member `Total` needs
  `.Add(Projections.Property(OrderColumns.TotalAmount), nameof(Row.Total))`. A repeated alias, or one
  over 63 bytes (PostgreSQL cuts it), is refused at `Add`.
- **`SetProjection` comes last.** Filters, order and paging are set before it. The projected object
  has only terminals. This keeps one builder chain, not two.
- A list without a transformer has no terminals: there is no `object[]` row.
- A criteria is immutable, so `ProjectionList.Add` returns a new list.
- `UniqueResult` follows `ISQLQuery.UniqueResult<T>` (`UniqueScalar.cs`): no row gives `null`, or
  throws when `TRow` is a non-nullable value type. A second row throws `NonUniqueResultException`.
- **Components** are read one column at a time. A whole component (`o.Total` as `Money`) is not a
  column and cannot be projected here.

## Decision 2: the DTO reader is reused, and columns convert themselves

**Reused:** the generated reader of `AliasToBean<T>()`, its rules for constructors and members
(ADR-0015), its column-map cache, its NULL errors and TORP0048 to TORP0055. The SQL names each column
with its alias, so the reader matches names exactly as it does for native SQL.

**Changed:**

- Each generated column gets a second delegate beside its binder: `read(reader, ordinal)`. It is the
  non-NULL expression that entity hydration uses (`ColumnReadExpression.ValueOf`,
  `src/Torpor.Generators/Mapping/Emission/ColumnReadExpression.cs:77`).
- A criteria projection hands the reader those delegates, indexed by select position. A member with a
  delegate uses it. A member without one (native SQL) reads by type, as today.
- The delegates are **not** put in the column-map cache. Its key is the command text, and two
  mappings of one table could render the same text with other converters.
- A member's type must be the column's type, or its nullable form. An `int` column does not fill a
  `long` member. Names and types are checked before any I/O.

So a column projects as it hydrates: its converter, its enum storage and its `jsonb` metadata. An enum
stored two ways in one factory, which `AliasToBean` over SQL refuses, works here.

A single column reads with the same delegate. `ResultTransformer<T>` and `IProjection<T>` require a
class (`IProjection.cs:28`), so it has its own small materializer. Record structs as DTOs stay
unsupported.

Not projectable, because there is no `Column<TEntity, TValue>` for them: a generated `xmin` version, a
`jsonb` document, and a column that criteria do not allow.

## Decision 3: NULL is never put where the type says it cannot be

A `Column<TEntity, TValue>` does not say whether the column is nullable (`Column.cs:13`).

| Case | Rule |
|---|---|
| `Property(column)` alone, `List` | `IList<TValue>`. A NULL throws, naming the column and `.OrNull()`, for a reference type too |
| `Property(column).OrNull()` | `IList<TValue?>` |
| A DTO member | As `AliasToBean`: a NULL in a non-nullable member throws, naming member and column |
| `[Query]` | Checked at build time (Decision 6) |

`OrNull` is two extension methods with one signature, one for `class` and one for `struct`, in two
static classes. **Probed:** C# picks the right one, with nullable warnings as errors, under Native
AOT.

The error of the DTO reader says "leave the NULLs out in SQL" (`ProjectionShape.cs:54`). For criteria
it must say "filter them with `IsNotNull()`".

## Decision 4: the SQL

```sql
SELECT t0."number" AS "Number", t0."total_amount" AS "TotalAmount"
FROM "orders" AS t0
WHERE "status" = $1 AND "tenant_id" = $2
ORDER BY t0."number" LIMIT $3
```

- A new `ProjectionSelectStatement` holds aliased columns, `distinct`, `where`, order, limit and
  offset. `SelectStatement` holds only column references (`SelectStatement.cs:32`), and
  `JoinSelectStatement` requires a join and has no order. `AliasedColumn` exists.
- **`ORDER BY` must be qualified.** PostgreSQL reads a bare name in `ORDER BY` as an output column
  first. **Probed:** `SELECT "status" AS "number" ... ORDER BY "number"` sorts by `status`. With
  `t0."number"` it sorts by `number`.
- With `Distinct`, PostgreSQL requires each `ORDER BY` expression in the select list. Torpor checks it
  at the terminal, before any I/O.
- `Count` ignores order and paging, as today. Without `Distinct` it runs today's `COUNT(*)`. With it,
  a second new node: `SELECT COUNT(*) FROM (SELECT DISTINCT ...) AS d`. `COUNT(DISTINCT c)` would be
  wrong: **probed**, it gave 3 where the list has 4 rows, one of them NULL.
- `ISqlDialect` gains one `Write` member for each node. Dialect implementers must add them.

## Decision 5: tenancy, hierarchies, paging, locks, tracking

- **Tenancy.** The projection renders through the same `CriteriaRenderContext.Filter`
  (`CriteriaRenderContext.cs:26-27`), so the discriminator and tenant predicates are there, bound in
  the same order. ADR-0013 requires this of any new select. There is no way to leave them out.
- **Hierarchies (ADR-0034).** `Query<CardPayment>()` keeps its discriminator filter. Columns are typed
  by entity, so a sibling's column does not compile. A column of a subtype is NOT NULL for that
  subtype's rows by its mapping, although the table allows NULL.
- **Paging.** `Skip` and `Take` carry over. Torpor adds no order. `Distinct` applies before them.
- **Locks.** After `SetLockMode` other than `None`, `SetProjection` throws (question 4), in both
  session kinds. A locked entity query checks versions (`LockedCriteria.cs:10-18`); a projected row
  has no identity to check. PostgreSQL also refuses `FOR UPDATE` with `DISTINCT` (**probed**).
- **Tracking.** Nothing is tracked and the identity map is not read. Values come from the database.
  A terminal flushes first exactly as an entity query does (ADR-0011, Decision 4). So with
  `FlushMode.Commit` or `Manual`, unflushed changes are not seen. `SetReadOnly` has no effect.
- **`Fetch`** before `SetProjection` throws: there is no entity to fill.
- **Stateless sessions** have the same members and the same SQL. There is nothing extra to build but
  the second implementation of `ICriteria<TEntity>` (`StatelessCriteria.cs:20`).

## Decision 6: `select` in `[Query]`

```csharp
[Query("from o in Orders where o.Status == status select o.Number")]
public partial ValueTask<IList<OrderNumber>> NumbersIn(OrderStatus status);

[Query("from o in Orders orderby o.Number select new OrderSummary(o.Number, o.Status, o.Notes, o.Total.Amount)")]
public partial ValueTask<IList<OrderSummary>> Summaries();
```

- The text reader of #178 refuses any `select` but the range variable
  (`Contexts/Queries/Text/UnsupportedConstructs.cs:47-51`). It would accept three more forms: a member
  path, `new T(...)`, and `new T { Member = path }`. `T` is the return type's row, by name: the text
  has no semantic model. Anonymous types, nested `new` and calls stay refused.
- Constructor arguments go by position to the constructor that ADR-0015 would choose. The generator
  aliases each column with the member's name and writes its own reader, as for `[Sql]`.
- The generated body is the criteria calls of Decision 1. No new runtime path.
- **The `select` clause decides first.** With `select o`, `long` and `bool` still mean count and
  exists. With `select o.Sequence`, a `long` return is that value.
- One row: `ValueTask<T?>` gives `null` for no row. `ValueTask<T>` throws, naming the method.
- **Build-time checks**, which criteria cannot make:

| Id | Reported when |
|---|---|
| TORP0290 | A nullable column goes into a member or return type that is not nullable. A `where` test does not silence it: declare `?` |
| TORP0291 | A member or return type is not the column's type or its nullable form |
| TORP0292 | `new T` does not match the return type, or its arguments do not match the constructor and members of `T` |

- **A signature query returns what it returns today:** the entity, `long` or `bool`. A DTO or a value
  is still refused (TORP0078, TORP0079). Such a method writes `[Query]`.

## Decision 7: joins, later

Joins need, beyond this ADR:

1. A join in the criteria definition (NHibernate's `CreateAlias` and `CreateCriteria`), with edges
   taken from the mapped associations.
2. Aliases on every column of every clause. A criterion is bound to one shape today
   (`Criterion.cs:90`).
3. The tenant and discriminator predicates of **each** joined table.
4. Outer joins, and order and paging on a joined select. `JoinSelectStatement` has inner joins only
   (`JoinSelectStatement.cs:35`).
5. Columns of an outer-joined row typed as nullable.

This ADR helps with (2) by qualifying the select list and `ORDER BY`. A join ADR can add joins to
`ProjectionSelectStatement`. **It waits for #94**, whose slices still change association descriptors
and loading (pull request #179), so that a many-to-many edge is joined like any other.

## Decision 8: aggregates, later

`Sum`, `Min`, `Max`, `Average` and grouping get their own ADR. Reasons:

- The result type is not the column's type (`SUM` of `int` is `bigint`), and over no row it is NULL.
- Grouping needs rules for which columns may be selected, and `HAVING`.
- `[Query]` reserves `group` (ADR-0023, Decision 11), and `[Sql]` covers it.

`Count` is already a terminal, and `Distinct` with `Count` covers NHibernate's `CountDistinct` of one
column. `Projections.Property` and `ProjectionList` leave room for `Projections.Sum` without a change.

## Decision 9: allocation targets

Measured today, per query, for 1, 100 and 1,000 rows of `(text, text?, numeric)` (JIT, .NET 10,
linux-arm64, PostgreSQL 18, synchronous):

| Rows | Hand-written Npgsql reader | `CreateSQLQuery` + `AliasToBean` |
|---|---|---|
| 1 | 2,035 B | 3,021 B |
| 100 | 18,375 B | 19,384 B |
| 1,000 | 162,564 B | 163,731 B |

The difference is about 1 KB per query, with its session, and nearly nothing per row.

Targets, pinned in `Torpor.Allocations.Tests` in Release:

- **Per row:** as the hand-written reader, the result object and its values. No boxing, no array.
- **Per query:** no more than the same `[Sql]` DTO query plus the criteria objects. Their size is
  **not measured**; slice 3 records it and pins it.
- Entity queries allocate what they allocate today.

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|---|
| Result type | `IList`, cast by the caller; `object[]` rows without a transformer | Typed; a list needs a transformer | Types, no boxing |
| Alias | Needed: `AliasToBean` skips a column without one ([source](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Transform/AliasToBeanResultTransformer.cs#L132)) | Defaults to the column's name; an unmatched column throws | A silent empty member is a bug |
| `AliasToBean` | Sets fields and properties by reflection | Constructor and public members, built at build time | Native AOT (ADR-0006) |
| `SetProjection` | Anywhere in the chain ([source](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/CriteriaImpl.cs#L537)); several arguments | Last, one argument | One builder, typed |
| `ProjectionList` | Mutable | Immutable | As all Torpor criteria |
| NULL of a single column | `null` in the list | Needs `.OrNull()` | Nullable reference types |
| Component | Whole component projectable (from general knowledge) | One column at a time | Flat reader |
| Row count | `Projections.RowCount()` | `Count()` | ADR-0011 |

EF Core also tracks nothing when a result holds no entity
([docs](https://learn.microsoft.com/en-us/ef/core/querying/tracking)). Its idea of `select new` is
what `[Query]` takes.

## Alternatives considered

- **Do nothing.** See question 1.
- **Positional DTOs in criteria** (NHibernate's `AliasToBeanConstructor`). The list is built at run
  time, so nothing could check it at build time. Names give better errors.
- **A generic `SetProjection` with a tuple**, `ProjectionList<(OrderNumber, string?)>`. No build step,
  but tuples reach public signatures, and it needs one overload per arity.
- **Expression lambdas** (`o => new { o.Number }`). Excluded by ADR-0038.
- **Columns without aliases, matched by position.** It saves a few bytes of SQL and needs a second
  reader.

## Slices

| # | Work | Exit test |
|---|---|---|
| 1 | `feat(mapping)!`: generated columns carry their name and reader | For a value object, an enum stored as text, a `string` to `string` converter, a `DateTimeOffset?` and a subtype column, the reader returns what hydration returns |
| 2 | `feat(sql)!`: the two nodes and their dialect members | SQL text for alias, `distinct`, qualified order and paging; a PostgreSQL row order where an alias hides a column |
| 3 | `feat(queries)`: `Property`, `OrNull`, `Distinct`, terminals, both session kinds | PostgreSQL scenarios for tenant, subtype filter, paging, distinct count, NULL, locks refused; a Native AOT scenario with a value object and an enum; allocation pins |
| 4 | `feat(queries)!`: `ProjectionList`, `SetResultTransformer`, the reader change | The `string` converter projects the converted value; a wrong name or type fails before I/O; `[Sql]` DTO tests unchanged; allocation pins |
| 5 | `feat(contexts)`: `select` in `[Query]` | Each form renders the SQL of its hand-written criteria; TORP0290 to TORP0292; incremental caching unchanged |

**Work in progress it meets**

- **#178** (`[Query]`, open): slice 5 needs it merged.
- **#93 (ADR-0034).** Slice 5 of that ADR is on `main` (#180). Its slice 7 changes `KnownEntity` and
  `ContextSelection` and lets repositories use hierarchy types (TORP0166 until then). Slice 5 here
  touches the same files. Neither blocks the other.
- **#94 (ADR-0035).** #179 changes `ISession`, `SessionFactory` and the associations. Slices here do
  not need it. Only joins do.
- **#101** (#177, open) edits `PostgreSqlDialect`; slice 2 rebases on it.

## Test plan

- Every row of the tables in Decisions 3 and 6 has a test.
- Both session kinds, sync and async, `List`, `UniqueResult` (none, one, two) and `Count`.
- **Mutations.** Drop the tenant predicate from the projected select: the isolation test fails. Read a
  DTO member by type again: the converter test fails. Unqualify `ORDER BY`: the alias order test
  fails. Count with `COUNT(DISTINCT c)`: the NULL count test fails.
- Native AOT: publish and run slices 3 and 4. A generic method reached through a generic virtual call
  has crashed there before when it called a static abstract member (learning of 2026-12-22).
  `SetProjection<TRow>` is such a method, so its body must not do that.

## Probes

The code was throwaway and is not in the repository.

| Probe | Result |
|---|---|
| Entity read, `AliasToBean` DTO and scalar list over a `string` to `string` converter | `abc`, `cba`, `cba` |
| Allocation, Decision 9 | As the table |
| PostgreSQL 18: alias in `ORDER BY`, `DISTINCT` with order and `FOR UPDATE`, counts over NULL | As Decisions 4 and 5 |
| Stand-ins for `Projections.Property`, `OrNull` and `SetProjection<TRow>`, published with Native AOT (linux-arm64) | Ran, no warning |

**Not verified:** the whole design end to end; the column reader delegates and
`SetResultTransformer` under Native AOT; the allocation of a criteria projection; the NHibernate
component row; how NHibernate treats a fetch or a lock with a projection.
