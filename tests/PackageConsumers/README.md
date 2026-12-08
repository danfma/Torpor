# Package consumers

Throwaway applications that `scripts/test-package-consumers.sh` builds against the packed `Torpor`
and `Torpor.Npgsql` packages, outside this repository's build (they are not in `Torpor.slnx`). They
prove what a nuspec cannot (ADR-0006, Decision 7, "Packaging"; `tasks/lessons.md`, 2026-12-04):
that the generator and the package's targets reach every project that calls
`Transformers.AliasToBean<T>()`, exactly once, so the call is intercepted.

| Consumer | Layout |
|---|---|
| `Direct` | references `Torpor` |
| `AdapterOnly` | references only `Torpor.Npgsql` |
| `Layered` | `App` → `ProjectReference(Infrastructure)` → `PackageReference(Torpor.Npgsql)`; a call site in the mapping project and one in the application |
| `OwnInterceptors` | references `Torpor` and sets `InterceptorsNamespaces` without appending |
| `WithoutSdkAnalyzer` | references `Torpor` with `ExcludeAssets="analyzers"` and removes the analyzer the SDK resolved, as an SDK honouring the exclusion would: the package target must add the generator |

Each prints `intercepted` lines and exits 0; a call the generator did not replace throws. The
script also requires each build to end with 0 warnings, NuGet's included: a warning in a consumer
is something a user of the packages would see.
