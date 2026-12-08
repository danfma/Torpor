# Spike: a generated session context with typed repositories

- **Status:** Spike, for the owner to decide (2026-12-08). Not an ADR, and not meant to be merged as it is.
- **Branch:** `spike/session-context` (from `main` 9fae5d7).
- **Answers:** the owner's idea of 2026-12-08 (a partial context that lists entities through an
  attribute, a typed repository per root, partial methods with queries, HQL in an attribute) and
  the two owner directions of 2026-12-05 (specification §8, items 7 and 8: typed per-entity
  accessors, and native SQL that names entities and properties).
- **Run it:** `scripts/test-context-spike.sh` (Native AOT, then JIT, against PostgreSQL in Docker
  or `TORPOR_TEST_PG`). See the errors: `dotnet build samples/Ordering/Ordering.Persistence -p:SpikeErrors=true`.

## Summary

[Certain] The prototype compiles and runs end to end against PostgreSQL 18, under the JIT and as
a Native AOT binary with no IL warning. Every query kind the owner described works: typed `Get`,
`Add`, `Delete`, a query derived from the method signature, a query in an HQL subset, a query in
native SQL with mapped-name placeholders, a method written by hand in the same partial class, and
a domain port implemented by the generated repository.

[Certain] No new execution path was needed. Signature and HQL queries become criteria queries
(ADR-0011) over the generated `<Stem>Columns`. SQL queries become `CreateSQLQuery($"…")` (ADR-0006)
with holes, and `AddEntity<T>()` for entities. The runtime gained only a base class and three
attributes (97 lines, `src/Torpor/Contexts`).

[Certain] The HQL subset cost about 450 code lines (lexer, parser, translator). The SQL placeholders
cost about 210. What they share, reading the context and partial methods, binding and emitting,
cost about 760. HQL is cheap only while it maps onto criteria. Joins, `select`, aggregates and
subqueries all need runtime work that criteria does not have today (section 4).

**Recommendation:** ship the context with signature queries and SQL placeholders first. Add HQL as
a second slice, scoped to what criteria can run, and grow it only together with criteria (section 5).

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

        // 2. In the HQL subset, translated to a criteria query at compile time.
        [Hql("from Order o where o.Status = :status and o.Total.Amount > :minimum order by o.PlacedAt desc")]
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

        // HQL query.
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
- **HQL subset.** The grammar is `from Entity [as] alias [where …] [order by path [asc|desc], …]`.
  Paths go through the alias (`o.Status`, and `o.Total.Amount` for a component member). The
  comparisons are `= <> != < <= > >=`, plus `is [not] null`. Conditions combine with
  `and`/`or`/`not` and parentheses. Values are always named parameters (`:name`), never literals.
  Keywords ignore case, and the name after `from` or after a dot may be a keyword (`Order`).
- **SQL placeholders.** The SQL itself is never parsed: the generator recognizes only placeholders,
  `:name` parameters, string literals and `--` comments.
  - `{Order}` becomes the table, and `{Order o}` the table with the alias `o`.
  - `{o.Status}` and `{Order.Total.Amount}` become the qualified column. `{Order.X}` uses the
    entity's alias when it has one.
  - `{o.*}` becomes every mapped column, qualified, which is what `AddEntity` reads.
  - `:name` binds the method parameter `name`, while `::` stays a cast. `{{` and `}}` are literal braces.
  - Any mapped entity of the assembly can be named, not only an aggregate, because SQL joins
    child tables freely.
- **Parameters.** Every `:name` must be a method parameter (TORP0107), every method parameter must
  be used (TORP0108), and its type must be the column's domain type (TORP0104). HQL checks the type
  through the column descriptor. SQL does not check it, because a hole's column is unknown without
  parsing the SQL. The runtime then binds the hole through the registered value conversions.

## 2. The compile errors, verbatim

They come from `samples/Ordering/Ordering.Persistence/SpikeErrors/BrokenSession.cs`, built with
`-p:SpikeErrors=true`. Each error is located on the parameter, the method name, or the exact
offending token inside the query string (line, column). A query string with escapes, or a raw
string literal, is located on the whole literal (section 6).

```text
BrokenSession.cs(14,2): error TORP0100: 'Ordering.Domain.Orders.OrderNote' is listed as an aggregate of 'BrokenSession' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings
BrokenSession.cs(20,60): error TORP0103: Parameter 'state' of 'FindByState' matches no mapped member of 'Order', so it cannot be an equality filter; the members are: id, number, status, notes, placedAt, version, totalAmount, totalCurrency, customerId
BrokenSession.cs(23,61): error TORP0104: Parameter 'status' is 'string', but 'Order.Status' compares with 'Ordering.Domain.Orders.OrderStatus'
BrokenSession.cs(26,42): error TORP0101: 'FindByNumber' returns 'System.Threading.Tasks.Task<System.Collections.Generic.List<Ordering.Domain.Orders.Order>>', which a repository query cannot produce; return ValueTask<IList<Order>>, ValueTask<Order?>, ValueTask<Order>, ValueTask<long> (count) or ValueTask<bool> (exists)
BrokenSession.cs(30,51): error TORP0102: 'CustomersByStatus' returns 'Ordering.Domain.Customers.Customer' rows, but its query reads 'Ordering.Domain.Orders.Order'
BrokenSession.cs(33,59): error TORP0109: HQL: expected 'by' but found 'o'
BrokenSession.cs(37,34): error TORP0106: HQL: 'Order' has no mapped member 'Stauts'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(41,34): error TORP0111: HQL: 'Total' is a component; compare one of its members: Total.Amount, Total.Currency
BrokenSession.cs(45,20): error TORP0110: HQL: 'OrderLine' is not an aggregate of 'BrokenSession'; known: Order
BrokenSession.cs(49,51): error TORP0109: HQL: the literal 100 is outside the supported subset; bind a parameter (:name) instead
BrokenSession.cs(53,51): error TORP0104: Parameter 'minimum' is 'int', but 'Order.Total.Amount' compares with 'decimal'
BrokenSession.cs(53,75): error TORP0107: ':status' is not a parameter of 'WrongHqlParameter'
BrokenSession.cs(54,79): error TORP0108: Parameter 'unused' of 'WrongHqlParameter' is not used by its query
BrokenSession.cs(57,22): error TORP0105: SQL placeholder '{Ordr.*}' names no mapped entity or alias; known: Customer, OrderLine, Order
BrokenSession.cs(61,49): error TORP0106: SQL: 'Order' has no mapped member 'PlacedOn'; the members are: Id, Number, Status, Notes, PlacedAt, Version, Total.Amount, Total.Currency, CustomerId
BrokenSession.cs(69,107): error CS1503: Argumento 1: não é possível converter de "Ordering.Domain.Customers.CustomerId" para "Ordering.Domain.Orders.OrderId"
```

The queries behind these errors:

| Line | Declaration |
|---|---|
| 20 | `FindByState(OrderStatus state, …)`, a signature query |
| 23 | `FindByStatus(string status, …)`, a signature query |
| 26 | `Task<List<Order>> FindByNumber(OrderNumber number)` |
| 30 | `[Hql("from Order o where o.Status = :status")] ValueTask<IList<Customer>> …` |
| 33 | `[Hql("from Order o where o.Status = :status order o.PlacedAt")]` |
| 37 | `[Hql("from Order o where o.Stauts = :status")]` |
| 41 | `[Hql("from Order o where o.Total > :minimum")]`, the brief's own example (section 4.4) |
| 45 | `[Hql("from OrderLine l where l.Quantity > :minimum")]` |
| 49 | `[Hql("from Order o where o.Total.Amount > 100")]` |
| 53–54 | `[Hql("from Order o where o.Total.Amount > :minimum and o.Status = :status")] …(int minimum, string unused)` |
| 57 | `[Sql("SELECT {Ordr.*} FROM {Ordr}")]` |
| 61 | `[Sql("SELECT {o.*} FROM {Order o} WHERE {o.PlacedOn} > :since")]` |
| 69 | `session.Orders.GetAsync(customerId)`: a plain C# error, because the generated `Get` is typed |

Design points shown by these errors:

- A method with an error gets a generated body that throws `NotSupportedException`. The build
  then shows only the Torpor error, not also CS8795 ("partial method must have an implementation").
- A syntax or resolution error stops that query's translation at the first problem. Parameter
  problems accumulate instead (line 53: three errors, one query).
- The spike uses ids TORP0100 to TORP0113, a range nothing on the main line uses, to stay clear of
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
- `[Hql]` is HQL's own name;
- `[Sql]` stands for NHibernate's `<sql-query>` named queries.

New names with no NHibernate analogue: `SessionContext`, `[Aggregate]` and `<Entity>Repository`.
NHibernate has no generated repositories, so these come from DDD and Spring, as the owner described.

## 4. HQL sizing, with numbers

### 4.1 What the subset cost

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

### 4.2 What the next 20% would add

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

### 4.3 Where HQL cannot go at all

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

### 4.4 A finding from the brief's own example

The brief's example, `o.Total > :minimum`, does not translate as written. In this model `Total` is
a `Money` component of two columns (`total_amount`, `total_currency`), and comparing a component as
a whole has no single SQL meaning. The prototype reports TORP0111 and requires `o.Total.Amount`,
which makes paths two levels deep for components. NHibernate HQL would accept the component path
too, but it compares components only with `=`. Spec §5.4 ("safe value-object semantics in filters")
is where a whole-component comparison would be defined, if ever.

## 5. Recommendation

**SQL with placeholders first, then HQL as a criteria-shaped subset.** Both, in that order. This
reverses the order of neither the owner's nor the supervisor's position: the owner wants HQL, and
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
2. **Second slice:** `[Hql]` as implemented here, plus `in`, `like` and literals. These are cheap,
   because each maps onto existing criteria calls.
3. **Later, only together with the criteria roadmap:** HQL joins by reference path, `select`/DTO
   projections and aggregates. Each needs runtime support first. Building them in an HQL translator
   before criteria has them would create a second query model, which is what ADR-0011 avoided.

**Why not HQL only:** HQL alone leaves out the queries that most need compile-time checking,
complex PostgreSQL SQL, and it costs more per feature.

**Why not SQL only:** the owner wants HQL. For simple filters HQL reads better and checks more,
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
  - The query string is plain text: no completion or highlighting inside `[Hql]`/`[Sql]`.
  - A raw string literal (`"""…"""`), or one with escapes, is located on the whole literal, not on
    the offending token.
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

1. **The order of the slices: SQL placeholders and signature queries first, HQL second?**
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
   *Recommendation:* yes. Anything richer goes to `[Hql]`/`[Sql]`, and the method name is never
   parsed (no `FindByStatusAndTotalGreaterThan`). Derived names are where Spring Data becomes hard
   to read and to diagnose.
6. **Paging convention for queries:** parameters named `skip`/`take`, a `Page` value object, or
   none? *Recommendation:* a small `Page` value object (`Page.Of(skip, take)`) recognized by type,
   never by name. Decide before HQL's next slice.
7. **Sync twins?** *Recommendation:* async only for generated queries, keeping `Get` in both forms
   as built. Revisit if a synchronous caller appears.
8. **DI:** generate `services.AddOrderingSession()` when the assembly references `Torpor.Hosting`?
   *Recommendation:* yes, scoped, over the scope's `ISession`. That is 10 generated lines.
9. **Keep the session-level generic `Get<TEntity, TId>`?** *Recommendation:* yes, as the secondary
   path (NHibernate familiarity, §8 item 7). Add the TORP diagnostic for a wrong `TId` at generic
   call sites later, independently.
10. **Literal typing in HQL** (`o.Status = 'placed'`): compare against the provider value, the
    domain enum name, or reject? *Recommendation:* reject in the first HQL slice, as built.
    Parameters are already typed, and literals invite ambiguity with converted value objects.
