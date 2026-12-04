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
- Ship a `DiagnosticSuppressor` for CS0649 and IDE0044 on ORM-written fields. Note after Phase 2
  (option A): the domain compilation cannot see the mappings, so the suppressor needs its own rule
  for which fields are "ORM-written" (lazy-type fields are easy; plain fields need a heuristic or
  an opt-in). Until then the sample uses `NoWarn`. Backlog, not blocking.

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
Status: Complete

Finding that reshaped this phase (verified on 2026-12-03; the owner chose option A): the
infrastructure compilation sees the domain only through its **reference assembly**
(`obj/<cfg>/<tfm>/ref/*.dll`). Private fields and private constructors of classes are stripped
there, and the Roslyn default `MetadataImportOptions.Public` hides private members even of full
assemblies. Neither lambdas nor `nameof` can reach `_status` from the infrastructure. Struct fields
survive, because they are needed for layout.

Option A, chosen by the owner:
- Public members are verified at compile time.
- Private fields are declared in the mapping by name and type, e.g. `Field<OrderStatus>("_status")`.
- Private fields are verified at startup by a generated `Verify()`. It calls every accessor with a
  null instance: a missing field or wrong type throws `MissingFieldException`, a correct field
  throws `NullReferenceException`. This holds under JIT and Native AOT.

- [x] `src/Torpor.Generators` (`netstandard2.0`, Roslyn incremental generator), packed into the `Torpor` nupkg under `analyzers/dotnet/cs` (not a separate package)
- [x] Mapping DSL in `Torpor.Mapping`. It is never executed for its effects: the generator reads it.
  - `ClassMapping<TEntity>` with `Table`, `Id<T>(field)`, `Field<T>(field)`,
    `Property(e => e.Member)` (auto-property, backing field by convention) and
    `Component<T>(field, c => ...)`. A component is a flattened value-object struct whose fields
    are visible in metadata.
  - `.Column(name)` and `.ConvertedBy<TConverter, TProvider>()`.
  - Plain `Func<,>` lambdas, no expression trees. Names must be literals or constants.
- [x] Generator: extract an equatable model from the semantic model (no `ISymbol`/`SyntaxNode`/`Location` in the pipeline output); diagnostics `TORP0001+` for non-extractable constructs (statements other than DSL calls, non-constant names, lambdas that are not a direct member access, missing `Table`/`Id`) with locations
- [x] Generator emits per entity:
  - accessors (declared on the declaring type);
  - `<Stem>Snapshot` struct (`<Stem>` = mapping name without `Mapping`, so names never collide);
  - a hydrator from `DbDataReader` by ordinal;
  - snapshot capture and field-by-field dirty comparison;
  - `Verify()`, plus one `<AssemblyName>.TorporMappings.VerifyAll()` registry per compilation.

  The hydrator's read path is **provisional** (typed `GetFieldValue<T>` + `IValueConverter` only)
  until ADR-0004 fixes it.
- [x] Tests (`tests/Torpor.Generators.Tests`, TUnit + `CSharpGeneratorDriver`, the domain referenced as a **reference assembly** like MSBuild does):
  - generated source compiles without warnings;
  - each diagnostic fires on its bad input;
  - **incremental caching**: an unrelated edit leaves all tracked steps `Cached`/`Unchanged`;
  - private members of the domain are invisible to the generator (documents the finding).
- [x] `samples/Ordering` (`Ordering.Domain` clean, `Ordering.Persistence` with the mapping and the generator as analyzer) + `tests/Torpor.Samples.Tests`: hydrate / capture / dirty / `Verify()` run against the generated code
- [x] `docs/adr/0002-mapping-dsl.md` (DSL shape, static-extraction rules, startup verification) and `docs/adr/0003-generator-placement.md` (mappings and generator in the infrastructure project, reference-assembly visibility, interceptors per compilation; risks 3/4); update spec §8.3 and risks 2–4

Blind review after merge (`agy`, 2026-12-03) found three majors the four reviewer rounds missed.
All were fixed on `fix/mapping-blind-review` with TORP0014–TORP0018:
- the backing-field workaround generated invalid identifiers;
- reference nullability was invisible to `Verify()`;
- components were not checked at build, and unmapped struct fields stayed default.

The same branch fixed the minors: token spans, no cascades, acronym column names, inaccessible
types, pipeline predicate/registry, a read-only `Columns`, arguments by parameter. It also added
the missing tests.

A second review round (backend, architecture, `agy`) added:
- component nullability checked against the real struct field;
- TORP0019 for empty names;
- case-insensitive accessor collisions;
- `GeneratedCodeNames` as the single contract for generated names;
- `BackingFields` and `GeneratedMemberNames` split out of `ColumnNaming`;
- an in-process test of the `Verify()` component probe against a recompiled domain.

Follow-ups from the Phase 2 reviews (not blocking; do them when Phase 3 grows the DSL):
- Split `MappingReader` (~900 lines; start with the four whole-mapping validators, which read no syntax): a DSL-chain reader and a whole-mapping rules validator
  (TORP0004/0006/0008/0012) working on the built `EntityMap`; dispatch DSL methods through a
  handler table instead of three `switch`es.
- Make `MemberMap` a sum type (`ScalarMember(ColumnMap)` / `ComponentMember(columns)`), removing
  the implicit "scalar has exactly one column" invariant before lazy references arrive (risk 13).
- `FieldTarget.OfField` / `OfProperty` factories (target construction is duplicated for entity and
  component).
- CI: extract the "publish AOT + fail on IL diagnostics" block to `scripts/`, and rename the
  `aot-spikes` job (it now proves product code) when the spikes are retired.
- `IValueConverter` namespace: decided with ADR-0004 (see ADR-0002).
- Extend TORP0012 (or add a rule) to the registry: a user type named `TorporMappings` in the
  assembly-derived namespace, or a type named like that namespace (assembly `Shop` with a global
  `class Shop`), today surfaces as CS0101/CS0576 inside `TorporMappings.g.cs`.

### Verification Plan
- `dotnet test --project tests/Torpor.Generators.Tests -c Release` → all pass, including both incremental-caching tests
- Mutation check: put a `SyntaxNode` in the pipeline model → `TriviaEditInMappingFileKeepsModelUnchanged` fails with `Modified`. The unrelated-file test alone does **not** catch it, because the tree instance is reused.
- `dotnet test --project tests/Torpor.Samples.Tests -c Release` → hydrate / dirty / `Verify()` pass, and the mismatched mapping reports every wrong field
- `dotnet publish tests/Torpor.Samples.Tests -c Release --use-current-runtime` → no `IL` diagnostics; the native binary passes all tests (CI job `aot-spikes`)
- `dotnet pack src/Torpor -c Release` → `unzip -l` shows `analyzers/dotnet/cs/Torpor.Generators.dll` and the nuspec has no dependencies; a scratch app consuming the local nupkg generates and runs `Verify()`
- `samples/Ordering/Ordering.Persistence` builds with `EmitCompilerGeneratedFiles=true` → `obj/**/Ordering.Persistence.Orders.OrderMapping.g.cs` exists

### Phase Summary
Done on 2026-12-03, merged as PR #8 (`71ef460`). CI is green on the runner: `build`, plus
`aot-spikes` with the samples tests as Native AOT (14/14 on linux-x64).

What was built:
- The `Torpor.Mapping` DSL.
- `src/Torpor.Generators`, packed into the `Torpor` nupkg with no package dependencies. It is
  organised as:
  - `Mapping.Reading`: reader, diagnostics, names;
  - `Mapping.Emission`: writers per member shape, the persistence and registry emitters, the
    provisional `ColumnReadExpression`;
  - `Emission`: `CodeWriter`, `GeneratedSyntax`;
  - `Pipeline`: equatable model types.
- Diagnostics TORP0001–TORP0013.
- The sample `samples/Ordering` and the `Torpor.Samples.Tests` suite, which also runs as
  Native AOT.

Key decisions:
- Option A: private fields are named in the mapping and checked by `Verify()` at startup
  (ADR-0002).
- The generator lives in the infrastructure project and in the `Torpor` package (ADR-0003).
- Generated type names come from the mapping name, so the name must end in `Mapping` (TORP0011).
- One registry per assembly: `<Assembly>.TorporMappings.VerifyAll()`.

Verification:
- build 0 warnings, 0 errors;
- 73 tests passing;
- AOT samples 14/14, with no IL warnings;
- the pack has the analyzer and no dependencies;
- the caching mutation is killed.

Reviews (4 rounds):
- backend-reviewer: REPROVADO in rounds 1–3 (layout, `ordinal++` side effect, correctness gaps),
  then APROVADO COM RESSALVAS;
- architecture-reviewer: APROVADO COM RESSALVAS in every round.

The remaining ressalvas are the follow-up list above.

To continue: Phase 3 starts with ADR-0004 (dialect/binding ports, read path, runtime contract of
generated code, `IValueConverter` namespace). Today tests call `OrderPersistence.*` directly.

## Phase 3: Walking skeleton on PostgreSQL
Status: Complete

Design: [ADR-0004](../docs/adr/0004-dialect-binding-and-runtime-contract.md), accepted for prototyping on
2026-12-03. The owner decided: adapters are named by driver; `IValueConverter` moves to
`Torpor.Conversion` with `notnull`; `TorporMappings` stays internal behind a public one-line wrapper.
Nullable reference types are a hard requirement in every API (`Get` returns `TEntity?`).
Work goes in slices; each slice lands on `main` on its own, after the review agents pass.

- [x] ADR-0004: two ports (dialect in core, binder per adapter), typed-getter read path, converters
  never see NULL, generic zero-boxing writes, `ColumnSet` mask, static-abstract contract plus a
  generated registry, NRT, sync and async over an I/O-free core
- [x] Slice 1: `refactor!:` move `IValueConverter` to `Torpor.Conversion` with `notnull`
  constraints; update the generator names, samples, tests and spec §3
- [x] Slice 2, generated contract (merged as #13) (ADR-0004 prototypes 1, 2, 4, 5 and 7):
  - `IEntityPersistence<TEntity, TId, TSnapshot>`, `EntityShape`, `ColumnSet`, `ParameterSink`,
    `IParameterBinder` and `ISqlDialect` in the core;
  - the generator emits a `sealed class` with typed getters, `Changes` and `Bind*`, plus
    `TorporMappings.AddTo(MappingCatalog)`;
  - lifted `ConvertedBy` for `T?`;
  - `PostgreSqlDialect` with golden SQL tests;
  - a counting reader and counting converter tests.
- [x] Slice 3, sessions:
  - [x] `SessionFactory`, `ISession` (`Get`/`GetAsync`, `Add`, `Flush`/`FlushAsync`, transactions,
    `Dispose`/`DisposeAsync`);
  - [x] `MappingCatalog`, `EntityModel` and `EntityEntryTable` (identity map plus contiguous
    snapshots);
  - [x] tested against in-memory fake ADO.NET classes and binder, with no database, also under
    Native AOT (`tests/Torpor.Samples.Tests/Sessions`);
  - [x] prototype 8 measured under Native AOT with a throwaway spike (removed; numbers in ADR-0004,
    "Implementation details decided in Phase 3, Slice 3"; Slice 6 re-measures);
  - [x] owner decisions: keep `ISession`; commit flushes first. Flush is all-or-nothing (implicit
    transaction), a failed flush makes an explicit transaction rollback-only, and a rollback
    discards the session;
  - [x] review (backend and architecture, 4 rounds) and merge (#14, d32eed4);
  - open follow-ups moved to "Carried over to the next plan" below.
- [x] Slice 4: `src/Torpor.Npgsql` (`NpgsqlParameterBinder` via `NpgsqlParameter<T>`, AOT-safe
  data-source setup), `tests/Torpor.Npgsql.IntegrationTests` (Testcontainers),
  `tests/Torpor.Npgsql.AotTests` (Native AOT, `TORPOR_TEST_PG`) and the CI job `npgsql-aot`. The
  existing `build` job keeps its name (it is a required check) and runs the whole solution, so it
  also gates the Testcontainers integration tests; there is no separate `integration` job.
  Details in ADR-0004, "Implementation details decided in Phase 3, Slice 4". Scenarios, each sync
  and async (cancellation async only):
  - [x] insert;
  - [x] get, where an identity-map hit returns the same instance and issues no second query;
  - [x] no `UPDATE` when the entity is clean, and an `UPDATE` of only the changed columns when dirty
    (Npgsql command log, plus a concurrent writer's column surviving in the database);
  - [x] value-object round-trip (strong id, converters, component);
  - [x] NULL round-trips for `string?`, `DateTimeOffset?` and a lifted converter that never sees NULL;
  - [x] rollback; commit flushes; cancellation honoured (pre-cancelled and in flight);
  - [x] parameters are `NpgsqlParameter<T>`, unnamed (positional `$n`); a typed NULL has the type of
    a non-null value;
  - [x] the scenarios live once in `tests/Torpor.Npgsql.Scenarios`, inherited by both suites
    (`[InheritsTests]`);
  - [x] `Ordering.Persistence` exposes the public one-line wrapper `OrderingMappings.AddTo` (ADR-0004
    owner decision 3); the scenarios register through it, and Slice 5 reuses it;
  - [x] the sync/async switch (`SessionApi`, `SessionCalls`) lives in `tests/Torpor.Testing.Sessions`,
    shared by `Torpor.Samples.Tests` and `Torpor.Npgsql.Scenarios`;
  - [x] review (backend and architecture: APROVADO COM RESSALVAS) and fixes;
  - [x] merge (#16, 1a9918c);
  - [x] one script, `scripts/test-npgsql-aot.sh`, publishes the AOT suite (0 IL diagnostics),
    starts a throwaway `postgres:17-alpine` container unless `TORPOR_TEST_PG` is set, and requires at
    least one executed test; it removes the native intermediates first, so an incremental publish
    cannot skip the IL analysis. The `npgsql-aot` job and the Husky.Net `pre-commit` hook (staged
    changes under `src/`, `samples/`, `tests/Torpor.Npgsql*`, `tests/Torpor.Testing.*`, the script,
    the hook or the build files; it builds the working tree) both call it. Without Docker or
    `TORPOR_TEST_PG` the hook fails; `git commit --no-verify` is the escape hatch. See
    `CONTRIBUTING.md`;
  - [x] `npgsql-aot` is a required status check on `main` (branch protection, 2026-12-03);
  - open trigger (second-adapter scenario extraction) moved to "Carried over to the next plan"
    below.
- [x] Slice 5: `samples/Ordering/Ordering.App` (Native AOT console app in CI, run by `scripts/test-npgsql-aot.sh`)
  - [x] the script also publishes and runs the sample (0 IL diagnostics, exit code 0) against the
    same database, passing it explicitly through `TORPOR_ORDERING_PG`;
  - [x] `OrderingSchema.ReadPostgreSql()` in `Ordering.Persistence` (embedded `.sql`) is the single
    DDL source for the sample and the Npgsql scenarios; revisit per dialect when a second provider
    arrives;
  - [x] review (backend and architecture: APROVADO COM RESSALVAS) and fixes;
  - [x] merge (#17, 913931d);
- [x] Slice 6: `benchmarks/Torpor.Benchmarks` (BenchmarkDotNet 0.15.8, `MemoryDiagnoser`) on PostgreSQL. Results in [`docs/benchmarks/0001-walking-skeleton.md`](../docs/benchmarks/0001-walking-skeleton.md) with environment details (CPU, OS, .NET, PostgreSQL and driver versions, container limits). Mean, P50, P95 and P99 plus allocated bytes per operation, BenchmarkDotNet defaults, `--launchCount 3`. `scripts/run-benchmarks.sh` starts one container (`--cpus 2 --memory 2g`) for every library and verifies, before measuring, that all libraries read the same order and send one `UPDATE` for a change and none when unchanged.
  - [x] End-to-end scenarios: get-by-id; N by id (10); load-modify-flush; flush of an unchanged entity (no `UPDATE`).
  - [x] Baselines: EF Core JIT; EF Core compiled model plus `EF.CompileAsyncQuery` (precompiled queries fail for the sealed entity in EF Core 10.0.15; reasons in the report); Dapper and Dapper.AOT; NHibernate 5.7.1 (JIT) as a reference only.
  - [x] Layout rule: `benchmarks/Baselines` holds the per-library adapters that the Startup apps or other projects reuse (`Ordering.EntityFrameworkCore` with both its runtime-built and compiled models, `Ordering.Dapper` with Dapper and Dapper.AOT). An adapter only the BenchmarkDotNet suite uses stays in `Torpor.Benchmarks/Contenders` (NHibernate).
  - [x] White-box exception: `Ordering.Persistence` grants `InternalsVisibleTo` to `Torpor.Benchmarks` only so the hydration microbenchmark can call the generated `OrderPersistence` directly. Every end-to-end and unit-of-work benchmark goes through the public `OrderingMappings.AddTo` and `ISession`.
  - [x] Each benchmark opens only its own library's store (target-specific setup), so the Torpor and Dapper.AOT end-to-end scenarios also run under Native AOT (measured, default job).
  - [x] Control experiment, same invocation as Torpor and Dapper: Dapper's load-modify-flush with Torpor's statements (`UPDATE` in an explicit transaction) takes 1,063.0 µs against Torpor's 1,062.1 µs and plain Dapper's 774.6 µs, so the `COMMIT` round trip explains the whole gap.
  - [x] Hydration microbenchmark over an in-memory reader (not a public claim).
  - [x] Prototype 8 re-measured under JIT and Native AOT: binder `Add<T>` through the interface vs direct, identity-map hit, clean flush. `ISession` vs sealed `Session` skipped (owner decision already taken; needs `InternalsVisibleTo` into the core).
  - [x] review (backend and architecture) and fixes;
  - [x] merge (#18, 0b70ce2);
  - Follow-ups (owner decisions):
    - [x] skip the implicit transaction when a flush sends a single statement (one extra `COMMIT` round trip made load-modify-flush 30–37% slower than EF Core and Dapper). Branch `phase-3/single-statement-flush`; ADR-0004, "Implementation details decided in Phase 3, single-statement flush"; re-measured in benchmark 0001, "After: single-statement flush";
      - [x] review (backend and architecture) and merge (#19, 2623252);
    - [x] batch several statements (`DbBatch`). Branch `phase-3/dbbatch-flush`; ADR-0004, "Implementation details decided in Phase 3, DbBatch flush"; measured in benchmark 0001, "After: DbBatch flush". Design items from the architecture review of the single-statement flush:
      - [x] (a) an execution strategy (alone, in a transaction, batched) chosen by a factory from the write count and the provider's capabilities, replacing the 0/1/N `if` duplicated in `WriteAll`/`WriteAllAsync` (`Torpor.Sessions.Writes`: `WriteExecution`, `WriteExecutionFactory`; `DatabaseProvider.WriteBatching`, `Atomic` for Npgsql after a premise test against PostgreSQL);
      - [x] (b) failure classification as an optional `DatabaseProvider` port (default: `SqlState`), so SqlClient can map `Number`/`Class`; pull the autocommit outcome out of `ImplicitTransaction` at the same time (`IFailureClassifier`, `AutocommitOutcome`);
      - [x] binding port: `IParameterBinder`/`ParameterSink` bind into a `DbParameterCollection` (command or batch command), a deliberate prerelease break accepted by the owner;
      - [x] review (backend and architecture) and merge (#20, d14fd75);
    - open follow-ups (hydration gap, first-query gap, `GetFieldValue<T>`) moved to "Carried over to the next plan" below.
- [x] Startup and footprint script `scripts/measure-startup.sh` (separate processes, apps in `benchmarks/Startup`): time to first query and peak RSS (20 interleaved new-process launches per variant, OS file cache warm; P50 and P95) and binary size, Torpor and Dapper.AOT as Native AOT, EF Core as framework-dependent ReadyToRun (no Native AOT without precompiled queries). Results in the same report.
- [x] Update spec §4 with what is now implemented vs planned (§4.1); README status section

#### Carried over to the next plan
Not done in Phase 3, still open, none blocks the phase:
- [ ] Remove `MappingCatalog.TryGet` (lookup now lives in `CompiledCatalog`; move its tests).
- [ ] Extract the tracker registry from `Session` before FK ordering (spec §8.1).
- [ ] Detect an `UPDATE` affecting 0 rows with optimistic concurrency.
- [ ] ADR-0005 (owner question): opt-in `[MappingSet]` groups and a compiled model separate from the
  provider (tenant per database without recompiling).
- [ ] Trigger, not a task yet: when a second adapter arrives, extract the driver-independent session
  scenarios (insert, get, clean and dirty flush, value objects, NULLs, transactions, cancellation)
  into their own project shared by every adapter, and keep only the parameter-type and typed-NULL
  scenarios in `Torpor.Npgsql.Scenarios`.
- [ ] Investigate the 9 ns hydration gap to hand-written code and the 3.5–5.8 ms first-query gap to
  Dapper.AOT (causes not measured; hypotheses in benchmark 0001, "Analysis").
- [ ] Npgsql `GetFieldValue<T>` allocations (open since Slice 4; the hydration benchmark uses an
  in-memory reader, so it does not cover the driver).

### Verification Plan
- Docker Desktop running: `dotnet test --project tests/Torpor.Npgsql.IntegrationTests -c Release` → all pass
- `dotnet publish tests/Torpor.Npgsql.AotTests -c Release -f net10.0 -p:PublishAot=true --use-current-runtime` → 0 IL warnings; native run with `TORPOR_TEST_PG` against a local container → all pass (`scripts/test-npgsql-aot.sh` does both)
- `dotnet publish samples/Ordering/Ordering.App -c Release -f net10.0 -p:PublishAot=true` → 0 IL warnings; run → exit 0
- CI green on the PR, including the AOT job
- Benchmark report exists and states allocated bytes per operation for Torpor, Dapper and EF Core (no pass/fail threshold yet — the numbers feed the next plan's decision)

### Phase Summary
Done on 2026-12-04. The Verification Plan is covered by the CI run of the final commit on `main`
(d14fd75, PR #20, [run 47342489789](https://github.com/danfma/Torpor/actions/runs/47342489789),
success): `build` (whole solution, including the Testcontainers integration tests), `aot-spikes`
and `npgsql-aot` (the Npgsql scenarios and the Ordering sample published and run as Native AOT).
The `npgsql-aot` job exists since PR #16, so PRs #13 and #14 did not run it; Slice 1 (950ef66)
had no PR. The commands were not re-run locally when closing the phase.

What was built, each as its own PR on `main`:
- Slice 1, `IValueConverter` moved to `Torpor.Conversion` with `notnull` (950ef66, no PR number).
- Slice 2, the generated runtime contract and `PostgreSqlDialect` (#13).
- Slice 3, `SessionFactory`, `ISession`, identity map and snapshots (#14).
- Slice 4, `src/Torpor.Npgsql` with integration and Native AOT suites and the `npgsql-aot` job (#16).
- Slice 5, the `samples/Ordering/Ordering.App` Native AOT sample (#17).
- Slice 6, `benchmarks/Torpor.Benchmarks`, `scripts/run-benchmarks.sh` and `scripts/measure-startup.sh` (#18).
- Single-statement flush, no implicit transaction for one write (#19).
- `DbBatch` flush, with execution strategies chosen by a factory (#20).

Key decisions (all in [ADR-0004](../docs/adr/0004-dialect-binding-and-runtime-contract.md)):
- Decision 1: dialect in the core, a parameter binder per adapter; adapters named by driver.
- Decision 2: typed-getter read path, converters never see NULL.
- Decision 3: generic, zero-boxing writes with a `ColumnSet` mask.
- Decision 4: static-abstract contract plus a generated registry.
- Decision 5: nullable reference types are part of the contract (`Get` returns `TEntity?`).
- Decision 6: sync and async over an I/O-free core.
- Implementation sections: "Slice 2b (generator)", "Slice 3 (sessions)", "Slice 4 (Npgsql)",
  "single-statement flush" and "DbBatch flush".
- Spec risks 11 and 12 are resolved by ADR-0004; risk 14 (ambient `TransactionScope`) was found and
  is open.

Measured ([benchmark 0001](../docs/benchmarks/0001-walking-skeleton.md), PostgreSQL 17.11 in Docker
Desktop, .NET 10.0.15, JIT unless noted; the host was busy in the "After" runs, so compare rows
within a table):
- Get by id: Torpor 324.1 µs and 4.04 KB, Dapper 328.8 µs and 3.68 KB, EF Core compiled 342.0 µs and
  4.48 KB. All six libraries are within about 8%, decided by the round trip.
- Load-modify-flush was a loss (Torpor 1,011.3 µs against Dapper 763.3 µs) because of the extra
  `COMMIT` round trip. After the single-statement flush, Torpor, EF Core compiled and Dapper lie
  within about one standard deviation.
- `DbBatch` flush: the batched insert is 4.9 times faster than the per-command control at N = 10 and
  10.7 times at N = 100, and 1.6 to 1.8 times faster than EF Core compiled. The batched update flush
  is on par with EF Core compiled (4.56 against 4.80 ms at N = 10).
- Allocations: the batched flush allocates 4.4 to 5.4 times fewer bytes than EF Core compiled.
- In-memory unit of work: an identity-map hit and a clean flush cost 11 to 17 ns with 0 B under JIT.
- Start-up (Native AOT): Torpor first query 30.7 ms P50, 14.1 MiB RSS and a 4.9 MiB executable,
  against Dapper.AOT 26.7 ms and EF Core ReadyToRun 280.3 ms and 124.9 MiB.

To continue with zero context:
- Read ADR-0004 first, then spec §4.1 (what is implemented) and benchmark 0001 ("Read this first").
- Verify with `dotnet csharpier check .`, `dotnet build -c Release`, `dotnet test --solution
  Torpor.slnx -c Release` (every suite, Docker running for Testcontainers) and
  `scripts/test-npgsql-aot.sh` (the Native AOT suite and the sample; it starts a throwaway
  `postgres:17-alpine` unless `TORPOR_TEST_PG` is set). Benchmarks: `scripts/run-benchmarks.sh`.
  `CONTRIBUTING.md` explains the Husky.Net `pre-commit` hook.
- The public surface to build on is `SessionFactory`, `ISession`, `DatabaseProvider` (with
  `WriteBatching`) and the generated `OrderingMappings.AddTo` wrapper pattern. There is no query API
  yet: every read is a get by id, so the next plan starts with `session.Sql($"...")`.
- Open work is the "Carried over to the next plan" list in this phase, plus the spec §7 risks still
  marked open: 5 (batched fetch), 6 (boxing documentation for future adapters), 7 (L2 cache), 9
  (`net11.0` beyond unit tests), 13 and 14.
- Releases are deferred by the owner until they ask: do not publish a NuGet version. Phase 4's
  release item stays open until then.

## Phase 4: Consolidation and next plan
Status: In progress

- [x] Spec §7: mark risks resolved/changed by ADR-0001…0004 with links
- [ ] Decide with the user whether to release `0.2.0-alpha.N` (Actions → Release, channel `alpha`)
- [x] Draft the next plan (query APIs, starting with `session.Sql($"...")`) using the measured baseline: [`plans/query-apis-sql-and-ast.md`](query-apis-sql-and-ast.md)

### Verification Plan
- Every risk in spec §7 is either marked resolved with an ADR link or still explicitly open
- `scripts/test-versioning.sh` and CI green on `main`

### Phase Summary
_(write when phase completes)_

## Final Recap
_(write when all phases complete: summary of the entire piece of work)_

## Deployment Plan
_(write when all phases complete: step-by-step deployment instructions)_
