# ADR-0042: Native SQL from parts

- **Status:** Accepted (2026-12-23; the owner took every recommended answer,
  [below](#owners-answers-2026-12-23)). **Slice 1 is built** (2026-12-24, [as
  built](#as-built-slice-1)); **slice 2 is done** (2026-12-24, [as built](#as-built-slice-2)): the
  cost did not show, and the cache is unchanged
- **Date:** 2026-12-23
- **Diagnostics:** none new. TORP0088 is extended (Decision 7)
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md), Decisions 2 to 7 (native SQL, the
  handler, conversions), and [ADR-0023](0023-session-context-and-repositories.md), Decisions 6 and 7
  (`[Sql]`, the mapped-name hole)
- **Amends:** ADR-0006, Decision 3, which deferred fragments
- **Reviewed** independently on 2026-12-23. The findings are applied in the text below
- **Evidence:** code read at `dc8787cd`, which has the array conversions of #196; a throwaway spike
  over the branch of #196 at `5835c426` ([Spike](#spike)); the sources linked below

## Context

`CreateSQLQuery($"...")` takes one interpolated string. Literal text is SQL and every hole is a
parameter (`src/Torpor/Sessions/Queries/SqlQueryHandler.cs:130`, `:144`, `:170`). One hole type is
text: `MappedName`, a table or column name taken from the mapping (`:197`).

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
    public static SqlFragment Empty { get; }        // not the same as default, which throws
    public bool IsEmpty { get; }

    public static SqlFragment Of(ref SqlFragmentHandler sql);

    // Decision 3
    public static SqlFragment And(params ReadOnlySpan<SqlFragment> conditions);
    public static SqlFragment Or(params ReadOnlySpan<SqlFragment> conditions);
    public static SqlFragment Where(params ReadOnlySpan<SqlFragment> conditions);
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
- **A struct.** A class makes `{null}` in a query compile as a fragment (spike). The struct holds one
  reference to an immutable object, so copying it between threads cannot tear.
- **`default` is not `Empty`.** `Empty` points to a shared empty content. `default(SqlFragment)` holds
  nothing and throws `InvalidOperationException` when it is spliced, passed to `And`, `Or` or `Where`,
  or asked for `IsEmpty`, as `default(MappedName)` and `default(Page)` throw. Otherwise a `tenant`
  field that nobody assigned would vanish from `Where(tenant, status)`, and the query would return
  every tenant's rows. "No condition" must be written: `SqlFragment.Empty`.
- **`Of` consumes its handler.** It copies the content into an array of its own, takes no pooled or
  shared buffer, and clears the handler. A default or already consumed handler is an
  `ArgumentException`, as in `CreateSQLQuery`. So a late `AppendLiteral`, even on a copy of the handler
  made before `Of`, cannot change a fragment (spike).
- **`SqlFragment` must never be an interpolated string handler itself**, although
  `SqlFragment f = $"..."` reads better. C# prefers a handler conversion for an interpolated string
  inside a hole. `name LIKE {$"%{term}%"}`, one text parameter today, would silently become the SQL
  text `%$1%`. The spike reproduced it. With `Of` the hole stays a parameter.
- **No text as `string`.** `Of(text)`, `Of("a" + text)` and a conversion from
  `string` do not compile (spike). There is no `Raw`.
- **Order and names** come from a `switch` between fragments. A mapped name is a `MappedName` hole,
  which a fragment accepts too. An identifier never comes from data.

## Decision 2: a fragment keeps values, not placeholders

The content is a flat array. Each entry is a literal `string` or an internal object that keeps one
hole with its type. Splicing walks the array and calls the outer handler: `AppendLiteral` for text,
and the same `AppendFormatted<T>` as a direct hole for a value.

- **There is nothing to renumber.** A fragment never holds `$1`. The outer handler numbers every hole
  as it arrives (`SqlQueryHandler.cs:313-318`), so `$n`, or `@pn` for a named style, is always right.
- **A hole behaves as a direct hole, by construction.** Conversion runs at splice time through the
  session's registry (`src/Torpor/Conversion/ValueConversions.cs:224`, `:268`). Value objects,
  enums, native enums, typed NULLs and arrays need no code here.
- **Typed, and the reason is not memory.** The object that keeps an `int` is a heap object, as a box
  is. Keeping `T` is needed because the registry is indexed by `T`, and because boxing a null `int?`
  loses the type that its NULL binds with.
- **Session-free.** The same fragment works in both session kinds, twice in one statement (its values
  are bound twice) and from several threads. A constant fragment can be a `static readonly` field.
- **Not free of the factory.** Its holes are resolved by the factory it is spliced into. A
  `MappedName` of an entity that factory does not map throws. A value object it does not register goes
  to the driver as it is, and fails at execution. The literal text is written for one database.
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

## Decision 3: `And`, `Or` and `Where`

| Call | No argument | Every part is `Empty` | One part left | More parts left |
|---|---|---|---|---|
| `And(...)` | `Empty` | `Empty` | `(a)` | `((a) AND (b))` |
| `Or(...)` | **Throws** `ArgumentException` | `Empty` | `(a)` | `((a) OR (b))` |
| `Where(...)` | `Empty` | `Empty` | `WHERE (a)` | `WHERE (a) AND (b)` |

- `Empty` parts are dropped, so no `WHERE 1=1` is needed.
- **`Or` of no argument throws.** `Or([.. regions])`, for a user with no allowed region, asks for no
  row. As `Empty` it would return every row. It is logically false, but Torpor does not invent a
  condition: the caller decides, before the query. An explicit `Empty` is different: the caller wrote
  "no condition here", so it is dropped.
- **`And` of no argument is `Empty`.** Requiring nothing is true, so leaving the condition out is the
  exact meaning, and `And([.. filters])` with no filter chosen is the normal case. `Where` follows
  `And`.
- **`Where` of nothing filters nothing.** `DELETE FROM orders {Where(status)}` with an empty `status`
  deletes every row. `IsEmpty` lets the caller check (question 5).
- An empty fragment beside a hand-written `AND` leaves a syntax error, which fails loudly. The fixed
  condition goes into `Where` too.
- The names and the `params ReadOnlySpan<>` shape are those of `Restrictions.And` and `Or`
  (`src/Torpor/Sessions/Queries/Criteria/Restrictions.cs:18`, `:22`). **The behaviour is not:** those
  refuse fewer than two terms (`:159`). Here one or zero remaining parts is the purpose.
- `HAVING` is `Of($"HAVING {condition}")` behind `IsEmpty`.

**Parentheses.** Every condition gets them, and so does the whole of `And` and `Or`. Torpor does not
parse SQL, so it cannot know that a part holds an `OR` of its own. A result of `And` or `Or` is marked,
so it is not wrapped again. This protects against a loose `OR` in a part that is **lexically
complete**: its own parentheses, quotes and comments are closed. It does not protect against anything
else (Decision 5).

**A direct splice adds no parentheses**, because a fragment may be a join or an order. So
`WHERE {filter} AND tenant_id = {t}`, with `filter` made by `Of($"a OR b")`, returns rows of other
tenants. The guide must say: conditions go through `And`, `Or` or `Where`, the tenant predicate
included.

## Decision 4: a fragment never binds as a value

C# prefers the non-generic overload for an argument typed `SqlFragment`, as it does for `MappedName`.
For any other static type the generic overload wins, and the runtime must refuse:

| Hole | What happens |
|---|---|
| `SqlFragment` | Spliced |
| `SqlFragment?`, and a generic `T` that is `SqlFragment`; `SqlFragment[]`; `List<SqlFragment>` | `InvalidOperationException` from `CreateSQLQuery`, by an entry that every registry holds, as mapped entities have (`RejectedConversion<T>`). No cost for other types |
| A generic `T` that is `SqlFragment?` | The same exception, by an entry of its own. A hole of a concrete `SqlFragment?` takes the `struct` overload and finds the entry of `SqlFragment`; this one takes the other overload, and without an entry it would be the `NotSupportedException` of an unknown `Nullable<T>` |
| `object` holding a fragment | The same exception, from one test that runs only when `T` is `object` |
| The same types inside a fragment | The same, at the splice |
| `IEnumerable<SqlFragment>` and other interfaces | Refused by Npgsql at execution (`InvalidCastException`). Not silent, but late. A test here would run for every reference-type hole |

Messages say what to write: "is SQL text, not a value: declare the variable as SqlFragment", and for
a collection, "combine it with And or Or".

A generic `T` is refused rather than spliced: code that takes a `T value` expects a parameter.
`{default}`, which today compiles and throws, becomes ambiguous (CS0121). `{null}` stays an error.

## Decision 5: what literal text can still do

- **A `--` comment.** Literal text that ends in a comment hides what follows on its line. The spike
  ran this on PostgreSQL: `WHERE g > {0} -- why AND g = {5}` returned 10 rows instead of 1, with no
  error for the unused parameter. In one string the author sees it. Across fragments nobody does, and
  the lost text can be the tenant predicate. **So `Of` ends a fragment whose literal text contains
  `--` with a line break.** This is a text search, not parsing. A false positive (`'--'` in a quoted
  text) costs one line break. With it, the same query returned 1 row.
- **Parts that are not lexically complete fail silently.** Each of these returned 100 rows instead of
  10 on PostgreSQL 18, with no error:

  | Parts | Why | Does the tenant predicate first avoid it? |
  |---|---|---|
  | `Of($"a) OR (b")` in `Where` | It closes the parenthesis Torpor opened | **No.** It leaks in either position |
  | `/*` in one part, `*/` in a later one | What is between them is a comment | Yes, for the predicate |
  | A quote opened in one part and closed in a later one | What is between them is text | Yes, for the predicate |
  | `-` right before a splice of a part that starts with `-` | The two make a `--` | Yes, for the predicate. The helpers avoid it, since they write `(` first |

  They are mistakes in constant text. Data cannot cause them, because data is always a parameter. But
  a test that only checks for errors does not find them. The guide requires each part to be lexically
  complete, and recommends the tenant predicate as the **first** part of `Where`. That keeps later
  parts from hiding it. It does not help when a part closes a parenthesis, and it does not save the
  other conditions. Torpor does not check: that would need a lexer for each dialect.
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
  on every execution. Results stay right. Slice 2 measured the cost
  ([benchmark 0026](../benchmarks/0026-full-column-map-cache.md)): 60 to 811 ns and 144 to 384 B for
  each execution of a text that is not cached, with entities of 5 and 25 columns and a projection of
  5. It did not show end to end, so the cache does not change. A shape of many more than 25 columns
  was not measured: measure again before relying on this for one. Scalars and `ExecuteUpdate` do not
  use the cache.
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
{2}" and needs a second form. It must cover `SqlFragment`, `SqlFragment?`, `SqlFragment[]` and
`List<SqlFragment>`; the last three would otherwise compile and throw at run time. Reasons: a `[Sql]` text is a constant that a reader can trust as whole,
and a repository method that takes SQL from its caller leaks the persistence. Such a method can be
written by hand. Allowing it later is additive.

`[Query]` and criteria are not touched.

## Decision 8: observability, Native AOT and allocation

- **Observability.** The log and the activity see one statement and its parameters, as today. Values
  stay parameters, so masking (ADR-0028, Decision 4) holds. The logged text now shows which filters
  were used.
- `SqlFragment` does not override `ToString`: a fragment in a plain `string` must not look like usable
  SQL.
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
   (Decisions 3 and 5). Nor is dropping always right: an unassigned part and an `Or` of nothing throw
   (Decisions 1 and 3).

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|---|
| Type | `SqlString`, from any `string` | `SqlFragment`, from an interpolated string only | Injection safety |
| Values | Beside the text, in `object[]` and `IType[]` | Inside the fragment, typed | They cannot get out of step; no boxed null |
| Where it is used | Criteria (`Expression.Sql`), dialects, extensions | Native SQL | Criteria conditions are typed; joins are in native SQL |
| Conjunction of nothing | `1=1` | Nothing | No filler in the statement |
| Disjunction of nothing | `1=0` | `Or()` throws | Decision 3 |
| `CreateSQLQuery(string)` | Text built by the caller | Not offered | ADR-0006, Decision 3 |

## Test plan

- **Overloads.** `SqlFragment` is spliced. Every row of Decision 4 throws, in both session kinds,
  directly and inside a fragment, a generic `T` that is `SqlFragment?` included, with and without a
  value. `{$"%{term}%"}` is one parameter, in a query and in a fragment.
- **Does not compile:** `Of(string)`, `{x:N2}`, a conversion from `string`.
- **`default`** throws in a splice, inside a fragment, in each helper and in `IsEmpty`. `Empty` does not.
- **The handler.** `AppendLiteral` after `Of`, on the handler throws and on an earlier copy leaves the
  fragment unchanged. `Of` refuses a default and a consumed handler.
- **As a direct hole.** For a value object, an enum as text, a native enum, `int?` with and without a
  value, a null `string`, a component, and an array and a list of each registered kind: a direct hole
  and the same hole in a fragment give the same parameter type and value, or the same exception.
- **Rendering.** Every cell of the table in Decision 3, golden, the `Or` that throws included. Nested `Or` in `And`. A hole before,
  inside and after a fragment. One fragment twice. A `--` comment. Positional and named placeholders.
- **PostgreSQL.** The example of Decision 1 in its eight combinations of filters; an `OR` part beside
  a tenant predicate returns no foreign row; the `--` case.
- **Sharing.** One fragment used by parallel sessions, and after an `await`.
- **Failure.** A hole that cannot bind disposes the command and returns the buffer.
- **`[Sql]`.** Each of the four parameter types of Decision 7 is TORP0088.
- **Contract and allocation.** `PublicQueryContractTests` lists the new members. Pins in
  `Torpor.Allocations.Tests` for the rows of Decision 8. A Native AOT scenario.
- **Mutations.** Remove the outer parentheses: the tenant test fails. Remove the line break: the
  comment test fails. Remove the `object` test: its row fails. Make `default` empty, or `Or()` empty: their
  tests fail.

## Slices

| # | Work | Exit test |
|---|---|---|
| 1 | `feat(sql)`: `SqlFragment` with `Of`, `Empty`, `IsEmpty`, `And`, `Or` and `Where`, its handler, the splice, the refusals, `[ConstantExpected]` on both handlers, TORP0088 for `[Sql]`; the guide section on optional filters, with its warnings | Everything in the test plan |
| 2 | `perf(sql)`: measure a full column map cache, and change its bound only if the cost shows. **Done:** it did not show ([as built](#as-built-slice-2)) | A recorded number |

The helpers ship with the splice. The splice alone invites `WHERE {filter} AND tenant_id = {t}`, with a
loose `OR` in `filter`. #196 is on `main`, so slice 1 can start.

## Spike

The code was throwaway and is not in the repository. It added the types above to a copy of the
source at `5835c426`, with Npgsql 11.0.0, SDK 11.0.101, `net10.0`, on osx-arm64.

| Ran | Result |
|---|---|
| A fragment between two holes, nested, repeated, empty | Right numbers and values |
| `Guid` value object, null `int?`, null value object, null `string`, array of the value object, unconstrained `T` | Parameters of the expected provider types. The three NULLs were compared with direct holes and are the same |
| The refusals of Decision 4, a generic `SqlFragment?` with and without a value included | As its table says |
| `default` in a splice, in a fragment, in `Where`, `And` and `IsEmpty`; `Or()` | Each throws |
| An append after `Of`, on the handler and on a copy; a default and a consumed handler | As Decision 1 |
| A fragment returned past an `await`; one fragment in 20,000 parallel queries | Right text; one distinct text |
| Compile errors of Decisions 1 and 4; CA1857 | As stated |
| A fragment type that is itself a handler | Takes over `{$"%{term}%"}` |
| PostgreSQL 18: a query with fragments and `= ANY`, the silent cases of Decision 5 with the tenant predicate first and not, `$1` in text, the plans in Context | As stated |
| Native AOT publish and run; allocation | As Decision 8. Run before `default` and `Or()` threw; the reviewed version ran under JIT only |

**Not verified:** enums and native enums in a fragment (same path, not run); a stateless
session; a named placeholder style; `net11.0`; the cost of a full column map cache (measured since,
[slice 2](#as-built-slice-2)); whether `auto` ever picks the generic plan for
this pattern on other data; CA1857 under other analysis levels; the "before" example, which was not
run; NHibernate behaviour, read in its source and not executed.

## Not decided, out of scope

- `When(condition, $"...")`, whose holes run only when the condition holds. `? :` with `Empty` is enough.
- `Join(separator, ...)`, for a partial `SET` or a list of orders, and a debugger display. Both wait for
  a real case. An `IN` list does not need `Join`: `= ANY({ids})` keeps one text and one parameter.
- Fragments in `[Sql]`, in `[Query]` or as a criteria restriction.
- `Raw(string)`, or an identifier from data. Not planned.
- A cache bound that evicts (Decision 6).
- Bulk `VALUES` lists, and splitting a fragment or reading its text.
- Expanding a component in a hole. It stays refused (ADR-0006, Decision 5).

## As built, slice 1

Slice 1 is built as Decisions 1 to 8 say, with the public API of Decision 1 and nothing else. What
the decisions did not say, and what was measured or run since:

- **A fragment with no text and no value is empty.** `Of($"")` has `IsEmpty` true and the helpers
  drop it, as they drop `Empty`.
- **The result of `And` or `Or` keeps its mark only as itself.** A fragment made with `Of` around it
  (`Of($"{either} AND c")`) is wrapped again, since it may hold anything.
- **TORP0088 has one message format, `Parameter '{0}' is '{1}', {2}`,** and two endings: the old one
  for a mapped entity or component, and `which is SQL text, not a value; a [Sql] method takes values
  only, so write this query by hand with CreateSQLQuery`. One id has one descriptor.
- **Decision 7's run-time failure was run before the refusal existed:** a `[Sql]` method with
  `SqlFragment[]` or `List<SqlFragment>` built with no diagnostic and threw from `CreateSQLQuery`.
- **`SqlFragment?[]` and `List<SqlFragment?>`** are in neither table: they get no entry and no
  TORP0088, so the driver refuses them at execution, as for an interface of fragments. The same
  holds for a `SqlFragment[]` held in an `object`: the `object` test looks for a fragment only.
- **A `--` formed by two texts** of a fragment (`a -` then `- why`, around an empty or a nested
  part) also ends it with a line break. A `-` before a *direct* splice stays the case of Decision 5.
- **Allocation**, building the query over a scripted driver and a binder that binds nothing
  (`SqlFragmentAllocationTests`, the same on .NET 10 and 11): 320 bytes for three holes and 272 for
  none, both the same on the base of the branch; 1,352 for the three holes as three fragments and
  `Where`; 272 with a shared constant fragment. The spike's figures of Decision 8 came from another
  setup and are not comparable.
- **Verified since the spike:** enums and native enums in a fragment, a stateless session, a named
  placeholder style, and PostgreSQL under JIT. The Native AOT scenarios run in CI.

## As built, slice 2

Measured, and no behaviour under `src/` changed ([benchmark
0026](../benchmarks/0026-full-column-map-cache.md), which also has the method and its limits).

- **The rule** was fixed before the end-to-end rounds. The cost shows if a query of one row is, on a
  full cache, slower by 2% or more with the verdict "slower" (a difference larger than that of two
  builds of the same code, and the same sign in every round), or allocates 10% or more extra bytes.
  It reads the default configuration, with automatic preparation off. The coordinator of the task
  chose both numbers; this ADR did not set them.
- **It did not show.** No one-row case was distinguishably slower, and the most extra allocation was
  5.5%. The end-to-end timing was too noisy to resolve 2% by itself; the isolated cost of resolving a
  header is at most 0.66% of the cached side's one-row P50, and 1.18% with automatic preparation on.
- **No bound that evicts, and no reuse of a resolved header.** Both stay possible; neither is
  decided. A shape of many more columns than 25 was not measured.

## Owner's answers (2026-12-23)

The owner accepted the recommended answer to all six questions.

| # | Question | Accepted answer |
|---|---|---|
| 1 | Build it, knowing that `IS NULL OR` usually keeps its index? | **Yes**, two small slices. The gain is optional joins and orders, values bound once, and no reason to call `AppendLiteral` by hand. The honest alternative is to document `IS NULL OR` and wait for a user who needs more |
| 2 | The name: `SqlFragment.Of`, or NHibernate's `SqlString`? | **`SqlFragment.Of`**. `SqlString` suggests that any text goes in |
| 3 | Three helpers, `And`, `Or` and `Where`, in the first slice? | **Yes.** They carry the parentheses rule. `Join` waits |
| 4 | What does `Or` do with no argument, as for a user with no allowed region? | **It throws.** The alternatives are `1=0`, as NHibernate does, which is right in logic but adds a condition nobody wrote, and `Empty`, which returns every row |
| 5 | May a `Where` whose parts are all empty disappear, in a `DELETE` or `UPDATE` too? | **Yes, documented**, with `IsEmpty` for the check. Torpor does not parse the statement, so it cannot tell a `DELETE` from a `SELECT`. The alternative is a second `Where` that throws unless at least one condition is left, for callers to choose in writes. It is additive |
| 6 | Should `[Sql]` methods accept a fragment parameter? | **No, for now** (Decision 7). It would cost nothing to build, and it lets callers of a repository write SQL |
