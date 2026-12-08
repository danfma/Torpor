# Report — feat/schema-qualified-tables (all commits pushed)

Commits: 9995641 feat(mapping)!: schema-qualified table names (A); 3df714f test(npgsql): RLS + scalar self-reference pinning (E); 3e70768 test: PostgreSQL 18 + uuidv7 (D); final docs/doc-comment commit after reviews.
(A and E were done by the previous agent; their red/mutation evidence is in that agent's work and not re-observed by me — not re-verified here beyond the green suites.)

## Items
- A: TableName value object in EntityShape and the 5 statements, dialect quotes each part, `Schema(...)` DSL, TORP0044, ADR-0002/0006 amended. Table("a.b") stays one identifier (per brief).
- D: full solution tests and AOT script ran green on postgres:18-alpine, so the image moved to 18 in PostgresContainer, ReferenceDatabase, scripts/test-npgsql-aot.sh and ci.yml. Uuidv7Scenarios (JIT + AOT, skip below PG18) pass: AOT script 245/245 (243 + 2 uuidv7), 0 IL warnings.
- E: RLS scenarios (RowSecurity) incl. the autocommit limit, now also noted in ADR-0013; self-reference generator test + PostgreSQL scenarios, result in ADR-0008.

## Reviews
- backend-reviewer: approved with reservations. Fixed: BracketDialect doc comment misplacement. Left: WriteTable duplicated between dialects (preference), `$"SELECT uuidv7()"` kept (CreateSQLQuery requires an interpolated handler; removing `$` breaks build), minor style nits. Its "tenant routing removed" finding is a false alarm (branch is behind main; three-dot diff is clean).
- architecture-reviewer: approved with reservations. Done: ADR-0013 RLS note; ADR-0002 notes the open conflict. Left open: ISqlDialect.Write(TableName) (OCP), PostgreSQL schema-name limits (63 bytes), Display/ToString duplication.
- blind-reviewer: approved with reservations (1 round). Ran tests at HEAD green, merged origin/main cleanly with green build/tests.

## Open, important
Branch is behind origin/main (#49, per-tenant schema routing). Merge is clean and green, but a `Schema(...)`-qualified table bypasses the search_path used by schema-per-tenant routing, so combining both would share one schema across tenants. Not fixed (needs a decision on the routing side after rebase); recorded in ADR-0002. Not rebased (would need force-push).

## Final verification (exact)
- csharpier check: 765 files, clean. Release build --no-incremental: 0 warnings, 0 errors.
- dotnet test: total 3053, failed 0, succeeded 2812, skipped 241 (AOT Environment* scenarios need TORPOR_TEST_PG; they run in the AOT script).
- pack: succeeded to ~/pack.
- scripts/test-npgsql-aot.sh: earlier standalone run 245/245, 0 IL warnings; the pre-commit hook run on the final commit exited 0, 0 IL matches.
