# Foundation: risk spikes and PostgreSQL walking skeleton

De-risk the architecture before building features: prove the Native AOT access model across
assemblies (Spike A), prove a statically extractable mapping DSL with an incremental generator
(Spike B), then deliver a production-grade walking skeleton — `Get` / `Add` / `Flush` with generated
snapshots and dirty checking on PostgreSQL — validated under JIT and Native AOT, with an allocation
baseline against Dapper and EF Core.

Out of scope (next plans): query APIs (`Sql`, `Criteria`, `Query`, HQL), lazy-loading semantics,
collection persistence, L2 cache, `LazyValue<T>`, composite mode, SQL Server/SQLite, ID generators
other than client-assigned.

Pending decision carried by this plan (2026-12-03, owner): synchronous vs explicit asynchronous lazy
loading (spec §7 risk 13). The work here stays synchronous. Lazy-loading semantics are out of
scope, but nothing in the mapping DSL or the generator may assume that loading is synchronous. An
ADR is required before lazy loading is implemented.

## Decisions (confirmed with the user on 2026-12-03)

| Topic | Decision |
|---|---|
| Goal | Production use if possible, no deadline pressure → each phase must be releasable quality, not throw-away |
| First database | PostgreSQL (Npgsql) |
| Converter rename | `IAotValueConverter` → `Torpor.Mapping.Conversion.IValueConverter<TDomain, TProvider>` (breaking change on a pre-release: `refactor!:`) |
| Test framework | TUnit (source-generated; the AOT suite is published with `PublishAot=true` and run natively) |
| Local containers | Docker Desktop (start it before integration tests) |
| Spike code | Kept as `samples/` and test fixtures: executable proof that each ADR still holds |
| Integration DB in AOT suite | GitHub Actions `services: postgres` + connection string env var (Testcontainers is likely not AOT-safe; JIT suite uses Testcontainers) |

## Conventions for every phase

- `main` is protected: each phase is one or more PRs, squash-merged with a Conventional Commits PR
  title (it drives the version — see `docs/releasing.md`).
- Coding rules: `~/.claude/rules/backend.md`. Mandatory reviewers before closing a phase:
  `backend-reviewer` + `architecture-reviewer` (REPROVADO blocks).
- New package versions go in `Directory.Packages.props` (central package management).
- Namespaces (business-meaningful, never `Services`/`Models`): `Torpor.Mapping` (+ `.Conversion`),
  `Torpor.Sessions` (+ `.Tracking` for identity map / entry table), `Torpor.Sql.Dialects`,
  `Torpor.Sql.Binding`; adapters `Torpor.Npgsql.*`. Nothing new goes in the root `Torpor` namespace.
- Projects under `src/` are packages and generate XML docs by folder convention
  (`Directory.Build.props`); tests/samples/benchmarks do not.
- AOT suites target a **single TFM** (`net10.0`) so `dotnet publish -f net10.0 -p:PublishAot=true`
  works (multi-TFM publish without `-f` fails with NETSDK1129); restore with `PublishAot` too.
- Every ADR lives in `docs/adr/NNNN-title.md` (context, options, decision, consequences, evidence =
  test names) and the spec (`docs/specification.md`) is updated to match.

## For Future Agents
As work proceeds: mark checkboxes `- [x]` as items complete; when a phase is done,
set its status to `Complete` and write its **Phase Summary** (what was done, key
decisions, anything needed to continue with zero context); run the phase's
**Verification Plan** and record the result before moving on. When all phases are
done, fill in **Final Recap** and **Deployment Plan**.

## Phase 0: Rename and test infrastructure
Status: Complete

- [x] Rename `src/Torpor/Conversion/IAotValueConverter.cs` → `src/Torpor/Mapping/Conversion/IValueConverter.cs` (namespace `Torpor.Mapping.Conversion`); update spec §3 and risk 12 (§6 needed no change)
- [x] Add `Directory.Packages.props` (central package management) with TUnit pinned (1.90.3)
- [x] Create `tests/Torpor.Tests` (TUnit, `net10.0;net11.0`, MTP runner via `global.json` `test.runner`) with converter tests using a non-trivial conversion through a static-abstract generic call
- [x] Add `tests/` to `Torpor.slnx` (`samples/` moved to Phase 1, when the first sample exists); test projects non-packable by default
- [x] CI: `dotnet test --solution Torpor.slnx` in `ci.yml` and in the `pack` job of `release.yml`; `setup-dotnet` also installs the .NET 10 runtime for the `net10.0` test target
- [x] XML docs: folder convention in `Directory.Build.props` (projects under `src/`)
- [x] PR #3 `refactor(mapping)!: rename IAotValueConverter to IValueConverter` — merged (`d1b391d`)

### Verification Plan
- `dotnet build Torpor.slnx -c Release` → 0 warnings, 0 errors
- `dotnet test --solution Torpor.slnx -c Release` → all tests pass (≥1)
- `grep -rn "IAotValueConverter" src docs` → no matches
- `scripts/release-version.sh alpha` after merge → `0.1.0-alpha.2` (0.1.0 is still unreleased, so a breaking change stays in 0.1.0 and only the pre-release counter advances; the original expectation `0.2.0-alpha.1` was wrong)

### Phase Summary
Done locally (2026-12-03): build 0/0; 4 tests pass (2 per TFM); nupkg contains only `Torpor` with
`lib/*/Torpor.xml`; csharpier, actionlint, test-versioning green. Reviews: backend + architecture
APROVADO COM RESSALVAS; applied: test helper rename (`ConverterInvocation`, avoids `System.Convert`),
non-trivial conversion with a `From`-factory value object, docs convention, plan updates (suite
separation, `-f net10.0` for AOT, ADR-0004 read path, namespace map). Rejected after testing: the
reviewer's `Directory.Build.targets` idea for docs — it is imported after the SDK computes
`DocumentationFile`, so the XML vanished from the nupkg. Open for ADR-0002: justify `IValueConverter`
under `Torpor.Mapping` although queries (§5.2/§5.4) will also use it.
Merged as PR #3; CI green on the runner (4 tests, both TFMs). Next version: `0.1.0-alpha.2`.

## Phase 1: Spike A — Native AOT access across assemblies (risks 1, 8)
Status: Complete

- [x] ~~Add `samples/` folder to `Torpor.slnx`~~ Deviation: the fixtures live in `tests/Torpor.Spikes.AotAccess.Fixtures` because they hold deliberately broken shapes; `samples/Ordering` becomes a clean domain in Phase 2, built with the option chosen in ADR-0001
- [x] Fixture domains: `Ordering` (sealed `Order`, `OrderId`/`CustomerId`/`Money` value objects, readonly/init/collection fields, internal struct and internal class probes, option B generated types), `Invoicing` (option A), `LazyRuntime` (option C), `SharedKernel` (generic base `AggregateRoot<TId>`), `Shipping` (second option B assembly, derived entity)
- [x] `tests/Torpor.Spikes.AotAccess` (single TFM `net10.0`) with **hand-written** accessors covering the private constructor, readonly and init fields, value objects, collections, generic entities over reference and value types, base-class fields, `UnsafeAccessorType` limits with a positive control, and lazy references with a loader (B and C, zero allocation)
- [x] Same test project published as Native AOT (`PublishAot` in the project) and executed natively; CI job `aot-spikes` (bash with pipefail, grep for `(warning|error) IL`)
- [x] Unsupported shapes recorded with the JIT and AOT messages (internal struct and internal class fields via `UnsafeAccessorType`; base-class field through the derived type)
- [x] `docs/adr/0001-aot-member-access.md` (B vs C compared with a `Func<TId, T>` loader in both); spec risks 1 and 8 marked resolved
- [x] Owner chose **B** (2026-12-03) → ADR-0001 Accepted; spec §2, §2.3, §6 and risks 1/8 updated
- [x] PR #5 `test(spike): prove Native AOT member access and accept ADR-0001` — CI green (`build`, `aot-spikes` 21/21 native on linux-x64), merged (`58c13c1`)

### Verification Plan
- `dotnet test --project tests/Torpor.Spikes.AotAccess -c Release` → all pass (JIT)
- `dotnet publish tests/Torpor.Spikes.AotAccess -c Release -f net10.0 --use-current-runtime -o aot/member-access` → 0 IL diagnostics (`grep -E "(warning|error) IL[0-9]{4}"` on the log → empty) and a native executable exists
- Running the native executable → exit code 0, all tests passed

### Phase Summary
ADR-0001 **Accepted, option B** (the owner chose it on 2026-12-03). The generated lazy types are
public, in each domain assembly's `<RootNamespace>.LazyLoading`, marked `[EditorBrowsable(Never)]`.
The loader is a BCL `Func<TId, T>` set by the session. The domain references no Torpor runtime DLL.

Evidence (JIT and Native AOT, 0 IL diagnostics): 25/25 JIT tests (21 spike + 4 `Torpor.Tests`),
21/21 native on osx-arm64 and linux-x64.

Facts the Phase 2 generator must respect:
- Declare each accessor on the type that **declares** the field. A base-class field reached
  through the derived type throws `MissingFieldException`.
- Every entity needs a parameterless constructor, which may be private; base classes need a
  `protected` one.
- Write every mapped field during hydration: value objects start at `default`.
- Report an error on a `readonly` lazy field. The defensive copy reloads on every access, which is
  a silent N+1, proven by a test.
- Emit lazy types into the assembly's own namespace: the same fully qualified name in two domain
  assemblies is CS0433.
- Read the lazy-type layout from metadata, so mismatches with precompiled domains are detected at
  compile time.
- Ship a `DiagnosticSuppressor` for CS0649 and IDE0044 on ORM-written fields.

`UnsafeAccessorType` cannot reach a field whose type is inaccessible, whether struct or class. AOT
reports only the generic "Specified method is not supported.", so the tests assert exception types,
with a positive control.

Open items:
- `LazyValue<T>` loader signature (ADR-0002 / Phase 2).
- Session lifetime captured by loader delegates (with `ISession`, Phase 3).
- Option E, `partial` sugar (ADR-0002).
- `aot-spikes` is not yet a required status check on `main`.

Deviation: the fixtures live in `tests/Torpor.Spikes.AotAccess.Fixtures`, and `samples/Ordering`
moves to Phase 2.

Reviews: backend REPROVADO (formatting only), then APROVADO. Architecture APROVADO COM RESSALVAS
three times; all ressalvas were applied. They flipped the recommendation from C to B and added the
`Func` loader, the `readonly` trap and the version-mismatch asymmetry.


## Phase 2: Spike B — static mapping DSL and incremental generator (risks 2, 3, 4)
Status: Not started

- [ ] `src/Torpor.Generators` (`netstandard2.0`, Roslyn incremental generator), packed into the `Torpor` nupkg under `analyzers/dotnet/cs` (not a separate package)
- [ ] Minimal mapping DSL in `Torpor.Mapping`: `ClassMapping<TEntity>` with `Table`, `Id`, `Property` (field or property, column name), `Component` (flattened value object) — constructor-body only, lambdas/`nameof` only
- [ ] Generator: extract an equatable model from the semantic model (no `ISymbol`/`SyntaxNode` in the pipeline output); diagnostics `TORP0001+` for non-extractable constructs (loops, computed names, conditionals) with locations
- [ ] Generator emits per entity: Phase 1 accessors, `<Entity>Snapshot` struct, hydrator from `DbDataReader` by ordinal, snapshot capture and field-by-field dirty comparison. The hydrator's read path is **provisional** (typed `GetFieldValue<T>` + `IValueConverter` only) until ADR-0004 fixes it
- [ ] Tests (`tests/Torpor.Generators.Tests`, TUnit + `CSharpGeneratorDriver`): generated source compiles without warnings; each diagnostic fires on its bad input; **incremental caching** — an unrelated edit leaves all tracked steps `Cached`/`Unchanged`
- [ ] `docs/adr/0002-mapping-dsl.md` (DSL shape and its static-extraction rules) and `docs/adr/0003-generator-placement.md` (which project hosts mappings, how interceptors will reach call sites in other projects; risks 3/4); update spec §8.3 and risks 2–4

### Verification Plan
- `dotnet test --project tests/Torpor.Generators.Tests -c Release` → all pass, including the incremental-caching test
- Mutation check: make the generator embed a `SyntaxNode` in the model → caching test fails
- `dotnet pack src/Torpor -c Release` → `unzip -l` shows `analyzers/dotnet/cs/Torpor.Generators.dll`
- `samples/Ordering` mapping compiles with the packed analyzer (project reference with `OutputItemType=Analyzer`) and generated files are visible under `obj/` with `EmitCompilerGeneratedFiles=true`

### Phase Summary
_(write when phase completes)_

## Phase 3: Walking skeleton on PostgreSQL
Status: Not started

- [ ] Core ports in `Torpor` (named by capability): SQL dialect (identifier quoting, parameter placeholders, `INSERT`/`UPDATE`/`SELECT by id` rendering) and typed parameter binding; decide whether they are one or two ports (risk 11) **and the read path for value objects** (`IValueConverter` vs provider-specific reads vs `ISqlParamBinder<T>`, risk 12) in `docs/adr/0004-dialect-and-binding-ports.md`; adjust the Phase 2 hydrator accordingly
- [ ] `ISessionFactory` / `ISession` minimal surface: `Get<TEntity, TId>`, `Add`, `Flush`, explicit transaction (`BeginTransaction`/`Commit`/`Rollback`), `Dispose`/`DisposeAsync`; async variants for I/O
- [ ] `IdentityMap<TEntity, TId>` and `EntityEntryTable<TEntity, TId, TSnapshot>` (contiguous snapshots), wired to the generated code from Phase 2
- [ ] `src/Torpor.Npgsql`: PostgreSQL dialect + `NpgsqlParameter<T>` binding; AOT-safe data source setup (verify `NpgsqlSlimDataSourceBuilder` or equivalent); package metadata like `Torpor`
- [ ] `tests/Torpor.Npgsql.IntegrationTests` (JIT, Testcontainers.PostgreSql): insert, get (identity map hit returns same instance), update only when dirty (no `UPDATE` when clean), value object flattening round-trip, rollback discards changes
- [ ] `tests/Torpor.Npgsql.AotTests` (single TFM `net10.0`): the same scenarios, published Native AOT, using `TORPOR_TEST_PG`; **not** in the `dotnet test --solution` run (excluded from the solution test run or skipped explicitly when the variable is missing)
- [ ] Separate CI jobs: `unit` (solution tests, no Docker — also what the release `pack` job runs), `integration` (Testcontainers), `aot` (`services: postgres`, publish + run native); the release stays independent of Docker
- [ ] `samples/Ordering/Ordering.App`: console app using the skeleton, published Native AOT in CI
- [ ] `benchmarks/Torpor.Benchmarks` (BenchmarkDotNet, `MemoryDiagnoser`): get-by-id and load-modify-flush vs Dapper and EF Core on PostgreSQL; results committed to `docs/benchmarks/0001-walking-skeleton.md` with environment details
- [ ] Update spec §4 with what is now implemented vs planned; README status section

### Verification Plan
- Docker Desktop running: `dotnet test --project tests/Torpor.Npgsql.IntegrationTests -c Release` → all pass
- `dotnet publish tests/Torpor.Npgsql.AotTests -c Release -f net10.0 -p:PublishAot=true --use-current-runtime` → 0 IL warnings; native run with `TORPOR_TEST_PG` against a local container → all pass
- `dotnet publish samples/Ordering/Ordering.App -c Release -f net10.0 -p:PublishAot=true` → 0 IL warnings; run → exit 0
- CI green on the PR, including the AOT job
- Benchmark report exists and states allocated bytes per operation for Torpor, Dapper and EF Core (no pass/fail threshold yet — the numbers feed the next plan's decision)

### Phase Summary
_(write when phase completes)_

## Phase 4: Consolidation and next plan
Status: Not started

- [ ] Spec §7: mark risks resolved/changed by ADR-0001…0004 with links
- [ ] Decide with the user whether to release `0.2.0-alpha.N` (Actions → Release, channel `alpha`)
- [ ] Draft the next plan (query APIs, starting with `session.Sql($"...")`) using the measured baseline

### Verification Plan
- Every risk in spec §7 is either marked resolved with an ADR link or still explicitly open
- `scripts/test-versioning.sh` and CI green on `main`

### Phase Summary
_(write when phase completes)_

## Final Recap
_(write when all phases complete: summary of the entire piece of work)_

## Deployment Plan
_(write when all phases complete: step-by-step deployment instructions)_
