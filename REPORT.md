# Report: Phase 6 native SQL DTO projections (branch feat/dto-projections, all pushed)

## Commits
4196284 runtime port; 4120abb generator; b554a27 packaging targets; c84d296 PostgreSQL JIT+AOT scenarios and Ordering sample; c74ef2d ADR-0015; 77c9cad first review fixes; 84e7fe7 unique-projection fix + default literals; b7c0e06 keyword-named members escaped + null-reading unique test; adc958b one projection per nullability reading, mistyped property is its own member; final: docs alignment.
(First six by the previous agent; PROGRESS.md records their red/mutation evidence: IsDBNull-guard removal -> 4 generator tests fail; package-consumer mutations detected.)

## Done by this agent
- Unique projection of a null-reading row: test TwoRowsReadAsNullAreNotUnique; mutation (restore `_result is not null` check) -> fails.
- Keyword-named members: AMemberNamedLikeAKeywordIsEscaped. Default literals: AnOptionalParametersDefaultIsReproducedForEveryLiteralKind.
- Nullability variants: AnObliviousTypeArgumentDoesNotShareAProjectionWithAnAnnotatedOne; mistyped required property: ARequiredPropertyOfAnotherTypeThanItsParameterIsNotInitializedTwice (reports TORP0052). Red state for these two not captured before the fix.

## Reviews
backend-reviewer / architecture-reviewer: round 1 ran under the previous agent (77c9cad); I did not see verdicts.
blind-reviewer: round 1 REPROVADO (keyword names; missing unique test) -> fixed; round 2 REPROVADO (nullability grouping; mistyped property) -> fixed; round 3 APROVADO COM RESSALVAS (stale comments/ADR fixed).

## Verification (last full run before the final docs-only commit)
csharpier check: clean (815 files). Build Release --no-incremental: 0 warnings, 0 errors (run on 84e7fe7). dotnet test: 3086 total, 0 failed, 228 skipped (Npgsql AOT tests, run by the AOT script). pack: succeeded (on 84e7fe7). scripts/test-npgsql-aot.sh: exit 0, 0 IL#### warnings (on 84e7fe7; the commit hook re-ran it on each later commit). Blind reviewer independently reported AOT 232/232 and package consumers passing on the final code.
Not re-run after adc958b: --no-incremental build, pack.

## Not done / open
- Phase 6 Verification Plan benchmark (DTO projection vs Dapper/EF/NHibernate).
- ProjectionList.List() does not reject a null from a hand-written IProjection.Read.
- Oblivious generic variant (e.g. Box<string> from a nullable-disabled file) gets CS8601 warnings in its generated file.
- TORP0053 message points at the declaration, not the call site; get-only override of a settable property is dropped; required fields are not matched to constructor parameters; ProjectionEmitter lists the member name twice among accepted names (cosmetic); init nullable property is Needed (documented in ADR-0015); a comment line in OrderWalkthrough.cs is 117 columns.
