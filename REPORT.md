# Report: fetch strategies, step 3 (implementation) — PARTIAL

Branch `feat/fetch-strategies`, all commits pushed to origin (head `d250ae0`).
Commits of this stage: `eb12e6e` feat(sql)!: array predicate, AddArray, KeyCollector (slice 1);
`1f36412` feat(loading)!: BatchSize on OneToMany, batched lazy collections (slice 2, collections);
`d250ae0` fix(loading): review fixes, benchmark data sources enable arrays, after column.

## Delivered
**Slice 1.** `InArrayPredicate` + `ISqlDialect.Write` overload (PostgreSQL `x = ANY($n)`); `IParameterBinder.AddArray<T>` (Npgsql: `NpgsqlParameter<T[]>`);
`EntityStatementSyntax.SelectByColumnIn/SelectByKeys`; `EntityStatements.CollectionArraySelects`; internal `KeyCollector`/`KeyBatch<T>`.
Tests: `CriteriaSyntaxTests.RendersEveryComparisonAndNullPredicate` (+null args), `TenantStatementSyntaxTests` (array select with tenant, SelectByKeys, composite key rejected),
`EntityStatementSyntaxTests` (array select, schema-qualified), `PublicSyntaxContractTests`, `ParameterBinderContract.AddArray*` (Npgsql JIT+AOT), `KeyCollectorTests` (9),
PostgreSQL `KeyArrayScenarios` (Guid array, empty array, single key; JIT and AOT suites).
Red evidence: before the product code the test projects failed to compile (missing `InArrayPredicate`, `AddArray`, `KeyCollector`, `SelectByKeys`) — compile-time red only.
Mutation: rendering `= ANY(` as `= (` failed 5 unit tests (`RendersEveryComparisonAndNullPredicate`, `SelectsEveryColumnByAnArrayOfColumnValues`, ...ByAnArrayOfKeysOfASchemaQualifiedTable, `SelectByKeysIncludesTenantAfterTheKeyArray`, `ArrayCollectionSelectIncludesTenantAfterTheOwnerKeys`) and the 3 PostgreSQL scenarios.

**Slice 2, collections only.** `OneToMany(...).BatchSize(n)` (DSL, generator, TORP0056), `BatchSize` value object, `CollectionFieldReader`, `OneToManyEdge` gains `BatchSize` and `Field`,
factory guard for readers of another entity/child, tracker scan (`ICollectionOwners.Collect`), `SessionCollectionLoader` batching with a per-edge mark,
`ICollectionSource.ReadChildrenBatch(Async)`, `GroupedEntityList` (rows stitched by the row's FK), `PersistentBag.FillLoaded`, array-binding failure translation,
`EnableArrays()` in `NpgsqlScenario`, `NpgsqlTenantSchema.CreateDataSource`, sample and benchmark data sources; sample maps `BatchSize(25)` and the Ordering walkthrough has 3 new steps.
Tests: `CollectionBatchLoadingTests` (10 tests, fake database: first batch 1,2,3; next batches and scalar for a lone owner; touching owner 5 first loads 5,1,2; initialized bag not reloaded;
moved child stitched by row key; failed batch then retry forms the same batch; disposed session throws before any command; added owner not in batch; array failure message with inner exception),
`BatchSizeTests`, generator tests (emission, TORP0056 for 0, -3, non-constant), PostgreSQL `AlbumScenarios.FourAlbumsListedInOneSessionLoadTheirGuestsInABatchOfThreeAndALoneOwner` (JIT and AOT).
Mutations run (source change asserted, build 0 errors): scan returns nothing → 8 tests fail; owners without rows left uninitialized → 6 fail; mark advanced before the statement → 8 fail incl. the retry test;
slot always 0 → both `TouchingTheFirstOwner...` tests fail. (A fifth mutation, dropping the altered-identifier condition, was NOT caught: no test — see Not done.)
Existing tests changed because the sample's `Lines` is now batched: delete-cascade tests that expected one scalar lines select per order now expect `= ANY($1)` / fewer statements
(`AFlushWritesInsertsThenUpdatesThenDeletesAcrossTypes`, `PagesStoredDraftsThroughTheDomainPortAndDeletesTheSeededRows`, PostgreSQL `AFlushSendsTheInsertTheUpdateAndTheDeleteInOneBatchInThatOrder`). Real PostgreSQL showed the batch there.
Deviations are in ADR-0016 "Amendment 1" (TORP0057 not allocated; tracker binds itself to loaders; `IsOwned` wraps the throwing check; progress flag for array translation).

## NOT done (plainly)
- Reference batching (`ClassMapping.BatchSize`, `ReferenceBatchLoader`, amended reference loader), query-level fetch (`ICriteria.Fetch`, `Get` with a fetch, `Associations` descriptors, `CallStaging`, `QueryBatch`), slice 3 and its tests/mutations, `TorporFetch` benchmarks, TORP0057, spec §5.5 / ADR pointer edits, generator diagnostics beyond TORP0056.
- Tests missing for ADR slice-2 rules: forgotten owner, altered-identifier candidate, shared/replaced field, tenant-failing candidate (`IsOwned`), queued-member ownership failure, delete-cascade batch with altered-id check, `Initialize` async path under a failed batch inside an explicit transaction, tenant two-tenant PostgreSQL scenario, schema-route batch scenario, versioned children, slim-source-without-arrays scenario, key-type matrix beyond Guid.
- Case (c) (many-to-one) is still 1 + K round trips.

## Benchmarks (docs/benchmarks/0010, after section)
Same sandbox, same flags. b M=100,N=100: 20.83 ms/101 RT → 7.87 ms/5 RT (hand-written ANY 4.65 ms/2 RT); b M=100,N=10: 8.61 → 1.65 ms (5 RT). Allocations remain several times the hand-written ones.
Gate: `GetByIdBenchmarks.Torpor` 117.3 µs/5.09 KB (baseline 117/5.0), `LoadManyById` 944 µs/25.12 KB (baseline 1.04 ms/25.1 KB): no regression. Case (c) differences are variance (code unchanged). A first run crashed because the benchmark data sources lacked `EnableArrays()`; fixed and rerun.

## Reviews
- backend-reviewer: APROVADO COM RESSALVAS (no rule violation). Applied: no `SelectByKeys` rendering, `??=`, unused usings. Left open: member order in `EntityTracker`/`KeyCollector`/`CollectionChildrenReader`, overloaded `WithoutRemoved` name, sync/async duplication, test-only `TryGetSlot`/`Batch<T>`.
- architecture-reviewer: REPROVADO once. Fixed: tracker bound to the shared `AssociationLoaders.None` (now only when the entity has collections), unbatched `LoadAsync` no longer an async state machine, `KeyCollector.AddArray` message. Left open (not re-reviewed): `BatchSize` in `Torpor.Sessions.Loading` creates a namespace cycle with `Associations`; `ExecutionProgress` flag in the materializer should move to the I/O boundary before slice 3; splitting a separate batched loader class; `IsOwned` uses an exception for control flow (debt).
- blind-reviewer (round 1 of at most 3): APROVADO COM RESSALVAS, no confirmed behavioural defect. Left open: FK type/equality must equal the PK's for the batch path (otherwise `InvalidCastException`/"row names a key not asked for", not translated, retry fails the same way) — document or fall back; `AnAddedOwnersCollectionIsNeverInABatch` is weak (the added owner is outside the scan window); no tests for the tenant candidate paths; a dropped candidate makes the batch smaller than n; `CollectionArraySelects` rendered for every edge even with `BatchSize.One` (a third-party dialect throwing on the new node would fail factory build); `SelectByKeys` unused in production. No second blind round was run after these notes.

## Verification (final, after `d250ae0`)
- `dotnet csharpier check .`: "Checked 890 files", no error.
- `dotnet build Torpor.slnx -c Release --no-incremental`: 0 warnings, 0 errors.
- `dotnet test --solution Torpor.slnx -c Release`: total 3480, failed 0 (includes PostgreSQL JIT suites in Docker).
- `dotnet pack Torpor.slnx -c Release --no-build -o ~/pack`: packages created.
- `scripts/test-npgsql-aot.sh`: exit 0, 0 `IL####` warnings (run standalone after `d250ae0`; also run by the pre-commit hook on each commit).
