# Phase 6 (multi-tenancy) handoff — 2026-12-08

State of `plans/developer-journey-8020.md`: Phases 1–5 and 7 are merged; Phase 8 is deferred
(ADR-0014). Phase 6 is the only open phase.

## Branches
- `feat/multi-tenancy` at `aab8dab`: the column model (ADR-0013), verified green on that commit:
  csharpier 0, build 0/0, 2680 tests passed, `dotnet pack` 0, `scripts/test-npgsql-aot.sh` exit 0
  (215/215, 0 IL warnings). Five blind-review rounds; the fifth approved with reservations.
- `wip/multi-tenancy-round5` (this branch): one extra commit with the UNFINISHED, UNVERIFIED work on
  the fifth round's reservations. An agent was stopped mid-refactor (it was splitting the generated
  `EnsureTenant` into a non-writing verification and a separate `FillTenant`). It may not build.
  Either finish it or discard it and redo the items below from `feat/multi-tenancy`.

## Fifth-round reservations (the brief of the stopped agent)
1. `EntityTracker.Add`: the ownership check runs before the instance (`ReferenceEquals`) check, so a new
   instance with a tracked id and an empty tenant gets `TenantMismatchException` instead of the
   already-tracked error. Instance check first; for the same tracked instance verify only its own
   tenant. This should remove ADR-0013 Decision 6's known limit (repeated Add of a tracked child
   whose parent is not admitted yet).
2. A refused `Add` must leave the entity untouched: fill the tenant after the last check that can
   refuse (`AttachLoaders`). Reconcile `InsertRevalidatesOwnershipAndFailureRetainsFill` and
   `RefusedStagedAddDoesNotFillTenant` with that single rule.
3. Detached `Delete` of a tenant-scoped entity should accept an empty tenant (the WHERE binds the
   session tenant and affected rows are checked); a different non-empty tenant still throws.
4. `MappingReader` (~328-345): return early when `AddMember` failed, so one mapping error does not
   also report TORP0041.
5. One column-name comparison rule in `CompiledCatalog` (FK vs tenant column) and
   `EntityShape.TenantOrdinalOf`.
6. ADR-0013: one status (column model accepted; routing proposed); condense the checkpoint sections.
7. `OwnedTenantResolver`: adopt the public `ITenantResolver` descriptor only when the factory
   requires a tenant, if that keeps "the validated resolver is the resolved resolver".

## After that
- Blind review, then a PR for the column model, squash-merge on green CI, record Phase 6 progress
  in the plan.
- Slice C2b in its own branch: database/schema-per-tenant routing (typed `Database` option,
  `IMultiTenancyConnectionProvider`, Npgsql schema adapter, safe `search_path` on pooled
  connections, once-per-route checks), PostgreSQL scenarios, sample.

## Owner decision pending
A tenant resolver registered after `AddTorpor` throws (fail closed), which blocks
`WebApplicationFactory.ConfigureTestServices` overrides. ADR-0013 Open question 8 proposes a
resolver factory on `TorporOptions` (public API).

## Conventions for whoever continues
Tests first; mutation check on the main rule; reviews (backend, architecture, blind) before a merge;
final verification = csharpier, Release build, solution tests, `dotnet pack`, the AOT script. Style
rules: the owner's backend rules (blank lines around blocks and multi-line statements, `var`
assigned once, fields → constructors → properties → methods, statics last, no Util/Helper/Manager).
Unmeasured costs are recorded in `docs/benchmarks/0005`–`0007`.
