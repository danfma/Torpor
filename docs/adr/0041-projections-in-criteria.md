# ADR-0041: Projections in criteria and in `[Query]`

- **Status:** Accepted (2026-12-22; owner accepted the recommended answers). Slices 1 to 5 are
  built; see [As built](#as-built)
- **Date:** 2026-12-22
- **Issue:** #99
- **Diagnostics:** TORP0290 to TORP0309 (reserved; TORP0290 to TORP0292 are assigned below)
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md) (SQL AST, projections),
  [ADR-0011](0011-criteria-queries.md) (criteria), [ADR-0013](0013-multi-tenancy.md) (tenancy),
  [ADR-0015](0015-dto-projection-runtime-shape.md) (DTO reader),
  [ADR-0023](0023-session-context-and-repositories.md) (repositories, `[Query]`),
  [ADR-0034](0034-table-per-hierarchy-inheritance.md) (hierarchies),
  [ADR-0038](0038-compiled-linq-queries.md), Decision 6
- **Amends:** ADR-0006, Decisions 1 (two syntax nodes and their two `ISqlDialect` members) and 7,
  and ADR-0015, the projection contract; ADR-0011, which leaves out DTO projections and `DISTINCT`; ADR-0023, Decisions 4 and 8,
  so that `[Query]` may select and return a DTO or a column value
- **Evidence:** code read at `b8d1388`; pull request #178 (`feat/99-query-text`, then open, since
  merged) read at `2d34bd3`; NHibernate 5.7.1 source; throwaway probes ([Probes](#probes))

## Decisions taken by the owner

The owner accepted the seven recommendations on 2026-12-22 ("aceito as recomendações do ADR-0041").
The options stay in the table, so that a later change starts from what was weighed.

**What it is worth today.** A user can already read a DTO with `[Sql]` (ADR-0023 slice 2) or
`CreateSQLQuery`. Or they can load read-only entities (ADR-0032), which reads every column. A
projection in criteria adds three things: names checked by the compiler, the tenant predicate added
by Torpor (`[Sql]` adds none), and conditions that compose. It adds nothing for grouping or joins.

| # | Question | Options | Accepted answer and cost |
|---|---|---|---|
| 1 | Build it now? | (a) Slices 1 to 5. (b) Criteria only, slices 1 to 4. (c) **Not now**: keep `[Sql]` | **(a)**, after #178 merges. Cost: five PRs, three breaking changes (generated columns, dialect interface, projection contract). (c) is honest: it costs a user with column tenancy a hand-written tenant predicate. Triggers to leave (c): such a user asks for a narrow read; a measured hot path pays for columns it does not use; the join ADR starts |
| 2 | How is a projected value converted? | (a) By the column's own conversion. (b) By CLR type, as `AliasToBean` does today. (c) (b), and refuse the columns where it is wrong | **(a)** (Decision 2). (b) silently returns the stored value for some columns. Cost of (a): one reader delegate per generated column, and a breaking change to `IProjection<T>`. (c) is smaller and leaves those columns unprojectable |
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
- The guide does not say this (`docs/guide/queries.md:451`). It should, whatever is decided here.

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
  names the member, as in NHibernate. An internal `ProjectionList<TResult>` already exists
  (`src/Torpor/Sessions/Queries/ProjectionList.cs:11`) and is renamed.
- **The default alias is the generated column's member name** (`Number`, `TotalAmount`,
  `CustomerId`). `Column.Name` is the database name (`Column.cs:41`), so columns gain a second
  property, `MemberName`. A DTO member `Total` needs
  `.Add(Projections.Property(OrderColumns.TotalAmount), nameof(Row.Total))`. `Add` refuses a repeated
  alias, ignoring case. The alias never reaches the SQL (Decision 4).
- **`SetProjection` comes last.** Filters, order and paging are set before it. The projected object
  has only terminals. This keeps one builder chain, not two.
- A list without a transformer has no terminals: there is no `object[]` row.
- A criteria is immutable, so `ProjectionList.Add` returns a new list.
- With no row, `UniqueResult` follows `ISQLQuery.UniqueResult<T>` (`UniqueScalar.cs`): `null`, or a
  throw when `TRow` is a non-nullable value type. A NULL follows Decision 3. A second row throws
  `NonUniqueResultException`.
- **Components** are read one column at a time. A whole component (`o.Total` as `Money`) is not a
  column and cannot be projected here.

## Decision 2: the DTO reader is reused, and columns convert themselves

**Reused:** the generated reader of `AliasToBean<T>()`, its rules for constructors and members
(ADR-0015), its name matching, its NULL errors and TORP0048 to TORP0055.

**Changed:**

- Each generated column gets a second delegate beside its binder: `read(reader, ordinal)`. It is the
  non-NULL expression that entity hydration uses (`ColumnReadExpression.ValueOf`,
  `src/Torpor.Generators/Mapping/Emission/ColumnReadExpression.cs:77`), so `<Stem>Columns` also needs
  the `FromProvider` helper that persistence classes have. `Column.Generated` and
  `TextColumn.Generated` take the member name and the delegate.
- `SetResultTransformer` builds the `ProjectionColumnMap` once, from the alias list, with today's
  resolver. It does not use the column-map cache. That cache is keyed by command text, stops at 64
  entries (`ColumnMapCache.cs:40`), and criteria make many texts. So names fail before any I/O.
- The delegates travel in their own type, `ProjectionColumnReaders`, keyed by member. It has a valid
  `None`, which native SQL passes: there the map exists only after the result header arrives.
  `ProjectionColumnMap` stays ordinals only.
- The type also answers `IsNone` (native SQL). `Validate` calls `EnsureMember<TMember>(member)` to
  refuse a member whose column has another type, and to skip a member without a column. Generated
  code uses `IsNone` to choose the text of the NULL error (Decision 3).
- **Amended** (the owner, 2026-12-23): `Has(member)`, whether a column fills the member, is
  internal. Only the type itself asks it.
- The contract becomes `Validate(ValueConversions, ProjectionColumnReaders)` and
  `Read(reader, columns, readers, conversions)`. Generated code asks
  `readers.TryGet<TMember>(member, out var read)` and reads by type only when `IsNone`.
- A member with a delegate is checked against it: the column's type, or its nullable form. An `int`
  column does not fill a `long` member. With `None`, members are checked against the registry as
  today. In criteria, a member that no column fills is not checked at all.
- **A hand-written `IProjection<T>`** may ignore the delegates, and would then return stored values.
  So criteria refuse it unless it declares `static virtual bool UsesColumnReaders` as `true` (default
  `false`; the generator writes `true`). This is the implementer's promise, which Torpor cannot check,
  and its documentation says so. Native SQL accepts any projection, as today.

So a column projects as it hydrates: its converter and its enum storage. An enum stored two ways in one factory, which `AliasToBean` over SQL refuses, works here.

A single column reads with the same delegate. `ResultTransformer<T>` and `IProjection<T>` require a
class (`IProjection.cs:28`), so it has its own small materializer. Record structs as DTOs stay
unsupported.

Not projectable, because there is no `Column<TEntity, TValue>` for them: a generated `xmin` version, a
`jsonb` document (`JsonColumn` is another type), and a column that criteria do not allow.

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
SELECT "number", "total_amount"
FROM "orders"
WHERE "status" = $1 AND "tenant_id" = $2
ORDER BY "number" LIMIT $3
```

- **No SQL aliases.** Torpor built the select list, so it knows each column's position. The statement
  is today's `SelectStatement` with fewer columns.
- `Distinct` needs a complete new node, `DistinctSelectStatement`, with its own table, columns,
  `where`, order and paging. It cannot wrap a `SelectStatement` as the lock does: `DISTINCT` goes
  inside its text. The dialect shares the common body between the two.

  ```sql
  SELECT DISTINCT "status" FROM "orders" WHERE "tenant_id" = $1 ORDER BY "status" LIMIT $2
  ```

  PostgreSQL then requires each `ORDER BY` expression in the select list (**probed**). `List` and `UniqueResult` check it
  before any I/O; `Count` ignores the order.
- `Count` ignores order and paging, as today. Without `Distinct` it runs today's `COUNT(*)`. With it,
  a second new node, which wraps the first: `SELECT COUNT(*) FROM (SELECT DISTINCT ...) AS d`. `COUNT(DISTINCT c)` would be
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
- **Implementations.** `ICriteria<TEntity>` has three. `LockedCriteria.SetProjection` throws.
  `SessionCriteria` and `StatelessCriteria` (which throws too when it holds a lock) hand over to
  **one** projected implementation over `CriteriaCommandBuilder`, which already takes an
  `IQueryOrigin`.

## Decision 6: `select` in `[Query]`

```csharp
[Query("from o in Orders where o.Status == status select o.Number")]
public partial ValueTask<IList<OrderNumber>> NumbersIn(OrderStatus status);

[Query("from o in Orders orderby o.Number select new OrderSummary(o.Number, o.Status, o.Notes, o.Total.Amount)")]
public partial ValueTask<IList<OrderSummary>> Summaries();
```

- Before slice 5, the text reader of #178 refused any `select` but the range variable. This decision
  made it accept three more forms (see [As built](#as-built), Slice 5): a member
  path, `new T(...)`, and `new T { Member = path }`. `T` is the return type's row, by name: the text
  has no semantic model. Anonymous types, nested `new` and calls stay refused.
- Constructor arguments go by position to the constructor that ADR-0015 would choose. The generator
  gives each column the member's name as its alias and writes its own reader, as for `[Sql]`.
- The generated body is the criteria calls of Decision 1. No new runtime path.
- **The `select` clause decides first.** With `select o`, `long` and `bool` still mean count and
  exists. With `select o.Sequence`, a `long` return is that value.
- A query that projects and takes an `Association<TEntity>` parameter is refused at build time
  (TORP0077), as a count query is: there is no entity to fill.
- One row: `ValueTask<T?>` gives `null` for no row. `ValueTask<T>` throws, naming the method.
- **Build-time checks**, which criteria cannot make:

| Id | Reported when |
|---|---|
| TORP0290 | A nullable column goes into a member or return type that is not nullable. A `where` test does not silence it: declare `?` |
| TORP0291 | A member or return type is not the column's type or its nullable form |
| TORP0292 | `new T` does not match the return type, or its arguments do not match the constructor and members of `T` |

- **A signature query returns what it returns today:** the entity, `long` or `bool`. A DTO or a value
  is still refused (TORP0078). Such a method writes `[Query]`.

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

This ADR adds no alias to the SQL, so it solves none of these. **The join ADR waits for #94**, whose
slices still change association descriptors and loading (pull request #179), so that a many-to-many
edge is joined like any other.

## Decision 8: aggregates, later

`Sum`, `Min`, `Max`, `Average` and grouping get their own ADR. Reasons:

- The result type is not the column's type (`SUM` of `int` is `bigint`), and over no row it is NULL.
- Grouping needs rules for which columns may be selected, and `HAVING`.
- `[Query]` reserves `group` (ADR-0023, Decision 11), and `[Sql]` covers it.

`Count` is already a terminal. `Distinct` with `Count` replaces NHibernate's `CountDistinct` of one
column, but counts NULL as one value: add `IsNotNull()` to get NHibernate's number.
`Projections.Property` and `ProjectionList` leave room for `Projections.Sum`.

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
- **Per query:** the same `[Sql]` DTO query plus the criteria objects and the column map. Their size
  is **not measured**; slices 3 and 4 record it and pin it.
- Entity queries allocate what they allocate today.

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|---|
| Result type | `IList`, cast by the caller; `object[]` rows without a transformer | Typed; a list needs a transformer | Types, no boxing |
| Alias | Needed: `AliasToBean` skips a column without one ([source](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Transform/AliasToBeanResultTransformer.cs#L132)) | Defaults to the column's member name; an unmatched column throws | A silent empty member is a bug |
| `AliasToBean` | Sets fields and properties by reflection | Constructor and public members, built at build time | Native AOT (ADR-0006) |
| `SetProjection` | Anywhere in the chain ([source](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Impl/CriteriaImpl.cs#L537)); several arguments | Last, one argument | One builder, typed |
| `ProjectionList` | Mutable | Immutable | As all Torpor criteria |
| NULL of a single column | `null` in the list | Needs `.OrNull()` | Nullable reference types |
| Component | Whole component projectable (from general knowledge) | One column at a time | Flat reader |
| Row count | `Projections.RowCount()` | `Count()` | ADR-0011 |
| Distinct count | `CountDistinct`, skips NULL | `Distinct` then `Count()`, counts it | It equals the length of the list |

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
- **SQL aliases, matched by the header as in native SQL.** A bare name in `ORDER BY` means the output
  column first (**probed**: an alias hid a table column and changed the order). It would need qualified
  order nodes, a PostgreSQL limit on alias length, and the text-keyed cache.

## Slices

| # | Work | Exit test |
|---|---|---|
| 1 | `feat(mapping)!`: generated columns carry their member name and reader | For a value object, an enum stored as text, a `string` to `string` converter, a `DateTimeOffset?` and a subtype column, the reader returns what hydration returns |
| 2 | `feat(sql)!`: the two nodes and their dialect members | SQL text for `distinct` with order and paging, and for the distinct count, run on PostgreSQL |
| 3 | `feat(queries)`: `Property`, `OrNull`, `Distinct`, terminals, both session kinds | PostgreSQL scenarios for tenant, subtype filter, paging, distinct count, NULL, locks refused; a Native AOT scenario with a value object and an enum; allocation pins |
| 4 | `feat(queries)!`: `ProjectionList`, `SetResultTransformer`, the `IProjection` change | The `string` converter projects the converted value; an enum stored two ways projects; a wrong name or type, and a hand-written projection, fail before I/O; `[Sql]` DTO tests unchanged; Native AOT scenario; allocation pins |
| 5 | `feat(contexts)`: `select` in `[Query]` | Each form renders the SQL of its hand-written criteria; TORP0290 to TORP0292; incremental caching unchanged |

**Work in progress it meets**

- **#178** (`[Query]`, merged): slice 5 builds on it.
- **#93 (ADR-0034).** Slice 5 of that ADR is on `main` (#180). Its slice 7 changed `KnownEntity` and
  `ContextSelection` and lets repositories use hierarchy types. Slice 5 here touches the same
  files.
- **#94 (ADR-0035).** #179 changes `ISession`, `SessionFactory` and the associations. Slices here do
  not need it. Only joins do.
- **#101** (#177, open) edits `PostgreSqlDialect`; slice 2 rebases on it.

## Test plan

- Every row of the tables in Decisions 3 and 6 has a test.
- Both session kinds, sync and async, `List`, `UniqueResult` (none, one, two) and `Count`.
- **Mutations.** Drop the tenant predicate from the projected select: the isolation test fails. Read a
  DTO member by type again: the converter test fails. Accept a hand-written projection: its refusal
  test fails. Count with `COUNT(DISTINCT c)`: the NULL count test fails.
- Native AOT: publish and run slices 3 and 4. A generic method reached through a generic virtual call
  has crashed there before when it called a static abstract member (learning of 2026-12-22).
  `SetProjection<TRow>` and `SetResultTransformer<TResult>` are such methods: their bodies must not do
  that, and slice 4 probes its shape first.

## Probes

The code was throwaway and is not in the repository.

| Probe | Result |
|---|---|
| Entity read, `AliasToBean` DTO and scalar list over a `string` to `string` converter | `abc`, `cba`, `cba` |
| Allocation, Decision 9 | As the table |
| PostgreSQL 18: alias in `ORDER BY`, `DISTINCT` with order and `FOR UPDATE`, counts over NULL | As Decisions 4 and 5 and the alternatives say |
| Stand-ins for `Projections.Property`, `OrNull` and `SetProjection<TRow>`, published with Native AOT (linux-arm64) | Ran, no warning |

**Not verified:** the whole design end to end; `SetResultTransformer` under Native AOT (the column
reader delegates were probed later, see [As built](#as-built)); a map built from aliases; the allocation of a criteria
projection; the NHibernate component row; how NHibernate treats a fetch or a lock with a projection.

## As built

Slices 1 to 5 (2026-12-23). The points below are **decided by the implementation, not confirmed by
the owner**, except those listed here; each takes the narrower public API.

**Confirmed as public by the owner, 2026-12-23:** `NullableReferenceProjections`,
`NullableValueProjections` (with `OrNull`), `ProjectionColumnReaders.EnsureMember<TMember>` and
`ProjectionShape.NullInProjectedMember`. The owner also made
`ProjectionColumnReaders.Has` internal (Decision 2, amended).

**Slice 1**

- `Column<TEntity, TValue>.MemberName` is public. The reader delegate is internal: only the runtime
  reads rows with it. `Generated` takes it, so it is visible there.
- The reader is the non-NULL read of hydration. The caller decides NULL first.
- The persistence and columns classes call a converter through `__FromProvider` and `__ToProvider`,
  so that fields named `_fromProvider` and `_toProvider` do not collide. A field that maps to one of
  those member names, as `<__FromProvider>k__BackingField` does, is refused (TORP0040).
- **Probed** under Native AOT (linux-arm64, .NET 10, PostgreSQL 18), before the code: static
  readers that call a converter's static abstract member through a generic helper, invoked from a
  generic virtual method over value and reference row types. No IL warning, and the values were
  right.

**Slice 2**

- The count node is `DistinctCountStatement`, made by `DistinctCountStatement.Of(select)`.
- It refuses a select with an order or paging. A count has neither, as `CountStatement`, and
  wrapping a paged select would count the page.
- Its alias is written `AS d`, unquoted.

**Slice 3**

- `Projections.Distinct` takes a projection, as NHibernate's does:
  `Distinct(Property(column))`. It composes with `OrNull` in either order.
- The two `OrNull` classes are `NullableReferenceProjections` and `NullableValueProjections`.
- A lock, a `Fetch` and a column of another mapping throw `InvalidOperationException` in
  `SetProjection`. A distinct criteria sorted by a column it does not select throws it from `List`
  and `UniqueResult`, sync and async, before any command; `Count` ignores the order.
- `Property` gives the same projection for a column on every call, kept in the column, and `OrNull`
  keeps what it made on the projection it was called on. A generated `[Query]` that selects a value
  therefore allocates no projection after its first run.
- `UniqueResult` with no row follows Decision 1: `null`, or a throw for a non-nullable value type.
- **Measured** (scripted driver, .NET 10 and 11, linux-arm64, pinned in
  `ProjectionAllocationTests`): a row allocates what a hand-written reader of it allocates, and an
  empty query, with its stateless session, about 2.5 KB more than reading the reader by hand.
- An entity query allocates what it did before these slices (measured, stateless and tracked, on
  .NET 10 and 11): the paged selects keep the shape once, and a projected criteria asks its session
  for the value conversions, so no criteria holds a reference to them.

**Slice 4**

- **Probed** under Native AOT (linux-arm64, .NET 10) before the code: `SetResultTransformer<TResult>`
  as a generic virtual method that calls a virtual method of the transformer, which alone calls the
  projection's static members and builds the reader over column delegates for value and enum types.
  No IL warning, right values. Decision 2's shape holds.
- `ProjectionColumnReaders` is in `Torpor.Sql`, beside `ProjectionColumnMap`. Its public members are
  `None`, `IsNone`, `TryGet<TMember>` and `EnsureMember<TMember>`, which `Validate` calls; `Has` is
  internal (Decision 2, amended). Generated code calls `IsNone`, `TryGet` and `EnsureMember`; `None`
  has no generated caller. `TryGet<TMember>` matches the column's type exactly, not a base type of
  it.
- Generated `Read` reads a member by its type whenever `TryGet` gives false, not only when
  `IsNone`. `Validate`, which runs first, is what refuses a column of another type.
- `OrNull` has no effect on a projection added to a list: the member says whether a NULL is allowed.
- `ProjectionShape.NullInProjectedMember` is the NULL error of a criteria ("filter the NULLs with
  IsNotNull()"); native SQL keeps `NullInMember`.
- A member whose column has another type throws `InvalidOperationException`.
- `Projections.Distinct` over a list returns a list. A distinct projection passed to `Add` throws
  `ArgumentException`; `SetProjection` of an empty list throws `InvalidOperationException`.
- The internal materializer `ProjectionList<TResult>` is now `ProjectionRows<TResult>`.
- A list's rows allocate what a hand-written reader of them allocates. What an empty query of one
  column allocates over a hand-written reader is pinned in `ProjectionAllocationTests`.

**Slice 5**

- The reading of `select` is `QuerySelection` in the query model; `SelectionBinder` checks it, and
  the generated body is the criteria calls of Decision 1.
- The written type of `new` is compared with the return type by name, simple or qualified, without
  type arguments. The written name is put together from its tokens, so the spaces and line breaks
  between them do not count.
- The two forms of `new` are not mixed: `new T(...) { ... }` is refused (TORP0092), as are an empty
  `new T()`, named arguments, a call, arithmetic and a nested `new`.
- An initializer names settable or `init` properties only. A constructor parameter without a
  default is filled by position, unless it is also a `required` property, which an initializer sets
  by name.
- `new` of a mapped entity is TORP0292: `select o` reads entities.
- With more values by position than the constructor has parameters, TORP0292 names the way out: the
  initializer, or that none can fill the class, when a member is outside the constructor, and
  otherwise to pass only the parameters. The initializer it suggests names every member when the
  values outnumber the members it would name, as in a class without constructor parameters, and
  says to leave out what no member takes.
- A list of nullable rows with a `new` is TORP0078: a `new` always creates its row.
- A `ValueTask<T>` of one value selects without `OrNull`, so a NULL in a column mapped NOT NULL
  throws there as it does in a list and in an entity read. It throws naming the method for no row.
  For a value type the body adds `Take(2)`, reads the list and takes its only element, so it reads
  two rows at most; a second throws `NonUniqueResultException`, and each call allocates the list.
  Its SQL therefore ends in a `LIMIT`. A reference type keeps `UniqueResult`.
- A `ValueTask<T?>` over a column mapped NOT NULL still reads a NULL as `null`, as no row does.
- `select` of a component, a generated `xmin` or a `jsonb` document gets the message of a
  comparison on it (TORP0082).

**With paging and functions (ADR-0023, Amendment 5 and Decision 9)**

- A `[Query]` with a `select` takes a `Page` when it returns a list. A page on one selected value,
  `long` and `bool` included, is TORP0077.
- A function in a `select` or in a `new` argument is TORP0092, and its message names the way out.

**Limits**

- A criteria projection, one or a list, takes columns and not functions:
  `Projections.Property(Functions.Lower(column))` fails with CS0411, which names no way out. A
  member that did would be public API that no ADR foresees; it waits for the owner.

**Open notes, to be taken up with the aggregates** (not built)

- One representation of a column in `Projection` and `ProjectionList`.
- `RowsRead` and the result shape computed once in the binder (`QueryReturn.ShapeFor`).
- One place that splits what `DtoReading` finds into refusals and warnings, for `[Sql]` and
  `[Query]`.
