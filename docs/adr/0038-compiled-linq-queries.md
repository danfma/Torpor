# ADR-0038: LINQ queries compiled at build time

- **Status:** Proposed
- **Date:** 2026-12-22
- **Issue:** #99
- **Diagnostics:** TORP0230 to TORP0259 (reserved; TORP0230 to TORP0236 designed below, none
  allocated in code)
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md) (SQL AST, projections),
  [ADR-0011](0011-criteria-queries.md) (criteria), [ADR-0013](0013-multi-tenancy.md) (tenant
  predicate), [ADR-0014](0014-compiled-linq.md) (the deferred LINQ design),
  [ADR-0017](0017-fetch-strategies.md) (`Fetch`),
  [ADR-0023](0023-session-context-and-repositories.md) (repositories, `[Sql]`, the designed and
  unbuilt `[Query]`), [ADR-0034](0034-table-per-hierarchy-inheritance.md) (subtype filter),
  [ADR-0037](0037-jsonb-criteria-queries.md) (`jsonb` paths)
- **Would amend, if accepted and built:** ADR-0023 Decision 8 (`[Query]` names a C# method instead
  of holding text). It would close ADR-0014.
- **Evidence:** code read at `875e020e`; four throwaway probes on SDK 11.0.101, Apple M1 Pro
  ([Probes](#probes)); external sources linked where they are used.

## Decisions for the owner

**What it is worth today.** Little. LINQ syntax adds no query that Torpor cannot already run. What
users miss is joins, projections and grouping in typed queries, and those are missing from the
*criteria runtime*. A LINQ front end built now could only say `where` and `orderby`, which criteria
already say. `[Sql]` methods already cover joins, projections and grouping, with table and column
names checked at build time. No user has asked for LINQ in the notes and issues I read.

| # | Question | Options | Recommendation | Cost |
|---|---|---|---|---|
| 1 | Build LINQ now? | (a) no; (b) yes, slices 2 and 3; (c) close #99 as won't do | **(a) Do not build it now.** Keep #99 open with the triggers below | None. Users keep writing criteria or `[Sql]` |
| 2 | Give criteria `&`, `\|` and `!` now? | (a) yes; (b) no | **(a).** NHibernate has them. `a && (b \|\| c)` replaces nested `Restrictions` calls | Slice 1: about 30 runtime lines. `if (criterion)` starts to compile (Decision 5) |
| 3 | If LINQ is built, by which mechanism? | (a) a C# *template method* named by `[Query]`; (b) the query text of ADR-0023; (c) interceptors | **(a).** The C# compiler checks the types, and rename and completion work. This replaces the text form you chose in ADR-0023 | The query's parameters are declared twice. More generator work per edit than (b) |
| 4 | Keep both `[Query]` forms? | (a) one form; (b) text and template | **(a).** Two spellings of one thing are two binders to maintain | The text form is dropped before it exists |
| 5 | Null semantics of `!=` and `!` on a nullable column | (a) SQL's, with a warning; (b) add `OR ... IS NULL`, as EF Core does; (c) SQL's, silent | **(a).** The same SQL as criteria, and no surprise | One warning to write and to document |
| 6 | What comes first for joins and projections? | (a) projections in criteria, then joins; (b) the LINQ front end | **(a).** Both help every user, with or without LINQ | A separate ADR amending ADR-0011 |

**Triggers that change the answer to question 1.** Any one is enough to reopen it:

- A real project has ten or more repository methods that only filter and order one table, written by
  hand over `Query()` or as `[Sql]`. The count is my proposal; choose another if you prefer.
- Criteria have projections and one join, and users ask for a shorter way to write them.
- C# lets an interceptor replace an argument or read captured values. That reopens Decision 2, not
  only the timing.

## Context

### Why ADR-0014 was deferred

ADR-0014 wanted `session.Query<Order>().Where(o => o.Status == status)`. An interceptor replaces the
*call*, but its arguments have already been evaluated. Generated code receives a delegate or an
expression tree and cannot name the local `status`. The only ways to read it were reflection over
the closure, names invented by the compiler, or expression trees. All three were refused.

### What changed since

| Fact | Then | Now |
|---|---|---|
| Interceptors | Stable, call target only | The same. The Roslyn spec says "stable support in .NET 9.0.2xx SDK and later", which covers the .NET 10 and 11 SDKs, and that interception happens "after lowering of the receiver and arguments is completed" ([spec](https://github.com/dotnet/roslyn/blob/main/docs/features/interceptors.md)). I found no proposal for argument interception; the search was not exhaustive |
| A place for named queries | None | Partial query methods on repositories (ADR-0023, slices 1 and 2 shipped). A method's parameters have names, so **captures are no longer needed** |
| `[Query("from o in ...")]` | Not designed | Designed in ADR-0023 Decision 8. Not built: the pipeline registers only `SignatureQueryKind` and `SqlQueryKind` (`src/Torpor.Generators/Contexts/ContextPipeline.cs:40`) |
| Join syntax | None | `JoinSelectStatement` (ADR-0035): inner joins only, with no order, limit, grouping or aggregate (`src/Torpor/Sql/Syntax/JoinSelectStatement.cs:10-38`). Criteria do not use it |

So the capture problem is solved by *where the query lives*, not by a new compiler feature.

### What LINQ gives that criteria do not

| Gap | Is it syntax or runtime? | Cheapest way to close it |
|---|---|---|
| Familiar operators (`&&`, `\|\|`, `!`) | Syntax | Operators on `Criterion<TEntity>`: slice 1 |
| Familiar comparisons (`o.Status == status`) | Syntax | A LINQ front end. Operators on `Column` are a trap (Decision 5) |
| Projection to a record | Runtime | Criteria projection with NHibernate's names: `SetProjection(...)`, then the existing `SetResultTransformer(Transformers.AliasToBean<T>())` and its build-time reader |
| Join | Runtime | Criteria over `JoinSelectStatement`, once it has order and paging |
| Grouping and aggregates | Runtime | New AST nodes. Until then, `[Sql]` |

**Criteria can close every runtime gap more cheaply than LINQ, because LINQ needs the same runtime
work first.** ADR-0023 Decision 11 set the rule: a translator never offers what criteria lack,
because that would create a second query model. This ADR keeps it.

`SetProjection` and `SetResultTransformer` are both on NHibernate's `ICriteria`
([source, 5.7.1](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/ICriteria.cs)).
Torpor columns have no common base type without `TValue`
(`src/Torpor/Sessions/Queries/Criteria/Column.cs:13`), so a list of mixed columns needs one. That
belongs to the ADR of question 6.

### Prior art: EF Core precompiled queries

EF Core finds LINQ queries in the source and generates interceptors that hold the final SQL and the
row reader. A design-time tool does it (`dotnet ef dbcontext optimize --precompile-queries`, or an
MSBuild package at publish), not a source generator.

- **State.** The documentation still says "highly experimental" and "not yet suited for production
  use" ([docs](https://learn.microsoft.com/en-us/ef/core/performance/nativeaot-and-precompiled-queries),
  updated 2026-06-24).
- **Dynamic queries are not supported.** A query must be one expression, from the root to the
  terminal call. Under Native AOT any other query fails at **run time**, with "Query wasn't
  precompiled and dynamic code isn't supported with NativeAOT"
  ([`QueryNotPrecompiled`, v11.0.0](https://github.com/dotnet/efcore/blob/v11.0.0/src/EFCore/Properties/CoreStrings.resx)).
  The generator that would warn during the build is still open
  ([#32727](https://github.com/dotnet/efcore/issues/32727)).
- **Other limits.** No `from ... select` syntax, and no value converters with captured state (both
  in the docs above). General support for value converters is still tracked in
  [#33541](https://github.com/dotnet/efcore/issues/33541).
- **Captured values.** The interceptor receives the expression tree and reads each value with
  `Expression.Lambda(...).Compile(preferInterpretation: true)`
  ([generator, v11.0.0, line 886](https://github.com/dotnet/efcore/blob/v11.0.0/src/EFCore.Design/Query/Internal/PrecompiledQueryCodeGenerator.cs#L886)).
  This is the run-time expression compilation that #99 forbids.

The lesson is not that build-time LINQ is impossible. EF Core must accept any `IQueryable`, anywhere.
Torpor can choose a place where the hard cases do not exist.

## Decision 1: do not build a LINQ front end now

Slice 1 is worth doing on its own. The rest of this ADR fixes *which* design is built if a trigger
fires, so that ADR-0023 slice 3 is not started with another one by accident.

## Decision 2: if built, `[Query]` names a template method

```csharp
public sealed partial class OrderRepository
{
    [Query(nameof(LargeOrdersQuery))]
    public partial ValueTask<IList<Order>> LargeOrders(
        OrderStatus status, decimal minimum, CancellationToken cancellationToken = default);

    private static QueryRows<Order> LargeOrdersQuery(
        QueryRows<Order> orders, OrderStatus status, decimal minimum) =>
        from o in orders
        where o.Status == status && o.Total.Amount > minimum
        orderby o.PlacedAt descending
        select o;
}
```

The generator reads the template with Roslyn's semantic model and implements the partial method with
the criteria calls a user would write:

```csharp
session.Query<Order>()
    .Where(Restrictions.And(OrderColumns.Status.Eq(@status), OrderColumns.TotalAmount.Gt(@minimum)))
    .OrderBy(OrderColumns.PlacedAt.Desc())
    .ListAsync(@cancellationToken);
```

- **The template is never called.** `QueryRows<T>` (proposed name, in `Torpor.Contexts`) has no public
  constructor, and every member throws `NotSupportedException`. It has the methods the C# query
  pattern needs, with `Func<>` parameters. No expression tree is ever built.
- **A template** is a `static`, expression-bodied method of the same repository class. It takes
  `QueryRows<T>`, then the value parameters of the partial method, with the same names and types. It
  returns `QueryRows<T>`.
- **Method syntax works too:** `orders.Where(o => ...)` and `from o in orders where ...` are the same
  operations to the compiler.
- **Results** are those of ADR-0023 Decision 4: a list, zero or one, exactly one, a count, or exists.

### The mechanisms compared

| | Interceptors on `Where(o => ...)` | `[Query("text")]` (ADR-0023) | `[Query(nameof(Template))]` | Operators on criteria (slice 1) |
|---|---|---|---|---|
| Types checked by the C# compiler | yes | no, by Torpor's binder | **yes** | yes |
| Completion, rename, nullable warnings | yes | no | **yes** | yes |
| Captured variables | **blocked** | parameters | parameters | ordinary C# |
| Needs from the user's project | `InterceptorsNamespaces`, which our package already sets (`src/Torpor/build/Torpor.targets`), and the generator in every calling project | nothing | nothing | nothing |
| Private field without a getter | not reachable | reachable | not reachable | reachable |
| `<` on a value object without operators | not C# (CS0019) | reachable | not C# (CS0019) | `Lt` |
| Declared once | yes | yes | no, parameters twice | yes |

The two "not reachable" rows are the real price of the template. A domain that hides its fields needs
a getter, or stays with criteria.

**Why not interceptors with expression trees**, reading the captured field without compiling? I
tried it. On the AOT binary, *building* the tree for `o.Total.Amount > minimum` throws
`InvalidOperationException` ("The binary operator GreaterThan is not defined for the types
'System.Decimal' and 'System.Decimal'"), and the publish step reported no warning about it.
Comparisons on an enum, `Guid`, `int`, `DateTimeOffset?` and a record struct worked. The cost is also
high: 984 B and about 3.8 µs to build one enum comparison, against 48 B and 18 ns for the criteria
leaf.

`[UnsafeAccessorType]` (.NET 10) might name a closure class by string (not probed), but the string would be a name the C#
compiler invents. ADR-0014 refused that, and the reason still holds.

## Decision 3: the hard cases

A query that cannot be translated is **always a build error**. Its method gets a body that throws,
as other refused queries do today (ADR-0023 Decision 4). There is no run-time fallback and no
filtering in memory.

| Case | What happens |
|---|---|
| **Captured variables** | There are none: a value is a parameter of the template. A field, a property of the repository or a static member is TORP0233; the message says to pass it as a parameter. Constants and enum members are accepted |
| **Conditional `Where`** | A template is one expression, so an `if` is TORP0230 and `flag ? a : b` is TORP0231. The answer is composition: a `[Query]` method may return `ICriteria<Order>`, and the caller adds `Where` to it under any condition. That works because criteria render at run time |
| **Query split across methods** | A template that calls another template is TORP0231 in the first version. Returning `ICriteria<T>` covers reuse. Inlining can come later, since the source is in the same assembly |
| **Unknown method or operator** | TORP0231 on the smallest expression. The message lists what is supported and points to `[Sql]` |
| **Generated names in a template** (`OrderColumns`, `OrderAssociations`) | A generator does not see its own output, so they have no type while the template is read: TORP0231. Templates use domain members only |

```csharp
[Query(nameof(DraftsQuery))]
public partial ICriteria<Order> Drafts(CustomerId customer);   // composable: no I/O, no ValueTask

var query = repository.Drafts(customer);
if (since is { } date) query = query.Where(OrderColumns.PlacedAt.Ge(date));
```

## Decision 4: the first operator subset and its meaning

**Accepted:** `from`, `where` (repeated means AND), `orderby` with `descending`, `select o`; `==`,
`!=`, `<`, `<=`, `>`, `>=` between a mapped member and a value, either way round; `&&`, `||`, `!`;
`== null` and `!= null`; `values.Contains(o.Member)`; `Skip`, `Take`, and `Fetch(o => o.Lines)`.
**Refused at first:** everything else, including string functions (ADR-0023 slice 4 owns them).

| Topic | Rule |
|---|---|
| **Members** | A property resolves to the mapped member of the same name and type: `o.Status` is the field `_status`, and `o.Total.Amount` is a component leaf. `o.CustomerId` is the reference's key. No match is TORP0232. The generator trusts that the getter returns the field, because it cannot read a getter's body in another assembly |
| **Nulls** | SQL's three-valued logic, as criteria. `o.CustomerId != customer` is true in C# when the order has no customer, but SQL drops that row. So `!=` and `!` over a nullable column is a **warning, TORP0234**, unless the same expression tests that column for null. EF Core adds the null check instead ([docs](https://learn.microsoft.com/en-us/ef/core/querying/null-comparisons)) |
| **Nullable parameters** | Refused, as in ADR-0023 Decision 4: `column = NULL` is never true |
| **Enums and converted values** | Bound by the column's own converter, because the output is a criteria call. `==` on a value object means equality of the stored value, even if the type defines `==` in another way. `<` on an enum stored as text would compare text, so it is TORP0231 |
| **Whole component** (`o.Total == total`) | TORP0082, naming its members, as today |
| **Tenant filter** | Added by the criteria when it renders (`src/Torpor/Sessions/Queries/Criteria/CriteriaRenderContext.cs:21-34`). The template cannot remove it |
| **Subtype filter (TPH)** | `QueryRows<CardPayment>` becomes `Query<CardPayment>()`, and ADR-0034 slice 4 adds the discriminator. `o is CardPayment` on the root is TORP0231 until that ADR's open question 7 is answered |
| **`jsonb` paths** | Not in the first version. ADR-0037 already has typed paths in criteria |
| **Fetch** | `Fetch(o => o.Lines)`, the name NHibernate's LINQ uses. It becomes `ICriteria.Fetch` and runs as a second statement |
| **Tracking and flush** | Entities are tracked and `FlushMode.Auto` flushes first, as any criteria. Projections are not tracked |
| **Lock and read-only mode** | Not in the template. Return `ICriteria<T>` and call `SetLockMode` or `SetReadOnly` |
| **Projection to a record** | `select new OrderRow(o.Number, o.Total.Amount)`, only after criteria have projections. A nullable column into a non-nullable parameter is already a C# warning, because the compiler sees the domain types |
| **Join** | `join c in customers on o.CustomerId equals c.Id`, only along a mapped reference (TORP0236), only after criteria have joins |
| **Grouping** | Not planned. Use `[Sql]` |

**Diagnostics.** All are errors except TORP0234.

| Id | Rule |
|---|---|
| TORP0230 | The template is missing or has the wrong shape |
| TORP0231 | The expression is not supported |
| TORP0232 | The member is not mapped |
| TORP0233 | The value is not a parameter or a constant |
| TORP0234 | Warning: SQL and C# treat null differently here |
| TORP0235 | The projection cannot be read (with projections) |
| TORP0236 | The join does not follow a mapped reference (with joins) |

TORP0079, TORP0082 and TORP0087 are reused. If the text form is dropped, TORP0089 to TORP0092 are
never allocated. TORP0237 to TORP0259 stay reserved.

## Decision 5: `&`, `|` and `!` on `Criterion<TEntity>`, and nothing on `Column`

NHibernate's `AbstractCriterion` defines `&`, `|`, `!`, `true` and `false`
([source, 5.7.1, lines 49-90](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Criterion/AbstractCriterion.cs#L49-L90)).
Torpor adds the same five, so `&&` and `||` work:

```csharp
// today
.Where(Restrictions.And(
    OrderColumns.Status.Eq(status),
    Restrictions.Or(OrderColumns.TotalAmount.Gt(minimum), OrderColumns.Notes.IsNotNull())))

// slice 1
.Where(OrderColumns.Status.Eq(status)
    && (OrderColumns.TotalAmount.Gt(minimum) || OrderColumns.Notes.IsNotNull()))
```

- `true` and `false` both return `false`, as in NHibernate. That makes `&&` and `||` evaluate both
  sides. The side effect is that `if (criterion)` compiles and never enters. NHibernate has the same
  hole; the documentation must say so.
- **No `==` or `<` on `Column<TEntity, TValue>`.** In the probe, `Status == 1` works, but
  `Status == null` on an `int` column silently becomes a *reference* comparison and gives `bool`.
  `Where` then refuses to compile, with an error that does not mention `IsNull()`. `Eq` and `IsNull`
  stay the only spelling.

## Decision 6: generator cost in the IDE

A new query kind joins the existing context pipeline, which is triggered by `[Aggregate]`. The
transform runs again after every edit in the project. What it returns is compared by value, so
unchanged queries write no file.

Probe: 200 queries in 20 files plus 1,000 other files; one unrelated file edited 25 times; three runs
under heavy machine load. **Allocation is the reliable number. CPU time is only an order of
magnitude.**

| Front end | Allocated per edit | CPU per edit (median of each run) | A comment typed above the queries of one file |
|---|---|---|---|
| Text, parsed only | 2.4 MB | 34 to 42 ms | rewrites nothing |
| Template, semantic model | 11.3 MB | 84 to 163 ms | rewrites nothing |
| Interceptors, 20,000 other `Where`/`OrderBy` calls in the project | 532 MB | 1.7 to 2.8 s | rewrites that file's 20 interceptors |
| Interceptors, no other such calls | 8.8 MB | 58 to 65 ms | rewrites that file's 20 interceptors |

- Interceptors are the worst case. The generator must ask the compiler about every method called
  `Where`, and their location data holds a checksum of the whole file.
- The text row leaves out Torpor's own binding, so the real gap to the template is smaller.
- The template cost is acceptable for this size, but not free. **Gate for slice 2:** repeat this
  measurement on the real generator, and keep each query's transform a pure function of its template
  and its mapped entity.

## NHibernate comparison

| Topic | NHibernate | Torpor | Reason |
|---|---|---|---|
| LINQ entry | `session.Query<T>()` is an `IQueryable<T>` | `Query<T>()` stays criteria; LINQ is written in a template method | Native AOT, no expression trees |
| Unsupported expression | An exception at run time | A build error | Correctness |
| `&`, `\|`, `!` on criteria | Yes | Yes (slice 1) | Parity |
| Conditional composition | On the `IQueryable` | On the returned `ICriteria<T>` | One query model |
| Grouping in LINQ | Yes | No, use `[Sql]` | Scope |

The NHibernate LINQ rows come from general knowledge of its provider. I did not probe them.

## Alternatives

- **Interceptors with explicit state:** `Where(status, static (o, s) => o.Status == s)`. It works
  today and composes under an `if`. It reads worse than `OrderColumns.Status.Eq(status)` and has the
  interceptor costs above. Rejected.
- **`IQueryable<T>` with a run-time provider.** Refused by #99 and by the AOT result above.
- **The text form of ADR-0023.** Cheaper per edit, declared once, and it reaches private fields. It
  loses to the template on types, rename and completion. It is the fallback if you answer question 3
  with (b), and ADR-0023 already specifies it.
- **An `[Expression]`-style lambda in an attribute.** C# does not allow lambdas as attribute
  arguments.

## Slices

Only slice 1 is recommended now. The others wait for a trigger.

| Slice | Content | Exit test |
|---|---|---|
| **1. Criteria operators** | `&`, `\|`, `!`, `true`, `false` on `Criterion<TEntity>`; the queries guide | `a && (b \|\| !c)` gives the same SQL and parameters as the nested `Restrictions` calls |
| **2. Template, filters and order** | `QueryAttribute`, `QueryRows<T>`, a third `IQueryKind`; TORP0230 to TORP0234 | For every accepted form, the SQL and parameters equal the hand-written criteria. The IDE measurement is repeated |
| **3. Paging, fetch, composition** | `Skip`, `Take`, `Fetch`, and the `ICriteria<T>` return type | A conditional `Where` over a returned criteria, on PostgreSQL, under JIT and AOT |
| **4. Projections** | `select new Record(...)`; TORP0235. Needs criteria projections | A record read with a value object, an enum and a nullable column |
| **5. Join** | One inner join along a mapped reference; TORP0236. Needs criteria joins | Both tables carry the tenant predicate |

**Conflicts with work in progress**

- **#93 (ADR-0034).** Its slice 4 edits `CriteriaRenderContext` and the generated columns. Slice 1
  touches only `Criterion.cs`, so it can run in parallel. Slice 2 should wait for ADR-0034 slice 4,
  and also for slice 7, which changes the `ContextEntity` model that slice 2 reads.
- **#94 (ADR-0035).** It is the current user of `JoinSelectStatement`. Slices 1 to 3 do not touch
  that type. The criteria join work would extend it, so it should wait for #94.

## Test plan

- **Slice 1:** unit tests for each operator, for precedence and for grouping; both criteria
  implementations (`ISession` and `IStatelessSession`); the public API contract test.
- **Generator (slices 2 and up):** one golden test per accepted form, compared with hand-written
  criteria; one test per refusal, checking the id and the exact location; caching tests for an edit
  elsewhere, an edit in the same file, and an edit of the mapped entity.
- **Nulls:** PostgreSQL rows with a null key, for `==`, `!=` and `!`, that show the SQL result and the
  warning.
- **Tenancy:** a template query with two tenants returns only its own rows.
- **AOT:** the scenarios run in the existing AOT suite with zero IL warnings.
- **Mutations:** translate `||` as AND; do not mirror `minimum < o.X`; drop TORP0234. A test must
  fail each time.

## Probes

The code was throwaway and is not in the repository.

| Probe | What ran | Result |
|---|---|---|
| Template compiles | The sample's `Order` and a `QueryRows<T>` stub, with `where`, `orderby`, `join`, `group` and `select new` | Compiles. A template named only by `nameof`, with IDE0051 as an error: 0 warnings, 0 errors |
| C# catches mistakes | A wrong type, a private field, `<` on `OrderNumber`, `o.Notes.Length` | CS0019, CS1061, CS0019, CS8602 |
| Captures | Expression trees under JIT and a Native AOT binary (osx-arm64) | The `decimal` tree throws under AOT; the other five types work. Reading the value through `FieldInfo` works |
| Operators | Stand-ins for `Criterion` and `Column` with the same generic shape | As Decision 5 describes |
| Generator cost | Roslyn 4.14 `GeneratorDriver`, three front ends | The table in Decision 6 |

**Not verified**

- The template end to end. The probes read it and compiled a hand-written implementation, but no
  generator produced one.
- The cost inside Rider or Visual Studio.
- Why the `decimal` tree fails under AOT. Trimming of the `decimal` operators is my guess.
- NHibernate's LINQ behaviour.
- That no user wants LINQ. I read only the repository, the open issues and the project notes.
