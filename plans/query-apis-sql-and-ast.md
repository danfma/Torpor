# Query APIs: native SQL and the neutral SQL AST

Make Torpor usable for reads beyond get-by-id: `session.Sql($"...")` returning tracked entities,
DTOs and scalars, plus commands, with NHibernate's `FlushMode` semantics, all rendered through a
minimal neutral SQL AST (spec §5.1) that the generated statements also adopt. PostgreSQL (Npgsql)
only; JIT and Native AOT.

Out of scope (later plans, built on this AST): intercepted `session.Query<T>()`, `Criteria<T>`,
compiled HQL, eager loading (§5.5), relationships and lazy loading, deletes and FK ordering, other
dialects, the stateless session and JSON columns (spec §8).

## Decisions (confirmed with the user on 2026-12-04)

| Topic | Decision |
|---|---|
| Next track after Phase 3 | Query APIs (over completing writes, JSON columns or the stateless session) |
| Scope of this plan | `session.Sql` complete plus the base of the neutral SQL AST |
| `session.Sql` results | Tracked entities (identity map + dirty checking), DTOs (`ProjectTo<T>()`), scalars and commands |
| Flush before queries | NHibernate parity: `FlushMode.Auto` (default), `Commit`, `Manual`; native SQL without declared tables flushes everything under `Auto` |
| Materialization | `ToList`/`ToListAsync`, `Single`/`FirstOrDefault` (and async), streaming via `IAsyncEnumerable<T>` |
| AST adoption | The existing generated statements (get by id, insert, update) move onto the AST, so it ships with real consumers |

## Conventions for every phase

Same as `plans/foundation-spikes-and-walking-skeleton.md` ("Conventions for every phase"), plus:

- Work is delegated to agents with tight briefs; the supervisor verifies, runs `backend-reviewer`
  and `architecture-reviewer` (REPROVADO blocks), and opens a PR only as the merge vehicle.
- Every public API honours nullable reference types (an oblivious type is a diagnostic, never a
  guess).
- Every phase that adds runtime behaviour adds scenarios to the shared `[InheritsTests]` suite, so
  they run under JIT (Testcontainers) and Native AOT (`scripts/test-npgsql-aot.sh`, 0 IL warnings).
- Benchmarks compare against Dapper and EF Core running the same raw SQL, same run, and published
  runs use `scripts/run-benchmarks-cloud.sh -- --filter ... --launchCount 3`.
- NHibernate is the reference for API shape and semantics; deviations are recorded in the ADR with
  the reason.

## For Future Agents
As work proceeds: mark checkboxes `- [x]` as items complete; when a phase is done,
set its status to `Complete` and write its **Phase Summary** (what was done, key
decisions, anything needed to continue with zero context); run the phase's
**Verification Plan** and record the result before moving on. When all phases are
done, fill in **Final Recap** and **Deployment Plan**.

## Phase 1: ADR-0006, query runtime contract
Status: Not started

- [ ] Write `docs/adr/0006-query-runtime-contract.md` (context, options, decision, consequences,
  evidence), deciding:
  - [ ] the minimal `SqlAst` (select list, from, where, parameters, order by, limit/offset, insert,
    update): immutable node types, where they live (`Torpor.Sql.Syntax` or similar business
    namespace), and how `ISqlDialect` renders and caches the text;
  - [ ] `TorporSqlInterpolatedHandler` (spec §5.2): generic `AppendFormatted<T>` with no boxing,
    value objects through generated binders, placeholders per dialect, what is a parameter vs a
    literal fragment, and how unsafe string concatenation is prevented;
  - [ ] the `session.Sql` API shape (NHibernate's `CreateSQLQuery`/`AddEntity`/`SetResultTransformer`
    as reference): entity results, `ProjectTo<T>()`, `Scalar<T>()`, `ExecuteNonQuery`, and the
    materializers (list, single, first-or-default, `IAsyncEnumerable<T>`);
  - [ ] how the generator discovers projection types at build time (interceptor on `ProjectTo<T>()`
    vs an attribute on the DTO), consistent with ADR-0003 (generator in every consuming project);
  - [ ] column-to-member matching for entities and DTOs (by name, by ordinal from the reader once
    per query shape), and the error for a missing or extra column;
  - [ ] `FlushMode` (`Auto`, `Commit`, `Manual`) on the session, how `Auto` decides which entity
    types a query touches (declared synchronized tables, like NHibernate's
    `AddSynchronizedQuerySpace`, else everything), and its interaction with explicit transactions;
  - [ ] streaming rules: the connection stays open during iteration, a second command on the same
    session while a reader is open is rejected (or not) with a clear error;
  - [ ] identity-map behaviour for entity results (a loaded instance is reused, its state is not
    overwritten by the query row, as in NHibernate).
- [ ] Update spec §5 to point at ADR-0006 and record deviations from §5.2/§5.3.

### Verification Plan
- ADR reviewed by `architecture-reviewer` (APROVADO or APROVADO COM RESSALVAS with ressalvas
  addressed or recorded).
- Owner approves the ADR before Phase 2 starts.

### Phase Summary
_(write when phase completes)_

## Phase 2: Neutral SQL AST under the existing statements
Status: Not started

- [ ] Implement the minimal `SqlAst` node types and `ISqlDialect` rendering for PostgreSQL.
- [ ] Move the generated get-by-id, insert and update statements onto the AST, with the rendered
  text cached as today (the 64-mask UPDATE cache keeps its behaviour).
- [ ] Unit tests: every node renders the exact PostgreSQL text; the cached text is identical to
  today's statements (no SQL change visible in `CommandLog` scenarios).

### Verification Plan
- `dotnet build -c Release --no-incremental` → 0 warnings, 0 errors.
- `dotnet test --solution Torpor.slnx -c Release` → 0 failed.
- `scripts/test-npgsql-aot.sh` → exit 0, 0 IL warnings.
- Same-run benchmark: `EndToEnd` get-by-id and load-modify-flush show no regression in time or
  allocated bytes versus `main`.

### Phase Summary
_(write when phase completes)_

## Phase 3: `session.Sql`, scalars and commands
Status: Not started

- [ ] `TorporSqlInterpolatedHandler` with generic, non-boxing parameters into `IParameterBinder`.
- [ ] `session.Sql($"...").Scalar<T>()` (sync and async) and `ExecuteNonQuery` (sync and async),
  joining the session's transaction when one is active.
- [ ] `FlushMode` on the session (`Auto` default, `Commit`, `Manual`) with `Auto` flushing before a
  native SQL statement, and synchronized-table declarations if ADR-0006 adopts them.
- [ ] Scenarios: parameter types (including value objects and nullable values), placeholders,
  transaction joining, auto-flush before the statement, `Manual` skipping it.

### Verification Plan
- Build 0/0; all tests pass; `scripts/test-npgsql-aot.sh` exit 0 with 0 IL warnings.
- A mutation that removes the auto-flush makes a scenario fail (record the result).
- Benchmark `Scalar<T>` and `ExecuteNonQuery` against Dapper and EF Core raw SQL (same run): time
  and allocated bytes recorded in a new section of the benchmark report.

### Phase Summary
_(write when phase completes)_

## Phase 4: `session.Sql`, tracked entity results
Status: Not started

- [ ] Entity results for mapped types: hydration through the generated persistence classes,
  column matching resolved once per query shape, identity-map reuse, dirty checking afterwards.
- [ ] Materializers: `ToList`/`ToListAsync`, `Single`/`SingleAsync`,
  `FirstOrDefault`/`FirstOrDefaultAsync`, `IAsyncEnumerable<T>` streaming, with nullable
  annotations matching NHibernate's semantics (`FirstOrDefault` returns `T?`).
- [ ] Clear errors: missing column, unmapped type, `Single` with 0 or 2+ rows, a second command
  while streaming (per ADR-0006).
- [ ] Scenarios under JIT and AOT, including a query that returns an already-loaded entity and a
  flush after modifying a queried entity.

### Verification Plan
- Build 0/0; all tests pass; `scripts/test-npgsql-aot.sh` exit 0 with 0 IL warnings.
- Mutation: break identity-map reuse → a scenario fails.
- Benchmark "load N orders by SQL" (N = 10, 100) against Dapper and EF Core raw SQL (same run).

### Phase Summary
_(write when phase completes)_

## Phase 5: `session.Sql`, DTO projections
Status: Not started

- [ ] Generator support for projection types discovered per ADR-0006: build-time hydration, no
  reflection, nullability-aware (a non-nullable member rejects SQL `NULL` with a clear error).
- [ ] `ProjectTo<T>()` with every materializer of Phase 4.
- [ ] Generator diagnostics (new TORP ids) for unsupported projection members, recorded in
  ADR-0006 and tested in `Torpor.Generators.Tests`.
- [ ] Scenarios under JIT and AOT.

### Verification Plan
- Build 0/0; all tests (including generator tests) pass; `scripts/test-npgsql-aot.sh` exit 0
  with 0 IL warnings.
- Benchmark DTO projection against Dapper and Dapper.AOT (same run).

### Phase Summary
_(write when phase completes)_

## Phase 6: Carried over from the foundation plan
Status: Not started

- [ ] Remove `MappingCatalog.TryGet` (lookup lives in `CompiledCatalog`).
- [ ] Detect an `UPDATE` affecting 0 rows (prerequisite of optimistic concurrency).
- [ ] Investigate the hydration gap to hand-written code (9 ns on macOS arm64, 12 ns in the cloud
  calibration) and Npgsql `GetFieldValue<T>` allocations.
- [ ] ADR-0005 (`[MappingSet]` groups, compiled model separate from the provider): owner reviewing;
  do not start before the owner's answer. Not a blocker for Phases 1–5.

### Verification Plan
- Build 0/0; all tests pass; `scripts/test-npgsql-aot.sh` exit 0 with 0 IL warnings.
- Findings of the investigation recorded in the benchmark report, with same-run numbers.

### Phase Summary
_(write when phase completes)_

## Final Recap
_(write when all phases complete)_

## Deployment Plan
_(write when all phases complete)_
