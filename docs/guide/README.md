# Torpor user guide

Task-oriented pages: how to do one thing with Torpor, with code that compiles today. The
[specification](../specification.md) describes the design, and the [ADRs](../adr) record why each
decision was taken; the guide links to them instead of repeating them.

> Torpor is pre-alpha. The API changes without notice; the guide follows `main`.

1. [Getting started](getting-started.md): the projects, Native AOT, the Npgsql data source, a
   factory without a host, `AddTorpor` with the generic host.
2. [Mapping](mapping.md): columns, converters, components, enums, `jsonb` documents, many-to-one
   references, entity and element collections, composite keys.
3. [Sessions, transactions and flush](sessions.md): the identity map, what a flush writes and in
   which order, flush modes, transactions, session state, `EntityRefresh`.
4. [Queries](queries.md): criteria, repositories and signature queries, `[Query]` and `[Sql]` methods, native SQL,
   projections, fetch strategies.
5. [Concurrency](concurrency.md): version counters, `xmin`, the owner's version, `LockMode` and
   `Force`.
6. [Multi-tenancy and routing](multi-tenancy.md): a tenant column, a database or a schema per
   tenant, a session over your own connection and transaction.
7. [Diagnostics and observability](observability.md): statement logging, tracing and metrics.
8. [Migrations and the database schema](migrations.md): what a table needs, the create script and
   its test, the enum DDL, recipes for Flyway, DbUp and Atlas, schema validation.
9. [Diagnostics reference](diagnostics-reference.md): every `TORPxxxx` build diagnostic, its cause
   and its fix.

## About the snippets

Every snippet is copied from code the build compiles and the tests run, and says where it comes
from in its first line:

- `samples/Ordering/...` is the Ordering sample, a Native AOT console application that CI publishes
  and runs against PostgreSQL (`scripts/test-npgsql-aot.sh`).
- `tests/...` is a test, used where the sample shows nothing. The PostgreSQL scenarios
  (`tests/Torpor.Npgsql.Scenarios`) also run as a Native AOT binary.
- `benchmarks/...` is a benchmark program the solution builds.

The exceptions are short examples that are not part of the build: a line of your own program, SQL
you add by hand, and the commands of other tools, such as the
[migration recipes](migrations.md#using-a-migration-tool), where the page says which versions they
were run with.

Snippets are excerpts: their indentation is reduced, and a `// ...` line marks lines left out.
Nothing else is changed.

Tests run each scenario through both the synchronous and the asynchronous API. They do it with small
helpers of `tests/Torpor.Testing.Sessions` that take a `SessionApi api` argument. In your code, call
the method the helper stands for:

| Helper in a test | Call it as |
|---|---|
| `session.Get<T, TId>(api, id)`, `session.Get<T, TId>(api, id, mode)` | `session.GetAsync<T, TId>(id)`, `session.GetAsync<T, TId>(id, mode)` |
| `session.Refresh(api, entity)`, `session.Refresh(api, entity, mode)` | `session.RefreshAsync(entity)`, `session.RefreshAsync(entity, mode)` |
| `session.Lock(api, entity, mode)` | `session.LockAsync(entity, mode)` |
| `session.Initialize(api, owners, association)` | `session.InitializeAsync(owners, association)` |
| `session.Flush(api)` | `session.FlushAsync()` |
| `session.Begin(api)`, `transaction.Commit(api)` | `session.BeginTransactionAsync()`, `transaction.CommitAsync()` |
| `session.Insert(api, entity)`, `session.Update(api, entity)`, `session.Delete(api, entity)`, `session.InsertMultiple(api, entities)`, `session.UpdateMultiple(api, entities)`, `session.DeleteMultiple(api, entities)` on an `IStatelessSession` | `session.InsertAsync(entity)`, `UpdateAsync(entity)`, `DeleteAsync(entity)`, `InsertMultipleAsync(entities)`, `UpdateMultipleAsync(entities)`, `DeleteMultipleAsync(entities)` |
| `List(query, api)`, `query.UniqueResult(api)`, `query.UniqueResult<T>(api)`, `query.List(api)`, `query.ExecuteUpdate(api)` | `query.ListAsync()`, `UniqueResultAsync()`, `UniqueResultAsync<T>()`, `ListAsync()`, `ExecuteUpdateAsync()` |

Every asynchronous method takes an optional `CancellationToken` and has a synchronous twin
(`Get`, `Flush`, `List`...).
