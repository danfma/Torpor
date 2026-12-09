# ADR-0023: A session context with typed repositories and compile-time queries

- **Status:** Accepted in direction by the owner on 2026-12-08; details below are proposed where marked. **Partially implemented:** slice 1 (the context, typed repositories, signature queries) shipped (Amendment 1); slices 2 to 4 are designed and not built.
- **Date:** 2026-12-08
- **Closes** specification §8 item 7 (typed entity accessors) and item 8 (mapped identifiers in native SQL). **Amends** [ADR-0006](0006-query-runtime-contract.md) (Decision 3: the interpolated handler gains a mapped-name hole, slice 2; Decision 1: one more public AST node and one more required `ISqlDialect` overload, slice 4) and [ADR-0011](0011-criteria-queries.md) (Exclusions: criteria gain function expressions, slice 4). [ADR-0014](0014-compiled-linq.md) stays deferred; Decision 12 says what of its goal this route meets. Slice 4 adds a required dialect overload: its commit is marked `!`.
- **Why now:** the owner (2026-12-08): "Assembly Domain: define as entidades. Assembly Infra (persistence): criamos uma class parcial Session ou SessionConfig, com uma lista de entidades referenciadas por um atributo (assim como o JsonSerializer faz). Isso seria o suficiente para que o gerador entendesse que aquela classe deve ser aumentada para suportar todas aquelas entidades. Criaríamos vários sub-repositórios, um para cada entidade root, deixando toda a API tipada e gerando queries, etc. Cada sub-repositório seria uma classe abstrata parcial também, a qual poderia ser estendida com funcionalidade do usuário (ou através de uma interface definida pelo usuário), etc. Assim como o Spring Boot faz." After the spike: "Aprovado, transforme em ADR e fatias de implementação."
- **Evidence:**
  - **the spike**, branch `spike/session-context`, draft pull request #62 (not for merge): commit `7df68b0` (context, repositories, signature queries, an HQL subset, SQL placeholders), `b89a688` (C#'s query syntax replaces the HQL subset), `f7ef8ca` (functions in `[Query]`, both styles), its document `docs/design/session-context-spike.md` on that branch, and `scripts/test-context-spike.sh`, which runs the prototype against PostgreSQL 18 under the JIT and as a Native AOT binary. The spike is evidence only: none of its code is merged (Decision 14);
  - **the code at `9fae5d7`** (`origin/main`): `src/Torpor/Sessions/ISession.cs`, `src/Torpor/Sessions/Queries/{ISQLQuery,ISQLQueryOfTResult,SqlQueryHandler,SqlQuery,Transformers,ResultTransformer}.cs`, `src/Torpor/Sessions/Queries/Criteria/{ICriteria,Column,TextColumn,Restrictions}.cs`, `src/Torpor/Sql/{EntityShape,TableName}.cs`, `src/Torpor/Sql/Syntax/ISqlDialect.cs`, `src/Torpor.Hosting/TorporServiceCollectionExtensions.cs`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0059);
  - ADR-0019 to ADR-0021 on `main`, ADR-0022 on `origin/docs/explicit-reference-state` (pull request #63) and the implementation of ADR-0019 on `origin/feat/unidirectional-one-to-many` (pull request #64), read for the interactions and the diagnostic ids.

  Each fact is marked **observed** (the spike ran it), **read** (the code or an ADR, at the commits above) or **reasoned**. Nothing was built or run for this ADR. The NHibernate column of the deviations table is **documented** (its reference documentation), not probed.

## Context

### What the spike showed

- **S1 (observed).** The prototype compiles and runs every query kind end to end against PostgreSQL 18, under the JIT and as one Native AOT binary with no IL warning: a typed `Get`, `Add` and `Delete`, a query derived from a method's signature, a C# query expression in an attribute, native SQL with mapped-name placeholders, a method written by hand in the same partial class, and a domain port implemented by the generated repository.
- **S2 (observed).** No new execution path was needed. Signature and `[Query]` queries become criteria calls over the generated `<Stem>Columns` (ADR-0011); `[Sql]` becomes `CreateSQLQuery($"…")` (ADR-0006) with `AddEntity<T>()`. The runtime gained a base class and attributes, 97 lines.
- **S3 (observed).** A source generator does not see another generator's output, so the context pipeline cannot read `OrderColumns` as symbols: it recomputes the names from the mapping generator's own model, as a second pipeline inside `MappingGenerator`. A context therefore lives in the assembly of its mappings.
- **S4 (observed).** `SyntaxFactory.ParseExpression` parses the text of a C# query expression with no compilation around it and reports syntax errors with exact spans. There is no semantic model: every name is bound by hand against the mapping. The translator over Roslyn's tree is 366 code lines, against 508 for the hand-written HQL lexer, parser and translator it replaced.
- **S5 (observed).** Roslyn's parser accepts SQL-style calls inside the query: `lower(o.Name)`, `coalesce(o.Notes, fallback)`, `my_func(o.Name)`, `now()` and `ext.unaccent(o.Name)` parse without a diagnostic. `date_trunc('day', …)` is CS1012 (a character literal of more than one character) and `date_trunc("day", …)` is clean. `public.unaccent(…)` is CS1525 (`public` is a keyword) and `@public.unaccent(…)` is clean.
- **S6 (observed).** Functions cost about 180 runtime lines whichever syntax names them: a `FunctionCall` node in the SQL syntax tree, a dialect member with its PostgreSQL rendering, criteria functions and a `[SqlFunction]` attribute. A C# member (`c.Name.ToLower()`) and an SQL-style name (`lower(c.Name)`) translate to the same node, and both returned the same rows.
- **S7 (observed).** Compiled as real C# against an `IQueryable<Order>` stub, the member style compiles unchanged, and the SQL style compiles only with `using static` of a class of marker methods (`lower`, `coalesce`, …).
- **S8 (observed).** A method with an error gets a generated body that throws, so the build shows the Torpor error and not also CS8795. Errors are located on the offending token inside the string for a plain literal, a concatenation of literals, a verbatim literal and a single-line raw literal.
- **S9 (observed, the spike's known gaps).** Placeholders emit names unquoted and ignore a mapping's `Schema(...)`. An error inside a literal with escapes or a multi-line raw literal is located on the whole literal. A parameter must have exactly the column's type (`int` against `decimal` is refused). A function's result is text only, and only `==` applies to it. Function names are PostgreSQL's, with no per-dialect table. Placeholders inside `/* */` comments and dollar-quoted strings are expanded. Every context depends on the collected list of all entities, so a change to any column re-emits every context; the pipeline's diagnostics step is combined with the whole compilation (**read** in `ContextPipeline.cs`); and there is no generator test for the context.
- **S10 (not measured by the spike).** Performance, incremental behaviour on a large model, the IDE experience, a tenant-scoped session under the context, and trimming beyond one sample binary.

### Torpor today (read)

- **T1.** `ISession.Get<TEntity, TId>(id)` compiles with any `TId` and fails at run time for a wrong one (specification §8 item 7).
- **T2.** `ISession.CreateSQLQuery` takes only an interpolated string (`SqlQueryHandler`): literal text is SQL and every hole is a bound parameter. There is no `string` overload. The handler is created with the session and reads the driver's placeholder style from the query it prepares.
- **T3.** `ISqlDialect.QuoteIdentifier(string)` exists; `EntityShape.Table` is a `TableName` with an optional schema (ADR-0002 as amended) and `EntityShape.Columns` lists the mapped columns in ordinal order.
- **T4.** `Transformers.AliasToBean<T>()` works only where an interceptor replaces the call (ADR-0015); `ResultTransformer<T>.Generated<TProjection>()` is the public entry for a projection type named explicitly. A call written by a generator is not seen by any generator (S3), so it is never intercepted (**reasoned**).
- **T5.** Criteria have no joins, projections, aggregates other than `Count`, functions, or column-to-column comparisons (ADR-0011, Exclusions). `ICriteria<T>` has `Where`, `OrderBy`, `Skip`, `Take`, `Fetch(Association<T>)`, `List`, `UniqueResult` and `Count`, each terminal in a synchronous and an asynchronous form.
- **T6.** Native SQL is never rewritten: a tenant-column session adds no tenant predicate to it, and a native entity result must carry the tenant column and passes the row guard (ADR-0013, Decision 7). Criteria carry the tenant predicate (ADR-0013, Decision 5).
- **T7.** `AddTorpor` registers `ISession` as scoped (ADR-0012, Decision 3). `ISession` does not expose its dialect.
- **T8.** Diagnostic ids: TORP0059 is the highest on `main`; TORP0060 is unallocated (ADR-0017, Amendment 1); TORP0061 to TORP0063 are used by pull request #64 (ADR-0019); TORP0064 to TORP0067 are reserved by ADR-0021 (ADR-0020 allocates none); TORP0068 to TORP0071 by ADR-0022. This ADR starts at **TORP0072**.

## Owner decisions (2026-12-08)

Decided in his words:

1. **The shape** (the quote under *Why now*): entities in the domain assembly; in the persistence assembly a partial class that lists entities through an attribute, as `JsonSerializerContext` does; one typed sub-repository per root; each repository extensible by the user's own code or through an interface the user defines.
2. **Partial methods, and a query language in an attribute:** "Sim, podemos ir com o método parcial e também com a opção de escrever em HQL numa anotação sobre o método parcial, para casos mais complexos (que o compilador já iria verificar e apontar o problema durante a compilação)".
3. **The language is C#'s query-expression grammar, not HQL:** "Para o HQL, se possível, vamos variar somente um pouco e usar uma sintaxe mais LINQ: `FROM {} ... SELECT...`". So `[Query]` holds a C# query expression, parsed by Roslyn (`SyntaxFactory.ParseExpression`), with the method's parameters named bare. There is no HQL.
4. **Braces belong to SQL, not to `[Query]`:** "Não vejo necessidade, mas acho que poderia ser útil no mapeamento dentro do `SQL` puro: `[Sql("""SELECT o.id AS "Id" FROM {Order} o""")]` (o que poderia ser utilizado para desreferenciar o nome mapeado." So `[Query]` has no placeholders and `[Sql]` has `{…}` placeholders that dereference mapped names (Decision 6).
5. **Functions in `[Query]`:** "esse é um ponto discutível. É certo que quem conhece C#, conhecerá as fontes, mas isso pode induzir os usuários a achar que qualquer construção seria válida […] mas podemos seguir essa linha por hora. Outra opção seria sempre usar funções desacopladas `lower(o.Name)` […] pode ser justamente um ponto de diferenciação. Se teremos LINQ suportado, ter duas sintaxes de query talvez faça sentido. Valide o mais factível, por hora." The validation (S5 to S7) supports both, layered (Decision 9).
6. **JSON:** "Uma vantagem que vejo da sintaxe LINQ é que campos JSON podem facilmente serem mapeados." Member paths into a typed `jsonb` member are a planned extension (Decision 11).
7. **More than one provider:** "a mesma consulta e schema pode valer para implementações diferentes do banco. Logo, usar funções específicas de um banco pode quebrar outro (digamos que temos mais de uma implementação: in memory, postgres, SQL Server, etc). Talvez seja necessário permitir que o usuário defina mais de uma Query no mesmo método, apontando para diferentes providers, permitindo uma padrão e sobrescritas por provider. Idealmente isso deveria ser portável, mas exceto se gerarmos uma enum com todos os providers disponíveis naquele assembly, teremos que usar uma string para identificar cada." The supervisor answered that the provider can be identified by type, with a generic attribute over the dialect type, and he did not object (Decision 10).
8. **Other query languages:** he likes EdgeQL's and ArangoDB's syntaxes and accepts that they cost more (*Alternatives considered*).
9. **The spike as a whole:** "Aprovado, transforme em ADR e fatias de implementação."

**Approved with the direction** (he approved the spike that does this and said nothing against it), each with its alternative:

| # | Approved | Alternative, not taken |
|---|---|---|
| A1 | The context is a **facade** over `ISession` | The context is the session, as EF Core's `DbContext`: it would fork the session API that tenancy, the supplied connection and decorators are built around |
| A2 | **Mapping stays in `ClassMapping<T>`**, and the context lives in the assembly of its mappings | The attribute carries the mapping, as `JsonSerializable` carries options: a second mapping source next to ADR-0002 |
| A3 | **Signature queries are equality only, AND only, matched by parameter name**; the method name is never parsed | Derived method names (`FindByStatusAndTotalGreaterThan`), as Spring Data: hard to read and to diagnose |
| A4 | **Sealed partial repositories with partial methods** the generator implements | Abstract repositories with a generated sealed subclass (the Spring Data shape he first described): one more type per repository and a factory, for mocking that a port interface already gives |
| A5 | **Generated queries are asynchronous** (`ValueTask<…>`, an optional `CancellationToken`) | The return type chooses a synchronous or an asynchronous body (Open question 5) |
| A6 | **The order of delivery:** the context with signature queries and `[Sql]` first, `[Query]` second, growing only together with criteria | `[Query]` first: it leaves out the complex PostgreSQL queries that most need a compile-time check |

## Decision 1: the context is a generated facade over `ISession`

```csharp
// Ordering.Persistence, next to the mappings.
[Aggregate(typeof(Order))]
[Aggregate(typeof(Customer))]
public sealed partial class OrderingSession;

// Any project that references it. No generator runs here.
await using var session = factory.OpenSession();
var db = new OrderingSession(session);

var order = await db.Orders.GetAsync(orderId, ct);   // GetAsync(customerId) is CS1503
db.Customers.Add(customer);
await db.FlushAsync(ct);                             // NHibernate's Flush, not SaveChanges
```

- **`Torpor.Contexts.SessionContext`** (public abstract class, in the `Torpor` package): a protected constructor taking an `ISession` (`null` throws `ArgumentNullException`), `ISession Session { get; }`, and forwarders with the session's names: `Flush`, `FlushAsync`, `BeginTransaction`, `BeginTransactionAsync`. The generator adds `: SessionContext`, a public constructor `(ISession session)` and one property per aggregate (Decision 3). *Proposed:* the base class forwards both the synchronous and the asynchronous form, as every session operation is paired.
- **The context adds no semantics.** Every generated member is a call the user could have written against `ISession`: the unit of work, the identity map, `FlushMode` (ADR-0006, Decision 9), transactions and failures are the session's. `context.Session` and `repository.Session` are the way to the rest of the session API.
- **The context does not own the session.** It is not disposable and never disposes, closes, flushes or discards the session it was given. Whoever opened the session ends it. One context per session is the intended use; two contexts over one session share its unit of work, which is allowed and unremarkable.
- **Cost:** one object per context and one per repository on first use (`_orders ??= new(...)`), nothing per call.
- **The class the user writes** is a class and not a record, `partial`, not static, not generic, not nested in a non-partial type, neither file-local nor nested in a file-local type, with no base class other than `SessionContext`, no primary constructor and no constructor of its own taking an `ISession`: **TORP0072** otherwise.
- **The context lives in the assembly of its mappings** (A2, S3): an entity listed that has no `ClassMapping` in the same compilation is **TORP0073**. A context in another assembly would need the mapping model exported as metadata (the manifest of ADR-0014, Decision 3); it is not built.
- **The session-level generic calls stay** (`ISession.Get<TEntity, TId>`), as the secondary path specification §8 item 7 describes. The compile-time check of `TId` at generic call sites, sketched there, is independent of this ADR and not part of it.

## Decision 2: aggregates, roots and children

- **`[Aggregate(typeof(T))]`, repeated, one per root** (*proposed name and shape*, Open question 1), in `Torpor.Contexts`, with two optional named arguments, `Property` and `Repository`, that name the repository property and the repository class (Decision 3). The generator triggers on the attribute (`ForAttributeWithMetadataName`).
- **A root is what the user lists.** The generator cannot know aggregate boundaries, so it checks only that the entity is mapped (TORP0073) and that no two aggregates of one context produce the same member name (**TORP0074**, also reported for an entity listed twice).
- **An entity that is not listed has no repository.** Its rows are reached through its root: the root's collection, `Fetch`, or `GetAsync(id, association)` (Decision 3). It can still be named in `[Sql]`, which joins any mapped table (Decision 6), and never as a source in `[Query]` (Decision 8).
- **A listed entity that is the child of a cascading collection** (`Cascade.All | Cascade.DeleteOrphans`, such as `OrderLine` under `Order`) is a **warning, TORP0075** (*proposed*): the listing is usually a mistake, and when it is not (the child is also read on its own), the warning is suppressed on that attribute.
- **A listed child of a key-owning collection** (ADR-0019, `.Key(...)`, which shipped before this slice merged, so the rule is built: Amendment 1): its repository has **no `Add`** (*proposed*, Open question 9). ADR-0019 (Decision 3) refuses at flush a child that is in no collection, and accepts as redundant one that is; a typed API should not offer a call that can only fail or do nothing. `Get`, `Delete` and queries remain, as ADR-0019 allows them for a child on its own. `<Child>Columns` has no member for the key (ADR-0019, Decision 2), so neither a signature query nor `[Query]` can filter children by their parent; `[Sql]` can, writing that column as raw SQL.

## Decision 3: repositories

```csharp
public sealed partial class OrderingSession
{
    public sealed partial class OrderRepository : IOrderReports   // a port of the domain, no Torpor attribute
    {
        public partial ValueTask<IList<Order>> FindByStatus(OrderStatus status, CancellationToken cancellationToken = default);

        // Written by hand, over the generated typed columns.
        public ValueTask<IList<Order>> DraftsOf(CustomerId customer, CancellationToken cancellationToken = default) =>
            Query().Where(OrderColumns.CustomerId.Eq(customer)).Where(OrderColumns.Status.Eq(OrderStatus.Draft)).ListAsync(cancellationToken);
    }
}
```

- **One nested class per aggregate, `<Context>.<Entity>Repository`** (A4; *naming proposed*, Open question 2). Nested, so two contexts in one namespace may list the same entity, and the repository reads as part of its context. The property is the entity's name followed by `s` (`Orders`, `Customers`), unless `[Aggregate(typeof(Person), Property = "People")]` names it. Torpor ships no inflector: one rule, and an override. `Repository = "…"` renames the class, which two listed entities with the same simple name need. Either name, chosen or default, must be a C# identifier that the context can declare (not its own name, not a member of `SessionContext` or of `object`, and not the aggregate's other name): **TORP0096** otherwise, and nothing is generated for that aggregate. A default name that cannot be used (`[Aggregate(typeof(Order))]` on a class `Orders`) is refused the same way, and the message says which argument to set. A keyword is accepted and written escaped (`@class`).
- **Always sealed, always partial.** When the user declares no part, the generator emits `public sealed partial class`, or `internal sealed partial class` when the entity or its identifier is not public (the property on the context follows). When the user declares one, the generator emits `sealed partial class` with no accessibility, so the user's part decides it, and the property on the context repeats it: a part written with no modifier is private, as any nested class is, and so is its property. A part that another assembly can name (`public`, `protected`, `protected internal`, in a context that is itself visible outside) over an entity or an identifier that is not public is **TORP0098**, which names the less accessible type: every forwarder would expose it. Nothing in a repository is virtual: a test replaces a repository through a port (`IOrderReports`), not by subclassing.
- **What the user's part may hold:** partial methods without a body, which the generator implements (Decision 4); ordinary methods, properties and interfaces, which are the user's own code; nothing else is required. It declares no constructor: the generator emits an internal one taking the session, and a repository holds no other state. A class that needs another service takes the context (or a port) as a dependency instead of being a repository. A nested `<X>Repository` with partial methods whose `X` is not an aggregate of the context is **TORP0076**, which names the aggregates; when `X` is listed and its repository was renamed with `Repository = "…"`, TORP0076 says so and names that repository instead. **Every generated body goes through a private field that holds the session**, which the generator names so that no member of the user's part has that name, and never through `Session`, `Query()` or another member the user can write or a refused query can take: a refusal never breaks the rest of the generated file.
- **Generated members, slice 1** (the identifier type is the mapping's, so another type does not compile):

  | Member | Forwards to |
  |---|---|
  | `ISession Session { get; }` | the context's session |
  | `TEntity? Get(TId id)`, `ValueTask<TEntity?> GetAsync(TId id, CancellationToken = default)` | `ISession.Get<TEntity, TId>` / `GetAsync` |
  | `TEntity? Get(TId id, Association<TEntity> fetch)` and its `GetAsync` | ADR-0017's `Get` with a fetch |
  | `void Add(TEntity entity)`, `void Delete(TEntity entity)` | `ISession.Add` / `Delete` |
  | `ICriteria<TEntity> Query()` | `ISession.Query<TEntity>()` |

- **Typed forwarders follow the session.** Whenever `ISession` gains a per-entity member, the same pull request adds its one-line forwarder to the generated repository: `Get`/`GetAsync(TId, LockMode)` and `Lock`/`LockAsync(TEntity, LockMode)` with ADR-0020; `Initialize`/`InitializeAsync(TEntity owner, Association<TEntity>)` and the many-owner forms with ADR-0022, for which the repository is the natural typed place. Neither ADR needs to be accepted for this one to ship: a forwarder exists only when its session member does.
- **How a repository gets its session:** from its context, lazily. Repositories resolved from DI on their own would lose the guarantee that the repositories of one context share one unit of work (Decision 12 says how DI sees them).

## Decision 4: partial-method queries: kinds, results and control parameters

A partial method without a body, declared in a repository part, is a query the generator implements. Its kind is decided by its attribute, never by its name:

| Declaration | Kind | Becomes |
|---|---|---|
| no attribute | signature query (Decision 5) | a criteria query |
| `[Sql("…")]` | native SQL with mapped-name placeholders (Decision 6) | `CreateSQLQuery($"…")` |
| `[Query("…")]` | a C# query expression (Decision 8) | a criteria query |

- **Which partial methods are queries.** A partial method without a body is the generator's to implement only when it is an instance method, states its accessibility (an extended partial method), has a signature the compiler binds, and carries no attribute other than the query attributes of this ADR (`[Sql]`, `[Query]`, once their slices ship) and inert ones: `System.ObsoleteAttribute`, `System.ComponentModel.EditorBrowsableAttribute`, `System.Runtime.CompilerServices.MethodImplAttribute`, and anything in `System.Diagnostics` (its nested namespaces included, so `System.Diagnostics.CodeAnalysis` too) or in `JetBrains.Annotations`. Any other attribute means another generator or a later slice owns the method (`[GeneratedRegex]`, `[LibraryImport]`, `[LoggerMessage]`), and a static partial method is never a query. Such a method gets no generated body from Torpor: the compiler, or its own generator, speaks for it. A method left aside only for an attribute the compiler found is told so, as information and never as a warning (**TORP0097**, on the attribute): a repository may rightly hold another generator's partial method, and a build that treats warnings as errors must not fail for it.
- **A query** is not generic, does not return by reference, has no `ref`, `in` or `out` parameter, and has neither the name and the parameter types of a generated member of its repository (Decision 3) nor the name of its `Session` property; it carries at most one of the two attributes: **TORP0077** otherwise, naming the rule broken. A query refused for declaring a generated member again stands in its place, with the throwing body: the forwarder is left out, and so is the `Session` property when a query took its name, so the build shows the Torpor error and not also a C# error in the generated file.
- **The return type decides the result** (**TORP0078** for any other type, listing the types the kind accepts; **TORP0079** when the entity returned by a signature or `[Query]` method is not the entity the query reads):

  | Return type | Signature and `[Query]` | `[Sql]` |
  |---|---|---|
  | `ValueTask<IList<T>>`, `T` an entity | `ListAsync` | `AddEntity<T>().ListAsync` |
  | `ValueTask<T?>`, `T` an entity | `UniqueResultAsync`: zero or one; two distinct instances throw `NonUniqueResultException` (ADR-0011), and no `LIMIT 1` is added | the same, through `AddEntity<T>()` |
  | `ValueTask<T>`, `T` an entity | as `T?`, and no row throws `InvalidOperationException` naming the method (*proposed*) | the same |
  | `ValueTask<long>` | `CountAsync` | a scalar, `UniqueResultAsync<long>` |
  | `ValueTask<bool>` | exists: `CountAsync(…) > 0` in slice 1 (an `EXISTS` form needs criteria support and is not designed here) | a scalar, `UniqueResultAsync<bool>` |
  | `ValueTask<S>`, `ValueTask<S?>` or `ValueTask<IList<S?>>`, `S` a scalar | not accepted | `UniqueResultAsync<S>` or `ListAsync<S>` (slice 2). A scalar list is declared as the session returns it, with a nullable element |
  | `ValueTask<D?>`, `ValueTask<IList<D>>`, `D` a DTO | not accepted until `select new` exists (Decision 11) | a DTO (slice 2; Decision 6) |
  | `ValueTask` | not accepted | `ExecuteUpdateAsync`, the count discarded (*proposed*, Open question 8) |

  In signature and `[Query]` queries `T` is the repository's entity. In `[Sql]` it may be any mapped entity of the assembly, because SQL joins freely.
- **Entity, scalar or DTO, decided in that order.** `T` is a mapped entity of the assembly. `S` is a scalar: a type of the core's own set, read from one column with no registration (ADR-0006, Decision 4: the sixteen value types listed there, with `string` and `byte[]`), or a type a mapping of this assembly stores in one column (a value object with a converter, an enum). `D` is any other class. So `string` and `byte[]` are scalars although they are classes, and a value object is a scalar, never a DTO.
- **`T?` against `T` needs nullable annotations.** A return type declared where nullable reference types are disabled is neither "zero or one" nor "exactly one": TORP0078, asking for the annotation. The generator never guesses from an oblivious type.
- **Control parameters are recognized by type, never by name.** A `CancellationToken` (at most one, in any position) is passed to the asynchronous call. Every other parameter is a value of the query. Three more control types are reserved on the same rule, each when its dependency exists: `Association<TEntity>` becomes `Fetch(...)` in signature and `[Query]` queries (slice 3; `ISQLQuery` has no fetch); `LockMode` becomes `SetLockMode(...)` (with ADR-0020); a paging value becomes `Skip`/`Take` (Open question 3).
- **A value parameter's type** is checked where the generator knows the column it meets (signature and `[Query]`): it must be the column's domain type `V`, whether the column is `V` or `V?`, or a type C# converts to `V` by a built-in implicit numeric conversion (`int` to `long` or `decimal`, and so on: the closed table of the C# specification, matched by type name, because the query text has no semantic model): **TORP0081** otherwise. This closes the spike's exact-type gap (S9) without importing C#'s user-defined and nullable conversions (*proposed*, Open question 7). **A nullable parameter (`V?`) is refused**, for a nullable column too: `column = NULL` is never true, so a filter that may be null has no single meaning. A null test is written `o.Member == null` in `[Query]`. The generated call (`Column.Gt(@minimum)`) is then converted by the C# compiler itself. `[Sql]` does not check a parameter's type: the column a hole meets is unknown without parsing SQL.
- **A method with an error** is implemented with a body that throws `NotSupportedException`, so the build reports the Torpor error only (S8). A syntax error, an unsupported construct or an unknown member stops the translation of that query; identifier and parameter problems accumulate, so one build shows them all.
- **Every value parameter of a `[Sql]` or `[Query]` method must be used by its query** (**TORP0087**): an unused filter is the bug this API exists to prevent. In a signature query every value parameter is a filter by definition.

## Decision 5: signature queries (A3)

- Every value parameter names a typed column of the root, ignoring case: `status` (a scalar), `number` (a value object), `customerId` (a reference's key), `totalAmount` (a component's member, flattened as `<Stem>Columns` flattens it). No match is **TORP0080**, which lists the members.
- **One parameter, one member.** A parameter names the member of exactly its name; failing that, the one member of its name ignoring case. A name that matches two members only by ignoring case is ambiguous (a mapping refuses two members that differ only by case, TORP0008, but the key of a reference is named by the columns alone, so `OrderId` can stand beside a scalar `Orderid`), and two parameters cannot name one member (`status` and `Status`): both are TORP0080, with what the parameter matched.
- Each parameter is an equality filter (`Column.Eq`) and the filters are joined by AND. No parameter at all means every row (`ValueTask<long> CountAll()`).
- The method name is never read: `FindByStatus`, `Placed` and `Whatever` behave the same. Anything richer (another operator, OR, ordering) is a `[Query]`, a `[Sql]` or a hand-written method.
- A member that cannot be compared is **TORP0082**: a database-generated version (`xmin`, ADR-0016). A collection, a whole component and the key of a key-owning collection have no column descriptor and are simply not members (TORP0080).
- **Enums (ADR-0021):** an enum column is `Column<TEntity, TEnum>` in every storage, so the parameter is the enum itself and binds through its storage (integer, text or native), as any criteria value does. Nothing here depends on ADR-0021 being accepted: today's enum with a hand-written converter is typed the same way.
- **Tenancy and flush:** a signature query is a criteria query: a tenant-column session adds its predicate and `FlushMode.Auto` flushes first, with no code here.

## Decision 6: `[Sql]`: native SQL with mapped-name placeholders

```csharp
// His form: the table dereferenced, the alias and the columns written as SQL.
[Sql("""SELECT o.id AS "Id", o.number AS "Number" FROM {Order} o WHERE o.status = :status""")]
public partial ValueTask<IList<OrderSummary>> Summaries(OrderStatus status, CancellationToken cancellationToken = default);

// The alias-registering form: everything mapped is dereferenced.
[Sql("""
    SELECT {o.*} FROM {Order o} JOIN {Customer c} ON {c.Id} = {o.CustomerId}
    WHERE {c.Name} = :customerName AND {o.Status} = :status
    ORDER BY {o.Number} FOR UPDATE OF o SKIP LOCKED
    """)]
public partial ValueTask<IList<Order>> LockPendingOf(string customerName, OrderStatus status, CancellationToken cancellationToken = default);
```

**The placeholders**, the whole grammar (`Entity` is the simple name of a mapped entity of the assembly, root or not, or its namespace-qualified name in the two table forms when two mapped entities share a simple name, as in `{Billing.Order o}`; `alias` is an identifier of ASCII letters, digits and `_`, not starting with a digit; a member path is written as in `[Query]`: `Status`, `Total.Amount`, `CustomerId`):

| Placeholder | Becomes (PostgreSQL, `Order` mapped with `Schema("sales")`, `Table("orders")`) | Notes |
|---|---|---|
| `{Order}` | `"sales"."orders"` | The table, schema-qualified when the mapping has `Schema(...)`, each part quoted by the dialect. His form: the alias, if any, is his own SQL |
| `{Order o}` | `"sales"."orders" o` | The same, and **registers `o` as an alias of `Order`** for the whole text, wherever it appears. The alias is written as given, unquoted |
| `{o.Status}` | `o."status"` | The column of a registered alias, qualified by it |
| `{Order.Status}` | `"status"` | **The bare column**, quoted and never qualified. It works with an alias the user wrote himself (`o.{Order.Status}`) and with none |
| `{o.*}` | `o."id", o."number", …` | Every mapped column of the entity, in `EntityShape.Columns` order, qualified: exactly what `AddEntity` reads, the version and the tenant column included |
| `{Order.*}` | `"id", "number", …` | The same list, bare |
| `{{`, `}}` | `{`, `}` | Literal braces |

- **Why the bare form is never qualified:** the spike qualified `{Order.X}` with the table's name. With a schema that is `"sales"."orders"."status"`, and PostgreSQL rejects the table's name once the user has aliased the table in his own SQL, which is exactly his form. A bare column is correct in both.
- **Errors, each on the placeholder:** malformed text inside braces, an alias registered for two entities, or an alias equal to an entity's name (**TORP0083**); a name that is neither a mapped entity nor a registered alias, or a simple name two mapped entities share (**TORP0084**, listing the entities, by full name when ambiguous, and the aliases); an unknown member (**TORP0085**, listing the members); a whole component (`{o.Total}`; TORP0082, listing its members: name one of them).
- **Parameters: `:name` is a parameter of the method**, by its exact name. It becomes a hole of the interpolated `CreateSQLQuery`, so its value is bound through the factory's value conversions (ADR-0006, Decision 5; an enum through its registration, ADR-0021) and never spliced into the text. A name used twice is bound twice. A `:name` that is no parameter is **TORP0086**; a parameter never named is TORP0087; a parameter whose type is a mapped entity or a component, which no hole can bind, is **TORP0088**. `:` starts a parameter only when a letter or `_` follows and no `:` precedes: `::` stays a cast, `:=` and `[1:2]` are untouched, and a slice over names is written with a space (`[lo : hi]`).
- **What the generator reads, and all it reads:** placeholders and `:name`. It skips, unchanged, single-quoted strings (`''` doubled, and `E'…'` with backslash escapes), double-quoted identifiers, `--` comments, `/* */` comments (nested) and dollar-quoted strings; the spike skipped only the first and the third (S9).
- **What the generator never does: it never parses the SQL.** It does not validate the statement, the names written as raw SQL, or the result's columns against the method's return type; it adds no tenant predicate (T6), no lock, no ordering and no paging; it does not rewrite. A statement the database rejects fails at its first run, as any native SQL does. That is the price of covering everything PostgreSQL has (CTEs, `SKIP LOCKED`, `jsonb` operators, `set_config`).
- **Entity results** go through `AddEntity<T>()`: tracked, identity-mapped, staged outside a user's transaction, guarded by the tenant row check, as any native entity query (ADR-0006, ADR-0013).
- **DTO results (slice 2):** for a return type whose element is a DTO (Decision 4), the context generator emits the projection itself and passes `ResultTransformer<D>.Generated<TProjection>()`. It cannot write `Transformers.AliasToBean<D>()`: no interceptor reaches generated code (T4). The seam is in the generator: today `ProjectionEmitter` writes one file per projected type, holding a `file readonly struct` that implements `IProjection<D>` and the interceptors of its call sites (**read**). Slice 2 splits it into the part that writes the struct and the part that writes the interceptors; the context's generated file holds its own copy of the struct for each DTO its methods return, because a `file` type is visible only in its file. The rules of ADR-0015 hold unchanged: columns match members by name or snake_case, a needed member without a column throws before the first row, and the diagnostics about the projected type, TORP0048 to TORP0055, are reported on the method's return type (TORP0045 to TORP0047 are about the `AliasToBean` call and do not apply). `AS "Id"` in his example is that matching.
- **Flush:** `FlushMode.Auto` flushes before the statement, as before any `CreateSQLQuery` (ADR-0006, Decision 9).

## Decision 7: the mapped-name hole, how placeholders are quoted by the dialect (*proposed*)

The generator does not know the dialect, so it cannot quote. A placeholder therefore becomes a **hole of a dedicated type** in the generated interpolated string, and the session's dialect renders it at run time. This is the "typed identifier hole" specification §8 item 8 sketched, used by generated and hand-written code alike.

```csharp
namespace Torpor.Sql;

public readonly struct MappedName
{
    public static MappedName Table(EntityShape shape);                          // "sales"."orders"
    public static MappedName Column(EntityShape shape, int ordinal);            // "status"
    public static MappedName Column(EntityShape shape, int ordinal, string alias);   // o."status"
    public static MappedName Columns(EntityShape shape);                        // "id", "number", …
    public static MappedName Columns(EntityShape shape, string alias);          // o."id", o."number", …
}

// SqlQueryHandler gains a non-generic overload: a hole of this type is text, every other hole stays a parameter.
public void AppendFormatted(MappedName name);
```

- **Only mapped names reach the text.** A `MappedName` is built from an `EntityShape` and an ordinal, never from a string of the caller, except the alias, which is checked to be a plain identifier (`ArgumentException`) and written unquoted. It is injection-safe by construction.
- **Rendering.** The table is `QuoteIdentifier(schema).QuoteIdentifier(name)`, or the name alone without a schema; a column is `QuoteIdentifier(column)`. The query's text is still assembled on every call, as for any `CreateSQLQuery` (S10: not measured; slice 2 measures it).
- **The seam.** `SqlQuery` has no dialect today: `Session.PrepareSQLQuery` builds it from the session, a command, the binder and the conversions (**read**). The quoted texts belong to `CompiledCatalog`, which already renders each entity's statements with the provider's dialect: an internal `MappedNames` component beside `EntityStatements` renders an entity's quoted table and columns on first use and keeps them. `PrepareSQLQuery` passes it to `SqlQuery` as one more constructor argument, and the handler's new overload asks the query to write the name, so a hole copies characters and allocates nothing. A session decorator already forwards `PrepareSQLQuery` to the session it wraps, so decorators need no change. The lookup is by the generated shape, the same instance criteria check a descriptor against; a shape the catalog did not compile is `InvalidOperationException`. ADR-0019 derives a second shape for the statements of a key-owning child, so slice 2 tests the lookup for such a child when ADR-0019 has shipped.
- **Overload resolution** (**reasoned**, not compiled): for an argument of type `MappedName` both `AppendFormatted<T>(T)` and the new overload apply by identity, and C# prefers the non-generic one, as specification §8 item 8 already assumed. Slice 2's first test pins it.
- **For hand-written queries** the generated `<Stem>Columns` gains `Table` and `All()` / `All(alias)`, and `Column<TEntity, TValue>` gains `Name` and `Of(alias)`, each returning a `MappedName`: `session.CreateSQLQuery($"SELECT {OrderColumns.All("o")} FROM {OrderColumns.Table} o WHERE {OrderColumns.Status.Of("o")} = {status}")`.
- **Alternatives, not taken.** Quoting in the generator with ANSI double quotes: it fixes the dialect at build time, against the owner's direction on providers (Decision 10). A template rendered once per factory and executed with an argument list: faster, but a second native execution path beside the handler; it is the follow-up if slice 2's measurement asks for it.

## Decision 8: `[Query]`: C#'s query-expression grammar (owner decisions 2 and 3)

```csharp
[Query("from o in Orders where o.Status == status && o.Total.Amount > minimum orderby o.PlacedAt descending select o")]
public partial ValueTask<IList<Order>> LargeOrders(OrderStatus status, decimal minimum, CancellationToken cancellationToken = default);
```

- **The text is a C# query expression**, parsed with `SyntaxFactory.ParseExpression` (S4). The generator owns no lexer and no parser, the grammar needs no documentation, and the text can be pasted into a C# file to see it parse. It is bound by hand against the mapping and translated at build time into the criteria calls a user would write over `<Stem>Columns`: no second query model, no run-time parsing, no expression tree.
- **No placeholders, no `:name`.** The source is a repository property of the context (`Orders`), which names exactly the roots; an entity's type name (`from o in Order`) is **TORP0090** with the known sources. Paths go through the range variable (`o.Status`, `o.Total.Amount`, `o.CustomerId`), with the member names of `<Stem>Columns`' own model. A value is a method parameter by its bare name, as a lambda would capture it: an identifier that is neither is **TORP0091** on that token.
- **What slice 3 accepts** is what criteria run today:
  - `from v in Source`, any number of `where` clauses (ANDed, as in LINQ), `orderby path [ascending | descending], …`, and `select v`;
  - comparisons `==`, `!=`, `<`, `<=`, `>`, `>=` between a path and a parameter, either way round (`minimum < o.Total.Amount` is mirrored); `path == null` and `path != null` (`IsNull`, `IsNotNull`); `&&`, `||`, `!` and parentheses, with C#'s precedence;
  - `values.Contains(o.Member)`, where `values` is a parameter that is an array or a collection of the column's type: `Column.In`. It is the one member call of slice 3, and ADR-0014 (Decision 2) already chose this spelling.
- **Refused, each naming the construct and pointing to `[Sql]` (TORP0092):** `join`, `let`, a second `from`, `group`, `into`, a typed range variable, a projection other than the range variable, any other method call, arithmetic, a conditional, a cast, an indexer, a lambda, a comparison of two paths, and a literal other than `null`. **The literal rule, in one place:** in a comparison only `null` is a literal (Open question 6 may widen it); from slice 4 on, a string or integer literal is also accepted as the argument of a function whose declared parameter has that type (Decision 9), and nowhere else. A whole component in a comparison is TORP0082 with its members; a syntax error is **TORP0089**, carrying Roslyn's own id and message (`CS1733: Expected expression`).
- **The result** is the source's entity (TORP0079), in the shapes of Decision 4. For `ValueTask<long>` and `ValueTask<bool>` the `orderby` is accepted and ignored, as `Count` ignores it.
- **Error locations.** A diagnostic inside the string is reported on the offending token for a plain literal, a concatenation of literals, a verbatim literal and a raw literal, single-line **and multi-line**, with or without escapes: slice 3 adds the per-character map for escapes and the per-line map for a multi-line raw literal that the spike lacked (S9). `[Sql]` uses the same map from slice 2 on, for the plain cases, and gains the rest with slice 3. A `const` or a `nameof` in the argument is located on the whole argument.
- **What it costs in expectations** (the owner's own worry, decision 5): text that looks like LINQ invites all of LINQ. The answer is the quality of the refusals: each names the construct, lists what is supported, and points to `[Sql]`. Nothing fails at run time and nothing is ever filtered on the client.
- **Messages from Roslyn are English**, whatever the build's language: analyzers must not use the current culture (RS1035).
- **Binding differs from `[Sql]`** (bare names against `:name`): each attribute looks like its own language, and a bare name in SQL cannot be told from a column without parsing SQL (Open question 10).

## Decision 9: functions in `[Query]`: both styles, layered (owner decision 5)

**The rule.** A **short, closed list of C# members** covers what every C# developer expects and what means the same on every database. **SQL-style names** cover database functions, Torpor's built-in ones and the user's declared ones. Both translate to the same `FunctionCall` node (S6; `like` is the one exception, below), so the runtime cost is paid once.

| Layer | The first function slice (slice 4), complete | Translates to |
|---|---|---|
| C# members, on a `string` member | `x.ToLower()`, `x.ToUpper()`, `x.StartsWith(p)`, `x.EndsWith(p)`, `x.Contains(p)`, and `a ?? b` | the built-ins `lower`, `upper`, `starts_with` and `coalesce`, and two built-ins that have no SQL-style spelling in this slice, the suffix test and the substring test |
| SQL-style names, built in | exactly seven: `lower(x)`, `upper(x)`, `trim(x)`, `length(x)`, `coalesce(a, b)`, `starts_with(x, p)`, `like(x, pattern)` | the same node, with one exception: `like` becomes the `Like` predicate criteria already have |
| SQL-style names, declared | `[SqlFunction("unaccent", typeof(string), typeof(string))]` on the context: name, result type, argument types | the node, with the name as declared |

- **The C# layer keeps C#'s meaning.** `StartsWith`, `EndsWith` and `Contains` test a prefix, a suffix and a substring literally: `%` and `_` in the argument are not wildcards (PostgreSQL: `starts_with`, and the equivalents for the other two, chosen by the dialect). `like(x, pattern)` has SQL's meaning: the caller writes the pattern.
- **The C# list stays closed and short.** Operators over collections (`Any`, `Select`, `Where`, `SelectMany`) are never in it until criteria have joins and subqueries. Every refusal lists both layers and points to `[Sql]`: an unsupported call is TORP0092; an unknown SQL-style name is **TORP0093**, listing the known names and `[SqlFunction]`; a wrong number or type of arguments is **TORP0094**.
- **Arguments** are member paths, parameters, other function calls, and literals where the function's declared parameter is a `string` or an integer.
  - **A string literal is written as C# writes it, with double quotes:** `date_trunc("day", o.PlacedAt)`, not `'day'`, which Roslyn rejects as CS1012 (S5). TORP0089 adds that hint when the error is CS1012. A raw literal (`"""…"""`) keeps the text readable and its error locations exact.
  - **A schema-qualified function** is written as a member access: `ext.unaccent(o.Name)`, declared as `[SqlFunction("ext.unaccent", …)]`. A schema that is a C# keyword needs `@`: `@public.unaccent(o.Name)` (S5).
- **Results are typed** (the spike's text-only gap, S9): the criteria side is a generic computed value, `Computed<TEntity, TValue>`, with the comparisons a column has (`Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `IsNull`, `IsNotNull`), so `length(o.Notes) > limit` and `date_trunc("day", o.PlacedAt) == day` are checked against the declared result type like any column. A function declared with a `bool` result is a condition by itself (`where like(c.Name, pattern)`).
- **Text functions take `string` members.** A value object or an enum stored as text is not a `string` to this binder (an enum column is never a text column, ADR-0021 Decision 2): TORP0094, naming the member's type. Accepting a member by its provider type is not designed.
- **Per dialect.** The node carries a name that says whether it is a built-in or a declaration. A dialect renders each built-in from its own table and renders a declared name as written, schema-qualified, with its argument list. A built-in a dialect has no rendering for throws `NotSupportedException` naming the function and the dialect when the statement is rendered; it is never passed through verbatim. `ISqlDialect.Write(FunctionCall, SqlTextWriter)` is a **required** overload, with no default (ADR-0006, Decision 1).
- **`[SqlFunction]` declarations** are checked at build time: a name that is not an identifier or `schema.identifier`, a declaration repeated with the same name and arity, one that hides a built-in, or a type the binder cannot check is **TORP0095**.
- **The marker methods.** `Torpor.Contexts.QueryFunctions` (*proposed name*) is a public static class with one method per built-in, named and typed as the query writes it (`public static string lower(string value)`), each throwing `NotSupportedException`. Torpor never calls them and `[Query]` does not need them. With `using static`, a query text using SQL-style names compiles as real C# (S7), which keeps the text paste-able into a future compiled LINQ and gives the names a signature an IDE can show. Lower-case names break the .NET naming rules, suppressed for that one class. A test keeps the class and the generator's function table in step. A user who wants the same for a declared function writes its marker.

## Decision 10: more than one provider: the shape reserved now (owner decision 7)

- **`[Query]` is portable by construction:** it goes through the SQL syntax tree, and a dialect renders it. What can differ per database is a function, and Decision 9 gives every built-in a rendering per dialect.
- **`[Sql]` is one database's SQL.** A method may later carry a default and overrides by dialect **type**: `[Sql("…")]` next to `[Sql<SqlServerDialect>("…")]`, a generic attribute `SqlAttribute<TDialect> where TDialect : ISqlDialect`. It is checked by the compiler, needs no string and no generated enum, and names a type the application already references. `[SqlFunction<TDialect>(…)]` is reserved the same way, for a declared function whose name differs per database.
- **What ships in the first slices: the default form only.** `SqlAttribute` and `SqlFunctionAttribute` are non-generic, one per method (or per name and arity). The generic forms are new types with the same name and another arity, so adding them breaks nothing (**reasoned**, not compiled). TORP0077's rule "at most one query attribute" then becomes "one default and at most one per dialect type".
- **Not built now:** a second provider, the generic attributes, and the seam they need: generated code must ask the session which dialect it runs on, and `ISession` does not expose it (T7).

## Decision 11: reserved extensions

Each is outside the first four slices, has an obvious place in this design, and waits for what it depends on.

| Extension | What it will look like | Depends on |
|---|---|---|
| **`jsonb` member paths** (owner decision 6) | The member path simply continues into the document's typed members: `o.Preferences.Theme == theme`, with names from the mapped type's `JsonTypeInfo<T>` (specification §8 item 4: type-safe paths, a build error for a path that does not exist). Containment and existence get SQL-style names. `[Sql]` needs nothing: the operators are SQL | `jsonb` mapping, which does not exist today, and the JSON path nodes of the SQL syntax tree |
| **Projections in `[Query]`** | `select new OrderSummary(o.Number, o.Total.Amount)` or an object initializer; the method returns the DTO | A projection in criteria or a select list in the syntax tree |
| **Joins in `[Query]`** | `join c in Customers on o.CustomerId equals c.Id`: both sides and the key equality are explicit, checked against the mapped reference | A join model in criteria |
| **Aggregates** | `group … by …` with `Count`, `Sum`, `Min`, `Max`, `Average` as a closed set | Aggregates in criteria |
| **Paging** | A paging value recognized by type (Open question 3) | The owner's answer; about 40 generator lines |
| **Provider overrides** | Decision 10 | A second dialect |
| **Synchronous queries** | The return type without `ValueTask` (Open question 5) | A synchronous caller |
| **Lock and initialize** | `LockMode` as a control parameter and forwarders (Decisions 3 and 4) | ADR-0020, ADR-0022 |

Building joins, projections or aggregates in the translator before criteria have them would create the second query model ADR-0011 avoided.

## Decision 12: interactions

| With | Rule |
|---|---|
| **ADR-0002** (mapping, `Schema(...)`) | Unchanged; `{Order}` renders the mapped schema. Under database routing an entity mapped with `Schema(...)` bypasses the route's `search_path` in `[Sql]` exactly as it does in generated SQL (ADR-0002, amendment of 2026-12-08) |
| **ADR-0003** (generator placement) | The context is generated in the infrastructure project, by the generator already in the `Torpor` package. Callers see ordinary public types and need no generator |
| **ADR-0006** (native SQL, `FlushMode`) | `[Sql]` is `CreateSQLQuery`: same flush, staging, discard and failure rules. Decision 3's deferred "quoted identifiers" is delivered by the mapped-name hole; free fragment composition stays deferred |
| **ADR-0011** (criteria) | Signature and `[Query]` queries are criteria. `[Query]` never offers what criteria lack |
| **ADR-0012** (hosting) | The context is created per scope over the scope's `ISession` and does not dispose it. Registration is one line today, and a generated extension is Open question 4. A repository is reached through its context; a port is registered by the application from it |
| **ADR-0013** (tenancy) | Column model: `Get`, signature and `[Query]` queries carry the tenant predicate; `Add` fills and `Delete` verifies, as the session does. `[Sql]` is not filtered: an entity result needs the tenant column (`{o.*}` has it) and passes the row guard, and a scalar or a DTO is the author's responsibility. Routing: nothing specific. The spike ran no tenant session (S10): slice 1 tests one |
| **ADR-0014** (compiled LINQ, deferred) | **Met:** a query written in C#'s own syntax, checked at build time, translated to the same criteria, with no expression tree, and a build error for anything unsupported. The capture problem that deferred it does not arise: values are named parameters of a method. **Not met:** inline composition at a call site with lambdas and captured locals; type checking by the C# compiler itself (the binder applies a subset of C#'s rules); completion, colouring and rename inside the string (a renamed member breaks the build at the string, which is the safety that matters); queries composed conditionally, which stay hand-written criteria. ADR-0014 stays deferred, and its manifest (Decision 3) is not needed while the context lives with its mappings |
| **ADR-0015** (DTO projections) | `[Sql]` returning a DTO, slice 2 (Decision 6) |
| **ADR-0017** (fetch) | `Get(id, association)` on the repository, slice 1. `Fetch` in generated queries through an `Association<TEntity>` parameter, slice 3. Hand-written `Query().Fetch(...)` always |
| **ADR-0018** (supplied connection) | A context takes any `ISession`, so `new OrderingSession(factory.WithOptions().Connection(c).Transaction(t).OpenSession())` needs nothing new. The supplied session's rules reach the context unchanged: `BeginTransaction` is refused, the last flush is the application's call, a failure discards the session. Slice 1 tests it |
| **ADR-0019** (key-owning collections) | Decision 2. A child has a repository only when listed |
| **ADR-0020** (`LockMode`) | Forwarders on the repository and a control parameter, when it ships. A lock in `[Sql]` is the author's SQL (`FOR UPDATE … SKIP LOCKED`, which ADR-0020 leaves to raw SQL): Torpor does not see it, so ADR-0020's "no transaction, no lock" check and its version check of tracked rows do not apply there |
| **ADR-0021** (enums) | Decision 5 for parameters and columns. Text functions do not apply to an enum column (Decision 9). An enum bound in a `[Sql]` hole uses its registration |
| **ADR-0022** (explicit reference state) | `Initialize` forwarders when it ships. A reference stays `o.CustomerId` in queries, whatever type holds it in the domain |
| **Specification §8 item 7** | Closed: the shape is "a property on a generated context"; the generic calls stay as the secondary path |
| **Specification §8 item 8** | Closed: the syntax inside the string that it rejected is resolved at build time, so its three objections (a run-time parser, a cost per execution, concatenated strings) do not apply, since an attribute argument is a constant; and its typed identifier hole is Decision 7. Its open points are answered: helper names (Decision 7), aliases and qualified columns (`{Order o}`, `{o.Member}`), a component (one member at a time), a column list (`{o.*}`) |

## Decision 13: diagnostics

Category `Torpor.Context`, reported by the infrastructure generator. All are errors except TORP0075, a warning, and TORP0097, information. The ids are contiguous from the first free one (T8), except TORP0096 to TORP0098, which slice 1 added after TORP0083 to TORP0095 had been given to the later slices (Amendment 1). The messages are the standard: each refusal says what **is** supported and, in a query, points to `[Sql]`. `{…}` marks what the message fills in.

| Id | Slice | Reported on | Message |
|---|---|---|---|
| TORP0072 | 1 | the class | `'{Context}' has [Aggregate] but cannot be a session context: {it is a record \| it is not partial \| it is a file-local type \| it is static \| it is generic \| it is nested in a type that is not partial \| it is nested in a file-local type \| it has the base class '{Base}' \| it declares a primary constructor \| it declares a constructor taking ISession}; declare it as 'public sealed partial class {Context}' and let the generator add the base class and the constructor` |
| TORP0073 | 1 | the attribute | `'{Entity}' is listed as an aggregate of '{Context}' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings` |
| TORP0074 | 1 | the second attribute | `Aggregates '{A}' and '{B}' of '{Context}' {both produce the member '{Name}' \| are the same entity}; list each entity once, and set Property = "…" or Repository = "…" on one [Aggregate] when two entities share a name` |
| TORP0075 (warning) | 1 | the attribute | `'{Child}' is listed as an aggregate of '{Context}', but it is a child of the collection {Owner}.{Collection} (Cascade.All \| Cascade.DeleteOrphans) and its rows are normally reached through '{Owner}'; remove the [Aggregate], or suppress this warning if '{Child}' is also read on its own` |
| TORP0076 | 1 | the class | `'{Context}.{X}Repository' declares partial methods, but {'{X}' is not an aggregate of '{Context}'; the aggregates are: {list}; add [Aggregate(typeof({X}))] \| the repository of '{X}' in '{Context}' is named '{Name}'; declare the methods in '{Name}'} or implement them by hand` |
| TORP0077 | 1 (2, 3) | the method | `'{Method}' cannot be a repository query: {it is generic \| it returns by reference \| parameter '{p}' is ref, in or out \| it has two CancellationToken parameters \| it has the name and the parameters of the generated member '{Member}' \| it has the name of the generated property 'Session' \| it has both [Query] and [Sql]}; a repository query is a partial instance method with value parameters, at most one CancellationToken, and one of: no attribute (equality filters by parameter name), [Query] or [Sql]` (the tail names no attribute that does not exist yet. In slice 1 it is `…; a repository query is a partial instance method whose value parameters are equality filters by name, with at most one CancellationToken; write anything else by hand over Query()`; slice 2 names `[Sql]` and slice 3 adds `[Query]`) |
| TORP0078 | 1 (2) | the return type | `'{Method}' returns '{Type}', which a repository query cannot produce; return ValueTask<IList<Order>>, ValueTask<Order?>, ValueTask<Order>, ValueTask<long> (count) or ValueTask<bool> (exists)` (the list is the kind's own, Decision 4), or `'{Method}' returns '{Type}' where nullable reference types are disabled; enable them and return Order? (zero or one) or Order (exactly one)` |
| TORP0079 | 1 (3) | the return type | `'{Method}' returns '{Returned}' rows, but its query reads '{Read}'` |
| TORP0080 | 1 | the parameter | `Parameter '{p}' of '{Method}' {matches no mapped member of '{Entity}' \| matches the members {A} and {B} of '{Entity}', which differ only by case \| matches the member '{Member}' of '{Entity}', as parameter '{q}' does}, so it cannot be an equality filter; the members are: {list}; use [Query] or [Sql] for anything else` (in slice 1: `…; write anything else by hand over Query()`; slice 2 names `[Sql]` and slice 3 adds `[Query]`) |
| TORP0081 | 1 (3, 4) | the parameter | `Parameter '{p}' is '{Type}', but '{Entity}.{Member}' compares with '{ColumnType}' or a numeric type C# converts to it implicitly` (in slice 4, a function's result is named in place of the member: `'lower(c.Name)' compares with 'string'`) |
| TORP0082 | 1 (2, 3) | the parameter, the placeholder or the path | `{Query \| SQL \| Parameter '{p}'}: '{Member}' cannot be compared: {it is a database-generated version (ADR-0016) \| it is a component; name one of its members: {list}}` |
| TORP0083 | 2 | the placeholder | `SQL: {'}' closes no placeholder; write '}}' for a literal brace \| '{text}' is not a placeholder; write {Entity}, {Entity alias}, {Entity.Member}, {alias.Member}, {alias.*} or {Entity.*} \| the alias '{a}' is registered for both '{A}' and '{B}' \| the alias '{a}' is also the name of a mapped entity}` |
| TORP0084 | 2 | the placeholder | `SQL placeholder '{text}' names no mapped entity or alias; entities: {list}; aliases registered with {Entity alias}: {list}` |
| TORP0085 | 2 (3) | the member | `{SQL \| Query}: '{Entity}' has no mapped member '{Name}'; the members are: {list}` |
| TORP0086 | 2 | the `:name` | `SQL: ':{name}' is not a parameter of '{Method}'; the parameters are: {list}; a cast is written '::', and a ':' that is not a parameter is followed by a space` |
| TORP0087 | 2 (3) | the parameter | `Parameter '{p}' of '{Method}' is not used by its query` |
| TORP0088 | 2 | the parameter | `Parameter '{p}' is '{Type}', a mapped {entity \| component}, which SQL cannot bind; pass its identifier or one of its members` |
| TORP0089 | 3 | the token Roslyn reports | `Query: {CS id}: {Roslyn's message}` (for CS1012: `…; write a string argument with double quotes, "day", not 'day'`), or `Query: the text is not a query expression; write 'from o in {Source} where … select o'` |
| TORP0090 | 3 | the source | `Query: '{Name}' is not a repository of '{Context}'; known: {list}` |
| TORP0091 | 3 | the identifier | `Query: '{Name}' is neither the range variable '{v}' nor a parameter of '{Method}'` |
| TORP0092 | 3 | the construct | `Query: {the construct, quoted} is not supported yet{; the reason, when one line says it}; [Query] supports {the list of the slices built}; use [Sql] for anything else` |
| TORP0093 | 4 | the name | `Query: '{name}' is not a known SQL function; known: {built-in list}, {declared list} (declared); declare others with [SqlFunction] on the context, or use [Sql]` |
| TORP0094 | 4 | the call or the argument | `Query: '{name}' takes {n} argument(s) ({types}), but {m} were given`, or `Query: argument {i} of '{name}' is '{Type}', but it takes '{Expected}'` |
| TORP0095 | 4 | the attribute | `[SqlFunction("{name}")] on '{Context}' cannot be used: {the name is not an identifier or schema.identifier \| it is declared twice with {n} argument(s) \| it hides the built-in '{name}' \| '{Type}' is not a type [Query] can check}` |
| TORP0096 | 1 | the attribute | `{{Property \| Repository} = "{name}" \| The default name '{name}'} cannot name the {repository property \| repository class} of '{Entity}' in '{Context}': {it is not a C# identifier \| it is the name of the context \| a session context already has a member named '{name}' \| it is also the name of the {repository class \| repository property} of this aggregate}; {remove it to get '{Default}', or choose another name \| set {Property \| Repository} = "…" on its [Aggregate]}` |
| TORP0097 (information) | 1 | the attribute on the method | `'{Method}' carries [{Attribute}], so Torpor does not read it as a signature query; another generator must implement it, or the attribute must be removed` |
| TORP0098 | 1 | the repository part | `'{Context}.{Repository}' is declared {accessibility}, but its members expose {the entity '{Entity}' \| the identifier '{TId}' of '{Entity}'}, which is less accessible; declare the part as internal` |

TORP0048 to TORP0055 (ADR-0015) are reused unchanged for a DTO return type. A slice number followed by others in parentheses means the first slice introduces the id and the others report it for their own query kind. The reserved extensions allocate their ids when they are designed.

## Decision 14: implementation slices, in order, each shippable

**The prototype is not merged.** Every slice is written test-first from this ADR, on a branch from `main`; `spike/session-context` stays as evidence. Thrown away with it: the `Ordering.ContextSpike` project, the `SpikeErrors` folder and its `-p:SpikeErrors=true` switch, `scripts/test-context-spike.sh`, the TORP01xx placeholders, the HQL lexer and parser, unquoted emission, `ComputedText`, and the diagnostics step combined with the compilation.

Conventions for every slice (the plan's): each test first and seen failing for the stated reason; one mutation check on the slice's main rule, per `tasks/lessons.md`; generator tests in `tests/Torpor.Generators.Tests/Contexts` (the pattern of `Mapping/IncrementalCachingTests.cs`); fake-database tests over the sample's mappings in `tests/Torpor.Samples.Tests`; PostgreSQL scenarios as an abstract class in `tests/Torpor.Npgsql.Scenarios`, run under the JIT by `Torpor.Npgsql.IntegrationTests` and under Native AOT by `Torpor.Npgsql.AotTests` (`scripts/test-npgsql-aot.sh`: exit 0, 0 IL warnings); the Ordering sample exercises the slice under Native AOT. Sizes are estimates from the spike's line counts, for production code without tests.

### Slice 1: the context, typed repositories, signature queries (`feat(contexts)`)

- **Size (estimate):** large: about 900 generator lines, 100 runtime lines. **Measured after the fourth review round:** 2,089 generator lines of code, 2,922 lines in all, in 51 files, and 30 runtime lines of code, 90 in all, in 2 files: about twice the estimate, most of it the rules for source that is half typed or that the compiler refuses (Amendment 1). How it was counted: the files are `src/Torpor.Generators/Contexts/**/*.cs`, `src/Torpor.Generators/MappingGenerator.cs`, `src/Torpor.Generators/Pipeline/StableHash.cs` and `src/Shared/CascadeFlags.cs` for the generator, and `src/Torpor/Contexts/*.cs` for the runtime; the lines in all are `wc -l` over them, and a line of code is one that is neither blank nor starts with `//` (so documentation comments are not code).
- **Public API:** `SessionContext`, `AggregateAttribute` (with `Property` and `Repository`); generated: the constructor, the repository properties, the nested repositories with the members of Decision 3, and signature queries.
- **Runtime seams:** none. The session is not touched.
- **From the spike, not reused:** its reader, binder and emitter as code; its pipeline shape (every context on the collected entity list, diagnostics combined with the compilation); exact-type parameter matching; the `Ordering.ContextSpike` walkthrough project.
- **Generator:** a second pipeline in `MappingGenerator`, triggered by `[Aggregate]` on the context class (as built: `MappingGenerator` is the composition root in `Torpor.Generators` and registers `Mapping.MappingPipeline` and `Contexts.ContextPipeline`; `Mapping` does not reference `Contexts`). Its transform reads the context's symbol across all its parts, so a repository part in another file than the attribute's, and its partial methods (a signature query carries no attribute), are read from there. This relies on `ForAttributeWithMetadataName` running its transform again on every change of the compilation, not only of the attribute's file (**observed** in slice 1, whose first incremental test pins it; the fallback, a second syntax provider over the nested partial classes of a context, combined by the context's name, was not needed and is not built: Amendment 1). Its models are value-equal, except that a model which locates a diagnostic names the syntax tree it was read from and is equal only for that tree instance (Amendment 1). Each context depends only on the entities it lists, not on the collected list of every entity (S9). Source and diagnostics are separate outputs, and neither is combined with the compilation.
- **Diagnostics:** TORP0072 to TORP0082, and TORP0096 to TORP0098 (Amendment 1).
- **Tests.**
  - Generator: golden source of a context with two aggregates, with and without a user part, with a `Property` override, with an internal entity (the repository's accessibility follows); the emitted code compiles; one test per diagnostic, asserting id, message and **location** (the attribute, the parameter, the return type); a method in error gets the throwing body and no CS8795; the numeric-conversion table (accepted: `int` to `long` and to `decimal`; refused: `decimal` to `int`, `string` to a value object, a nullable parameter).
  - Incremental: an edit in an unrelated file leaves the context's steps cached; an edit of an entity the context does not list re-emits nothing of it; an edit of a listed entity's column re-emits that context only; adding a partial method to a repository part declared in another file than the attribute's re-emits it, and so does declaring a repository part for the first time (the generated accessibility changes).
  - Fake database: `Get` hits the identity map on the second call; a signature query sends the criteria's exact text and parameters (one, two and no filter; a reference key; a component member; a value object); each result shape, including two distinct rows for `T?` (`NonUniqueResultException`) and no row for `T`; count and exists; `Add` then a query flushes first under `FlushMode.Auto`; a cancelled token; a tenant-column session adds its predicate and binds the tenant.
  - PostgreSQL, JIT and AOT: a walkthrough over an owned session, over a supplied session (ADR-0018: a flush joins the application's transaction, `BeginTransactionAsync` on the context is refused), and over two tenants of a tenant-column mapping.
  - Sample: `OrderingSession` in `Ordering.Persistence` with `Orders` and `Customers`; the draft-orders criteria of `Ordering.Persistence/Orders/DraftOrders.cs` moves into `OrderRepository` (as a signature query where it fits, by hand where it orders); a domain port is implemented by a repository.
  - Mutations: (1) match parameters by position instead of name, and the two-filter test fails; (2) drop the `TId` typing of `Get`, and the "wrong identifier does not compile" test fails.

### Slice 2: `[Sql]` with placeholders, entity and DTO results (`feat(contexts)`, `feat(sql)`)

- **Size (estimate):** medium: about 400 generator lines, 150 runtime lines.
- **Public API:** `SqlAttribute`; `MappedName` and `SqlQueryHandler.AppendFormatted(MappedName)`; `<Stem>Columns.Table` and `All`, `Column.Name` and `Of` (Decision 7).
- **Runtime seams:** `MappedNames` in `CompiledCatalog` and the extra constructor argument of `SqlQuery` (Decision 7).
- **From the spike, not reused:** its `SqlTemplate`, which bakes unquoted names into the text, ignores `Schema(...)`, qualifies `{Entity.Member}` with the table's name and skips only two kinds of region.
- **Generator:** the template reader (placeholders, `:name`, the skipped regions of Decision 6), the alias pass, the projection of a DTO return type through the projection model and the struct half of `ProjectionEmitter` (Decision 6), and the map from a position in the string to the source, for plain, concatenated, verbatim and single-line raw literals.
- **Diagnostics:** TORP0083 to TORP0088; TORP0077, TORP0078 and TORP0082 (a whole component in a placeholder) reported for `[Sql]`; TORP0048 to TORP0055 on a DTO return type.
- **Tests.**
  - Runtime: a `MappedName` hole is text and adds no parameter, while a neighbouring hole is bound (pins the overload resolution); golden PostgreSQL text for each factory, with and without a schema, with a name that needs quoting (mixed case, an embedded quote); an alias that is not an identifier throws; a shape of another factory throws; a second dialect of the test suite (`BracketDialect`) quotes its own way.
  - Generator: golden source for every row of Decision 6's table; his form and the alias-registering form; an alias used before the placeholder that registers it; `::`, `:=`, `[1:2]` and `{{ }}` left alone; placeholders and `:name` inside each skipped region left alone; a name bound twice; one test per diagnostic with its location inside a plain, a concatenated, a verbatim and a raw literal; a DTO return type emits a projection and each projection diagnostic lands on the return type; incremental: editing the SQL text re-emits that context only.
  - Fake database: an entity query tracks and identity-maps its rows; a scalar, a scalar list, a DTO and a DTO list; a statement with no result runs `ExecuteUpdate`; `FlushMode.Auto` flushes first; a tenant-column entity result is guarded (a foreign row throws) and a scalar is not filtered.
  - PostgreSQL, JIT and AOT: a join of two schema-qualified tables with a mixed-case column (it fails with `42P01` or `42703` if any name is emitted unquoted or without its schema); a CTE; `FOR UPDATE … SKIP LOCKED` inside an explicit transaction; an enum and a value object bound through `:name`; his form with a DTO.
  - Sample: the order summary of `Ordering.App/SummarizeOrder.cs` (`AliasToBean<OrderSummary>` today) becomes a `[Sql]` method that returns the DTO.
  - Benchmark (the plan's convention for a hot path; not blocking): one `[Sql]` entity query against the same query hand-written with literal names, allocated bytes and time, recorded in `docs/benchmarks/`.
  - Mutations: (1) render a name without `QuoteIdentifier`, and the golden and the mixed-case scenario fail; (2) ignore the schema, and the golden fails; (3) expand a placeholder inside a string literal, and its test fails.

### Slice 3: `[Query]` over what criteria run today (`feat(contexts)`)

- **Size (estimate):** medium: about 500 generator lines, no runtime line.
- **Public API:** `QueryAttribute`; the `Association<TEntity>` control parameter (Decision 4).
- **Runtime seams:** none.
- **From the spike, not reused:** the HQL lexer, parser and translator of `7df68b0`; the translator of `b89a688` as code, with its whole-literal locations for escaped and multi-line raw literals.
- **Generator:** the translator over Roslyn's tree (clauses, comparisons, logic, `null`, `Contains` as `In`, ordering), every refusal of Decision 8, and the position map completed for escapes and multi-line raw literals, shared with `[Sql]`.
- **Diagnostics:** TORP0089 to TORP0092, with TORP0079, TORP0081, TORP0082, TORP0085 and TORP0087 reused.
- **Tests.**
  - Generator: golden criteria calls for every accepted form, and for each one a test that builds the hand-written criteria and asserts the same SQL text and the same ordered parameters (ADR-0014 Decision 7's rule); precedence of `&&` over `||` and parentheses; a mirrored comparison; several `where` clauses; one test per refusal, asserting that the message names the construct, the supported list and `[Sql]`; locations inside a literal with escapes, a verbatim literal with `""`, and a multi-line raw literal, on the exact token; a `const` argument located on the argument; incremental as in slice 2.
  - Fake database: each result shape; `Contains` with an empty, a one-value and a many-value collection (criteria's `In` rules); a `Fetch` parameter loads the collection in the second statement; the tenant predicate.
  - PostgreSQL, JIT and AOT: the walkthrough's queries, ordering by a component member, a value-object comparison, `In` over a list of identifiers.
  - Sample: the ordered part of the draft-orders query becomes a `[Query]` method.
  - Mutations: (1) translate `||` as AND, and its SQL-equality test fails; (2) drop the mirror of `p < o.X`, and its test fails.

### Slice 4: the function-call node and the layered functions (`feat(sql)!`, `feat(contexts)`)

- **Size (estimate):** medium: about 250 runtime lines, 300 generator lines.
- **Public API:** `FunctionCall` in the SQL syntax tree and the required `ISqlDialect.Write(FunctionCall, SqlTextWriter)`; `Computed<TEntity, TValue>` and the criteria functions; `SqlFunctionAttribute`; `QueryFunctions` (the markers).
- **Runtime seams:** the node, the dialect member with PostgreSQL's table of built-ins, the criteria functions over it. The comparison writer already parenthesizes an operand that is not a column or a parameter (S6).
- **From the spike, not reused:** `ComputedText` and its `Eq`-only comparison; names passed to PostgreSQL verbatim; the hard-coded cases of `QueryTranslator.Functions.cs`, replaced by one table.
- **Generator:** one function table (name, arity, argument kinds, result type, criteria factory) serving both layers and the declared functions; literals as function arguments.
- **Diagnostics:** TORP0093 to TORP0095; TORP0081, TORP0089 (the CS1012 hint) and TORP0092 extended.
- **Tests.**
  - Runtime: golden PostgreSQL text for every built-in, nested calls, a declared and a schema-qualified name; every test dialect and decorator implements the overload, and an external dialect without it does not compile (the existing contract test); a built-in with no rendering in a test dialect throws naming both; each comparison of `Computed`.
  - Generator: each member and its SQL-style twin produce the same criteria call; the marker class and the table agree (names, arities, types); a query text using SQL-style names compiles as C# with `using static QueryFunctions`; one test per diagnostic; `'day'` gives TORP0089 with the hint and `"day"` translates; `@public.f(x)` and `ext.f(x)`; a value-object member as a text argument is refused.
  - Fake database and PostgreSQL, JIT and AOT: each built-in in both styles returns the same rows; `StartsWith` with `%` and `_` in the argument matches literally; `length(x) > n`; a declared function with a non-text result.
  - Sample: the sample gains one case-insensitive customer lookup that uses a function.
  - Mutations: (1) render `StartsWith` as `LIKE` without escaping, and the `%` test fails; (2) pass an unknown built-in through verbatim, and its test fails.

### Then, the reserved extensions (Decision 11), each a slice of its own when its dependency exists

Paging and DI registration wait only for the owner's answers (Open questions 3 and 4) and are small. The `LockMode` and `Initialize` forwarders ship with ADR-0020 and ADR-0022. Provider overrides wait for a second dialect; `jsonb` paths for `jsonb` mapping; projections, joins and aggregates in `[Query]` for the same features in criteria.

## Amendment 1 (2026-12-08, implementation): what slice 1 shipped and what it settled

- **The pickup of a repository part in another file holds as designed.** `ContextIncrementalTests` runs the generator twice over one driver: a partial method added to a repository part, in another file than the one that carries `[Aggregate]`, makes the attribute's transform run again (its step is `Modified`) and the context is emitted again with the method. The pipeline is `ForAttributeWithMetadataName`, combined with the collected mapped entities, with no second syntax provider. The same tests pin the rest of the design: an unrelated file leaves every step after the transform `Cached`; an edit of an entity the context does not list leaves its selection `Unchanged` and its emission `Cached`; an edit of a listed entity's column emits that context only; declaring a repository part for the first time emits it again.
- **A diagnostic is located through its syntax tree, still without the compilation.** A location made of a path and a span is one a `#pragma warning disable` cannot reach (**observed**: the pragma test of TORP0075 failed with such a location), and Decision 2 has that warning suppressed on its attribute. The context's models therefore name the syntax tree a span belongs to, and two of them are equal only for the same tree instance. A tree is replaced whenever its file is edited, so a model the pipeline kept is always a span of a tree the compilation still holds. The price: an edit anywhere in a file that holds a part of a context gives another declaration, which is read and bound again; its file is added again only when its text changes. This departs from the mapping pipeline's models, which hold no Roslyn object and are located through the compilation when they have a diagnostic.
- **Shipped.** Runtime: `Torpor.Contexts.SessionContext` and `AggregateAttribute`, nothing under `Torpor.Sessions`. Generator: `Torpor.Generators.MappingGenerator`, now the composition root of two pipelines, `Mapping.MappingPipeline` and `Contexts.ContextPipeline` (reading, the selection of the listed entities, binding, emission); TORP0072 to TORP0082 and TORP0096 to TORP0098 with the messages of Decision 13. Sample: `OrderingSession` in `Ordering.Persistence`, whose `OrderRepository` implements the domain's `IDraftOrders` explicitly; `DraftOrders` is gone.
- **The numeric conversions by type name** (Decision 4) are the compiler's own: a test compares the table with `Compilation.ClassifyConversion` over every pair of the numeric types, `nint` and `nuint` included.
- **Decided in the first review round** (the text above is amended to match):
  1. **Which partial methods are queries** (Decision 4): an instance method that states its accessibility, binds, and carries no attribute but an inert one. A static method or a method with any other attribute is another generator's: no diagnostic, no body. The reason "it is static" left TORP0077.
  2. **The generator never throws on source that is half typed.** A throw is CS8785 and removes every generated file, the mappings' included. An `[Aggregate]` whose argument is not a type that binds lists nothing, and the compiler reports it; an unbound generic (`typeof(List<>)`) is TORP0073. A partial method whose return type or a parameter's type does not bind, or with a parameter that has no name yet, is not read: it gets no Torpor diagnostic and no body, and the compiler's errors stand (the type's own, and CS8795). A nested class is a repository part only if it is not generic and, when no aggregate names it, has a stem before `Repository`.
  3. **Names** (Decision 3): `Property` and `Repository` are validated (TORP0096, added after the ids of the later slices were given out). TORP0074 also covers a property named as another aggregate's repository class, two properties that differ only in the case of their first letter (one field would keep both repositories), and an entity listed twice under other names, for which its message says "are the same entity".
  4. **TORP0072** gained two reasons: a file-local type and a primary constructor. **TORP0077** gained three: a return by reference, a query that has the name and the parameter types of a generated member, and a query named `Session`.
  5. **A context's file name** is its namespace, then the CLR names of its containing types and its own joined by `+`, then a hash of all that, always: `Outer.Ledger` and `Outer<T>.Ledger` are two files, and so are `Ledger` and `ledger` (a generator's file names are compared ignoring case) and two names that differ by a character a file name cannot hold. The hash is unconditional because adding it only when needed would take knowing the other contexts, and each context is read on its own.
  6. **The pragma on TORP0075, as the generator driver sees it** (**observed**): the driver does not drop a generator diagnostic that a `#pragma warning disable` covers. It keeps it, in its run result and in the diagnostics it hands to the build, marked as suppressed in source, which is what the compiler then leaves out. With a location made of a path and a span the mark is absent.
  7. **Decided in the second review round.** TORP0072's constructor rule compares the CLR type, so `ISession?` counts. The name rules of TORP0096 apply to default names too (Decision 3). A parameter must name exactly one member, and one no other parameter names (Decision 5, TORP0080). The copy the generator keeps of the members of `SessionContext` and of `object` is held against the runtime by a test, as its copy of the provider types is.
  8. **ADR-0019 shipped under this slice** (the branch was rebased on it), so Decision 2's rule for a key-owning collection is built: a listed child of one is still TORP0075, and its repository has no `Add`. The mapping model marks such a collection by its key column; a key-owning collection must cascade `All | DeleteOrphans` (TORP0062), so it is always one that owns its children as TORP0075 means it. When an entity is the child of several owning collections, the one that owns its key is the one named. What a collection owns of its children is one value of three (nothing, the rows, the rows and the key), so a collection that owns the key without the rows cannot be written; the mapping model says whether a cascade owns its children, and the cascade that does has one name in the generator.
  9. **Decided in the third review round.** A generated body qualifies every member of its class it calls, so a parameter named as one cannot hide it (written `this.Query()` and `this.Session` in that round; item 10 replaced both with the generator's own session field and `base.Session`); types are already written from `global::`. A class nested in a file-local type cannot be a context (TORP0072). TORP0076 names the repository when the entity the class is named after is listed under another repository name. The inert attributes grew (Decision 4), because any other attribute silently leaves a valid query to CS8795. In slice 1, TORP0077 and TORP0080 point to a method written by hand over `Query()` and not to `[Query]` or `[Sql]`, which nobody can write yet; each attribute's name comes back with its slice, `[Sql]` in slice 2 and `[Query]` in slice 3 (Decision 13).
  10. **Decided in the fourth review round.** A refused query must not break the rest of the generated file, so a repository keeps its session in a private field and every generated body goes through it; the field's name is the first of `_session`, `_session2`, … that no member of the user's part has. The `Session` property is not emitted when a query took its name. In the context, the generated bodies read `base.Session`, which a member of the context named `Session` cannot hide. A partial method left aside for an attribute is told so as information (TORP0097). `[Aggregate]` on a record is refused (TORP0072). A repository part more visible than its entity or its identifier is refused (TORP0098), and a part with no modifier is private with its property (Decision 3). The ids TORP0097 and TORP0098 follow TORP0096, after those of the later slices.
- **Smallest readings, where the text above is silent.** Each is what slice 1 does today and a point for the owner, not a decision of this ADR:
  1. TORP0072 and TORP0077 report the first rule broken, in the order their messages list the rules, not one diagnostic per rule.
  2. A class refused by TORP0072, an aggregate refused by TORP0073, TORP0074, TORP0096 or TORP0098, and a `<X>Repository` refused by TORP0076 get no generated code, so the partial methods declared for them are also CS8795. Only a method in error of an accepted repository gets the throwing body of Decision 4.
  3. TORP0097 is reported for the first attribute that is not inert, and not for an attribute the compiler could not find (the compiler reports that one). It is reported only in a nested class the context takes for a repository part: the repository of an aggregate, or a class named as one that declares queries.
  4. No method can carry `[Sql]` or `[Query]` before slices 2 and 3 add them, so the reason "it has both [Query] and [Sql]" of TORP0077 is not reported yet. Until then a method written with one of them carries an attribute the compiler cannot find, and is left to the compiler as any method with another attribute is.
  5. `ValueTask<IList<T?>>` and `ValueTask<IList<T>?>` are TORP0078. A list declared where nullable reference types are disabled is accepted: only `T` against `T?` needs the annotation.
  6. A return type whose rows are another mapped entity of the assembly, listed or not, is TORP0079; any other type is TORP0078.
  7. TORP0075 is reported once per attribute, and only for a collection whose cascade holds both `Cascade.All` and `Cascade.DeleteOrphans`. When several such collections have the entity as their child, it names the one that owns the child's key, if there is one, and otherwise the first by owner and then by collection name.
  8. A listed entity whose mapping was rejected for a diagnostic of its own gets no TORP0073 and no repository.
  9. Messages name an entity by its simple name; TORP0081 names types with their namespace, and TORP0078 names the return type without namespaces.
  10. A member the user writes by hand that clashes with a generated one is left to the compiler, which reports it in the generated file: a field or a property of the context named as a generated one, a constructor of the context that is not the primary one and does not take the session (CS7036), and, in a repository part, a constructor taking the session, a member named `Session` or a method with the name and the parameter types of a forwarder.
  11. A query that returns exactly one row or tells whether a row exists is an `async` method, so an exception of its own call (a null argument refused by a column, a cancelled token) arrives through the task it returns; a query that lists, finds zero or one, or counts returns the session's task directly, and the same exception is thrown at the call.
- **Known follow-ups, left for slice 2:**
  1. One diagnostic carrier for the three pipelines: the contexts' (`ContextDiagnostic` with a `SourceAnchor`) and the mappings' and projections' (`PipelineDiagnostic` with a `SourceSpan`, located through the compilation). Slice 2 reports TORP0048 to TORP0055 from the context pipeline and will meet both.
  2. One strategy per query kind, covering eligibility, binding and emission. Today the kind is decided early, in the reader (which partial methods are queries, which attributes are inert), and consumed late, in the query emitter, which is tied to the signature query's plan; in between, a bound query's plan is typed as the signature query's and the repository binder creates the signature-query binder itself. `[Sql]` is the second kind and needs all three places to ask the kind. The lists of inert attributes in `ContextNames` are eligibility policy and move into that strategy.
  3. The messages of TORP0077 and TORP0080 get back the tails Decision 13 writes as the attributes come to exist: `[Sql]` with slice 2, `[Query]` with slice 3.
  4. `ClrIdentity` and `TypeDisplay` are neutral symbol utilities that live in `Mapping.Reading` and have two consumers outside it (the contexts and the projections): a neutral namespace.
  5. The generator class composes two pipelines under the name of one (`MappingGenerator`), and `ProjectionGenerator` keeps the other naming. Its full name is the directory of the generated files, so the name is decided once.
  6. A value type for a type reference (how code names it, its CLR identity, how messages name it) instead of the parallel strings of `QueryParameter`, `ForwarderParameter` and `ContextEntity`, and of the CLR identity `RepositoryForwarders` builds by concatenation.
  7. The mapping pipeline has the exposure slice 1 closed for contexts: its files are named after the mapping's metadata name (`<MappingMetadataName>.g.cs` and the like), and a generator's file names are compared ignoring case. Two mappings in one namespace whose names differ only by case (`OrderMapping`, `orderMapping`) make `AddSource` throw, which is CS8785 and no generated file at all. It predates this slice and is not changed here.
  8. **Done (ADR-0023 follow-up 8).** One list, `Mapping.EntityMap.CriteriaColumns`, holds every query-nameable physical column in ordinal order with a nullable `CriteriaDescriptor`: null means the column exists but is not comparable (today only the generated version). The columns emitter, `ContextEntity.Of` and the criteria-name conflict check all read it. **For ADR-0021 and `jsonb`:** `CriteriaColumn.Descriptor` is the one place that decides a member's descriptor, and today it looks only at whether the provider type is text, so an enum stored as text or a `jsonb` member with a string provider would get `TextColumn` (with `Like`): each must decide its descriptor there from the member's kind; and a second kind of non-comparable column must carry its refusal reason in the model, because the TORP0082 reason in `SignatureQueryBinder` names the generated version.
  9. `NameCheck` has nine positional parameters: a type for "one of the aggregate's two names" would carry five of them.
  10. The chain of containing types is walked two ways in `Contexts.Reading` (`ContextClassRules.ContainersOf`, `ContextHintName`).
  11. `DisplayFormats.Short` moves with `ClrIdentity` and `TypeDisplay` (follow-up 4).
  12. The runtime writes the owning cascade out by itself (`src/Torpor/Sessions/Associations/CollectionEdges.cs`) and does not read `CascadeFlags.Owning`: the generator has one name for it, the runtime a copy. The session code is not touched by this slice.
  13. `CascadeFlags` sits in the namespace `Torpor.Layout`, named for `LazyRef`'s layout: shared source wants a neutral namespace.
- **Reservations of the last review round (round 5: the three reviewers approved with reservations), carried to the start of slice 2.** Each leaves a C# error or warning in the generated file with no Torpor diagnostic, or duplicates a rule; none was found in valid use and none makes the generator throw:
  14. **The user's repository part has no shape rule**, as the context class has (TORP0072): a part that is a record, static or abstract, or that has a primary constructor, is accepted, and the generated `sealed partial class` with its own constructor does not compile beside it (CS8862, CS0261). The primary constructor is the likely one (an attempt to inject a dependency). Smallest reading 10 covers only "a constructor taking the session".
  15. **TORP0096 does not refuse a name the generator itself writes:** `Repository = "Query"`, `"Get"`, `"Add"` or `"_session"` (CS0542); `Repository = "_orders"` beside the default property `Orders`, the field of the same aggregate (CS0102); `Property = "_arglist"`, whose field `__arglist` is a keyword. The rule needs the forwarders' names, the session field and the aggregate's own field, and the field name needs the escape.
  16. **The session field's free name and the forwarder checks read only the part's own member names:** a nested type named `_session`, or a base class of the part with `_session`, `Session` or `Get(Guid)`, is not seen (CS0102, or CS0108 warnings inside the generated file, which a build with warnings as errors cannot fix).
  17. **A hand-written `Session`, `Query()` or `Get(Guid)` in the part** is still left to the compiler (smallest reading 10), while the comment in `Emission/QueryEmitter.cs` reads as if the case were closed: either omit the generated member when the part's member names hold it, or correct the comment.
  18. **`[Aggregate(typeof(List<Missing>))]`** gets TORP0073 on top of the compiler's own error: the "does it bind" check looks only at the top level of the type.
  19. **Rules decided in two places:** which partial methods are queries and which are set aside (two filters in the reader; it moves with follow-up 2, TORP0097 included); "a query took the name `Session`" (the refusal and the omission of the property); "visible outside its assembly" (the reader for the context, the rule for the part, from the emitter's accessibility string); the repository part of an aggregate found by name in three places; the session field's naming policy in the orchestrator; `BoundRepository`'s nine positional parameters.
  20. **Done: follow-up 8 before ADR-0021 merges.** The single ordered list lives in `Mapping.EntityMap.CriteriaColumns` and its shape is derived from the value-equal mapping model, not stored as value-equal descriptors. Both consumers and criteria-name conflict validation share it rather than relying only on `ColumnsShapeTests`; model tests cover components, reference keys, descriptor kinds and an `xmin` generated version present at its physical ordinal with a null descriptor and omitted from emission. Equality and incremental tests verify the mapping model that the pipeline actually compares.

## Alternatives considered

- **HQL** (the owner's first idea, built in commit `7df68b0` and replaced): a lexer and a parser to own (about 355 lines for a small subset) and a third dialect to learn, for the same queries.
- **ArangoDB's AQL and EdgeQL** (owner decision 8). AQL lines up with what `[Query]` covers clause for clause (`FOR o IN orders FILTER o.status == @status SORT o.placed_at DESC RETURN o`), and even its `==`, `&&` and `||` are C#'s: it would buy nothing in meaning and cost a grammar and a parser. EdgeQL's value is its shapes and path navigation (`select Order { number, customer: { name } }`), which need nested projections and joins by association path, the features criteria lack today whatever the syntax. Either language means owning a parser again. If EdgeQL's shapes are wanted later, they can be borrowed as a projection notation once the runtime can run them.
- **A query written as real C#** (a lambda or a query expression in the method body): ADR-0014's problem, unchanged.
- **Typed holes only, with no placeholder syntax** (specification §8 item 8's first input alone): safe, but the SQL stops reading as SQL. Decision 7 keeps the holes for hand-written queries and puts the syntax on top of them.

## Deviations from NHibernate

| # | NHibernate (documented) | Torpor | Why |
|---|---|---|---|
| D1 | No generated repositories; `ISession` is the API | A generated context and repositories over `ISession`, which stays the core | The owner's direction; the names come from DDD and Spring Data |
| D2 | `ISession.Get<T>(object id)` | `repository.Get(TId id)`, typed by the mapping | A wrong identifier type is a compile error |
| D3 | Named queries (`<query>`, `<sql-query>`) fetched by a string name and resolved at start-up or first use | `[Query]` and `[Sql]` on a partial method, resolved at build time | No name to mistype, and the errors are build errors |
| D4 | Native SQL placeholders `{o.*}` and `{o.Property}`, resolved by parsing the string at run time, with the alias registered by `AddEntity("o", …)` | The same two placeholders, resolved at build time, plus `{Entity}` for the table, `{Entity alias}` to register an alias in the text, and `{Entity.Member}` for a bare column | Torpor does not parse native SQL at run time (ADR-0006, Decision 2); the table and bare-column forms are the owner's |
| D5 | `:name` parameters set with `SetParameter("name", value)` | `:name` bound to the method's parameter of that name | Checked at build time, both ways |
| D6 | HQL | Not offered; C#'s query-expression grammar in `[Query]` | Owner decision 3 |
| D7 | The LINQ provider accepts an expression and fails at execution for what it cannot translate | A closed list, a build error for the rest, never client evaluation | Native AOT and early errors (ADR-0014's rule) |
| D8 | SQL functions registered on the dialect or the LINQ registry at configuration | `[SqlFunction]` on the context, checked at build time | No run-time registry |
| D9 | `Flush` | `Flush`, forwarded | None; listed because EF Core's `SaveChanges` was considered and refused |

## Consequences

- Typed access per entity is the main path, and a query's mistakes (a wrong member, a wrong type, an unused parameter, an unknown placeholder) are build errors located inside the string.
- Native SQL follows the mapping: renaming a column or moving a table to another schema changes the mapping only.
- The repository and property names, and the member names inside query strings, become a source contract, as `<Stem>Columns` already is.
- A query in a string has no completion and no colouring, and its text is bound by Torpor's own rules, a subset of C#'s. Users who know LINQ will meet refusals; each one must stay good enough to act on.
- **Breaking (slice 4):** `ISqlDialect` gains a required overload, and a new built-in function is from then on a change every third-party dialect must follow. Slices 1 to 3 add public surface and break nothing.
- The generator grows by roughly 2,000 lines and the runtime by 500 (estimates), in a part of the generator that depends on the mapping model but not the reverse. Slice 1 alone measured 2,089 generator lines of code against the 900 estimated, so the total is more likely near 4,000.
- `[Query]` can never do more than criteria: its roadmap is criteria's roadmap.

## Not verified

- **Performance** of generated queries, and of the mapped-name hole against literal names (slice 2 measures the second).
- **Incremental behaviour** of the context pipeline on a large model and in an IDE. Its design (per-context entity selection, no compilation in the outputs, a repository part in another file picked up through the attribute's transform) is built and pinned by the tests of slice 1 (Amendment 1); what it costs per keystroke on a large model is not measured.
- **The mapped-name hole** (Decision 7), the **projection emitted by the context generator** (Decision 6) and the **generic attributes** next to the non-generic ones (Decision 10) are designed from reading the code and the language rules; none was compiled.
- **The position map for multi-line raw literals** (Decision 8) is designed, not prototyped.
- **A collection as a `[Sql]` parameter** (`= ANY(:ids)`): whether a `CreateSQLQuery` hole binds an array today was not checked; slice 2 checks it and documents the answer.
- **The IDE experience** in Rider and Visual Studio: navigation to a partial method's implementation, diagnostics while typing, and how fast they appear.
- **NHibernate's behaviour** in the deviations table is from its documentation, not from a probe.

## Open questions (for the owner)

The default is what the slices build if the question is not answered. Where a choice can be widened later without breaking anything, the default is the narrower one.

1. **The attribute's name and shape.** `[Aggregate(typeof(T))]` repeated; a single `[SessionContext(typeof(A), typeof(B))]`; or a generic `[Aggregate<T>]`. **Recommendation:** the repeated `typeof` form, the `JsonSerializable` analogy he named, with `Property` and `Repository` as its named arguments. **Default:** that.
2. **Repository and property names.** Nested `Context.OrderRepository` and a property made of the entity's name and `s`, with `Property = "People"` and `Repository = "…"` to override; or top-level repository names; or an inflector. **Recommendation:** nested, one suffix rule, the overrides, no inflector. **Default:** that.
3. **Paging.** A small `Page` value object (`Page.Of(skip, take)`) recognized by type as a control parameter, in signature and `[Query]` queries; `[Sql]` writes its own `LIMIT :take OFFSET :skip`. **Recommendation:** yes, by type and never by parameter name. **Default:** not built until answered: a generated query has no paging, and a hand-written `Query().Skip(…).Take(…)` covers it.
4. **DI registration.** Generate `services.AddOrderingSession()` (the context and each of its repositories, scoped, over the scope's `ISession`) when the compilation can see `IServiceCollection`. **Recommendation:** yes; about ten generated lines. **Default:** not generated; the documentation shows `services.AddScoped(sp => new OrderingSession(sp.GetRequiredService<ISession>()))`.
5. **Synchronous twins of generated queries.** **Recommendation:** asynchronous only, with `Get` in both forms as the session has it; a return type without `ValueTask` stays TORP0078 and is free to mean "synchronous" later. **Default:** asynchronous only.
6. **Literals in `[Query]` comparisons** (`o.Total.Amount > 100m`, `o.IsActive == true`, `o.Status == OrderStatus.Placed`). **Recommendation:** accept `null`, a constant of the compared column's own enum type, and a `bool`, numeric or string literal against a column of exactly that primitive type; refuse a literal against a value object. **Default:** `null` only, as the approved spike; literals as function arguments (Decision 9) are not affected.
7. **Parameter types.** Exactly the column's type, or also C#'s built-in implicit numeric conversions (Decision 4). **Recommendation and default:** with the numeric conversions; user-defined and nullable conversions stay refused.
8. **`[Sql]` statements without a result.** `ValueTask` runs `ExecuteUpdateAsync` and discards the count. Returning the affected rows needs a way to tell it from a scalar `SELECT`, for example `[Sql("…", Returns = SqlResult.AffectedRows)]`. **Recommendation:** ship `ValueTask` now and decide the count when a method needs it. **Default:** `ValueTask` only; `ValueTask<int>` is a scalar read.
9. **The repository of a key-owning child without `Add`** (Decision 2), or with an `Add` that fails at flush as the session's does. **Recommendation and default:** without `Add`; it applies only once ADR-0019 has shipped.
10. **Two parameter spellings:** bare names in `[Query]`, `:name` in `[Sql]`. **Recommendation and default:** keep both; each is its language's own, and SQL cannot use bare names without a parser.
11. **The marker class** (`QueryFunctions`, Decision 9): its name, and whether it ships with slice 4 or waits for compiled LINQ. **Recommendation and default:** ship it with slice 4, since it costs one line per function and documents the signatures.
12. **The session's tenant as a reserved `[Sql]` parameter** (a `:tenant` Torpor fills from `ISession.TenantIdentifier`). **Recommendation:** no; ADR-0013 (Decision 7) keeps native SQL explicit, and a hand-written method can pass it. **Default:** not built.
