# Report: feat/query-fetch — ADR-0017 slice 3, query-level fetch of collections (2026-12-08)

## Commits (all pushed to origin/feat/query-fetch; no PR opened)
- 30b1d05 refactor(queries): address the backend review of query-level fetch
- 70534c7 docs(adr): record what ADR-0017 slice 3 shipped and measure query-level fetch (note 0011)
- 0dbfc52 test(queries): PostgreSQL scenarios and a sample walkthrough step for query-level fetch (ADR-0017 slice 3)
- 18037f3 feat(sessions)!: Get and GetAsync with a fetched collection (ADR-0017 slice 3)
- 8efb14a feat(queries)!: fetch a collection with ICriteria.Fetch in one more statement (ADR-0017 slice 3)
- c857845 feat(queries)!: generate <Stem>Associations descriptors for one-to-many collections (ADR-0017 slice 3)

## Items
1. **Generated descriptors — done.** `<Stem>Associations` per entity with a collection, one
   `OneToManyAssociation<TEntity, TChild>.Generated(<Persistence>.CriteriaShape, index, "Name")` per
   collection; public/internal by entity and child types; TORP0012 extended to the name (only for an
   entity with a collection). New public types `Association<TEntity>`, `OneToManyAssociation<,>`.
   Tests: `AssociationDescriptorTests` (6). Red: 4 failed first (no `ShelfAssociations`, CS0246 `Association<>`
   in the consumer, `Expected to be equivalent to [TORP0012]`).
2. **`ICriteria<T>.Fetch(collection)` — done.** `FetchingEntityQuery` runs inside `QueryRun` (one auto-flush,
   implicit transaction commits after the last fetch); one statement per fetch (scalar for one owner,
   `ANY($1)` for more) through the slice-2 `KeyCollector`/`CollectionChildrenReader`/`GroupedEntityList`
   (new `FetchChildren(Async)` reuses `SelectOf`/`BatchSelectOf`/`WithoutRemoved`); `CallStaging` publishes
   parents and children all or none; bags filled in `Complete`. Tests: `CriteriaFetchTests` (18: 3 parents → 2 RT
   in result order, 1 parent scalar, 0 parents/Take(0) 1 RT, call order + duplicate fetch, Count, tracked parent
   with initialized bag, paging, auto-flush order + `open,begin,commit`, failure outside tx → `open,begin,rollback`,
   write restored, nothing tracked; failure inside tx → parents kept, no bag, rollback-only; UniqueResult + readable
   after dispose; descriptor validation), `CallStagingTests` (3), tenant test
   `TenantBatchLoadingTests.ACriteriaFetchBindsTheTenantAfterTheKeysOfTheReturnedParents`.
   Red: `ThreeParentsLoadTheirTracks…` "Expected to have count equal to 2", `ADescriptorOfAnotherMapping…`
   "Expected to throw ArgumentException", failure tests "Expected to throw InvalidOperationException".
   Mutations (script asserts text changed and 0-error build): skip the fetch statement → 9 fail; skip stitching
   (Fill) → 9 fail; fetch initialized bags → 1 fails; drop child tenant bind → tenant test fails; no call staging →
   `AFailedFetchStatementTracksNothing…` fails (sync+async) — this one first SURVIVED: the test read
   `Commands[^1]`, and the fake does not record a failed command; fixed to count commands, then killed;
   publish parents before the fetch → 9 fail (via a double publish, not a clean signal).
   Not tested: a converter reading a lazy member during the fetch statement (guard) — covered only by
   `QueryCommand.Read` entering the guard as every statement does.
3. **`Get`/`GetAsync(id, association)` — done with a deviation (Amendment 2).** Hit: `Initialize` semantics
   (batch applies), initialized → no command, removed → null without command. Miss: **two round trips in one
   call** (row by id, then the scalar children select), both staged and published together; no `DbBatch`/
   `QueryBatch` (out of this branch's scope). Tests: `GetFetchTests` (13). No runtime red (the API did not compile
   before the implementation); validated by mutations: no staging → failure test fails (also first survived for the
   `Commands[^1]` reason, fixed); hit skips loading → 1 fails; miss skips fetch → 6 fail.
4. **Reference fetch — not built.** Needs the edge's `ReferenceKeyReader` (Decision 6 reference half, unbuilt) and,
   for "readable after dispose", Decision 4's amended loader (out of scope). Recorded in Amendment 2.
5. **PostgreSQL, sample, benchmarks — done.** Shared `AlbumScenarios` (JIT and AOT):
   `APageOfTwoAlbumsFetchesAllThreeTracksOfEachInOneMoreStatement`, `GetWithAFetchedCollectionReadsTheAlbumAndItsTracksInTwoStatements`
   (sync+async). Mutation: LIMIT on the children statement → both page scenarios fail. Ordering walkthrough: new
   step `FetchLinesWithTheOrders` (no existing check changed), ran under AOT. Benchmarks: `TorporFetch` contenders
   for (a) and (b), one run decided in advance; counted RT: fetch 2 everywhere, batched lazy 5 at M=100.
   (b) M=100,N=10: 1.51 → 1.42 ms; **M=100,N=100: 9.14 → 9.55 ms (slower) and allocations up (748 KB → 941 KB;
   6.3 → 8.9 MB), cause not investigated**; (a) unchanged (2 RT). No-regression gate (`GetById`, `LoadManyById`)
   not re-run. Details in note 0011, last section.
Docs: ADR-0017 status + Amendment 2; plan "Fetch strategies" section; note 0011 after columns.
No new diagnostic was needed; TORP0060 stays free.

## Reviews
backend-reviewer: REJECTED (1 mandatory blank line + 4 preferences) → fixed → REJECTED (2 blank lines created by the
fixes) → fixed; the reviewer stated that with those two fixed the verdict is APPROVED. Not re-run after the last fix.
Architecture and blind reviews: not run (supervisor's).

## Final verification (on 30b1d05)
- `dotnet csharpier check .` exit 0
- `dotnet build Torpor.slnx -c Release --no-incremental` exit 0, 0 warnings, 0 errors
- `dotnet test --solution Torpor.slnx -c Release` exit 0: 3924 total, 0 failed, 3565 succeeded, 359 skipped
- `dotnet pack Torpor.slnx -c Release --no-build -o ~/pack` exit 0 (7 files)
- `scripts/test-npgsql-aot.sh` exit 0, 365 tests 0 failed, 0 `IL####` lines; both walkthroughs completed

## Not done / not verified
- Reference fetch (item 4), Decision 4, the one-`DbBatch` `Get` miss, nested fetch.
- Two-tenant PostgreSQL fetch scenario and schema-route fetch scenario (tenant covered on the fake only).
- The extra allocation of a 100-owner fetch; the no-regression benchmark gate.
