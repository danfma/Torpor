# ADR-0015: DTO projections, what Phase 6 decided beyond ADR-0006

- **Status:** Accepted and implemented (2026-12-08).
- **Date:** 2026-12-08
- **Amended by [ADR-0041](0041-projections-in-criteria.md) (2026-12-23):** the projection contract takes the column readers of a criteria projection.
- **Scope:** native SQL DTO projections (`SetResultTransformer(Transformers.AliasToBean<T>())`),
  Phase 6 of `plans/query-apis-sql-and-ast.md`.
- **Builds on:** [ADR-0006](0006-query-runtime-contract.md), Decision 7 (projections), Decision 8
  (column matching) and Decision 12 (where query execution lives);
  [ADR-0003](0003-generator-placement.md).
- **Amends:** ADR-0006, Decision 7: the signature of `IProjection<TResult>.Read`, and the facts
  recorded under "Enabling interceptors" and "Packaging".
- **Evidence:** the tests named in each decision, all run on SDK 11.0.100 and Roslyn 4.14.0.

ADR-0006 left one decision open for this phase and stated three things as likely or probed. This
ADR closes the first and records what the implementation observed for the others. Where the
implementation departs from ADR-0006, Decision 7, the departure is listed in the decisions below;
the rest was implemented as written.

## Decision 1: a projection's own map type says which members are absent

ADR-0006 ("Open for Phase 6: representing absent members") listed three options. An optional
constructor parameter and a `set` property may have no column, and `ColumnMap` cannot say so: its
constructor rejects negative and repeated ordinals, and entity hydration relies on that.

| | 1. Presence set beside the map | 2. A map type for projections (chosen) | 3. An absent marker inside `ColumnMap` |
|---|---|---|---|
| `ColumnMap`'s invariant (every shape column has one reader ordinal) | kept | kept | lost: entity hydration would have to trust that resolution never produces the marker |
| What `Read` receives | two values that must agree | one value | one value |
| Per-row cost | two arguments | one argument, one array | one argument |

**Decision: option 2.** `Torpor.Sql.ProjectionColumnMap` is a public struct with an internal
constructor: `this[int member]` gives the reader ordinal, and `Has(int member)` tells whether the
result has a column for the member. `IProjection<TResult>.Read` takes it:

```csharp
static abstract TResult Read(DbDataReader reader, ProjectionColumnMap columns, ValueConversions conversions);
```

- A needed member (a parameter without a default, a `required` property, an `init` property)
  always has a column: `ProjectionColumnResolver` throws before the first row otherwise. Generated
  code asks `Has` only for an optional parameter and a `set` property.
- `ProjectionShape` (`Create(resultName, members)`) and `ProjectionMember` (`Needed`/`Optional`,
  with the accepted names) carry what the resolver needs. `ProjectionShape.NullInMember(member,
  column)` builds the error of a NULL in a non-nullable member, so every projection words it the
  same way.
- This is the break ADR-0006 announced (`feat!:`), made before any release shipped `IProjection`.
- Tests: `ProjectionColumnResolverTests`, `ProjectionShapeTests`,
  `ProjectionEmissionTests.AbsentColumnsFollowEachMembersRule`, and the surface test
  `PublicQueryContractTests.TheProjectionPortKeepsWhatGeneratedCodeCalls`.

Three internal points differ from ADR-0006's sketch:

- `ResultTransformer<T>.CreateReader(CompiledCatalog, string commandText)` also receives the
  command's text, the key of the column-map cache.
- `RowReader<TResult>` has `Validate()`, which the typed query calls with its usage checks, before
  the command is taken, so a member the factory cannot read fails before any flush or I/O.
- The reader is created by `SetResultTransformer`, not "at execution" as ADR-0006 says: the typed
  query runs once, so it is still one reader per execution. The consequence is that the
  projection's `Shape` is read, and its cache created in the factory, for a query that never
  runs; a hand-written projection whose static initializer throws fails in `SetResultTransformer`.
  Both happen before any I/O.

The entity cache's rules (key, bound of 64, full-header validation) moved to
`ColumnMapCache<TMap>`, which `EntityColumnMapCache` and the per-projection caches of
`ProjectionColumnMaps` both use. A projection finds its cache at
`ProjectionCacheSlot<TResult, TProjection>.Index`: the result type is part of the key (ADR-0006
says "keyed by `TProjection`"), because one hand-written type may implement `IProjection<>` for
two result types with two shapes
(`NativeSqlProjectionQueryTests.OneTypeProjectingTwoResultsKeepsTheirColumnMapsApart`).

## Decision 2: one generated file per projected type, and a struct projection

- Each projected type (distinct under its nullable annotations) gets its own file,
  `Torpor.Projections.<Name>.<hash>.g.cs`, with a `file readonly struct <Name>Projection`, a
  `file static class <Name>Interceptors` and its own `file` declaration of
  `System.Runtime.CompilerServices.InterceptsLocationAttribute(int version, string data)`.
  - A `file` attribute is visible only in its file, so one shared declaration is not possible; one
    per file lets a projection's source stay cached when another type's call sites change
    (`ProjectionInterceptionTests.AnEditElsewhereLeavesAProjectionsSourceUnchanged`).
  - The hash is FNV-1a of the type's fully qualified name plus how each member reads NULL, so
    `PageItem<string>` and `PageItem<string?>`, or one type written with and without annotations, get two files, and names do not depend on traversal order.
- The projection is a struct: the runtime specializes `ProjectionRowReader<TResult, TProjection>`
  for it, so the static abstract calls are direct, which a class projection would not give
  (ADR-0006, Decision 8, on shared canonical code). Not measured in this phase.
- **A non-generic interceptor of the generic call compiles and runs**, which ADR-0006 called
  likely: `ProjectionInterceptionTests.ACallNamingAConcreteClassIsInterceptedAndCompilesClean`, and
  under Native AOT `NativeSqlProjectionScenarios`.

## Decision 3: an expression tree is recognized by the generator, not by a null location

ADR-0006 expected `GetInterceptableLocation` to return `null` for a call inside an expression
tree. With Roslyn 4.14.0 it returns a location. The generator therefore walks the call's operation
parents and reports TORP0047 when the call sits in a lambda or a query clause converted to
`Expression<TDelegate>`; it still reports TORP0047 for a `null` location, and never assumes one
exists (`ProjectionDiagnosticTests`, both TORP0047 rows).

## Decision 4: the diagnostics (TORP0045 to TORP0055)

| Id | Reported when | Blocks |
|---|---|---|
| TORP0045 | the type argument is or contains a type parameter (`T`, `Envelope<T>`, `T[]`, `List<T>`) | yes |
| TORP0046 | `AliasToBean<X>` is referenced without being called (a method group); `nameof` is allowed | yes |
| TORP0047 | the call cannot be intercepted (an expression tree, or no interceptable location) | yes |
| TORP0048 | the generated `file` type cannot name the type or a type argument (`private`/`protected` nested, `file`, or not accessible in this assembly) | yes |
| TORP0049 | the type is abstract | yes |
| TORP0050 | the type has no public constructor | yes |
| TORP0051 | the type passes `where TResult : class` and is not a class with members (interface, delegate, array, `string`, `object`) | yes |
| TORP0052 | more than one candidate constructor, none a record's primary constructor | yes |
| TORP0053 | two members accept the same column name, ignoring case | yes |
| TORP0054 | a member's reference type has no nullable annotation (oblivious) | no |
| TORP0055 | a `required` member is not public with a public setter (possible in an `internal` class) and the constructor lacks `[SetsRequiredMembers]`: the projection fills public members only, and C# would reject the generated initializer (`CS9035`) | yes |

- TORP0045 to TORP0047 name the two ways out, as the run-time `NotSupportedException` does.
- TORP0054 follows TORP0020: reported as an error that a project may lower or suppress, and the
  member then reads NULL as null.
- A blocked call is left as written, so it reaches `Transformers.AliasToBean<T>()`, which throws.
- Rules ADR-0006 did not spell out:
  - a constructor with a `ref` or `out` parameter is not a candidate;
  - a record's primary constructor is recognized only for a record declared in the calling
    compilation (it is found through its declaration syntax; metadata does not mark it). A record
    from another assembly with a second public constructor reports TORP0052. A record with only
    its primary constructor, the usual shared DTO, is unaffected;
  - a public `required` field is initialized like a `required` property, because C# demands it
    (`CS9035`); other fields are not members;
  - a top-level `?` on the type argument (`AliasToBean<Tag?>()`, which already warns `CS8634`) is
    ignored;
  - a second row always makes `UniqueResult()` throw `NonUniqueResultException`: every projected
    row is a new instance, so NHibernate's "same instance" rule never applies.

## Decision 5: packaging, as observed

- `build/Torpor.targets` appends `Torpor.Generated` to `InterceptorsNamespaces`.
  `buildTransitive/Torpor.targets` imports it and adds the generator after
  `ResolveLockFileAnalyzers` when no `Torpor.Generators` analyzer is present.
- **Observed with SDK 11.0.100** (`scripts/test-package-consumers.sh`, run by the CI `build` job):
  - when a package has both folders, NuGet imports `buildTransitive/Torpor.targets` into every
    consumer, a direct one included; `build/Torpor.targets` is reached through that import, and
    alone only by a client that does not know `buildTransitive`;
  - the SDK hands the generator to every consumer, transitive ones included, even under
    `ExcludeAssets="analyzers"`. So on this SDK the fallback target adds nothing in the ordinary
    layouts. The consumer `WithoutSdkAnalyzer` exercises it: it removes the analyzer the SDK
    resolved, as an SDK that honoured the exclusion would, and the target adds the generator back
    (without the target that consumer fails: "received 0 Torpor.Generators analyzers");
  - the target adds the generator even for a reference that excludes analyzer assets, because
    Torpor does not work without it; `TorporEnsureGenerator=false` turns it off;
  - hooking it `AfterTargets="ResolvePackageAssets"` gives two generators, which the consumer test
    catches ("received 2 Torpor.Generators analyzers");
  - without the property, a consumer fails to build with `CS9137`, whose message names the fix.
- Projects of this repository that reference the generator as a project set
  `InterceptorsNamespaces` themselves.

## Not done in this phase

- The same-run benchmark of DTO projection against Dapper, Dapper.AOT, EF Core and NHibernate
  (the phase's Verification Plan) is not written.
- `ISQLQuery<T>` has no `AsyncEnumerable()` yet, for entities or projections.
