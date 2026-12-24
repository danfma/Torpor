# Queries

Torpor reads without `IQueryable`, expression trees or reflection. Pick the style by what the query
needs:

| Need | Style | Tracked |
|---|---|---|
| One entity by its identifier | `session.GetAsync<T, TId>(id)` | yes |
| Filters, order and paging built at run time | [criteria](#criteria): `session.Query<T>()` | yes |
| A fixed equality filter, named in the domain's terms | a [signature query](#repositories-and-signature-queries) on a repository | yes |
| A filter and an order over mapped members, written as a query | a [`[Query]` method](#query-methods) on a repository | yes |
| Any SQL, with table and column names taken from the mappings | a [`[Sql]` method](#sql-methods) on a repository | entities yes, DTOs and scalars no |
| Any SQL, written inline | [native SQL](#native-sql): `session.CreateSQLQuery($"...")` | with `AddEntity`, yes |
| A read model (DTO) | a [projection](#projections) | no |
| Entities to show, not to change | any entity query above with [`SetReadOnly(true)`](#read-only-queries) | read-only: identity, lazy loading, no snapshot, no writes |
| Bulk read with no unit of work | `Get`, `Query`, `CreateSQLQuery` on an [`IStatelessSession`](sessions.md#reading) | stateless: untracked, no lazy loading |

On `IStatelessSession`, queries never flush and return fresh untracked instances with no identity
map ([stateless reading](sessions.md#reading)). On `ISession`, every query runs in the session:
tracked results share its identity map, and under
`FlushMode.Auto` pending changes are flushed first ([sessions](sessions.md#flush-modes)). The
compiled LINQ of [ADR-0014](../adr/0014-compiled-linq.md) is designed but not built.

## Criteria

For each mapping the generator emits `<Entity>Columns`, one typed descriptor per mapped column
([ADR-0011](../adr/0011-criteria-queries.md)). A criterion is built from them, so a renamed column
or a value of the wrong type is a build error:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, LoadLinesInABatch
var orders = await session
    .Query<Order>()
    .Where(OrderColumns.Id.In(state.FirstBatchedOrderId, state.SecondBatchedOrderId))
    .ListAsync(cancellationToken);
```

```csharp
// The draft page of samples/Ordering, written as criteria
static ValueTask<IList<Order>> DraftPage(
    ISession session,
    OrderId[] ids,
    int skip,
    int take,
    CancellationToken cancellationToken
) =>
    session
        .Query<Order>()
        .Where(OrderColumns.Id.In(ids))
        .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
        .OrderBy(OrderColumns.Number)
        .OrderBy(OrderColumns.Id.Desc())
        .Skip(skip)
        .Take(take)
        .ListAsync(cancellationToken);
```

- A descriptor offers `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `In`, `IsNull`, `IsNotNull`, and `Like`
  on a text column; `Asc()` and `Desc()` order by it. A component's members are flattened
  (`OrderColumns.TotalAmount`, `OrderColumns.TotalCurrency`), a reference's key is a column
  (`OrderColumns.CustomerId`), and a value object compares with its own type through its
  converter.
- `Where` calls are joined by `AND`. `Restrictions.And`, `Or` and `Not` combine criteria, and so do
  the [logical operators](#logical-operators). A test lists one of each kind of criterion:

  ```csharp
  // tests/Torpor.Npgsql.Scenarios/CriteriaScenarios.cs
  var predicates = (Criterion<Order>[])
      [
          OrderColumns.TotalAmount.Eq(20m),
          // ...
          OrderColumns.Notes.IsNull(),
          OrderColumns.Notes.IsNotNull(),
          OrderColumns.Notes.Like("%frag%"),
          OrderColumns.Number.Like("CRITERIA-%"),
          OrderColumns.Id.In(),
          OrderColumns.CustomerId.IsNull(),
          OrderColumns.TotalCurrency.Eq(CurrencyCode.From("BRL")),
          Restrictions.And(
              Restrictions.Or(
                  OrderColumns.TotalAmount.Eq(10m),
                  OrderColumns.TotalAmount.Eq(30m)
              ),
              Restrictions.Not(OrderColumns.Status.Eq(OrderStatus.Placed))
          ),
      ];
  ```

- `ListAsync` returns the rows, `UniqueResultAsync` zero or one entity (two throw
  `NonUniqueResultException`), `CountAsync` the count of rows, ignoring order, paging, fetches,
  locks and the [read-only mode](#read-only-queries).
- A criteria is immutable: each call returns a new one, so a base query can be shared and extended.
- A composite key gets `IdEq(key)` ([mapping](mapping.md#composite-keys)):

  ```csharp
  // tests/Torpor.Npgsql.Scenarios/CompositeKeys/CompositeKeyScenarios.cs
  var criteria = session
      .Query<ClassGroup>()
      .Where(ClassGroupColumns.IdEq(new ClassGroupKey(theirs, id)));
  ```

`SetLockMode` locks the rows a criteria returns ([concurrency](concurrency.md#pessimistic-locks)).

In a table-per-hierarchy mapping ([ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md)),
`Query<Payment>()` returns every type, filtered by the root's `<Entity>Columns`.

A query of a subclass returns that class and the classes mapped below it: `Query<CardPayment>()`
adds a predicate on the discriminator, with the values as parameters. Its `<SubStem>Columns`,
here `CardPaymentColumns`, holds the inherited columns as well as its own:

```csharp
var cards = session
    .Query<CardPayment>()
    .Where(CardPaymentColumns.Amount.Gt(100m))
    .OrderBy(CardPaymentColumns.Last4.Asc());
```

A query of the root cannot filter on a column that only a subclass has: query the subclass.

A subclass has its own associations class too, `CardPaymentAssociations`, with the inherited
references and collections and its own. Pass its descriptors to `Fetch` and `Initialize`.

### Logical operators

`&`, `|` and `!` build what `Restrictions.And`, `Or` and `Not` build, with the same SQL and
parameters; `&&` and `||` are the same as `&` and `|`, as in NHibernate
([ADR-0038](../adr/0038-compiled-linq-queries.md), Decision 2). C# precedence and your parentheses
group the SQL:

```csharp
// tests/Torpor.Npgsql.Scenarios/CriteriaScenarios.cs
var grouped = seeded && (isPlaced || !unannotated) && (isDraft || isPlaced);
```

Both sides are always evaluated, so neither side can guard the other against a `null`. Each binary
operator makes a group of two terms: for a list of terms, pass them all to `Restrictions.And` or
`Or`.

> **Warning:** a criterion is not a condition. `if (criterion)` compiles and never enters its block,
> and `criterion ? x : y` is always `y`.

## Repositories and signature queries

A session context is a typed facade over a session, with one repository per aggregate root
([ADR-0023](../adr/0023-session-context-and-repositories.md)). Declare it in the mapping assembly:

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.cs
[Aggregate(typeof(Order))]
[Aggregate(typeof(Customer))]
public sealed partial class OrderingSession;
```

The generator adds the base class (`SessionContext`), a constructor taking the `ISession`, and the
`Orders` and `Customers` properties. Each repository forwards `Get`, `GetAsync`, `Add`, `Delete` and
`Query()` for its entity, and the context forwards `FlushAsync` and `BeginTransactionAsync`.
`[Aggregate(typeof(Person), Property = "People")]` names a property the default (`Persons`) gets
wrong.

The root and each subtype of a [table-per-hierarchy mapping](../adr/0034-table-per-hierarchy-inheritance.md)
may be listed. Their repositories share one identity map, and a subtype's `Query()` and signature
queries read its own rows only, and its `Get` and `GetAsync` throw `WrongClassException`, not
return `null`, for the identifier of a row of a sibling type.

A `[Sql]` query is not filtered by the discriminator: `{WirePayment}` is the table of the root. One
that returns a subtype filters the rows itself, or a row of another type throws
`WrongClassException`. A count or a command has no such check: `SELECT count(*) FROM {WirePayment}`
counts every payment, and a `DELETE` over it removes the rows of the siblings too. Filter by the
discriminator column under its physical name, which no placeholder stands for, such as
`WHERE kind = 'wire'`.

A placeholder names a class by its simple name. When a flat entity and a type of a hierarchy share
one, it is ambiguous (`TORP0084`), as for two flat entities: write the namespace-qualified name.

When a collection owns the key of its children, the repositories of its child type and of what
derives from it have no `Add`. The `Add` of the root repository, and of any other repository above
such a type, still accepts an instance of it: the session refuses it at the flush with
`InvalidOperationException`, before it writes anything, unless an owner's collection holds it.

A partial method declared without a body in the repository is a query the generator writes from
its signature:

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.OrderRepository.cs
public sealed partial class OrderRepository : IDraftOrders
{
    /// <summary>Lists the orders in a status.</summary>
    public partial ValueTask<IList<Order>> WithStatus(
        OrderStatus status,
        CancellationToken cancellationToken = default
    );

    /// <summary>Lists the orders of a customer in a status.</summary>
    public partial ValueTask<IList<Order>> OfCustomer(
        OrderStatus status,
        CustomerId customerId,
        CancellationToken cancellationToken = default
    );

    /// <summary>Finds the order with a number, or <see langword="null"/>.</summary>
    public partial ValueTask<Order?> FindByNumber(
        OrderNumber number,
        CancellationToken cancellationToken = default
    );

    /// <summary>Gets the order with a number; no such order is an error.</summary>
    public partial ValueTask<Order> GetByNumber(
        OrderNumber number,
        CancellationToken cancellationToken = default
    );

    /// <summary>Counts every order.</summary>
    public partial ValueTask<long> CountAll(CancellationToken cancellationToken = default);

    /// <summary>Tells whether an order is priced in a currency.</summary>
    public partial ValueTask<bool> AnyIn(
        CurrencyCode totalCurrency,
        CancellationToken cancellationToken = default
    );
```

- Each value parameter names a mapped member, ignoring case (`status`, `customerId`, and
  `totalCurrency` for a component member), and is an equality filter; the filters are joined by
  `AND`. The method's name is never read. A parameter that names nothing is TORP0080.
- The return type decides the result: `ValueTask<IList<T>>` a list, `ValueTask<T?>` zero or one,
  `ValueTask<T>` exactly one (none throws `InvalidOperationException` naming the method),
  `ValueTask<long>` a count, `ValueTask<bool>` whether any row matches.
- A `CancellationToken` parameter is passed to the call.
- An `Association<Order>` parameter is a `Fetch` of that association, and several are fetched in
  order. A count or exists query loads nothing to fetch and refuses one (TORP0077).
- A `Page` parameter is the [page](#paging) of the list.
- Anything richer is a [`[Query]` method](#query-methods) (another operator, `OR`, an order), a
  `[Sql]` method, or a method you write over `Query()`.

Use it:

```csharp
// samples/Ordering/Ordering.App/QueryThroughTheContext.cs
order.PlaceFor(customer);
ordering.Customers.Add(customer);
ordering.Orders.Add(order);
await ordering.FlushAsync(cancellationToken);

var ofCustomer = await ordering.Orders.OfCustomer(
    OrderStatus.Draft,
    customer.Id,
    cancellationToken
);

var found = await ordering.Orders.FindByNumber(number, cancellationToken);
var same = await ordering.Orders.GetByNumber(number, cancellationToken);
var drafts = await ordering.Orders.WithStatus(OrderStatus.Draft, cancellationToken);
var count = await ordering.Orders.CountAll(cancellationToken);
```

The context does not own its session; register it per scope over the scope's session, and a
domain port as one of its repositories ([getting started](getting-started.md#with-the-generic-host)).
A repository can implement a port of the domain (`IDraftOrders`) so the domain never sees Torpor's
query types.

## `[Query]` methods

A partial method with `[Query("...")]` is a query written in C#'s query syntax over mapped members.
The generator translates it at build time into the criteria calls you would write:

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.OrderRepository.cs
[Query(
    """
    from o in Orders
    where ids.Contains(o.Id) && o.Status == status
    orderby o.Number, o.Id descending
    select o
    """
)]
public partial ValueTask<IList<Order>> InStatus(
    OrderId[] ids,
    OrderStatus status,
    CancellationToken cancellationToken = default
);
```

- The source after `in` is the repository's own property (`Orders`). `select` takes the range
  variable, or [members of it](#select-in-query). There may be several `where` clauses, joined by
  `AND`, and one `orderby`. An enum stored as text is ordered by that text, not by the constants'
  values. `<` and `>` on a string member compare as the database's collation does; C# has no such
  operator.
- A condition compares a member (`o.Status`, `o.Total.Amount`) with a parameter or a constant, on
  either side, or tests it with `== null` or `!= null`. `&&`, `||`, `!` and parentheses combine
  conditions. `values.Contains(o.Member)` is `In`. A query captures nothing.
- A constant is a constant of the member's enum (`OrderStatus.Placed`), or a `bool`, number or
  string literal of exactly the member's type: `100m` for a `decimal`, not `100`. A value object
  takes a parameter.
- The return types are those of a signature query. An `Association<Order>` parameter is a `Fetch`,
  and a `CancellationToken` is passed to the call.
- A query follows SQL's null semantics, not C#'s. `o.CustomerId != customer` drops the orders with
  no customer, and the build warns (TORP0230). Write `(o.CustomerId != customer || o.CustomerId == null)`
  to keep them, or `(o.CustomerId != customer && o.CustomerId != null)` to say they are not wanted,
  in the same `where`: the warning reads each clause on its own. Under a `!` the two change places,
  and the message says which to write. A built-in function that reads two nullable columns, as
  `!starts_with(o.Member, o.Other)` does, gets no warning, and neither does `coalesce` or a function
  `[SqlFunction]` declares: say what you want of their null rows.
- A null array or collection given to `Contains`, or a default `ImmutableArray<T>`, throws
  `ArgumentNullException` before a query is sent.
- A `Page` parameter is the [page](#paging) of the list; the text says nothing about it.
- A [function](#functions) of a member compares as the member does.
- What is not listed here (joins, arithmetic, other calls) is TORP0092, which says on
  the token what to write instead. Use criteria or `[Sql]` for it. Paging written in the text is a
  build error too: take a `Page` parameter.

### Functions

A query calls functions in two ways that send the same SQL:

| C#, on a `string` member | SQL-style name |
|---|---|
| `c.Name.ToLower()`, `c.Name.ToUpper()` | `lower(c.Name)`, `upper(c.Name)` |
| `c.Name.StartsWith(p)` | `starts_with(c.Name, p)` |
| `c.Name.EndsWith(p)`, `c.Name.Contains(p)` | none |
| `o.Notes ?? fallback` | `coalesce(o.Notes, fallback)` |
| none | `trim(c.Name)`, `length(c.Name)`, `like(c.Name, pattern)` |

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.CustomerRepository.cs
[Query("from c in Customers where lower(c.Name) == name orderby c.Id select c")]
private partial ValueTask<IList<Customer>> NamedInLowerCase(
    string name,
    CancellationToken cancellationToken
);
```

- The database runs the function, so its rules apply, not C#'s. `trim` removes spaces only, not
  tabs or line breaks as `Trim()` does. `length` counts a character outside the Basic Multilingual
  Plane, such as an emoji, once, where `Length` counts two. `lower` and `upper`, `ToLower()` and
  `ToUpper()` included, follow the database's locale and not the current culture: with
  `en_US.utf8`, `upper('ß')` is `'ẞ'`, where C# keeps `'ß'`.
- `StartsWith`, `EndsWith` and `Contains` take their argument literally. In `like` the pattern is
  SQL's: `%` and `_` are wildcards.
- A function is compared with a parameter or a literal of its result's type, not with a member or
  another call. Lower a parameter before the call, as the sample's `Named` does.
- Text functions take `string` members. A value object or an enum stored as text is TORP0094.
- A string literal is written with double quotes, as in C#.
- The only literals a function takes are strings and whole numbers, except in `coalesce`, whose
  fallback is a constant of the member's type. Pass a `bool` or a `decimal` as a parameter.
- `using static Torpor.Contexts.QueryFunctions;` makes a text with SQL-style names compile as C#.

`[SqlFunction]` on the context declares a function of the database, with its result and argument
types. The name is sent without quotes, so PostgreSQL reads it in lower case: a function created
under a quoted name cannot be declared. A schema named like the range variable is read as the
variable: rename the variable. The build does not check for reserved words: a call of a function
named by one may fail when the query runs, or be read as SQL's own construct.

A schema is written as a member access, and one named like a C# keyword takes `@`
(`@public.similarity`). A function that returns `bool` is a condition by itself.

```csharp
// tests/Torpor.Npgsql.Scenarios/QueryTexts/CaptionShelf.cs
[Aggregate(typeof(Caption))]
[SqlFunction("strpos", typeof(int), typeof(string), typeof(string))]
[SqlFunction("pg_catalog.textregexeq", typeof(bool), typeof(string), typeof(string))]
internal sealed partial class CaptionShelf
```

In criteria (`Torpor.Sessions.Queries.Criteria`) the functions that give a value are in `Functions`,
and `Functions.SqlFunction<TEntity, TResult>` calls one of the database by its name. The conditions,
`Like`, `StartsWith`, `EndsWith`, `Contains` and `IsTrue` of a `bool` function, are in
`Restrictions`:

```csharp
var ada = session.Query<Customer>().Where(Functions.Lower(CustomerColumns.Name).Eq("ada"));
```

A value given to a function is bound as it is, with no converter. A column with a converter holds
something else than your values, so `[Query]` refuses it in a function (TORP0094), except as the
first argument of `coalesce`. Criteria do not refuse it: give the function the stored form, except
with `Coalesce`, whose fallback and comparisons go through the converter of its first operand.

## Paging

A signature or `[Query]` method that returns a list takes a `Page` (`Torpor.Sessions.Queries`):

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.OrderRepository.cs
[Query(
    """
    from o in Orders
    where ids.Contains(o.Id) && o.Status == OrderStatus.Draft
    orderby o.Number, o.Id descending
    select o
    """
)]
private partial ValueTask<IList<Order>> PageOfDrafts(
    OrderId[] ids,
    Page page,
    CancellationToken cancellationToken
);
```

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.OrderRepository.cs
ValueTask<IList<Order>> IDraftOrders.ListAsync(
    OrderId[] ids,
    int skip,
    int take,
    CancellationToken cancellationToken
) => PageOfDrafts(ids, Page.Of(skip, take), cancellationToken);
```

- `Page.Of(skip, take)` passes over `skip` rows and returns at most `take`. It is the criteria's
  `Skip` and `Take`: the same SQL and parameters. Neither number may be negative
  (`ArgumentOutOfRangeException`), and `Page.Of(0, 0)` is an empty page.
- `default(Page)` is not a page: the call throws `InvalidOperationException` before a statement is
  sent. So a parameter cannot be optional: `Page page = default` does not mean "every row", and the
  build refuses it (TORP0077). Declare a second method without the page.
- The parameter is recognized by its type, under any name. A method takes at most one, not
  nullable and not optional. A count, an exists or a one-entity result refuses it (TORP0077).
- **Order the rows.** Without an `orderby` that tells every row apart, PostgreSQL may repeat or
  leave out rows from one page to the next, and nothing warns. A signature query has no order, so
  page a `[Query]` that ends its `orderby` with a unique member, as the identifier above.
- A fetched association does not change the page: it is read by its own statement, never a `JOIN`.
- A `[Sql]` method refuses a `Page` (TORP0077): write `LIMIT :take OFFSET :skip` in its text and
  take the two numbers as `int` parameters.

## `[Sql]` methods

A partial method with `[Sql("...")]` runs native SQL whose table and column names come from the
mappings:

```csharp
// samples/Ordering/Ordering.Persistence/OrderingSession.OrderRepository.cs
[Sql(
    "SELECT {o.Number}, {o.Status}, {o.Notes}, {o.TotalAmount} FROM {Order o} WHERE {o.Id} = :id"
)]
public partial ValueTask<OrderSummary?> SummaryOf(
    OrderId id,
    CancellationToken cancellationToken = default
);

// ...
[Sql("SELECT {o.*} FROM {Order o} WHERE {o.Id} = :id")]
public partial ValueTask<Order?> FindNative(
    OrderId id,
    CancellationToken cancellationToken = default
);
```

| Placeholder | Becomes, for `Order` mapped to `orders` |
|---|---|
| `{Order}` | `"orders"`, schema-qualified when the mapping has `Schema(...)` |
| `{Order o}` | `"orders" o`, and registers `o` as the alias of `Order` for the whole text |
| `{o.Status}` | `o."status"` |
| `{Order.Status}` | `"status"`, never qualified |
| `{o.*}`, `{Order.*}` | every mapped column, in the order an entity result reads them |
| `{o.Total.Amount}` | a component member's column |
| `{{`, `}}` | literal braces |

- `:name` is the method's parameter of that name. It is bound, never spliced into the text. `::`
  stays a cast. A parameter the SQL does not use is TORP0087.
- The generator reads only placeholders and `:name`. It never parses or validates the SQL, and adds
  no tenant predicate, lock, order or paging: anything PostgreSQL accepts works, and a statement the
  database rejects fails when it runs.
- The return type decides the result: a mapped entity is tracked (as `AddEntity`), a class is a
  DTO filled by column name, a scalar is one column, `ValueTask` discards the count.

A test context shows an insert that ignores a conflict, a claim that skips locked rows, a delete
that returns what it deleted, an array parameter and a scalar:

```csharp
// tests/Torpor.Npgsql.Scenarios/SqlQueries/WorkQueue.cs (a test context)
/// <summary>Opens an item unless the queue has an open one of that title: the xmin of the new row, or <see langword="null"/>.</summary>
[Sql(
    "INSERT INTO {WorkItem} ({WorkItem.Id}, {WorkItem.Queue}, {WorkItem.Title}, {WorkItem.State}) VALUES (:id, :queue, :title, 'open') ON CONFLICT ({WorkItem.Queue}, {WorkItem.Title}) WHERE {WorkItem.State} = 'open' DO NOTHING RETURNING xmin"
)]
public partial ValueTask<uint?> OpenOnce(
    Guid id,
    string queue,
    string title,
    CancellationToken cancellationToken = default
);

// ...
/// <summary>Claims up to <c>count</c> open items, skipping the rows another transaction holds.</summary>
[Sql(
    "SELECT {w.*} FROM {WorkItem w} WHERE {w.Queue} = :queue AND {w.State} = 'open' ORDER BY {w.Title} LIMIT :count FOR UPDATE OF w SKIP LOCKED"
)]
public partial ValueTask<IList<WorkItem>> Claim(string queue, int count);

/// <summary>Deletes up to <c>count</c> done items and returns their identifiers.</summary>
[Sql(
    "DELETE FROM {WorkItem} WHERE {WorkItem.Id} IN (SELECT {WorkItem.Id} FROM {WorkItem} WHERE {WorkItem.Queue} = :queue AND {WorkItem.State} = 'done' ORDER BY {WorkItem.Title} LIMIT :count) RETURNING {WorkItem.Id}"
)]
public partial ValueTask<IList<Guid?>> Drain(string queue, int count);

// ...
/// <summary>Counts the items among some identifiers: an array is one hole.</summary>
[Sql("SELECT count(*) FROM {WorkItem} WHERE {WorkItem.Id} = ANY(:ids)")]
public partial ValueTask<long> CountAmong(Guid[] ids);

/// <summary>Takes an advisory lock that lasts until the transaction ends, or says another transaction holds it.</summary>
[Sql("SELECT pg_try_advisory_xact_lock(:key)")]
public partial ValueTask<bool> TryLock(long key);
```

An array parameter (`Guid[] ids`, or `OrderId[] ids`) is one hole, bound as a PostgreSQL array
([native SQL](#native-sql)); the data source needs `EnableArrays()` for it
([getting started](getting-started.md#the-data-source)).

`RefreshEntity` says what a returned row does to an entity the session already tracks
([sessions](sessions.md#a-native-write-and-the-entities-the-session-tracks)).

## Native SQL

`session.CreateSQLQuery($"...")` takes an interpolated string. Every hole is a bound parameter,
never SQL text ([parts of a query](#optional-filters) excepted), and binds without boxing ([ADR-0006](../adr/0006-query-runtime-contract.md)). The
API follows NHibernate's names:

```csharp
// samples/Ordering/Ordering.App/TenantRoutingWalkthrough.cs
var bound = await session
    .CreateSQLQuery(
        $"SELECT count(*) FROM order_notes WHERE tenant_id = {identifier.Value}"
    )
    .UniqueResultAsync<long>(cancellationToken);
```

A hole of an array or a `List<T>` is one parameter, bound as a PostgreSQL array, so write
`= ANY({ids})`. It works for the driver's types (`Guid[]`) and for a type with a registered conversion
(`OrderId[]`, or an enum, stored as text, as a number or as a [native database
enum](mapping.md#enums), which binds typed as the database's enum array), converted element by
element. A NULL element stays NULL, and a null collection binds NULL. The data source needs
`EnableArrays()` ([getting started](getting-started.md#the-data-source)).

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlTypedArrayScenarios.cs
var byArray = await session
    .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id = ANY({ids})")
    .UniqueResultAsync<long>();
```

Binding an array or list of these throws `InvalidOperationException`; write one hole per value:

- a type converted to `byte` or `sbyte`;
- elements that can be NULL (`T?[]`, or any array of a class value object) over a value provider
  type outside Torpor's core set and `uint`. The ones that bind are `Guid`, `int`, `long`, `short`,
  `bool`, `float`, `double`, `decimal`, `char`, `DateTime`, `DateTimeOffset`, `DateOnly`,
  `TimeOnly`, `TimeSpan` and `uint`.

An array of a [native database enum](mapping.md#enums) binds typed as the database's enum array.

Arrays of JSON documents are not bound, and neither are `IReadOnlyList<T>` and `IEnumerable<T>`:
pass an array or a `List<T>`. A null or empty array over `DateTime` is typed `timestamp[]`; cast
the hole (`{stamps}::timestamptz[]`) where the statement needs `timestamptz[]`.

| Call | Returns |
|---|---|
| `.UniqueResultAsync<T>()`, `.ListAsync<T>()` | one column of zero or one row, or of every row |
| `.AddEntity<T>()` then `.UniqueResultAsync()`, `.ListAsync()` | tracked entities; the row must carry every mapped column |
| `.SetResultTransformer(Transformers.AliasToBean<T>())` | [DTOs](#projections) |
| `.ExecuteUpdateAsync()` | the affected rows |

Each has a synchronous twin (`UniqueResult`, `List`, `ExecuteUpdate`). A native entity query can
write and return rows:

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlReturningScenarios.cs
var returned = await session
    .CreateSQLQuery($"UPDATE orders SET notes = {notes} WHERE id = {id} RETURNING *")
    .AddEntity<Order>()
    .UniqueResult(api);
```

Native SQL is not rewritten: a tenant-column session adds no tenant predicate to it
([multi-tenancy](multi-tenancy.md#native-sql)).

### Optional filters

A `SqlFragment` is a part of a native query: SQL text with its values, made from an interpolated
string with `SqlFragment.Of` and spliced into `CreateSQLQuery` by a hole
([ADR-0042](../adr/0042-native-sql-parts.md)). A search with optional filters is built from parts:

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/OrderSearch.cs
public SqlFragment Filter(Guid tenantId)
{
    var status = Status is { } wanted
        ? SqlFragment.Of($"o.status = {wanted}")
        : SqlFragment.Empty;

    var total = MinimumTotal is { } minimum
        ? SqlFragment.Of($"o.total_amount >= {minimum}")
        : SqlFragment.Empty;

    var customers =
        CustomerIds.Length > 0
            ? SqlFragment.Of($"o.customer_id = ANY({CustomerIds})")
            : SqlFragment.Empty;

    return SqlFragment.Where(
        SqlFragment.Of($"o.tenant_id = {tenantId}"),
        status,
        total,
        customers
    );
}

public SqlFragment Order() =>
    NewestFirst ? SqlFragment.Of($"o.placed_at DESC, o.id") : SqlFragment.Of($"o.number");
```

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/SqlFragmentScenarios.cs
var where = search.Filter(tenantId);
var order = search.Order();
var pageSize = 10;

return session
    .CreateSQLQuery(
        $"SELECT o.number FROM fragment_orders o {where} ORDER BY {order} LIMIT {pageSize}"
    )
    .ListAsync<string>()
    .AsTask();
```

With a status and a customer, newest first, this sends:

```sql
SELECT o.number FROM fragment_orders o WHERE (o.tenant_id = $1) AND (o.status = $2) AND (o.customer_id = ANY($3)) ORDER BY o.placed_at DESC, o.id LIMIT $4
```

Each hole of a fragment is bound as a direct hole of the same type, and the statement numbers the
parameters when the fragment is spliced. A fragment holds no session: it can be a field or a
`static readonly` constant, and serves both session kinds. A `MappedName` hole and another fragment
are text; everything else is a parameter.

| Call | Every part is `Empty` | Otherwise |
|---|---|---|
| `SqlFragment.And(...)` | `Empty`, also with no argument | the parts joined with `AND`, each in parentheses |
| `SqlFragment.Or(...)` | `Empty`; with no argument it throws `ArgumentException` | the parts joined with `OR`, each in parentheses |
| `SqlFragment.Where(...)` | `Empty`, also with no argument | `WHERE` and the parts joined with `AND` |

Choose an order or a column name with a `switch` between fragments, or a `MappedName` hole. There is
no way to make a fragment from a `string`, and an identifier never comes from data. A fragment is not
a value: a hole that would bind one as a parameter, such as `{fragments}` over a `SqlFragment[]`,
throws `InvalidOperationException` (combine them with `And` or `Or`). Other shapes, such as an
`IEnumerable<SqlFragment>`, a `SqlFragment?[]` or a fragment array held in an `object`, are refused
only by the driver, when the query runs. A `[Sql]` method does not take
a fragment (TORP0088).

Rules to follow, because Torpor does not parse SQL:

- **Conditions go through `And`, `Or` or `Where`**, the tenant predicate included, and put it
  **first**. A fragment spliced directly gets no parentheses, so
  `WHERE {filter} AND tenant_id = {tenant}` with a `filter` of `a OR b` returns other tenants' rows.
- **Each part is lexically complete:** its parentheses, quotes and comments are closed within it. A
  part that is not can widen the statement with no error, and the tenant predicate first does not
  protect against a part that closes a parenthesis. A fragment whose text contains `--` ends with a
  line break, so its comment hides nothing that follows.
- **No `$1` in the text.** It refers to the first parameter of the whole statement, whatever that
  is.
- **An empty `Where` filters nothing.** `DELETE FROM orders {where}` with every part empty deletes
  every row; check `where.IsEmpty` before a write.
- **Keep the order of the parts fixed**, so that the same filters give the same statement text, and
  use `= ANY({ids})` for a list: it is one parameter and one text, where one part per element would
  give a new statement for each length.
- **`default(SqlFragment)` is not `Empty`:** it throws wherever it is used, so a part nobody assigned
  cannot vanish from a statement.

Values are kept by reference: an array changed after `Of` binds its new content. A hole that cannot
bind throws from `CreateSQLQuery`, not from `Of`. Do not call `AppendLiteral` of a handler by hand:
it is unsupported and gives up injection safety (the analyzers report CA1857 for a text that is no
constant).

## Read-only queries

A query that loads entities can load them read-only: tracked, with their identity and lazy
collections, but with no snapshot, so they are never compared or written and a change made to one
in memory is ignored ([sessions](sessions.md#read-only-entities),
[ADR-0032](../adr/0032-read-only-entities.md)). Without a call of its own, every query reads in the
session's `DefaultReadOnly` mode, which is `false` unless the application sets it.

```csharp
// tests/Torpor.Npgsql.Scenarios/ReadOnly/ReadOnlyScenarios.cs
var query = session
    .Query<Order>()
    .Where(OrderColumns.Id.Eq(OrderId.From(id)))
    .Fetch(OrderAssociations.Lines)
    .SetReadOnly(true);
```

| Query | How it says the mode |
|---|---|
| `Get` | no overload: it reads in `DefaultReadOnly`; `session.SetReadOnly(entity, true)` turns a writable instance read-only afterwards |
| [Criteria](#criteria) | `.SetReadOnly(true)` or `.SetReadOnly(false)`, in either direction against the default. Like every modifier it returns a new criteria and the last call wins; its `Fetch` statements read in the same mode; it combines with `SetLockMode`; `Count` ignores it |
| [Signature queries](#repositories-and-signature-queries) | no flag of their own: they read in `DefaultReadOnly` |
| [`[Sql]` methods](#sql-methods) | `[Sql("...", ReadOnly = true)]` reads the method's entities read-only; without it, or with `false`, the method reads in `DefaultReadOnly`. On a method that returns no entity it is TORP0077 |
| [Native SQL](#native-sql) | `.SetReadOnly(true)` **before** `.AddEntity<T>()`, which reads it; a scalar, a transformer and `ExecuteUpdate` ignore it, since they track nothing. A query already run or consumed refuses it |
| [Projections](#projections) | none needed: a DTO is never tracked |

```csharp
// tests/Torpor.Npgsql.Scenarios/ReadOnly/TopicShelf.cs (a test context)
/// <summary>Lists the topics of a title, read-only whatever the session's default.</summary>
[Sql("SELECT {t.*} FROM {Topic t} WHERE {t.Title} = :title", ReadOnly = true)]
public partial ValueTask<IList<Topic>> Titled(
    string title,
    CancellationToken cancellationToken = default
);
```

A query meets the instances the session already tracks as they are. A read-only query returns a
writable instance unchanged, and it stays writable. A writable query, explicit or by default,
**promotes** a read-only instance it returns (or fetches) to writable, taking its current state as
its snapshot; a lazy or batched collection load and `Initialize` never promote
([sessions](sessions.md#read-only-entities)). An entity mapped
[`Mutable(false)`](mapping.md#immutable-entities-mutablefalse) is read-only whatever the query
says.

## Projections

A DTO is filled from columns by name or snake_case name, ignoring case (`total_amount` fills
`TotalAmount`), through its constructor or its settable members. Nothing is tracked. The DTO
references nothing of Torpor:

```csharp
// samples/Ordering/Ordering.Domain/Orders/Reading/OrderSummary.cs
public sealed record OrderSummary(
    OrderNumber Number,
    OrderStatus Status,
    string? Notes,
    decimal TotalAmount
);
```

Two ways to fill one: a `[Sql]` method that returns it (`SummaryOf` above), or native SQL with
`Transformers.AliasToBean<T>()`. The scenario below projects the tests' own `OrderSummary`
(`tests/Torpor.Npgsql.Scenarios/NativeSql/Projections/OrderSummary.cs`), a record with `Id`,
`Number`, `Status`, `Notes`, `PlacedAt`, `TotalAmount`, an optional `Channel` and a settable
`Lines`, not the sample's four-member record:

```csharp
// tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlProjectionScenarios.cs
/// <summary>One transformer for every session and thread of these scenarios, as NHibernate users keep one.</summary>
private static readonly ResultTransformer<OrderSummary> Summaries =
    Transformers.AliasToBean<OrderSummary>();

// ...
var summaries = await session
    .CreateSQLQuery(
        $"SELECT id, number, status, notes, placed_at, total_amount FROM orders WHERE id IN ({first}, {second}) ORDER BY id = {second}"
    )
    .SetResultTransformer(Summaries)
    .List(api);
```

The generator replaces each `AliasToBean<T>()` call with a generated reader
([ADR-0015](../adr/0015-dto-projection-runtime-shape.md)), so the call must name a concrete type
(TORP0045 to TORP0055). A member a column does not fill keeps its default (an optional parameter,
a settable property). A column no member accepts, two columns for one member, or a needed member
without a column throws `InvalidOperationException` before the first row is read. Value objects and enums of a mapped entity are read through their
converters and storages.

A converter whose domain type is itself a provider type, such as a `string` to `string`
converter that encrypts or normalizes a text, is not applied by these reads. Native SQL read
through `AliasToBean<T>()`, and a scalar or a scalar list (`UniqueResult<T>`, `List<T>`), converts
by the CLR type alone, and such a converter is not registered for its type: it applies to the
column of its mapping only, or it would rewrite every `string` any query reads. The stored value is
returned. Reading the entity applies the converter; a DTO or a scalar that needs the domain value
has to call `FromProvider` itself, or the member can be given a type of its own.

### Columns of a criteria

A [criteria](#criteria) can read columns instead of its entity
([ADR-0041](../adr/0041-projections-in-criteria.md)). `SetProjection` comes last, after the
filters, the order and the paging. One column gives its values; a list fills a DTO:

```csharp
// tests/Torpor.Npgsql.Scenarios/ProjectedReads/CriteriaProjectionScenarios.cs
var list = Projections
    .ProjectionList<Shipment>()
    .Add(Projections.Property(ShipmentColumns.Code))
    .Add(Projections.Property(ShipmentColumns.Priority))
    .Add(Projections.Property(ShipmentColumns.Weight), "kilos");

var summaries = session
    .Query<Shipment>()
    .OrderBy(ShipmentColumns.Code)
    .SetProjection(list)
    .SetResultTransformer(Transformers.AliasToBean<ShipmentSummary>());
```

`ShipmentSummary` is shortened here. Each value is read as the column's mapping reads it, with its
converter and enum storage, so a member has the column's type or its nullable form. An alias
defaults to the column's member name (`Code`, `TotalAmount`). Names and types are checked by
`SetResultTransformer`, before anything reaches the database. A NULL fails unless the member is
nullable, or, for one column, unless the projection says `.OrNull()`. `Projections.Distinct` takes
a column or a list. A criteria with a lock mode or a `Fetch` has no projection. `Where` takes
`Restrictions` and [functions](#functions) as in any criteria, and `Skip` and `Take` page the
projected rows, after `Distinct`; `Count` ignores them.

A projection, one or a list, takes columns and not functions:
`Projections.Property(Functions.Lower(column))` does not compile (CS0411). Project the column and
apply the function to the result, or write the statement in [`[Sql]`](#sql-methods).

A hand-written `IProjection<T>` is accepted by a criteria only if it declares `UsesColumnReaders`
and reads each value through `ProjectionColumnReaders.TryGet`.

### `select` in `[Query]`

A `[Query]` selects its range variable, one member, or a `new` of members, and generates the
criteria calls above ([ADR-0041](../adr/0041-projections-in-criteria.md), Decision 6):

```csharp
// tests/Torpor.Npgsql.Scenarios/QueryTexts/ErrandBoard.cs
[Query("from e in Errands where ids.Contains(e.Id) orderby e.Code select e.Runner")]
public partial ValueTask<IList<Guid?>> RunnersOf(Guid[] ids);

[Query(
    "from e in Errands where ids.Contains(e.Id) orderby e.Code select new ErrandCard(e.Code, e.Runner)"
)]
public partial ValueTask<IList<ErrandCard>> CardsOf(Guid[] ids);
```

About a `select` of a member or a `new`:

- `new T { Member = e.Member }` fills settable properties. A constructor takes its arguments by
  position.
- After a `select` of a member, `long` and `bool` are that value, not a count.
- `ValueTask<T?>` is null for no row. `ValueTask<T>` throws for no row and for a second one, and, as
  a list does, for a NULL in a column mapped NOT NULL.
- A method that returns a list may take a [`Page`](#paging), and the `where` may call
  [functions](#functions).
- A function in the `select` is TORP0092: select the member and apply the function to the result, or
  use `[Sql]`.
- The build refuses a column that may be null going into a member or type without `?` (TORP0290),
  another type (TORP0291) and a `new` that does not match (TORP0292).
- The class is matched by name: type arguments written after it are not checked, the return type's
  are used.
- A query with a `select` takes no `Association` parameter.

## Fetch strategies

A loaded entity holds the key of each reference and an unloaded list for each collection. Nothing
loads them implicitly except reading a collection ([ADR-0017](../adr/0017-fetch-strategies.md),
[ADR-0022](../adr/0022-explicit-reference-state.md)). Four ways to load them, from lazy to eager:

**Read the collection.** The first read loads it, synchronously. Load it without blocking a thread
with `InitializeAsync`:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, LoadLines
Expect.That(!LazyCollections.IsInitialized(order.Lines), "The lines were loaded eagerly.");

await session.InitializeAsync(order.Lines, cancellationToken);
```

**Batch the lazy loads.** With `.BatchSize(n)` on the collection mapping, reading one owner's
collection loads the collections of up to `n` owners the session holds, in one statement:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, LoadLinesInABatch
// BatchSize(25): reading the lines of the first order loads those of the second in the same statement.
_ = orders[0].Lines.Count();

Expect.That(
    LazyCollections.IsInitialized(orders[1].Lines),
    "The lines of the second order were not loaded with the first's (BatchSize)."
);
```

**Initialize a reference** of one owner or many, in one statement:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, LoadCustomer
// Loading the customer is a session call, never a getter: one statement, then the reference
// holds the target.
await session.InitializeAsync(order, OrderAssociations.Customer, cancellationToken);
```

```csharp
// tests/Torpor.Npgsql.Scenarios/NpgsqlScenarios.cs (many owners)
await reload.Initialize(api, listed, OrderAssociations.Customer);
```

**Fetch with the query.** `Fetch(association)` loads a collection or a reference of every returned
entity with one more statement, keyed by the returned ids, never a `JOIN`, so `Skip` and `Take`
stay exact:

```csharp
// samples/Ordering/Ordering.App/OrderWalkthrough.cs, FetchLinesWithTheOrders
// Fetch: the lines of every listed order load with the list, in one more statement.
var orders = await session
    .Query<Order>()
    .Where(OrderColumns.Id.In(state.FirstBatchedOrderId, state.SecondBatchedOrderId))
    .Fetch(OrderAssociations.Lines)
    .ListAsync(cancellationToken);
```

`GetAsync(id, association)` does the same for one entity:

```csharp
// tests/Torpor.Npgsql.Scenarios/Contexts/ContextScenarios.cs
var loaded = (await ordering.Orders.GetAsync(order.Id, OrderAssociations.Lines))!;
```

`<Entity>Associations` holds one descriptor per reference and collection; a key-only member has
none. A target the session already tracks costs no statement. A reference whose key has no row
throws `ObjectNotFoundException`. Batched and fetched loads bind their keys as one array, so the
data source needs `EnableArrays()` ([getting started](getting-started.md#the-data-source)). On an
`IStatelessSession`, `Query<T>().Fetch(...)` loads both many-to-one references (sharing loaded
targets within that call) and one-to-many and element collections (returned initialized and
read-only, where mutating members throw `NotSupportedException`); there is no `Initialize`, and
unfetched collection fields hold detached bags that throw `LazyInitializationException` on read.
Changing an unfetched one throws the same for a one-to-many, and `NotSupportedException` for an
element collection ([stateless reading](sessions.md#reading)).

(Snippets from tests use the suite's `api` helpers; see the
[guide's conventions](README.md#about-the-snippets).)
