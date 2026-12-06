# Benchmark 0003: native SQL scalars and commands

Phase 4, slice C, of `plans/query-apis-sql-and-ast.md` (ADR-0006, Decisions 3, 9 and 12):
`ISQLQuery.UniqueResult<T>` and `ExecuteUpdate` against the same raw SQL run by Dapper, Dapper.AOT,
EF Core and NHibernate, in the same run. Measured on 2026-12-05. **Development notes, not a public
claim.**

## What is measured

Two end-to-end classes in `benchmarks/Torpor.Benchmarks/EndToEnd`, each operation in a fresh
session, context or connection, as `GetByIdBenchmarks` does. The host verifies every store's result
before any benchmark process starts (`StoreVerification.VerifyNativeSqlAsync`).

| Class | Statement | Torpor | Dapper, Dapper.AOT | EF Core | NHibernate |
|---|---|---|---|---|---|
| `UniqueResultBenchmarks` | `SELECT version FROM orders WHERE id = $1` (the seeded read row) | `CreateSQLQuery($"…{id}").UniqueResultAsync<int>()` | `QuerySingleAsync<int>` | `Database.SqlQuery<int>($"… AS \"Value\" …").SingleAsync()`, which EF wraps in a `LIMIT 2` subquery | `CreateSQLQuery(…).SetGuid(…).UniqueResultAsync<int>()`, stateless session |
| `ExecuteUpdateBenchmarks` | `UPDATE orders SET notes = $1 WHERE id = $2` (the written row) | `CreateSQLQuery($"…").ExecuteUpdateAsync()` | `ExecuteAsync` | `Database.ExecuteSqlAsync($"…")` | `CreateSQLQuery(…).ExecuteUpdateAsync()`, stateless session |

- Torpor's session is clean, so under `FlushMode.Auto` the statement runs alone in autocommit: the
  flush policy scans the (empty) tracked entities and begins no transaction (ADR-0006,
  Decision 9). NHibernate runs in a stateless session, as its other read paths here do; a stateful
  one would add its own flush checks.
- Every contender binds the identifier as a `uuid` parameter. EF Core is the runtime-built model
  (raw SQL does not use the compiled model).

<!-- RESULTS -->
