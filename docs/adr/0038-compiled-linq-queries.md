# ADR-0038: The text query language first, C# LINQ later

- **Status:** Accepted (2026-12-22; owner's answers recorded below)
- **Date:** 2026-12-22
- **Issue:** #99
- **Diagnostics:** TORP0230 to TORP0259 (reserved). TORP0230 is assigned to the null-semantics warning
  (Decision 4), in code since ADR-0023 slice 3. The rest is held for C# LINQ
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md) (SQL AST, projections),
  [ADR-0011](0011-criteria-queries.md) (criteria), [ADR-0014](0014-compiled-linq.md) (the deferred
  LINQ design), [ADR-0023](0023-session-context-and-repositories.md) (repositories, `[Sql]`,
  `[Query]`), [ADR-0035](0035-many-to-many-collections.md) (join syntax)
- **Amends:**
  - ADR-0011 Decision 2, which says "No lambda, operator overload or string member-path API".
    Decision 2 below allows the logical operators on `Criterion<TEntity>`. Lambdas and string paths
    stay excluded.
  - ADR-0023, through its Amendment 3: the null warning, and one binder for every form of `[Query]`.
    Its Decision 8 (the text form) and its slices 3 and 4 stand.
- **Evidence:** code read at `875e020e`; throwaway probes on SDK 11.0.101, Apple M1 Pro
  ([Probes](#probes)); external sources linked where they are used.

## Owner's answers (2026-12-22)

| # | Question | Answer | What it decides |
|---|---|---|---|
| 1 | Defer C# LINQ? | "Aceito desde que tenhamos nossa linguagem LINQ-like textual funcionando" | C# LINQ waits. The `[Query]` text language is what Torpor builds (Decision 1) |
| 2 | `&`, `\|` and `!` on criteria? | "Sim" | Decision 2 |
| 3 | The mechanism, if C# LINQ is reopened? | "OK" | A template method (Decision 5) |
| 4 | Two forms of `[Query]`? | "Sim, por que não?" | Both may exist. One binder for both is this ADR's design (Decision 3) |
| 5 | Null semantics? | "OK" | SQL's, with a build warning (Decision 4) |
| 6 | Projections, then joins, in criteria? | "OK" | Their own ADR (Decision 6) |

I read "funcionando" as ADR-0023 slices 3 and 4 shipped: filters, order, fetch and functions. The
owner can correct that reading; it only moves the date when C# LINQ may be discussed again.

## Context

### Where Torpor stands

A repository method can be a signature query (equality only) or a `[Sql]` method. Both shipped with
ADR-0023 slices 1 and 2. The language between them is designed and not built: the generator registers
only `SignatureQueryKind` and `SqlQueryKind`
(`src/Torpor.Generators/Contexts/ContextPipeline.cs:40`). Anything with an `OR`, a range or an order
is hand-written criteria or SQL.

`[Sql]` covers joins, projections and grouping today. The names written as `{...}` placeholders are
checked at build time. The rest of the SQL is not, and **no tenant predicate is added** to it. That is
why a checked language over criteria is worth building.

### Why C# LINQ was deferred, and what changed

ADR-0014 wanted `Where(o => o.Status == status)` at any call site. An interceptor replaces the call
only "after lowering of the receiver and arguments is completed"
([Roslyn spec](https://github.com/dotnet/roslyn/blob/main/docs/features/interceptors.md)), so
generated code cannot read the local `status`. Interceptors are stable since SDK 9.0.2xx, but that
limit has not changed.

What changed is the place. A query on a repository method takes its values as **named parameters**, so
nothing is captured. The text form uses this today, and a template method could use it later.

### Prior art: EF Core precompiled queries

- The documentation still calls them "highly experimental" and "not yet suited for production use"
  ([docs](https://learn.microsoft.com/en-us/ef/core/performance/nativeaot-and-precompiled-queries)).
- A query must be one expression, from the root to the terminal call. Any other query fails at **run
  time** under Native AOT. The generator that would warn at build time is still open
  ([#32727](https://github.com/dotnet/efcore/issues/32727)).
- Captured values are read with `Expression.Lambda(...).Compile(preferInterpretation: true)`
  ([source, v11.0.0](https://github.com/dotnet/efcore/blob/v11.0.0/src/EFCore.Design/Query/Internal/PrecompiledQueryCodeGenerator.cs#L886)).
  Issue #99 rules that out for Torpor.

EF Core must accept any `IQueryable`, anywhere. Torpor chooses a place where the hard cases do not
exist.

## Decision 1: build the text language, defer C# LINQ

- **`[Query("from o in Orders where ... select o")]` is Torpor's query language.** ADR-0023 Decision 8
  stands, and its slice 3 is the next step of this work. Its slice 4 (functions) also stands as
  accepted there.
- **C# LINQ is deferred.** #99 stays open. It can be reopened when the text language works.
- **The hard cases of #99** have these answers in the text language:

| Case | Answer |
|---|---|
| Captured variables | None. A value is a parameter of the method. Another name is a build error (TORP0091) |
| Conditional `where` | Not in the text. Write criteria by hand over `Query()`, which composes under any `if` |
| A query split across methods | The same: criteria are immutable and can be shared |
| An unsupported construct | A build error that names it, lists what is supported and points to `[Sql]` (TORP0092). Never a run-time fallback, never filtering in memory |

## Decision 2: `&`, `|` and `!` on `Criterion<TEntity>`

NHibernate's `AbstractCriterion` defines `&`, `|`, `!`, `true` and `false`
([source, 5.7.1](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Criterion/AbstractCriterion.cs#L49-L90)).
Torpor adds `&`, `|` and `!`, and also `true` and `false` so that `&&` and `||` work:

```csharp
// today
.Where(Restrictions.And(
    OrderColumns.Status.Eq(status),
    Restrictions.Or(OrderColumns.TotalAmount.Gt(minimum), OrderColumns.Notes.IsNotNull())))

// with the operators
.Where(OrderColumns.Status.Eq(status)
    && (OrderColumns.TotalAmount.Gt(minimum) || OrderColumns.Notes.IsNotNull()))
```

- **Why change ADR-0011.** It excluded operator overloads without giving a reason. The project's rule
  is NHibernate's names and behaviour first, and NHibernate has these. The gain is in nested
  conditions, where parentheses read better than calls. `Restrictions` stays, and both give the same
  SQL.
- **The cost.** `true` and `false` both return `false`, as in NHibernate, so that both sides are
  always evaluated. The side effect is that `if (criterion)` compiles and never enters its block. The
  documentation must say so.
- **No comparison operators on `Column<TEntity, TValue>`.** In the probe, `Status == null` on an `int`
  column became a reference comparison of type `bool`. `Where` then refused it with an error that does
  not mention `IsNull()`. `Eq`, `Gt` and `IsNull` stay the only spelling.

## Decision 3: one binder behind every form of `[Query]`

Two forms may exist: the text now, a C# template method possibly later. Two binders would be two
sets of rules for one language, and they would drift apart. So:

```text
[Query("text")]            -> Roslyn syntax    -\
                                                 > query model -> binder -> criteria calls
[Query(nameof(Template))]  -> Roslyn semantics -/   (later)
```

- **The query model is neutral.** It holds the source, member paths, parameters, constants, operators
  and the source position of each part. It holds no Roslyn node, so it is compared by value and the
  pipeline can cache it.
- **The binder knows only the query model and the mapping.** Supported constructs, member lookup,
  comparable types, the null warning and the emitted criteria live there, once.
- **A front end only reads.** The text one parses the string and maps positions back to the source. A
  template one would read what the C# compiler already bound.
- **ADR-0023 slice 3 builds the model and the binder in this shape.** That is the only thing it does
  for C# LINQ.

## Decision 4: SQL null semantics, with a warning

A query follows SQL's three-valued logic, as criteria do. `o.CustomerId != customer` is true in C#
for an order with no customer, but SQL drops that row. EF Core adds a null check to hide the
difference ([docs](https://learn.microsoft.com/en-us/ef/core/querying/null-comparisons)). Torpor does
not. It warns:

- **TORP0230 (warning)**, on a comparison inside the text, when a `where` clause can keep in C# a row
  that holds null in a nullable column, and SQL drops it: typically `!=`, or `==`, `<`, `<=`, `>`, `>=`
  or `Contains` under a `!`. A `!` over `!=` cancels out and gives no warning.
- A null test says what the author wants, and silences the warning where it settles the null row:
  `where (o.CustomerId != customer || o.CustomerId == null)`.
- **Decision of the implementation (2026-12-23, slice 3).** This replaces "not reported when the same
  `where` clause also tests that column for null", which warned a clause that drops the row in C# too
  (`o.CustomerId != a && o.CustomerId == b`) and was silent on one that loses it
  (`o.CustomerId != a || !(o.CustomerId == null)`). The clause is judged whole, one nullable column at
  a time: the row holds null in it. Its comparisons and null tests are then fixed (SQL answers
  `UNKNOWN` to a comparison). Every other test may be true or false, a null test of another column
  included, and no comparison of another column answers `UNKNOWN`, as if it held a value. Each node
  carries the set of pairs (C# answer, SQL answer), at most six, so the cost is linear in the clause.
  The warning is reported when the clause can be true in C# and not true in SQL, once per column and
  clause, on a comparison that causes it.
- **The advice** joins the null test to that comparison, which makes SQL answer it as C# does wherever
  it stands: `(… || o.X == null)` keeps the null rows and `(… && o.X != null)` says they are not
  wanted, the two changing places under an odd number of `!`. A test written outside the `!` was not
  advised: beside `!(u || o.X == a)` it keeps rows that `u` excludes.
- **Arguments are assumed not null:** criteria throw `ArgumentNullException` for a null value, and a
  nullable parameter is refused.
- **Known limit:** the sets forget that one test may appear twice, so a clause can be warned for a
  combination that cannot happen.
- It applies to the text form from its first version, and to any later form, because the binder reports
  it. ADR-0023 Amendment 3 adds it to that ADR.

## Decision 5: if C# LINQ is reopened, `[Query]` names a template method

This is a sketch. It fixes the mechanism only.

```csharp
[Query(nameof(LargeOrdersQuery))]
public partial ValueTask<IList<Order>> LargeOrders(OrderStatus status, decimal minimum);

private static QueryRows<Order> LargeOrdersQuery(
    QueryRows<Order> orders, OrderStatus status, decimal minimum) =>
    from o in orders
    where o.Status == status && o.Total.Amount > minimum
    select o;
```

The generator reads the template and never runs it. The compiler checks the types, and completion and
rename work. `QueryRows<T>` is a marker type whose members only throw.

| | Text | Template | Interceptors on `Where(o => ...)` |
|---|---|---|---|
| Types checked by C# | no, by our binder | yes | yes |
| Completion and rename | no | yes | yes |
| Values | parameters | parameters, declared twice | captured: **blocked** |
| Private field without a getter | reachable | **not reachable** | not reachable |
| `<` on a value object without operators | reachable | **not C#** (CS0019) | not C# |

**Risks to accept when it is reopened**

- **Trusting getters.** `o.Status` would be matched to the field `_status` by name and type. If the
  getter computes something else, the query is silently wrong, and the generator cannot read a
  getter's body in another assembly. ADR-0014 wanted a build error there; that is not possible across
  assemblies.
- **Private state.** A domain that hides a field needs a getter, or uses the text form.
- **Left to that ADR:** how to tell a template's name from query text, since `nameof(X)` is a string
  constant and the text form accepts one (ADR-0023 Decision 8); paging inside the template, returning `ICriteria<T>` to compose it, and the
  template's shape for projections (another result type) and joins (a second source).

**Rejected mechanisms**

- *Expression trees read by an interceptor.* On a Native AOT binary, building the tree for
  `o.Total.Amount > minimum` (a `decimal`) threw `InvalidOperationException`, and publishing gave no
  warning about it. A tree that worked cost 984 B, against 48 B for the criteria leaf.
- *Interceptors with explicit state*, `Where(status, static (o, s) => o.Status == s)`. It could be
  built and would compose under an `if`, but it reads worse than `OrderColumns.Status.Eq(status)`.

## Decision 6: projections, then joins, in criteria

They are missing from the criteria runtime, not from the syntax. A translator never offers what
criteria lack (ADR-0023 Decision 11), so they come first, in their own ADR:

1. **Projections.** NHibernate's names: a new `SetProjection(...)` and a new `SetResultTransformer(...)`
   on criteria. Today only native SQL queries have the second one
   (`src/Torpor/Sessions/Queries/ISQLQuery.cs:152`). The build-time row reader of
   `Transformers.AliasToBean<T>()` can be reused.
2. **Joins.** `JoinSelectStatement` exists (ADR-0035) with inner joins only, and with no order or
   limit (`src/Torpor/Sql/Syntax/JoinSelectStatement.cs:10-38`). Every joined table must carry the
   tenant predicate.

`select new` and `join` then enter `[Query]`. Grouping stays reserved by ADR-0023 Decision 11, and
`[Sql]` covers it until then.

## Generator cost

Probe: 200 queries in 20 files plus 1,000 other files; one unrelated file edited 25 times; three
runs on a busy machine. Allocation is reliable. CPU time is only an order of magnitude.

| Front end | Allocated per edit | CPU per edit (median of each run) |
|---|---|---|
| Text, parsed only (no binding) | 2.4 MB | 34 to 42 ms |
| Template, semantic model | 11.3 MB | 84 to 163 ms |
| Interceptors, no other `Where` calls in the project | 8.8 MB | 58 to 65 ms |
| Interceptors, 20,000 other `Where`/`OrderBy` calls | 532 MB | 1.7 to 2.8 s |

The text form is the cheapest. Interceptors cost less than the template in a project with no other
such calls, and far more in one that uses LINQ to Objects a lot.

## Deviations from NHibernate

| Topic | NHibernate | Torpor | Reason |
|---|---|---|---|
| Query language | HQL and LINQ, translated at run time | `[Query]`, C#'s query grammar in text, translated at build time | Native AOT, early errors |
| LINQ in C# | `session.Query<T>()` is `IQueryable<T>` | Deferred; `Query<T>()` is criteria | No expression trees |
| `&`, `\|`, `!` on criteria | Yes | Yes | None |

## Slices

| Order | Work | Where | Exit test |
|---|---|---|---|
| 1 | Operators on `Criterion<TEntity>` | This ADR, one PR | `a && (b \|\| !c)` gives the same SQL and parameters as nested `Restrictions` calls |
| 2 | `[Query]` text, on the shared model and binder | ADR-0023 slice 3, with Amendment 3 | As ADR-0023 says, plus the null warning tests |
| 3 | Functions | ADR-0023 slice 4 | As ADR-0023 says |
| 4 | Projections, then joins | A new ADR | Set there |

Slice 1 touches `Criterion.cs` and the guide, so it can run beside #93 and #94. The conflicts of
slice 2 are in ADR-0023 Amendment 3. The join work extends `JoinSelectStatement`, so it waits for #94.

**Tests of slice 1:** each operator, precedence, and grouping; `ISession` and `IStatelessSession`;
the public API contract. Mutation: make `|` build an `And`, and the SQL test must fail.

**Tests of TORP0230:** `!=` and a negated `==`, `<` and `Contains` on a nullable column warn; the same
on a required column do not; `!(x != p)` does not; a null test that settles the null row silences it; a
`#pragma` suppresses it; and a PostgreSQL row with a null key shows the SQL result.

## Probes

The code was throwaway and is not in the repository.

| Probe | Result |
|---|---|
| A template over the sample's `Order`, named only by `nameof`, IDE0051 as an error | 0 warnings, 0 errors |
| Mistakes in a template: a wrong type, a private field, `<` on `OrderNumber` | CS0019, CS1061, CS0019 |
| Expression trees under Native AOT (osx-arm64) | The `decimal` comparison threw; enum, `Guid`, `int`, `DateTimeOffset?` and a record struct worked |
| The operators, on stand-ins of the same generic shape | As Decision 2 says |
| `SyntaxFactory.ParseExpression` on half-typed query text | Never threw; see ADR-0023 Amendment 3 |

**Not verified:** a template end to end; the generator cost inside Rider or Visual Studio; why the
`decimal` tree fails under AOT (trimming is my guess); NHibernate's LINQ and HQL rows, which come from
general knowledge.
