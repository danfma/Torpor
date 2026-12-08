# Spike: a generated session context with typed repositories

- **Status:** Spike, for the owner to decide (2026-12-08). Not an ADR, and not meant to be merged as it is.
- **Branch:** `spike/session-context` (from `main` 9fae5d7).
- **Answers:** the owner's idea of 2026-12-08 (a partial context that lists entities through an
  attribute, a typed repository per root, partial methods with queries, a query language in an
  attribute) and
  the two owner directions of 2026-12-05 (specification §8, items 7 and 8: typed per-entity
  accessors, and native SQL that names entities and properties).
- **Run it:** `scripts/test-context-spike.sh` (Native AOT, then JIT, against PostgreSQL in Docker
  or `TORPOR_TEST_PG`). See the errors: `dotnet build samples/Ordering/Ordering.Persistence -p:SpikeErrors=true`.
- **Follow-up (2026-12-08):** the owner asked for a "more LINQ" syntax (`from … select …`) instead of
  HQL. The `[Hql]` subset is replaced by `[Query]`, a C# query expression parsed with Roslyn
  (section 4). The HQL code is kept in the history (commit 7df68b0), and its sizing in section 4b.
- **Second follow-up (2026-12-08):** functions in `[Query]`, both as C# members and as decoupled SQL
  names, run end to end, and the comparison is in section 4c. The recommendation is both, layered.

## Summary

[Certain] The prototype compiles and runs end to end against PostgreSQL 18, under the JIT and as
a Native AOT binary with no IL warning. Every query kind the owner described works: typed `Get`,
`Add`, `Delete`, a query derived from the method signature, a C# query expression in `[Query]`, a query in
native SQL with mapped-name placeholders, a method written by hand in the same partial class, and
a domain port implemented by the generated repository.

[Certain] No new execution path was needed. Signature and `[Query]` queries become criteria queries
(ADR-0011) over the generated `<Stem>Columns`. SQL queries become `CreateSQLQuery($"…")` (ADR-0006)
with holes, and `AddEntity<T>()` for entities. The runtime gained only a base class and three
attributes (97 lines, `src/Torpor/Contexts`).

[Certain] The C# query syntax costs 366 code lines, one translator over Roslyn's tree, against 508
for the hand-written HQL lexer, parser and translator (both counted after formatting, section 4.1).
Roslyn removed the lexer and parser entirely (338 lines); binding its richer tree costs more than
binding HQL's. Any query language here is cheap only while it maps onto criteria: joins, `select`,
aggregates and subqueries all need runtime work that criteria does not have today (sections 4 and 4b).

**Recommendation:** ship the context with signature queries and SQL placeholders first. Add
`[Query]` (C# query syntax, not HQL) as a second slice, scoped to what criteria can run, and grow
it only together with criteria (section 5).

## 1. The API as the user writes it

### 1.1 The context and its repositories (`samples/Ordering/Ordering.Persistence/Sessions/OrderingSession.cs`)

The context lives in the persistence assembly, next to the mappings (section 3.2). The domain is
unchanged, except for the port `IOrderReports` the spike adds to show extension through an interface.

```csharp
[Aggregate(typeof(Order))]
[Aggregate(typeof(Customer))]
public sealed partial class OrderingSession
{
    public sealed partial class OrderRepository : IOrderReports
    {
        // 1. By signature: the parameter `status` names the member Status, so it is an equality filter.
        public partial ValueTask<IList<Order>> FindByStatus(
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        // By signature, a single optional result: the return type decides.
        public partial ValueTask<Order?> FindByNumber(
            OrderNumber number,
            CancellationToken cancellationToken = default
        );

        // By signature, a count.
        public partial ValueTask<long> CountByStatus(
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        // 2. A C# query expression in a string, parsed by Roslyn, translated to criteria at compile
        //    time. `status` and `minimum` are the method parameters, by their bare names.
        [Query(
            "from o in Orders where o.Status == status && o.Total.Amount > minimum orderby o.PlacedAt descending select o"
        )]
        public partial ValueTask<IList<Order>> LargeOrders(
            OrderStatus status,
            decimal minimum,
            CancellationToken cancellationToken = default
        );

        // 3. In native SQL with mapped-name placeholders: a join, and PostgreSQL's SKIP LOCKED.
        [Sql(
            "SELECT {o.*} FROM {Order o} JOIN {Customer c} ON {c.Id} = {o.CustomerId} "
                + "WHERE {c.Name} = :customerName AND {o.Status} = :status "
                + "ORDER BY {o.Number} FOR UPDATE OF o SKIP LOCKED"
        )]
        public partial ValueTask<IList<Order>> LockPendingOf(
            string customerName,
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        // 4. Extension through an interface: implements the domain port IOrderReports.
        [Sql("SELECT count(*) FROM {Order} WHERE {Order.Total.Amount} >= :minimum")]
        public partial ValueTask<long> CountAtLeast(
            decimal minimum,
            CancellationToken cancellationToken = default
        );

        // 5. Extension by hand, in the same partial class, over the generated typed columns.
        public ValueTask<IList<Order>> DraftsOf(
            CustomerId customer,
            CancellationToken cancellationToken = default
        ) =>
            Query()
                .Where(OrderColumns.CustomerId.Eq(customer))
                .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
                .OrderBy(OrderColumns.Number)
                .ListAsync(cancellationToken);
    }

    // A second root, with one query.
    public sealed partial class CustomerRepository
    {
        public partial ValueTask<Customer?> FindByName(
            string name,
            CancellationToken cancellationToken = default
        );
    }
}
```

```csharp
// Ordering.Domain: the port. It carries no Torpor attribute, so the domain stays persistence-ignorant.
public interface IOrderReports
{
    ValueTask<long> CountAtLeast(decimal minimum, CancellationToken cancellationToken = default);
}
```

### 1.2 Using it (`samples/Ordering/Ordering.ContextSpike/ContextWalkthrough.cs`, excerpt)

```csharp
await using var session = factory.OpenSession();
var db = new OrderingSession(session);

var order = await db.Orders.GetAsync(orderId);          // db.Orders.GetAsync(customerId) is CS1503
var large = await db.Orders.LargeOrders(OrderStatus.Placed, 1000m);
var drafts = await db.Orders.DraftsOf(customerId);
IOrderReports reports = db.Orders;                      // the application sees only the port

db.Customers.Add(customer);
db.Orders.Delete(drafts[0]);
await db.FlushAsync();                                  // NHibernate's Flush, not SaveChanges

await using var transaction = await db.BeginTransactionAsync();
var locked = await db.Orders.LockPendingOf("Ana", OrderStatus.Placed);
await transaction.CommitAsync();
```

### 1.3 The generated code, one of each

The generated file is `OrderingSession.Context.g.cs`. These excerpts are verbatim, except that
`global::` qualifiers are shortened here for reading.

```csharp
partial class OrderingSession : Torpor.Contexts.SessionContext
{
    public OrderingSession(ISession session) : base(session) { }

    private OrderRepository? _orders;

    public OrderRepository Orders => _orders ??= new OrderRepository(Session);

    partial class OrderRepository
    {
        internal OrderRepository(ISession session) => Session = session;

        public ISession Session { get; }

        // The basics: the identifier type is the mapping's, so another one does not compile.
        public ValueTask<Order?> GetAsync(OrderId id, CancellationToken cancellationToken = default) =>
            Session.GetAsync<Order, OrderId>(id, cancellationToken);

        public Order? Get(OrderId id) => Session.Get<Order, OrderId>(id);

        public void Add(Order entity) => Session.Add(entity);

        public void Delete(Order entity) => Session.Delete(entity);

        public ICriteria<Order> Query() => Session.Query<Order>();

        // Signature query.
        public partial ValueTask<IList<Order>> FindByStatus(OrderStatus @status, CancellationToken @cancellationToken) =>
            Session.Query<Order>()
                .Where(OrderColumns.Status.Eq(@status))
                .ListAsync(@cancellationToken);

        // [Query] (C# query syntax).
        public partial ValueTask<IList<Order>> LargeOrders(OrderStatus @status, decimal @minimum, CancellationToken @cancellationToken) =>
            Session.Query<Order>()
                .Where(Restrictions.And(OrderColumns.Status.Eq(@status), OrderColumns.TotalAmount.Gt(@minimum)))
                .OrderBy(OrderColumns.PlacedAt.Desc())
                .ListAsync(@cancellationToken);

        // SQL query: placeholders expanded at compile time, parameters become interpolation holes.
        public partial ValueTask<IList<Order>> LockPendingOf(string @customerName, OrderStatus @status, CancellationToken @cancellationToken) =>
            Session.CreateSQLQuery($@"SELECT o.id, o.number, o.status, o.notes, o.placed_at, o.version, o.total_amount, o.total_currency, o.customer_id FROM orders o JOIN customers c ON c.id = o.customer_id WHERE c.name = {@customerName} AND o.status = {@status} ORDER BY o.number FOR UPDATE OF o SKIP LOCKED")
                .AddEntity<Order>()
                .ListAsync(@cancellationToken);

        // SQL scalar query (the port's method).
        public partial ValueTask<long> CountAtLeast(decimal @minimum, CancellationToken @cancellationToken) =>
            Session.CreateSQLQuery($@"SELECT count(*) FROM orders WHERE orders.total_amount >= {@minimum}")
                .UniqueResultAsync<long>(@cancellationToken);
    }
    // ... CustomerRepository likewise.
}
```

### 1.4 The rules the prototype implements

- **Return type → result.** The prototype accepts five return types. `ValueTask<IList<T>>` gives a
  list. `ValueTask<T?>` gives zero or one row, through `UniqueResult`. `ValueTask<T>` gives exactly
  one row and throws when none is found. `ValueTask<long>` is a count and `ValueTask<bool>` an
  exists. Any other type is TORP0101. For an entity result, `T` must be the entity the query reads
  (TORP0102). A SQL query may return any mapped entity, through `AddEntity`.
- **Signature queries.** Every parameter except the `CancellationToken` must name a typed column of
  the root, ignoring case: `status`, `number`, `customerId` (a reference's key) or `totalAmount`
  (a component's member). Each parameter is an equality filter, and the filters are joined by AND.
  The method name is never parsed, so `FindByStatus`, `Placed` or `Whatever` all behave the same.
- **`[Query]`, C# query syntax.** The grammar is C#'s own:
  `from o in Orders [where …]* [orderby path [ascending|descending], …] select o`. The source is a
  repository property of the context. Paths go through the range variable (`o.Status`, and
  `o.Total.Amount` for a component member). The comparisons are `== != < <= > >=`, either way
  round (`minimum < o.Total.Amount` is mirrored), plus `== null` and `!= null`. Conditions combine
  with `&&`, `||`, `!` and parentheses. Values are method parameters by their bare names. Section 4
  lists what is refused.
- **SQL placeholders.** The SQL itself is never parsed: the generator recognizes only placeholders,
  `:name` parameters, string literals and `--` comments.
  - `{Order}` becomes the table, and `{Order o}` the table with the alias `o`.
  - `{o.Status}` and `{Order.Total.Amount}` become the qualified column. `{Order.X}` uses the
    entity's alias when it has one.
  - `{o.*}` becomes every mapped column, qualified, which is what `AddEntity` reads.
  - `:name` binds the method parameter `name`, while `::` stays a cast. `{{` and `}}` are literal braces.
  - Any mapped entity of the assembly can be named, not only an aggregate, because SQL joins
    child tables freely.
- **Parameters.** In `[Sql]`, every `:name` must be a method parameter (TORP0107). In `[Query]`,
  every identifier other than the range variable must be one (TORP0114). Every method parameter
  must be used (TORP0108), and in `[Query]` its type must be the column's domain type (TORP0104).
  `[Query]` checks the type through the column descriptor. SQL does not check it, because a hole's column is unknown without
  parsing the SQL. The runtime then binds the hole through the registered value conversions.

## 2. The compile errors, verbatim

They come from `samples/Ordering/Ordering.Persistence/SpikeErrors/BrokenSession.cs`, built with
`-p:SpikeErrors=true`, after the `[Query]` follow-up. Each error is located on the parameter, the
method name, or the exact offending token inside the query string (line, column), including inside
a concatenation of literals and a single-line raw string (section 4.2).

```text
BrokenSession.cs(14,2): error TORP0100: 'Ordering.Domain.Orders.OrderNote' is listed as an aggregate of 'BrokenSession' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings
BrokenSession.cs(22,13): error TORP0103: Parameter 'state' of 'FindByState' matches no mapped member of 'Order', so it cannot be an equality filter; the members are: id, number, status, notes, placedAt, version, totalAmount, totalCurrency, customerId
BrokenSession.cs(28,13): error TORP0104: Parameter 'status' is 'string', but 'Order.Status' compares with 'Ordering.Domain.Orders.OrderStatus'
BrokenSession.cs(33,42): error TORP0101: 'FindByNumber' returns 'System.Threading.Tasks.Task<System.Collections.Generic.List<Ordering.Domain.Orders.Order>>', which a repository query cannot produce; return ValueTask<IList<Order>>, ValueTask<Order?>, ValueTask<Order>, ValueTask<long> (count) or ValueTask<bool> (exists)
BrokenSession.cs(37,51): error TORP0102: 'CustomersByStatus' returns 'Ordering.Domain.Customers.Customer' rows, but its query reads 'Ordering.Domain.Orders.Order'
BrokenSession.cs(40,84): error TORP0109: Query: CS1733: Expected expression
BrokenSession.cs(44,40): error TORP0106: Query: 'Order' has no mapped member 'Stauts'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(48,40): error TORP0111: Query: 'Total' is a component; compare one of its members: Total.Amount, Total.Currency
BrokenSession.cs(52,27): error TORP0110: Query: 'Order' is not a repository of 'BrokenSession'; known: Orders
BrokenSession.cs(56,57): error TORP0115: Query: the literal 100m is not supported yet; pass it as a method parameter
BrokenSession.cs(60,57): error TORP0104: Parameter 'minimum' is 'int', but 'Order.Total.Amount' compares with 'decimal'
BrokenSession.cs(60,80): error TORP0114: Query: 'statsu' is neither the range variable 'o' nor a parameter of 'WrongParameters'
BrokenSession.cs(61,77): error TORP0108: Parameter 'status' of 'WrongParameters' is not used by its query
BrokenSession.cs(64,34): error TORP0115: Query: 'join' is not supported yet; the criteria runtime has no joins
BrokenSession.cs(67,41): error TORP0115: Query: the projection 'select new { o.Number }' is not supported yet; select the range variable ('select o')
BrokenSession.cs(73,34): error TORP0115: Query: 'group' is not supported yet; the criteria runtime has no aggregates
BrokenSession.cs(77,45): error TORP0106: Query: 'Order' has no mapped member 'PlacedOn'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(81,42): error TORP0106: Query: 'Order' has no mapped member 'Numbr'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(85,40): error TORP0115: Query: the method call 'o.Lines.Any(l => l.Quantity > 1)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(88,40): error TORP0115: Query: the method call 'o.Lines.Select(l => l.Description)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(91,40): error TORP0115: Query: the method call 'o.Notes.Substring(1)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(94,40): error TORP0115: Query: the method call 'o.Notes.Trim()' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(97,40): error TORP0115: Query: the method call 'string.IsNullOrEmpty(o.Notes)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(100,40): error TORP0115: Query: the method call 'Formats.Normalize(o.Notes)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(104,40): error TORP0116: Query: 'unaccent' is not a known SQL function; known: lower, coalesce, like, starts_with, upper (declared); declare others with [SqlFunction] on the context, or use [Sql]
BrokenSession.cs(107,40): error TORP0117: Query: 'lower' takes 1 argument(s) (text), but 2 were given
BrokenSession.cs(110,40): error TORP0117: Query: 'upper' takes 1 argument(s) (string), but 2 were given
BrokenSession.cs(113,58): error TORP0104: Parameter 'count' is 'int', but 'the compared value' compares with 'string'
BrokenSession.cs(116,46): error TORP0115: Query: 'o.Number' (Ordering.Domain.Orders.OrderNumber) as a text function argument is not supported yet; only string members are supported
BrokenSession.cs(120,22): error TORP0105: SQL placeholder '{Ordr.*}' names no mapped entity or alias; known: Customer, OrderLine, Order
BrokenSession.cs(124,49): error TORP0106: SQL: 'Order' has no mapped member 'PlacedOn'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(138,33): error CS1503: Argumento 1: não é possível converter de "Ordering.Domain.Customers.CustomerId" para "Ordering.Domain.Orders.OrderId"
```

The queries behind these errors:

| Line | Declaration |
|---|---|
| 22 | `FindByState(OrderStatus state, …)`, a signature query |
| 28 | `FindByStatus(string status, …)`, a signature query |
| 33 | `Task<List<Order>> FindByNumber(OrderNumber number)` |
| 37 | `[Query("from o in Orders where o.Status == status select o")] ValueTask<IList<Customer>> …` |
| 40 | `[Query("from o in Orders where o.Status == status orderby o.PlacedAt select")]`: Roslyn's own CS1733 |
| 44 | `[Query("from o in Orders where o.Stauts == status select o")]` |
| 48 | `[Query("from o in Orders where o.Total > minimum select o")]`, the brief's example (section 4b.4) |
| 52 | `[Query("from o in Order where …")]`: the entity type name is not a source |
| 56 | `[Query("from o in Orders where o.Total.Amount > 100m select o")]` |
| 60–61 | `[Query("from o in Orders where o.Total.Amount > minimum && o.Status == statsu select o")] …(int minimum, OrderStatus status)` |
| 64 | `join c in Customers on o.CustomerId equals c.Id` |
| 67 | `select new { o.Number }` |
| 70 | `where o.Notes.StartsWith(prefix)` |
| 73 | `group o by o.Status into g select g` |
| 77 | `[Query("from o in Orders " + "where o.PlacedOn == since " + "select o")]`: column 45 is `o.PlacedOn`, in the second literal |
| 81 | `[Query("""from o in Orders where o.Numbr == number select o""")]`: column 42 is `o.Numbr` |
| 120 | `[Sql("SELECT {Ordr.*} FROM {Ordr}")]` |
| 124 | `[Sql("SELECT {o.*} FROM {Order o} WHERE {o.PlacedOn} > :since")]` |
| 138 | `session.Orders.GetAsync(customerId)`: a plain C# error, because the generated `Get` is typed |

Design points shown by these errors:

- A method with an error gets a generated body that throws `NotSupportedException`. The build
  then shows only the Torpor error, not also CS8795 ("partial method must have an implementation").
- A syntax error, an unsupported clause or an unknown member stops that query's translation.
  Identifier and parameter problems accumulate instead (lines 59–60: three errors, one query).
- The spike uses ids TORP0100 to TORP0117, a range nothing on the main line uses, to stay clear of
  parallel work. Real ids would be assigned at implementation time.

## 3. Design decisions the prototype had to take

Each entry gives the choice, why, and the alternative. The choices the owner should confirm are
collected in section 7.

### 3.1 A facade over `ISession`, not a replacement

**Decided:** the context is a facade. `SessionContext` is a runtime base class with `Session`,
`FlushAsync` and `BeginTransactionAsync`. The generated part adds a constructor taking an
`ISession` and one repository property per aggregate. `ISession`, criteria, `CreateSQLQuery` and
`ClassMapping<T>` stay the NHibernate-shaped core. `context.Session` is the escape hatch, and so
is `repository.Session`.

**Why:**
- every query the generator emits is ordinary core API, so the facade adds no semantics to test twice;
- NHibernate users keep their mental model, the session being the unit of work;
- the context costs one object per scope, plus one per repository on first use.

**Alternative:** the context IS the session, implementing `ISession` or replacing it, as EF Core's
`DbContext` does. It is rejected because it would fork the session API, and decorators,
multi-tenancy (ADR-0013) and the supplied connection (ADR-0018) are built around `ISession`.

### 3.2 Where mapping lives: unchanged, and the context lives with it

**Decided:** `ClassMapping<T>` stays the only mapping source. The context must be declared in the
assembly of its mappings (TORP0100 otherwise).

**Why:** [Certain] a source generator never sees another generator's output, so the context
pipeline cannot read `OrderColumns`. It recomputes what it needs from the mapping generator's own
model. The spike adds the context as a second pipeline inside `MappingGenerator` (one line in
`Initialize`). It derives a small value-equal `ContextEntity` from each `EntityMap`, so a context
re-generates only when an entity's columns change. This also fits ADR-0003: mappings and
generation belong to the infrastructure project.

**Alternative:** let the attribute carry the mapping, as `JsonSerializable` carries options. It is
rejected because it would duplicate ADR-0002. A context in another assembly would need the mapping
model exported as metadata, as the §8 item 7 notes sketch with `[assembly: TorporEntityKey]`.

### 3.3 The entity list: `[Aggregate(typeof(T))]`, repeated

**Decided:** one attribute per root, repeated, in the `JsonSerializable(typeof(T))` style the owner
named.

**Why:** the attribute gives the generator the closed set of roots, and the generator triggers on
it through `ForAttributeWithMetadataName`.

**Alternatives:**
- `[SessionContext(typeof(Order), typeof(Customer))]`, a single attribute with an array;
- a generic `[Aggregate<Order>]`, more type-safe but less like `JsonSerializable`;
- inferring every mapped entity.

Inference is rejected: `OrderLine` is mapped but is not a root.

### 3.4 What "root" means to the generator

**Decided:** a root is whatever the user lists, and the generator only checks that it is mapped.

**Why:** the generator cannot know aggregate boundaries for sure.

**Possible later check:** a non-blocking warning when a listed entity is the child of a
`Cascade.All` collection (`OrderLine` under `Order`). The mapping model already has that edge. Not
built.

### 3.5 Repositories: nested, named `<Entity>Repository`, sealed partial, with partial methods

**Decided:** each repository is a nested class, `OrderingSession.OrderRepository`. The user may
declare a part of it to add methods.
- Partial methods without a body are implemented by the generator.
- Ordinary methods are the user's own code.
- An interface on the user's part (`: IOrderReports`) can be implemented by either kind.

When the user declares no part, the generator emits `public sealed partial class`. When the user
declares one, the generator adds no modifiers, so the user decides sealed or not.

**Why:**
- *Nested:* two contexts in one namespace may list the same entity without a name collision, and
  the repository is clearly a "sub-repository" of its context, in the owner's words.
- *Sealed partial with partial methods, not abstract:* the owner chose partial methods. C#'s
  extended partial methods let the generator implement the user's declaration in the same class,
  with no subclass, no virtual dispatch, and nothing to register in DI.

**Alternatives:**
- An abstract partial repository with abstract methods, plus a generated sealed subclass. This is
  the Spring Data shape. It allows mocking by subclassing, but it adds one type per repository and
  a factory, and a test can mock the port interface instead.
- A Spring-style interface (`[Repository<Order>] interface IOrders`) that the generator implements.
  It is attractive for ports, but domain interfaces must not carry Torpor attributes. This spike
  shows the domain port implemented by the generated class instead.
- Top-level repository names. They read shorter, but collide across contexts.

### 3.6 How a repository gets its session

**Decided:** the context passes its `ISession` to each repository's internal constructor, created
lazily (`_orders ??= new OrderRepository(Session)`). Repositories hold no other state.

**Alternative:** repositories resolved from DI on their own. That breaks the guarantee that every
repository of one context shares one unit of work.

### 3.7 Unit of work and transactions

**Decided:** these are unchanged. The context forwards `FlushAsync` (NHibernate's name, not EF
Core's `SaveChanges`) and `BeginTransactionAsync`. Queries follow the session's `FlushMode` (ADR-0006,
Decision 9). The SKIP LOCKED query in the walkthrough runs inside an explicit transaction.

**Alternative:** a `SaveChanges` that flushes and commits. It is rejected for NHibernate familiarity
and because transactions are implicit by default (ADR-0006, Decision 9).

### 3.8 Relation to `Torpor.Hosting` and DI

**Decided:** not built. `AddTorpor` already registers `ISession` as scoped, so one line registers a
context: `services.AddScoped(sp => new OrderingSession(sp.GetRequiredService<ISession>()))`. The
context does not own or dispose the session, because the scope does.

**Open:** whether to generate an `AddOrderingSession()` extension. The persistence assembly does
not reference `Torpor.Hosting`, so the generator would emit it only when that reference is present.
There is a recommendation in section 7.

### 3.9 Async only, `ValueTask`

**Decided:** generated queries return `ValueTask<…>`, take an optional `CancellationToken` by type,
and have no synchronous twins. The generated basics (`Get`/`GetAsync`) have both.

**Alternative:** let the return type choose sync (`IList<T>`) or async. It is cheap to add, at
roughly 20 lines in the binder.

### 3.10 Naming with NHibernate familiarity in mind

Choices made:
- `Get`, `GetAsync`, `Add`, `Delete`, `Query()`, `FlushAsync` and `BeginTransactionAsync` are the
  session's names;
- `[Query]` is neutral: the text is a C# query expression, so neither `[Hql]` nor `[Linq]` fits (the first iteration's `[Hql]` was HQL's own name);
- `[Sql]` stands for NHibernate's `<sql-query>` named queries.

New names with no NHibernate analogue: `SessionContext`, `[Aggregate]` and `<Entity>Repository`.
NHibernate has no generated repositories, so these come from DDD and Spring, as the owner described.

## 4. C# query syntax in `[Query]` (follow-up, replaces the HQL subset)

The owner asked for a "more LINQ" syntax, `from` first and `select` last. The supervisor's
hypothesis was to go all the way to C#'s own query-expression grammar: nobody learns a third
dialect, and the generator writes no lexer or parser. The prototype now does exactly that.

```csharp
[Query("from o in Orders where o.Status == status && o.Total.Amount > minimum orderby o.PlacedAt descending select o")]
public partial ValueTask<IList<Order>> LargeOrders(OrderStatus status, decimal minimum, CancellationToken cancellationToken = default);
```

`QueryTranslator` (`src/Torpor.Generators/Contexts/Queries/Expressions`) calls
`SyntaxFactory.ParseExpression(text)` and reports the first syntax error Roslyn found (TORP0109,
carrying Roslyn's id and message, such as `CS1733: Expected expression`). It requires a
`QueryExpressionSyntax`, then binds the tree by hand against the mapping metadata. There is no
semantic model: the string is not part of any compilation, so nothing is resolved by Roslyn.

**Decisions taken:**

- **Range source: the repository property (`Orders`), not the entity type (`Order`).** It reads like
  the LINQ a user would write against the context (`from o in db.Orders`), and it names exactly the
  roots the context lists, so a non-root (`OrderLine`) is refused by construction. The cost is a
  dependency on the property's plural (open question 3). `from o in Order` is TORP0110 with the
  known sources.
- **Parameters by bare name**, as a lambda would capture them. An identifier that is neither the
  range variable nor a parameter is TORP0114 on that token. `:name` is gone from `[Query]`; `[Sql]`
  keeps `:name`, because a bare name cannot be told apart from an SQL identifier without parsing
  SQL. So the two attributes now bind parameters differently: a small inconsistency, the price of
  each one looking like its own language.
- **Several `where` clauses** are ANDed, as in LINQ.
- **Refused, naming the clause (TORP0115):** `join`, `let`, a second `from`, `group`, `into`, a typed
  range variable (`from Order o in …`), a projection other than the range variable
  (`select new …`, `select o.Number`), method calls (`o.Notes.StartsWith(prefix)`), and any other
  expression kind (arithmetic, conditional, casts, indexers, lambdas).
- **Literals:** still refused, now that the grammar is C#. `null` is the one exception: `o.Notes == null`
  and `!= null` translate to `IsNull`/`IsNotNull`, which is C#'s own idiom and needs no typing.
  `true`/`false`, numbers and strings are refused with "pass it as a method parameter". The
  mapping has no `bool` column to compare with yet. A numeric or string literal would need the C#
  literal's type checked against a converted value object (`"placed"` against `OrderStatus`), the
  same open question as before (question 10).

### 4.1 Lines of code: what Roslyn's parser removed

All counts are after formatting (csharpier), without blank lines or comments, with physical lines in
parentheses. The HQL figure of section 4b.1 (450) was measured before formatting; formatted, the
same files count 508.

| Part | HQL subset (commit 7df68b0) | C# query syntax |
|---|---|---|
| Lexer and tokens | 104 (133) | 0 |
| Parser and syntax tree | 251 (348) | 0 (Roslyn) |
| Translator: binding, type checks, refusals | 153 (183) | 366 (436) |
| **Total** | **508 (664)** | **366 (436)** |

Roslyn removed the whole lexer and parser, 355 lines, about 70% of the HQL code. The translator
grew from 153 to 366 lines. Roslyn's tree has more node kinds than a purpose-built AST: every C#
construct must be classified and either translated or refused with its clause named. Net, the
query language costs 28% less. Mapping error positions back through concatenations and raw
strings added about 55 lines to `ContextReader`, which `[Sql]` benefits from too.

### 4.2 Error locations: from the parsed string back to the attribute argument

Roslyn's spans are offsets into the parsed string. The reader keeps a map of the attribute
argument: one piece per string literal, for a literal or a `+` concatenation of literals
(parenthesized or not), recording where each piece's value sits in the whole text and where it
sits in the source.

| Argument | Exact token reachable? |
|---|---|
| Regular literal without escapes | Yes (lines 43, 47, 51…) |
| Concatenation of literals | Yes, in whichever literal the token falls (line 76, second literal) |
| Verbatim `@"…"` without `""` | Yes |
| Single-line raw `"""…"""` | Yes (line 80) |
| Literal with escapes (`\"`, `\t`), verbatim with `""` | That literal's whole span: a per-character unescape map was not built (about 40 more lines) |
| Multi-line raw string | The whole literal: indentation removal breaks the mapping (a line-by-line map is possible) |
| `const` field or `nameof` in the argument | The whole argument |

### 4.3 What the syntax tree gives for free, and what it makes awkward

**Free:**
- Precedence and associativity (`&&` binds tighter than `||`) and parentheses, which the HQL parser
  implemented by hand.
- Diagnostics for malformed text, with exact spans and the messages C# users already know.
- Keyword handling: `Order`, `Orders` or `select` as a member name after a dot work as in C#. The
  HQL parser needed a special case because `Order` read as `order by`.
- The grammar is already known: nothing to document or teach, and a user can paste the text into
  a C# file to see it parse.

**Awkward:**
- C# allows far more than criteria can run, so every other construct must be refused explicitly.
  That is where the translator's lines went.
- A C# keyword as a member or parameter name needs `@` (`o.@event`), as in C#. Contextual
  keywords (`from`, `select`, `group`) are fine after a dot, but a range variable or parameter
  named `select` would confuse the parser, as it does in C#.
- `:param` is not available, so a typo'd parameter is an "unknown identifier", not an "unknown
  parameter". The message says both possibilities.
- Messages from Roslyn are in English (`CultureInfo.InvariantCulture`): analyzer rule RS1035 forbids
  the current culture. On this machine the surrounding compiler output is Portuguese.
- No semantic model: `o.Status == status` is bound by hand. Real C# rules (implicit conversions,
  lifted operators, `int` to `decimal`) do not apply. The prototype requires the parameter's type to
  be exactly the column's (TORP0104 on `int minimum` against `decimal`), which is stricter than C#.

### 4.4 Can the language grow without a redesign?

Yes. The two constructs the runtime lacks today have obvious translations once it has them:

- `select new OrderSummary(o.Number, o.Total.Amount)` (or an object initializer) maps one-to-one onto
  a DTO projection: the constructor arguments or initializer members are member paths, and the
  generator knows the DTO type through the method's return type, as ADR-0015's `AliasToBean` does.
  Positional arguments could be matched to the constructor's parameters. The translator would
  replace the refusal with a projection list, but needs a criteria projection or an SQL backend.
- `join c in Customers on o.CustomerId equals c.Id` names both sides and the key equality
  explicitly, so it maps onto an inner join on `customer_id = customers.id`, with no implicit join
  semantics to invent. The generator can check that the keys match a mapped reference
  (`ReferenceMap` knows `CustomerId` points to `Customer`). Criteria needs a join model first.
- `group … by … into g select new { g.Key, Total = g.Sum(x => x.Total.Amount) }` is where it gets
  harder: aggregates arrive as method calls with lambdas, which this subset refuses today. They are
  still a closed set (`Count`, `Sum`, `Min`, `Max`, `Average`) on a known variable.

The HQL-to-C# mapping stays one-to-one for the next 20% of section 4b.2. The runtime estimates there
are unchanged: they belong to criteria, not to the syntax.

### 4.5 Reasons not to use C#'s grammar here

- **The temptation to paste real LINQ.** Text that looks like LINQ invites `o.Notes.Contains(x)`,
  `let`, `Take(10)` and `ToLower()`. Each is refused with a clear message, but users will hit the
  refusals more often than with a visibly different language. [Likely] This is the main cost, and it
  is a cost of expectations, not of code.
- **IDE colouring and completion inside a string.** There are none, as for HQL or SQL. A
  `[StringSyntax]`-style hint has no "C# query" value. An IDE extension or a Roslyn completion
  provider could add it later, more easily for C# than for HQL because Roslyn already parses it.
- **`ParseExpression` inside an incremental generator.** [Likely] It is fine. It is a pure,
  thread-safe function of the string, and the generator calls it only when the emitter runs, which
  happens only when a context declaration or the entity list changes (both value-compared). It does
  not run for every keystroke in unrelated files. Parsing a 100-character expression costs
  microseconds. Not measured.
- **Roslyn version coupling.** The generator targets the Roslyn the SDK ships, and the tree's shape
  for query expressions has been stable since C# 3.0. A future C# feature inside the string would
  parse (with the SDK's language version) and be refused by the translator.
- **Real LINQ is already an option elsewhere.** ADR-0014 deferred compiled LINQ over lambdas. A
  string-based C# query is a different feature: it avoids the captured-values problem by naming
  parameters, at the cost of not being type-checked by the compiler itself.

None of these outweighs the gain. **Recommendation:** C# query syntax over HQL-like text, as built.

## 4c. Functions in `[Query]`: C# members, decoupled names, or both (second follow-up)

The owner (2026-12-08) weighed C# members (`o.Name.ToLower()`) against decoupled SQL-style names
(`lower(o.Name)`) and asked to validate what is most feasible. The spike now runs both, side by
side, for three cases: lower-casing, null coalescing, and a prefix test. It also prototypes one
function declared by the user. Everything below was run. The parser facts come from a scratch
program over Roslyn 4.14 (the generator's version), and the queries ran against PostgreSQL under
JIT and Native AOT.

### 4c.1 Does Roslyn's parser accept the decoupled style?

| Text inside the query | Roslyn's result | Usable by the binder? |
|---|---|---|
| `lower(o.Name) == name` | `InvocationExpression`, callee `IdentifierName 'lower'`, no diagnostic | Yes |
| `coalesce(o.Notes, fallback) == text` | Same, two arguments | Yes |
| `my_func(o.Name)` (snake_case) | Same: `my_func` is a valid C# identifier | Yes |
| `o.PlacedAt < now()` | `InvocationExpression` with an empty argument list | Yes |
| `date_trunc('day', o.PlacedAt)` | **CS1012 "Too many characters in character literal"** (zero-length span at the literal's end). The tree is still complete: a `CharacterLiteralExpression` whose text is `'day'` | Only if the binder ignores CS1012 and reads the token's text. The generator stops at the first syntax error, so today: no |
| `date_trunc("day", o.PlacedAt)` | `StringLiteralExpression "day"`, no diagnostic | Yes |
| `public.unaccent(o.Name)` | **CS1525 "Invalid expression term 'public'"** plus CS1073 and CS0742: `public` is a C# keyword | No |
| `@public.unaccent(o.Name)` | `SimpleMemberAccessExpression '@public.unaccent'`, no diagnostic | Yes: the binder can read `schema.function` as a member access. Any non-keyword schema (`ext.unaccent`) needs no `@` |

How the double-quoted form reads in the attribute:

- regular string: `[Query("from o in Orders where date_trunc(\"day\", o.PlacedAt) == day select o")]`;
- verbatim: `[Query(@"from o in Orders where date_trunc(""day"", o.PlacedAt) == day select o")]`;
- raw: `[Query("""from o in Orders where date_trunc("day", o.PlacedAt) == day select o""")]`.

The raw form reads as written and keeps exact error locations (section 4.2). The two escaped forms
are reported on the whole literal. A string argument to a function is the case where raw literals
pay off.

### 4c.2 The end-to-end slice, both styles

The walkthrough runs each pair against PostgreSQL and checks that both styles return the same rows.

| Case | C# member style | Decoupled style | Criteria call generated | SQL, by the dialect's rules (not captured from a log) |
|---|---|---|---|---|
| Lower-casing | `c.Name.ToLower() == name` | `lower(c.Name) == name` | `SqlFunctions.Lower(CustomerColumns.Name).Eq(@name)` | `(lower("name")) = $1` |
| Null coalescing | `(o.Notes ?? fallback) == text` | `coalesce(o.Notes, fallback) == text` | `SqlFunctions.Coalesce(OrderColumns.Notes, @fallback).Eq(@text)` | `(coalesce("notes", $1)) = $2` |
| Prefix | `c.Name.StartsWith(prefix)` | `like(c.Name, pattern)` (also `starts_with(c.Name, prefix)`) | `SqlFunctions.StartsWith(…)` / `CustomerColumns.Name.Like(@pattern)` | `starts_with("name", $1)` / `"name" LIKE $1` |
| Declared | none | `upper(c.Name) == name` with `[SqlFunction("upper", typeof(string), typeof(string))]` on the context | `SqlFunctions.Call("upper", CustomerColumns.Name).Eq(@name)` | `(upper("name")) = $1` |

`StartsWith` maps to PostgreSQL's `starts_with`, not to `LIKE prefix || '%'`. A prefix containing
`%` or `_` therefore needs no escaping, and C#'s meaning is kept. `like(x, pattern)` is SQL's
meaning: the caller writes the pattern.

**What the runtime needed: the real cost of functions, whichever syntax is chosen.** Code lines,
without blanks or comments, in the spike only:

| Where | What | Lines |
|---|---|---|
| SQL tree | `FunctionCall` (name and argument list), a new `SqlExpression` | 24 |
| Dialect | `ISqlDialect.Write(FunctionCall)`, abstract like every other member (a contract test requires it, so a default member was tried and dropped); `PostgreSqlDialect` writes `name(arg, …)`; the three test dialects implement it (3 lines each); the public-surface contract test lists the new node | ~30 |
| Criteria | `SqlFunctions` (`Lower`, `Coalesce`, `StartsWith`, `Call`), `ComputedText<TEntity>.Eq`, an internal `FunctionCriterion` and a delegate numbering parameters | 109 |
| Context runtime | `SqlFunctionAttribute` | 15 |
| **Runtime total** | | **~180** |

The comparison writer already parenthesizes any operand that is not a column or a parameter, so
`(lower("name")) = $1` needed no change. Not done: a per-dialect name table (the spike's logical
names are PostgreSQL's), a non-text computed type (`date_trunc` returns a timestamp: `ComputedText`
would need a typed sibling per value type, or a generic `Computed<TEntity, TValue>`), and functions
of two columns.

**Generator:** 195 lines in `QueryTranslator.Functions.cs` hold both styles plus declared
functions, about 60 more are spread over the reader, diagnostics and binder (reading
`[SqlFunction]`), and about 15 in the translator. Each case is a handful of hard-coded lines today:

| Per function added | C# member | Decoupled name |
|---|---|---|
| Generator | ~5 lines (receiver, method name, arity) | ~5 lines, or 1 row of a table (name, arity, argument kinds) |
| Criteria | ~12 lines (one `SqlFunctions` factory) | Same, shared |
| Dialect | 0–1 line per dialect (a name mapping) | Same |
| Declared by the user | not applicable | 0: the `[SqlFunction]` declaration is the table row |

A table-driven binder (name, arity, argument kinds, result kind, criteria factory) would bring both
styles down to about one row per function. The member style keeps a little more code per entry,
because it must also check that the receiver is a member path.

### 4c.3 The owner's worry, measured: unsupported constructs in the member style

Verbatim, located on the call itself, the innermost unsupported one when chained:

```text
BrokenSession.cs(85,40): error TORP0115: Query: the method call 'o.Lines.Any(l => l.Quantity > 1)' is not supported yet; [Query] supports o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]; use [Sql] for anything else
BrokenSession.cs(88,40): error TORP0115: Query: the method call 'o.Lines.Select(l => l.Description)' is not supported yet; [Query] supports … (same list)
BrokenSession.cs(91,40): error TORP0115: Query: the method call 'o.Notes.Substring(1)' is not supported yet; [Query] supports … (same list)
BrokenSession.cs(94,40): error TORP0115: Query: the method call 'o.Notes.Trim()' is not supported yet; [Query] supports … (same list)
BrokenSession.cs(97,40): error TORP0115: Query: the method call 'string.IsNullOrEmpty(o.Notes)' is not supported yet; [Query] supports … (same list)
BrokenSession.cs(100,40): error TORP0115: Query: the method call 'Formats.Normalize(o.Notes)' is not supported yet; [Query] supports … (same list)
```

- **Discoverable:** yes. Every refusal names the call, lists the whole supported set, and points to
  `[Sql]`. For `o.Notes.Trim().ToLower()` the error lands on `o.Notes.Trim()`, the part that
  breaks, so the user sees that `ToLower()` was fine.
- A user's own method (`Formats.Normalize`) gets the same refusal. The generator has no semantic
  model of the string, so it cannot say "this is your method". It only sees an unknown call.
- [Likely] The worry is real but bounded. Each unsupported construct fails at build time, at its
  location, with the list. Nothing fails at run time and nothing is silently filtered on the
  client. The cost is the number of refusals a LINQ-fluent user meets, not wrong results.

Decoupled style, verbatim:

```text
BrokenSession.cs(104,40): error TORP0116: Query: 'unaccent' is not a known SQL function; known: lower, coalesce, like, starts_with, upper (declared); declare others with [SqlFunction] on the context, or use [Sql]
BrokenSession.cs(107,40): error TORP0117: Query: 'lower' takes 1 argument(s) (text), but 2 were given
BrokenSession.cs(110,40): error TORP0117: Query: 'upper' takes 1 argument(s) (string), but 2 were given
BrokenSession.cs(113,58): error TORP0104: Parameter 'count' is 'int', but 'the compared value' compares with 'string'
BrokenSession.cs(116,46): error TORP0115: Query: 'o.Number' (Ordering.Domain.Orders.OrderNumber) as a text function argument is not supported yet; only string members are supported
```

The user-declared function binds with compile-time arity and type checks (lines 110 and 113), and
runs (`upper(c.Name) == name`, both runtimes). The declaration is
`[SqlFunction("upper", typeof(string), typeof(string))]` on the context: SQL name, return type,
argument types. The spike runs declared functions only when every type is `string` and the first
argument is a column, which is the limit `ComputedText` sets (section 4c.2).

### 4c.4 Copy-and-paste to future real LINQ

The scratch program compiled each query text as a real C# query expression in a method over an
`IQueryable<Order>` stub (Roslyn compilation, net10.0 references):

| Query text | Compiles unchanged? |
|---|---|
| `from o in Orders where o.Name.ToLower() == name select o` | Yes |
| `from o in Orders where (o.Notes ?? fallback) == text select o` | Yes |
| `from o in Orders where o.Name.StartsWith(prefix) select o` | Yes |
| `… where lower(o.Name) == name && like(o.Name, pattern) && coalesce(o.Notes, fallback) == text …` | **No**: CS0103 "The name 'lower' does not exist in the current context" (also `like`, `coalesce`) |
| The same, with `using static Sql;` and a static class of marker methods | Yes |

The marker class is three one-line methods that throw `NotSupportedException("SQL only")`, for
example `public static string lower(string value)`. Each one costs a line in a Torpor package and
gives the decoupled style a paste-able, type-checked signature. Two caveats:

- **Naming.** Lower-case snake_case method names trip the .NET naming analyzers (CA1707 and
  similar) in the package that declares them. They need a suppression, or PascalCase markers
  (`Sql.Lower`), which would then no longer be the text written in `[Query]`.
- **Not portable.** A real LINQ provider would have to recognize the markers. EF Core's
  `EF.Functions.Like` is the precedent: the markers are useful only to Torpor's own future LINQ.

User-declared functions would need the user to write the marker method too. Or the generator
could emit one per `[SqlFunction]`, about 5 lines each, but generated code is visible only in the
mapping assembly.

### 4c.5 Recommendation

**(c) Both, layered:**
- a short closed list of C# members every C# developer expects: `ToLower`/`ToUpper`, `StartsWith`,
  `EndsWith`, `Contains` on text, `??`, and later `collection.Contains(o.X)` for `IN`;
- plus decoupled names for database functions, built-in and user-declared.

| Criterion | (a) C# members only | (b) decoupled only | (c) both, layered |
|---|---|---|---|
| Generator lines per function | ~5; a table cannot cover receiver shapes uniformly | ~1 table row; 0 for declared ones | ~5 for the few members, ~1 row for the rest |
| Clarity of errors | Good, with the list; "unknown method" for anything LINQ-like | Good: unknown name, arity, types, all checked against a table | Good; the list grows with two sections |
| Risk of assuming all of LINQ works | Highest: it looks like LINQ | Lowest: obviously not C# | Bounded: the C# surface stays a short closed list |
| Portability across dialects | One mapping per dialect per member | One mapping per dialect per name; declared functions are by nature one dialect's | Same as (b), plus the members' mappings |
| Paste to future LINQ | Works unchanged | Needs marker methods | Members paste; database functions need markers, which is the honest signal that they are not portable C# |

Why (c):
- The member layer covers the cases where the C# meaning is unambiguous and portable across
  databases, which is exactly what pastes into LINQ.
- The decoupled layer covers what is database-specific (`date_trunc`, `unaccent`, `similarity`, the
  user's own functions). Pretending those are C# methods would be the misleading choice.
- Both layers translate to the same `FunctionCall` node, so the runtime cost (section 4c.2) is paid
  once, and it must be paid whichever syntax wins.

**Rules that keep (c) honest:**
- The member list stays closed and short, and nested LINQ operators (`Any`, `Select`, `SelectMany`,
  `Where` on collections) are never in it, until joins and subqueries exist in criteria.
- Every refusal names the list and `[Sql]`.

### 4c.6 EdgeQL and AQL, compared with C#'s query grammar

ArangoDB's AQL is nearly clause-for-clause the same as what `[Query]` covers: `FOR o IN orders
FILTER o.status == @status SORT o.placed_at DESC RETURN o` lines up with `from o in Orders where
o.Status == status orderby o.PlacedAt descending select o`. Even its `==`, `&&` and `||` are C#'s.
Its differences are lexical: `@param` markers, `SORT … DESC`, `RETURN`, `LIMIT`, and `COLLECT` for
grouping.

EdgeQL is further away. Its shapes (`select Order { number, customer: { name } } filter .status =
<str>$status`) and path navigation (`.customer.name`) correspond to what `[Query]` would get only
with projections into nested collections and joins by association path, which criteria does not
have yet (section 4b.2). Its type casts and set semantics have no C# counterpart.

Adopting either as written means owning a grammar and a parser again, as the removed HQL did:
section 4.1 measured that at about 355 lines of lexer and parser for a small subset, plus their
diagnostics and precedence rules, before any binding. For AQL the semantic payoff over C#'s grammar
is nil, because the clauses map one-to-one. For EdgeQL the payoff is its shapes, but they need the
same missing runtime features as `select new …` in C# syntax.

So the Roslyn-parsed form gets AQL's readability for free. EdgeQL's expressive part is a runtime
problem, not a syntax problem. If its shape syntax is wanted later, it could be borrowed as a
projection notation inside `select`.

## 4b. HQL sizing, with numbers (first iteration, superseded by section 4)

### 4b.1 What the subset cost

The subset implemented is the brief's example and the grammar of section 1.4. Lines are code lines
(no blank lines or comments), with physical lines in parentheses.

| Part | Files | Code (physical) |
|---|---|---|
| Lexer and tokens | `HqlLexer.cs`, `HqlToken.cs` | 100 (129) |
| Parser and syntax tree | `HqlParser.cs`, `HqlSyntax.cs` | 217 (314) |
| Translator to criteria (resolution, type checks) | `HqlTranslator.cs` | 130 (160) |
| **HQL total** | | **~450 (~600)** |
| SQL placeholders, for comparison | `SqlTemplate.cs` | 212 (285) |
| Shared by all query kinds (reader, binder, emitter, entity model, diagnostics, pipeline) | 9 files | ~760 (~1,040) |
| Runtime additions | `src/Torpor/Contexts` | 97 physical |

**Diagnostics the subset needs:**
- 4 of its own: syntax (TORP0109), unknown entity or not an aggregate (TORP0110), unknown member
  (TORP0106) and component compared (TORP0111);
- 4 shared with SQL and signature queries: TORP0104, TORP0107, TORP0108 and TORP0113.

"Syntax" is one id carrying many messages: expected token, unexpected character, construct
outside the subset, and path without the alias.

**Effort:** about a fifth of the spike's implementation time. The subset was cheap because every
construct maps one-to-one onto an existing criteria call: `Column.Eq/Ne/Lt/Le/Gt/Ge/IsNull`,
`Restrictions.And/Or/Not`, and `Order` with `Asc/Desc`.

### 4b.2 What the next 20% would add

These are estimates. The generator figures are lines of the same density. "Runtime" means `src/Torpor`.

| Feature | Generator | Runtime | Notes |
|---|---|---|---|
| `in (:list)`, `like :pattern` | ~40 | 0 | `Column.In(span)` and `TextColumn.Like` exist; a list parameter's element type must be checked. |
| Literals (`= 'placed'`, `> 100`) | ~80 | 0 | Typing a literal against a converted value object (`'placed'` vs `OrderStatus`) needs the converter's provider type and a rule; HQL itself is loose here. |
| Paging | ~40 | 0 | HQL has no `limit`; NHibernate uses `SetFirstResult`/`SetMaxResults`. Needs a convention (`int skip, int take` parameters), and that is a design decision. |
| Implicit join by reference path (`o.Customer.Name = :n`) | ~150 | ~250–400 | Criteria has no join or subquery criterion. Needs a new `Criterion` that renders `customer_id IN (SELECT id FROM customers WHERE …)` or a JOIN, through the SQL AST. `ReferenceMap` already knows the target. |
| `select o.Number, o.Total.Amount` / `select new OrderSummary(…)` | ~250 | ~0–300 | Criteria has no projection. Either translate HQL to SQL and use `SetResultTransformer(AliasToBean<T>)` (ADR-0015), which needs a second translation backend, or add projections to criteria. |
| Aggregates (`count`, `sum`, `avg`, `min`, `max`, `group by`, `having`) | ~200 | ~300+ | Criteria has only `Count()`. Same fork as `select`. |
| Subqueries (`exists`, `in (select …)`) | ~250 | ~300+ | No criteria support. |
| Explicit joins over collections (`join o.Lines l`) | ~300 | ~400+ | Row multiplication, `distinct`, fetch versus filter semantics (ADR-0017). |

[Likely] The next 20% costs roughly 1,300 generator lines plus 1,500–2,000 runtime lines. The
runtime part is the real cost: HQL stops being "syntax over criteria" and needs either a richer
criteria model or an HQL-to-SQL-AST backend.

### 4b.3 Where HQL cannot go at all

HQL has no syntax for these, in NHibernate either, so they need SQL:
- CTEs (`WITH`, `WITH RECURSIVE`);
- window functions (`row_number() over (…)`);
- `FOR UPDATE … SKIP LOCKED` / `NOWAIT` (NHibernate sets locks through `SetLockMode`, not the text);
- `LATERAL`;
- `jsonb` operators (`@>`, `?`, `->>`);
- `DISTINCT ON`;
- `INSERT … ON CONFLICT`;
- `RETURNING`;
- arrays (`= ANY(:ids)`);
- full-text search.

The walkthrough's `LockPendingOf` is a query in this list, and it runs today as SQL with placeholders.

### 4b.4 A finding from the brief's own example

The brief's example, `o.Total > :minimum`, does not translate as written. In this model `Total` is
a `Money` component of two columns (`total_amount`, `total_currency`), and comparing a component as
a whole has no single SQL meaning. The prototype reports TORP0111 and requires `o.Total.Amount`,
which makes paths two levels deep for components. NHibernate HQL would accept the component path
too, but it compares components only with `=`. Spec §5.4 ("safe value-object semantics in filters")
is where a whole-component comparison would be defined, if ever.

## 5. Recommendation

**SQL with placeholders first, then `[Query]` (C# query syntax) as a criteria-shaped subset.** Both,
in that order. After the follow-up, C# query syntax replaces HQL (section 4.5). This
reverses the order of neither the owner's nor the supervisor's position: the owner wants a query language, and
it is feasible.

1. **First shippable slice:**
   - the context, `[Aggregate]` and the nested repositories with the typed basics (`Get`,
     `GetAsync`, `Add`, `Delete`, `Query()`);
   - signature queries;
   - `[Sql]` with placeholders.

   This closes §8 item 7 (typed accessors: the "property on a generated context" option) and §8
   item 8 (mapped identifiers in native SQL). [Certain] It meets item 8's three objections to
   "custom syntax inside the string": no run-time parsing or per-execution cost, a compile-time
   check, and no concatenation risk, because an attribute argument is a constant. It also covers
   everything PostgreSQL has, which matters most for the owner's other project (CTEs, `set_config`,
   `SKIP LOCKED`, `jsonb`).
2. **Second slice:** `[Query]` as implemented here, plus `in` (`ids.Contains(o.Id)`), `like` (`o.Notes.StartsWith(prefix)`) and literals. These are cheap,
   because each maps onto existing criteria calls.
3. **Later, only together with the criteria roadmap:** `join`, `select`/DTO
   projections and aggregates. Each needs runtime support first. Building them in the query translator
   before criteria has them would create a second query model, which is what ADR-0011 avoided.

**Why not the query language only:** it alone leaves out the queries that most need compile-time checking,
complex PostgreSQL SQL, and it costs more per feature.

**Why not SQL only:** the owner wants a query language. For simple filters `[Query]` reads better and checks more,
including parameter types, which SQL placeholders cannot check without parsing SQL.

## 6. What the spike did NOT prove

- **Performance:** not measured. The generated code calls the same APIs as hand-written code, so
  [Likely] it costs the same. A SQL query re-renders its interpolated text on every call, as any
  `CreateSQLQuery` does.
- **Incremental generator behaviour on large models:**
  - [Likely] correct. `ForAttributeWithMetadataName` re-runs its transform on every compilation
    change, so reading the nested repositories' methods (other declarations) is not stale.
  - The output is value-equal, so unchanged contexts are not re-emitted.
  - The step is not tracked or tested for caching the way `MappingGenerator`'s steps are.
  - Every context depends on the collected entity list, so any column change re-emits every context.
- **IDE experience:**
  - Not tested in Rider or VS: partial-method navigation, diagnostics while typing, and how fast
    errors appear.
  - The query string is plain text: no completion or highlighting inside `[Query]`/`[Sql]`.
  - A multi-line raw string literal, or a literal with escapes, is located on that whole literal,
    not on the offending token (section 4.2).
- **Trimming beyond this sample:** one Native AOT binary with no IL warning, nothing more.
- **Quoting:** placeholders emit names as mapped and unquoted (`orders`, `total_amount`).
  Dialect-quoted identifiers (§8 item 8's `o."total"`) and schema-qualified tables (a FluxoEscolar
  need) are not handled.
- **SQL parsing gaps, by design:** placeholders inside `/* */` comments or dollar-quoted strings
  are still expanded. Only `'…'` strings and `--` comments are skipped. The alias pre-pass skips
  neither.
- **Not built:**
  - multi-tenant sessions (no reason for them to differ, but untested);
  - a synchronous API;
  - DI registration;
  - generator unit tests for the context (the existing 419 generator tests still pass);
  - a context or repository in another assembly than its mappings.

## 7. Open questions for the owner

1. **The order of the slices: SQL placeholders and signature queries first, `[Query]` second, in C# query syntax rather than HQL-like text?**
   *Recommendation:* yes (section 5).
2. **The attribute's name and shape:** `[Aggregate(typeof(T))]` repeated, a single
   `[SessionContext(typeof(A), typeof(B))]`, or a generic `[Aggregate<T>]`?
   *Recommendation:* keep the repeated `typeof` form, which is the `JsonSerializable` analogy you
   named. Add `Repository = "…"`/`Property = "…"` named arguments only if needed.
3. **Repository names: nested `Context.OrderRepository` with a naive plural property (`Orders`),
   or top-level names?**
   *Recommendation:* keep them nested. Add a `Property` named argument on `[Aggregate]` to override
   the plural (`Person` → `People`). Do not ship an English inflector.
4. **Sealed partial plus partial methods (built), or abstract plus a generated subclass (Spring
   Data)?** *Recommendation:* sealed partial. Mock through ports (`IOrderReports`), not by
   subclassing repositories.
5. **Signature queries: equality only, AND only, matched by parameter name?**
   *Recommendation:* yes. Anything richer goes to `[Query]`/`[Sql]`, and the method name is never
   parsed (no `FindByStatusAndTotalGreaterThan`). Derived names are where Spring Data becomes hard
   to read and to diagnose.
6. **Paging convention for queries:** parameters named `skip`/`take`, a `Page` value object, or
   none? *Recommendation:* a small `Page` value object (`Page.Of(skip, take)`) recognized by type,
   never by name. Decide before `[Query]`'s next slice (`Take`/`Skip` would be method calls, refused today).
7. **Sync twins?** *Recommendation:* async only for generated queries, keeping `Get` in both forms
   as built. Revisit if a synchronous caller appears.
8. **DI:** generate `services.AddOrderingSession()` when the assembly references `Torpor.Hosting`?
   *Recommendation:* yes, scoped, over the scope's `ISession`. That is 10 generated lines.
9. **Keep the session-level generic `Get<TEntity, TId>`?** *Recommendation:* yes, as the secondary
   path (NHibernate familiarity, §8 item 7). Add the TORP diagnostic for a wrong `TId` at generic
   call sites later, independently.
10. **Literal typing in `[Query]`** (`o.Status == "placed"`, `o.Total.Amount > 100m`): compare against the provider value, the
    domain enum name, or reject? *Recommendation:* reject in the first slice, as built, except `null`.
    Parameters are already typed, and literals invite ambiguity with converted value objects.
