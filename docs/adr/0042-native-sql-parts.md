# ADR-0042: Native SQL from parts

- **Status:** Proposed (2026-12-23). Nothing here is built
- **Date:** 2026-12-23
- **Diagnostics:** none new. TORP0088 is extended (Decision 7)
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md), Decisions 2 to 7 (native SQL, the
  handler, conversions), and [ADR-0023](0023-session-context-and-repositories.md), Decisions 6 and 7
  (`[Sql]`, the mapped-name hole)
- **Would amend:** ADR-0006, Decision 3, which defers fragments, when the first slice is built
- **Evidence:** code read at `6a337c70`; the array conversions of pull request #196, open, read at
  `5835c426`; a throwaway spike over that branch ([Spike](#spike)); the sources linked below

## Context

`CreateSQLQuery($"...")` takes one interpolated string. Literal text is SQL and every hole is a
parameter (`src/Torpor/Sessions/Queries/SqlQueryHandler.cs:130`, `:142`, `:168`). One hole type is
text: `MappedName`, a table or column name taken from the mapping (`:195`).

So a caller with optional filters cannot build the statement from parts. ADR-0006 deferred this: "it
needs parameter renumbering across fragments and a quoted-identifier fragment, and no scenario of
this plan needs it" (Decision 3, "Fragments"). The mapped-name hole has since delivered the second
half. What a caller can do today:

| Way | Cost |
|---|---|
| `({x}::text IS NULL OR col = {x})` for each filter | Every value is bound twice, and the cast is written by hand. It cannot express an optional join or order |
| `switch` between whole statements | Three optional filters are eight statements |
| Criteria or `[Query]` | The right answer when they can express the query. They have no joins, grouping or CTE |
| Call `SqlQueryHandler` by hand | It works, but `AppendLiteral` takes any `string`, so the injection guarantee is gone |

**The index argument is weaker than it is usually stated.** PostgreSQL removes `$1 IS NULL` when it
plans with the value. The spike read the plans of 200,000 rows on PostgreSQL 18:

| `plan_cache_mode` | Plan of `$1::text IS NULL OR col = $1` |
|---|---|
| `force_custom_plan` | Index scan |
| `auto`, sixth execution of a prepared statement, with one filter and with three | Index scan |
| `force_generic_plan` | Sequential scan |

A statement that is not prepared is planned with its values. A prepared one may switch to a generic
plan after five executions, if its estimated cost is close enough
([PostgreSQL](https://www.postgresql.org/docs/18/sql-prepare.html)). Npgsql prepares automatically
only when asked: `Max Auto Prepare` is 0 by default
([Npgsql](https://www.npgsql.org/doc/prepare.html)). So the main reasons for this ADR are
composition and safety. Index use is a reason only for applications that prepare statements.

**What others offer**

| Library | Fragment | Empty part | Text |
|---|---|---|---|
| NHibernate 5.7.1 | [`SqlString`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/SqlCommand/SqlString.cs), public, with `Empty`; `Expression.Sql(...)` puts one in a criteria, with values and types in separate arrays | [`Conjunction`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Criterion/Conjunction.cs) without terms is `1=1`; [`Disjunction`](https://github.com/nhibernate/nhibernate-core/blob/5.7.1/src/NHibernate/Criterion/Disjunction.cs) is `1=0` | Any `string` |
| EF Core | The [SQL query guide](https://learn.microsoft.com/en-us/ef/core/querying/sql-queries) shows none. It composes with LINQ over a subquery, or with `FromSqlRaw` | n/a | `FromSqlRaw` takes any `string`: "it is your responsibility" |
| [Dapper.SqlBuilder](https://github.com/DapperLib/Dapper/blob/main/Dapper.SqlBuilder/SqlBuilder.cs) | `Where(string sql, dynamic? parameters)` and others fill `/**where**/` in a template | A slot without clauses disappears | Any `string`; the parts of `Where` get no parentheses |
| [jOOQ](https://www.jooq.org/doc/latest/manual/sql-building/dynamic-sql/) | `Condition` | `noCondition()` starts a chain | Typed DSL |
| [sql-template-tag](https://github.com/blakeembrey/sql-template-tag), [Postgres.js](https://github.com/porsager/postgres) | A nested `` sql`...` `` is spliced | `empty`, and an empty `` sql`` `` | The first has `raw(string)` and `string` separators |
| [InterpolatedSql](https://github.com/Drizin/InterpolatedSql) | A mutable builder, `+=` and `AppendIf` over interpolated strings | Its examples start from `WHERE 1=1` | Interpolated |

A nested tagged template is the closest model. C# interpolated string handlers can give the same
shape and refuse a `string` at build time.

## Options

| | Option | For | Against |
|---|---|---|---|
| A | **An immutable fragment, spliced by a hole (chosen)** | Composes anywhere in the text; safe by type; additive | A new public type; the text varies by combination |
| B | Do nothing, document `IS NULL OR` | No API. Its plans are better than assumed | Casts, values bound twice, no optional join or order. People reach for `AppendLiteral` |
| C | A builder, `session.CreateSQLQuery().Append($"...").Where($"...")` | Familiar from Dapper | Mutable. Bound to a session, so a filter cannot be built outside it. A second way to make a query |
| D | An optional block in the text, `/*[ AND x = {x} ]*/` | Short | Torpor would parse SQL, which ADR-0006 Decision 2 refuses |
| E | A public `CreateSQLQuery(string, ...)` for raw text | Covers everything | Gives up the guarantee that motivates the API |
| F | SQL conditions inside criteria, as `Expression.Sql` | NHibernate has it | Does not help native SQL, where the joins are. Could be added later over A |

## Decision 1: `SqlFragment`, a readonly struct made by `Of`

In `Torpor.Sessions.Queries`:

```csharp
public readonly struct SqlFragment
{
    public static SqlFragment Empty { get; }        // the same as default
    public bool IsEmpty { get; }

    public static SqlFragment Of(ref SqlFragmentHandler sql);

    // Decision 3
    public static SqlFragment And(params ReadOnlySpan<SqlFragment> conditions);
    public static SqlFragment Or(params ReadOnlySpan<SqlFragment> conditions);
    public static SqlFragment Where(params ReadOnlySpan<SqlFragment> conditions);
    public static SqlFragment Join(SqlFragment separator, params ReadOnlySpan<SqlFragment> parts);
}

[InterpolatedStringHandler, EditorBrowsable(EditorBrowsableState.Never)]
public ref struct SqlFragmentHandler
{
    public SqlFragmentHandler(int literalLength, int formattedCount);

    public void AppendLiteral([ConstantExpected] string value);
    public void AppendFormatted<T>(T value);
    public void AppendFormatted<T>(T? value) where T : struct;
    public void AppendFormatted(MappedName name);
    public void AppendFormatted(SqlFragment fragment);
}

// added to SqlQueryHandler
public void AppendFormatted(SqlFragment fragment);
```

Before, with `IS NULL OR`:

```csharp
var query = session.CreateSQLQuery(
    $"""
     SELECT o.id, o.number, o.total_amount FROM orders o
     WHERE o.tenant_id = {tenantId}
       AND ({search.Status}::text IS NULL OR o.status = {search.Status})
       AND ({search.MinimumTotal}::numeric IS NULL OR o.total_amount >= {search.MinimumTotal})
       AND (cardinality({search.CustomerIds}::uuid[]) = 0 OR o.customer_id = ANY({search.CustomerIds}))
     ORDER BY o.number LIMIT {pageSize}
     """
);
```

After. The spike compiled and rendered this code:

```csharp
var status = search.Status is { } wanted
    ? SqlFragment.Of($"o.status = {wanted}")
    : SqlFragment.Empty;
var total = search.MinimumTotal is { } minimum
    ? SqlFragment.Of($"o.total_amount >= {minimum}")
    : SqlFragment.Empty;
var customers = search.CustomerIds.Length > 0
    ? SqlFragment.Of($"o.customer_id = ANY({search.CustomerIds})")
    : SqlFragment.Empty;
var order = search.NewestFirst
    ? SqlFragment.Of($"o.placed_at DESC, o.id")
    : SqlFragment.Of($"o.number");
var where = SqlFragment.Where(SqlFragment.Of($"o.tenant_id = {tenantId}"), status, total, customers);

var query = session.CreateSQLQuery(
    $"SELECT o.id, o.number, o.total_amount FROM orders o {where} ORDER BY {order} LIMIT {pageSize}"
);
```

```sql
-- status and customers given, newest first
SELECT o.id, o.number, o.total_amount FROM orders o WHERE (o.tenant_id = $1) AND (o.status = $2) AND (o.customer_id = ANY($3)) ORDER BY o.placed_at DESC, o.id LIMIT $4
-- no filter
SELECT o.id, o.number, o.total_amount FROM orders o WHERE (o.tenant_id = $1) ORDER BY o.number LIMIT $2
```

- **The name.** NHibernate's type is `SqlString`. That name promises what this type refuses: a
  `SqlString` is made from any `string` and carries no values. NHibernate also calls these pieces
  fragments (`SelectFragment`, `JoinFragment`, `ToFragmentString`). `Sql` alone collides with the
  namespace `Torpor.Sql` and the attribute `[Sql]`. `Of` follows `Page.Of`.
- **A struct, so there is no `null`.** `default` is `Empty`, and an array of fragments starts empty.
  A class needs a rule for `null`, and it makes `{null}` in a query compile as a fragment (spike).
  The struct holds one reference to an immutable object, so copying it between threads cannot tear.
- **`SqlFragment` must never be an interpolated string handler itself**, although
  `SqlFragment f = $"..."` reads better. C# prefers a handler conversion for an interpolated string
  inside a hole. `name LIKE {$"%{term}%"}`, one text parameter today, would silently become the SQL
  text `%$1%`. The spike reproduced it. With `Of` the hole stays a parameter.
- **No text as `string`.** `Of(text)`, `Of("a" + text)`, `Join(", ", ...)` and a conversion from
  `string` do not compile (spike). There is no `Raw`.
- **Order and names** come from a `switch` between fragments. A mapped name is a `MappedName` hole,
  which a fragment accepts too. An identifier never comes from data.

## Decision 2: a fragment keeps values, not placeholders

The content is a flat array. Each entry is a literal `string` or an internal object that keeps one
hole with its type. Splicing walks the array and calls the outer handler: `AppendLiteral` for text,
and the same `AppendFormatted<T>` as a direct hole for a value.

- **There is nothing to renumber.** A fragment never holds `$1`. The outer handler numbers every hole
  as it arrives (`SqlQueryHandler.cs:311-316`), so `$n`, or `@pn` for a named style, is always right.
- **A hole behaves as a direct hole, by construction.** Conversion runs at splice time through the
  session's registry (`src/Torpor/Conversion/ValueConversions.cs:216`, `:260`). Value objects,
  enums, native enums, typed NULLs and arrays need no code here. `= ANY({ids})` over a value object
  needs #196.
- **Typed, and the reason is not memory.** The object that keeps an `int` is a heap object, as a box
  is. Keeping `T` is needed because the registry is indexed by `T`, and because boxing a null `int?`
  loses the type that its NULL binds with.
- **Session-free.** The same fragment works in both session kinds, in any factory and dialect, twice
  in one statement (its values are bound twice) and from several threads. A constant fragment can be
  a `static readonly` field.
- **Lifetime.** `SqlQueryHandler` is a `ref struct` over a pooled buffer. A fragment owns its memory,
  so it can be a field, a return value or live past an `await`. `SqlFragmentHandler` is a
  `ref struct`, so `await` inside a hole stays refused.
- **Values are kept by reference.** An array changed between `Of` and `CreateSQLQuery` binds its new
  content. The documentation says so.
- **Errors come at the splice.** A hole that cannot bind (an entity, a component) throws from
  `CreateSQLQuery`, not from `Of`, which knows no registry. The outer handler releases its buffer and
  disposes the command, as for a direct hole.
- **Flat, not a tree.** `filter = And(filter, next)` in a loop, once per search word, would build a
  tree whose depth the end user controls, and a recursive walk could overflow the stack, which ends
  the process. Flat copying is quadratic for such a loop: 5,000 rounds took 161 ms in the spike.
  Passing a list once is linear: `And([.. list])`.

## Decision 3: `And`, `Or`, `Where` and `Join`

| Call | No part | One part | More parts |
|---|---|---|---|
| `And(...)`, `Or(...)` | `Empty` | `(a)` | `((a) AND (b))` |
| `Where(...)` | `Empty` | `WHERE (a)` | `WHERE (a) AND (b)` |
| `Join(separator, ...)` | `Empty` | `a` | `a, b` with the separator `$", "` |

- Empty parts are dropped, so no `WHERE 1=1` is needed.
- **Every condition gets parentheses, and so does the whole of `And` and `Or`.** Torpor does not parse
  SQL, so it cannot know that a part holds an `OR` of its own. Without them,
  `WHERE {Or(a, b)} AND tenant_id = {t}` would return rows of other tenants. A result of `And` or `Or`
  is marked, so it is not wrapped again.
- **A direct splice adds no parentheses**, because a fragment may be a join or an order. So
  `WHERE {filter} AND ...` with `filter` made by `Of($"a OR b")` has that same hole. The guide must
  say: conditions go through `And`, `Or` or `Where`, the tenant predicate included.
- An empty fragment beside a hand-written `AND` leaves a syntax error, which fails loudly. The fixed
  condition goes into `Where` too.
- **`Where` of nothing filters nothing.** `DELETE FROM orders {Where(status)}` with an empty `status`
  deletes every row. This is the same hazard as `if` around a clause. `IsEmpty` lets the caller check
  (question 5).
- `Or` of nothing is `Empty`, not false as in NHibernate: a list of alternatives nobody chose is a
  filter nobody asked for.
- `Join` covers a partial `SET`, a list of orders and `UNION ALL`. Its separator is a fragment. It is
  not for `IN` lists: `= ANY({ids})` keeps one text and one parameter.
- The names and the `params ReadOnlySpan<>` shape are those of `Restrictions.And` and `Or`
  (`src/Torpor/Sessions/Queries/Criteria/Restrictions.cs:18`, `:22`). `HAVING` is
  `Of($"HAVING {condition}")` behind `IsEmpty`.

## Decision 4: a fragment never binds as a value

C# prefers the non-generic overload for an argument typed `SqlFragment`, as it does for `MappedName`.
For any other static type the generic overload wins, and the runtime must refuse:

| Hole | What happens |
|---|---|
| `SqlFragment` | Spliced |
| A generic `T` that is `SqlFragment`; `SqlFragment?`; `SqlFragment[]`; `List<SqlFragment>` | `InvalidOperationException` from `CreateSQLQuery`, by an entry that every registry holds, as mapped entities have (`RejectedConversion<T>`). No cost for other types |
| `object` holding a fragment | The same exception, from one test that runs only when `T` is `object` |
| The same types inside a fragment | The same, at the splice |
| `IEnumerable<SqlFragment>` and other interfaces | Refused by Npgsql at execution (`InvalidCastException`). Not silent, but late. A test here would run for every reference-type hole |

Messages say what to write: "is SQL text, not a value: declare the variable as SqlFragment", and for
a collection, "join it with And, Or or Join".

A generic `T` is refused rather than spliced: code that takes a `T value` expects a parameter.
`{default}`, which today compiles and throws, becomes ambiguous (CS0121). `{null}` stays an error.

## Decision 5: what literal text can still do

- **A `--` comment.** Literal text that ends in a comment hides what follows on its line. The spike
  ran this on PostgreSQL: `WHERE g > {0} -- why AND g = {5}` returned 10 rows instead of 1, with no
  error for the unused parameter. In one string the author sees it. Across fragments nobody does, and
  the lost text can be the tenant predicate. **So `Of` ends a fragment whose literal text contains
  `--` with a line break.** This is a text search, not parsing. A false positive (`'--'` in a quoted
  text) costs one line break. With it, the same query returned 1 row.
- Not covered: an unclosed `/*` or quote, and a `--` made by joining two texts that each hold one
  dash. These are mistakes in constants, which the first test shows.
- **`$1` in the text** of a fragment refers to the first parameter of the whole statement, whatever
  that is. The spike ran one: it compared with another hole's value, silently. The rule of ADR-0006,
  Decision 2 stays: do not write placeholders. Torpor does not check, because `'$5'` is valid text
  and `$1` is another matter in another dialect. The fragment documentation repeats the rule, since
  the number is less predictable there.
- **`AppendLiteral` called by hand** can still pass any text, on both handlers. The compiler needs the
  method to be public. `[ConstantExpected]` on its parameter makes the .NET analyzers report CA1857
  for a variable and nothing for a constant (spike, with `AnalysisLevel` `latest-recommended`). Add it
  to `SqlQueryHandler` too. It is a warning, not a barrier. The documentation says that calling a
  handler by hand is unsupported and gives up injection safety. An analyzer of our own is not worth
  it for now.

## Decision 6: text that varies

*k* independent filters make up to 2^*k* texts.

- **Torpor's column map cache** holds 64 texts per result shape and never evicts
  (`src/Torpor/Sql/ColumnMapCache.cs:40`). Its premise, "the entries grow with call sites", weakens:
  one call site with six filters can fill it. After that, a new text of that shape resolves its header
  on every execution. Results stay right. The cost was **not measured**. No change is proposed;
  slice 2 measures it, and a bound that evicts is the follow-up if it shows. Scalars and
  `ExecuteUpdate` do not use the cache.
- **Npgsql's automatic preparation**, when enabled, is keyed by text and evicts the least recently
  used
  ([source](https://github.com/npgsql/npgsql/blob/main/src/Npgsql/PreparedStatementManager.cs)).
  Rare combinations may never reach the five uses that prepare them, or may push others out.
- In exchange, each combination is planned for the filters it has.
- The guide says: keep the order of the parts fixed, use `= ANY`, and never make one part per element
  of a list the end user controls.

## Decision 7: `[Sql]` methods do not take fragments, for now

The generator turns `:name` into a hole of the parameter
(`src/Torpor.Generators/Contexts/Queries/Sql/SqlQueryEmitter.cs:75`). So the new overload would make
a `SqlFragment` parameter work **by accident**, against the documented rule that a `:name` value is
never spliced into the text (ADR-0023, Decision 6).

**Decision: refuse it, in the same pull request as the overload.** TORP0088, "a type SQL cannot
bind", already refuses entities and components (`SqlQueryBinder.cs:336`). Its message says "a mapped
{2}" and needs a second form. Reasons: a `[Sql]` text is a constant that a reader can trust as whole,
and a repository method that takes SQL from its caller leaks the persistence. Such a method can be
written by hand. Allowing it later is additive.

`[Query]` and criteria are not touched.

## Decision 8: observability, Native AOT and allocation

- **Observability.** The log and the activity see one statement and its parameters, as today. Values
  stay parameters, so masking (ADR-0028, Decision 4) holds. The logged text now shows which filters
  were used.
- `SqlFragment` does not override `ToString`: a fragment in a plain `string` must not look like usable
  SQL. A debugger display shows the text with `?` for each value, never a value.
- **Native AOT.** One generic class per hole type, created where `T` is known, with one virtual
  method. No reflection. The spike published with Native AOT (osx-arm64, .NET 10), with no IL
  warning and the same output as under JIT.
- **Allocation.** A query without fragments is unchanged. Measured in the spike, .NET 10, Release, for
  building the query only:

| Query | Bytes |
|---|---|
| Three holes, no fragment, without and with this change | 1,168 and 1,168 |
| No hole, without and with this change | 528 and 528 |
| The same three holes as three fragments and `Where` | 2,064 |
| No hole, with a shared constant fragment | 528 |

The spike's handler was not tuned. The slices pin the real numbers.

## Where this differs from the first proposal

The proposal was an immutable, session-free fragment with typed values, spliced and renumbered, with
helpers that drop empty parts. The decision keeps it, and changes or corrects these points:

1. "It can defeat an index" holds only for generic plans, so it is not the main reason (Context).
2. Nothing is renumbered, because nothing is numbered before the splice (Decision 2).
3. "Without boxing" saves no memory. It keeps the type (Decision 2).
4. Being "built only from an interpolated string" must not make the type itself a handler (Decision 1).
5. Dropping empty parts is not enough: the helpers must add parentheses, and `Of` must close comments
   (Decisions 3 and 5).

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|---|
| Type | `SqlString`, from any `string` | `SqlFragment`, from an interpolated string only | Injection safety |
| Values | Beside the text, in `object[]` and `IType[]` | Inside the fragment, typed | They cannot get out of step; no boxed null |
| Where it is used | Criteria (`Expression.Sql`), dialects, extensions | Native SQL | Criteria conditions are typed; joins are in native SQL |
| Conjunction of nothing | `1=1` | Nothing | No filler in the statement |
| Disjunction of nothing | `1=0` | Nothing | Decision 3 |
| `CreateSQLQuery(string)` | Text built by the caller | Not offered | ADR-0006, Decision 3 |

## Test plan

- **Overloads.** `SqlFragment` is spliced. Every row of Decision 4 throws, in both session kinds,
  directly and inside a fragment. `{$"%{term}%"}` is one parameter, in a query and in a fragment.
- **Does not compile:** `Of(string)`, a `string` separator, `{x:N2}`, a conversion from `string`.
- **As a direct hole.** For a value object, an enum as text, a native enum, `int?` with and without a
  value, a null `string`, a component, and an array and a list of each registered kind: a direct hole
  and the same hole in a fragment give the same parameter type and value, or the same exception.
- **Rendering.** Every cell of the table in Decision 3, golden. Nested `Or` in `And`. A hole before,
  inside and after a fragment. One fragment twice. A `--` comment. Positional and named placeholders.
- **PostgreSQL.** The example of Decision 1 in its eight combinations of filters; an `OR` part beside
  a tenant predicate returns no foreign row; the comment case.
- **Sharing.** One fragment used by parallel sessions, and after an `await`.
- **Failure.** A hole that cannot bind disposes the command and returns the buffer.
- **`[Sql]`.** A fragment parameter is TORP0088, nullable too.
- **Contract and allocation.** `PublicQueryContractTests` lists the new members. Pins in
  `Torpor.Allocations.Tests` for the rows of Decision 8. A Native AOT scenario.
- **Mutations.** Remove the outer parentheses: the tenant test fails. Remove the line break: the
  comment test fails. Remove the `object` test: its row fails.

## Slices

| # | Work | Exit test |
|---|---|---|
| 1 | `feat(sql)`: `SqlFragment` with `Of`, `Empty` and `IsEmpty`, its handler, the splice, the refusals, `[ConstantExpected]` on both handlers, TORP0088 for `[Sql]` | Overload, direct-hole, comment, sharing and `[Sql]` tests; allocation pins; Native AOT scenario |
| 2 | `feat(sql)`: `And`, `Or`, `Where`, `Join`; the guide section on optional filters, with its warnings; the cost of a full column map cache, measured | Rendering table; PostgreSQL scenarios with a tenant predicate |

Slice 1 lands after #196, so that arrays are tested once. Without #196 only arrays of registered types
fail, as they do in a direct hole.

## Spike

The code was throwaway and is not in the repository. It added the types above to a copy of the
source at `5835c426`, with Npgsql 11.0.0, SDK 11.0.101, `net10.0`, on osx-arm64.

| Ran | Result |
|---|---|
| A fragment between two holes, nested, repeated, empty | Right numbers and values |
| `Guid` value object, null `int?`, null value object, null `string`, array of the value object, unconstrained `T` | Parameters of the expected provider types. The three NULLs were compared with direct holes and are the same |
| The refusals of Decision 4 | As its table says |
| A fragment returned past an `await`; one fragment in 20,000 parallel queries | Right text; one distinct text |
| Compile errors of Decisions 1 and 4; CA1857 | As stated |
| A fragment type that is itself a handler | Takes over `{$"%{term}%"}` |
| PostgreSQL 18: a query with fragments and `= ANY`, comments, `$1` in text, the plans in Context | As stated |
| Native AOT publish and run; allocation | As Decision 8 |

**Not verified:** enums and native enums in a fragment (same path, not run); a stateless
session; a named placeholder style; `net11.0`; the cost of a full column map cache; whether `auto` ever picks the generic plan for
this pattern on other data; CA1857 under other analysis levels; the "before" example, which was not
run; NHibernate behaviour, read in its source and not executed.

## Not decided, out of scope

- `When(condition, $"...")`, whose holes run only when the condition holds (question 4).
- Fragments in `[Sql]`, in `[Query]` or as a criteria restriction.
- `Raw(string)`, or an identifier from data. Not planned.
- A cache bound that evicts (Decision 6).
- Bulk `VALUES` lists, and splitting a fragment or reading its text.
- Expanding a component in a hole. It stays refused (ADR-0006, Decision 5).

## Questions for the owner

| # | Question | Recommended answer |
|---|---|---|
| 1 | Build it, knowing that `IS NULL OR` usually keeps its index? | **Yes**, two small slices. The gain is optional joins and orders, values bound once, and no reason to call `AppendLiteral` by hand. The honest alternative is to document `IS NULL OR` and wait for a user who needs more |
| 2 | The name: `SqlFragment.Of`, or NHibernate's `SqlString`? | **`SqlFragment.Of`**. `SqlString` suggests that any text goes in |
| 3 | How many helpers: `And`, `Or`, `Where`, `Join`? | **All four.** `And`, `Or` and `Where` carry the parentheses rule. `Join` is the one that could wait |
| 4 | Also `SqlFragment.When(condition, $"...")`? | **Not now.** It is shorter than `? :`, but the compiler does not know that the holes run only when the condition holds, so nullable values still warn. It can be added later |
| 5 | Should an all-empty `Where` be allowed in a `DELETE` or `UPDATE`? | **Yes, documented**, with `IsEmpty` for the check. Torpor does not parse the statement, so it cannot tell a `DELETE` from a `SELECT` |
| 6 | Should `[Sql]` methods accept a fragment parameter? | **No, for now** (Decision 7). It would cost nothing to build, and it lets callers of a repository write SQL |
