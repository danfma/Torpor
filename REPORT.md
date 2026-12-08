# Phase 6 finishing round: report

Branch `feat/tenancy-finishing`, all commits pushed to origin (no PR opened):
- 16d9576 feat(hosting)!: TorporOptions.TenantResolver factory
- 2297986 fix(tenancy): accept Delete that only takes back a pending Add
- dbaa2a9 fix(collections)!: check every collection before AttachLoaders adopts any
- 8ace1fe fix(hosting): review follow-ups (options copy, doc comment, 3 tests)

## 1. Resolver factory
`TorporOptions.TenantResolver` (Func<IServiceProvider, ITenantResolver>?), called once per scope with the scoped provider. AddTorpor registers IOptions<TorporOptions>; the factory is read from it, so Configure/PostConfigure after AddTorpor replace it (only this option is read late; the rest stays captured at AddTorpor). Factory + registered resolver refused at AddTorpor and at factory creation, message names both. Null/invalid -> "valid tenant" failure. ADR-0013 Decision 9 and Open question 8 amended.
Tests: tests/Torpor.Hosting.Tests/TenantResolverFactoryTests.cs (14 incl. per-scope, Configure/PostConfigure override, only-resolver override, conflicts, null/invalid, root refused, tenantless ignores, routing receives tenant, global session, cleared factory).
Red: 10 of the first 11 failed ("requires a verifiable scoped ITenantResolver registration"; option did nothing). Mutation: removing the creation-time EnsureSingleSource fails FactoryOverrideAndAResolverRegisteredBeforeAddTorporAreRefusedAtFactoryCreation.

## 2. Delete of a just-added child
EntityTracker.Delete: entry New and not Unseen -> ownership check with AcceptPendingTargets; otherwise Verify. Detached/loaded/unseen-returned Deletes stay refused (ADR-0013 Decision 6 explains).
Tests (TenantAssociationTests): DeleteOfAJustAddedChildWithUnsetParentTenantTakesTheAddBack (inverted), ParentAddedAndFlushedAfterTheChildWasTakenBackInsertsNoChild, ChildInACascadeCollectionTakenBack...AdmittedAgainByTheParentsPersistCascade (documents that the parent's cascade re-admits a child its bag still holds), ChildTakenBackCanBeAddedAgainBeforeItsParent, TakenBackChildWithAParentOfAnotherTenantIsStillRefusedAtReAdd. DeleteOfChildWithUnsetParentTenantStaysRefused unchanged and green.
Red: all 5 failed with TenantMismatchException "during delete". Mutation (condition made always false, built OK): the same 5 fail. 10ad564 regression tests green.

## 3. AttachLoaders
Reproduced: AttachLoadersAtomicityTests.RefusedAddLeavesEarlierCollectionsOfTheEntityUnadopted(Add/Delete) failed ("Expected to be the same reference", first field had become a bag). Fix: generated AttachLoaders looks loaders up once into locals, calls CollectionAttachment.EnsureAdoptable for every collection, then assigns references and bags. No-collection entity keeps its empty body. Allocation: none new on the load path (reasoned, not measured; one type test per collection on Add/Unseen, none on Loaded). Generator test ChecksEveryCollectionBeforeAttachingAnyOfThem added; existing generator assertions updated.

## Reviews
- backend-reviewer: approved with reservations. Fixed: misplaced doc comment. Left: member order of static FactoryIn/AdoptFrom, hand-written CopyTo, duplicated EntityOrigin switch, possible double blank line in generated code.
- architecture-reviewer: approved with reservations, no boundary issues. Left open (scope): split resolver source out of OwnedTenantResolver; narrow late-bound options type; single Delete outcome enum; implicit call order of the three ICollectionWriter methods.
- blind-reviewer: one round, approved with reservations (not rejected). Fixed: AddTorpor's options copy overwriting a pre-AddTorpor Configure with null; added global-session and cleared-factory tests. Left: PostConfigure of other options is silently ignored (documented in ADR/XML doc); `Deletes` helper name in TenantRows counts all writes. Not re-run after the follow-up commit.

## Verification (final tree 8ace1fe)
- dotnet csharpier check .: 0 issues (771 files)
- dotnet build Torpor.slnx -c Release --no-incremental: 0 warnings, 0 errors
- dotnet test --solution Torpor.slnx -c Release: exit 0, 3178 total, 2919 succeeded, 0 failed, 259 skipped
- dotnet pack: exit 0, output ~/pack
- scripts/test-npgsql-aot.sh: exit 0, 0 IL#### warnings
Pre-commit hook (AOT script) passed on every commit.

## Not done / notes
- Commit dbaa2a9 carries `!` although it may not be a public break (new runtime method called by regenerated code); fixing needs a history rewrite, left to the owner.
- Did not touch TenantAssignment/TenantOperations naming or the two hosting routing options.
