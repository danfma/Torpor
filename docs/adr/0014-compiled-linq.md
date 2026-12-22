# ADR-0014: Compiled LINQ onto criteria

- **Status:** Deferred (2026-12-07, owner decision). The stable C# interceptor API replaces only the
  call target; captured values cannot reach generated code without expression trees, closure
  reflection or compiler-internal names (see Context and Decision 6). The descriptor criteria of
  ADR-0011 stay the supported query surface until C# offers argument or body interception. The
  architecture review's notes (single mapping model for same- and cross-assembly call sites, manifest
  encoded on the generated descriptors, extension methods instead of `ICriteria` members, getter
  name+type matching, `!`/`?.` on references, first-interceptor packaging) apply if this is resumed.
  Alternatives presented and not chosen: explicit state (`Where(status, static (o, s) => o.Status == s)`),
  EF Core-style closure access through `[UnsafeAccessor]`, an explicit code fix.
- **Note** ([ADR-0038](0038-compiled-linq-queries.md), 2026-12-22): still deferred, until the `[Query]` text
  language of ADR-0023 works. If it is reopened, the mechanism is a template method, not the lambda
  overloads designed below.
- **Scope:** Phase 8 of `plans/developer-journey-8020.md`.
- **Builds on:** ADR-0003 (generation in the compilation that owns a call site), ADR-0006
  (interceptors, generated-code placement and Native AOT constraints), ADR-0008 (foreign-key
  references), and ADR-0011 (generated column descriptors and the criteria runtime).
- **Date:** 2026-12-07.

## Context

ADR-0011 deliberately made criteria the executable query model. It gives a PostgreSQL worker typed
predicates, ordering, paging and tracked results without reflection or expression trees. Its explicit
surface is appropriate inside a persistence adapter, but the common query is more naturally written:

```csharp
var orders = session
    .Query<Order>()
    .Where(order => order.Status == status)
    .OrderBy(order => order.Number)
    .Skip(offset)
    .Take(limit)
    .List();
```

Phase 8 is not a second query provider. It is build-time syntax sugar over Phase 5: supported lambdas
must become the same `Column` operations, `Restrictions`, `Order`, immutable `CriteriaDefinition`, SQL
AST and execution path as hand-written criteria. In particular, Native AOT rules out compiling or
interpreting `Expression<T>` at run time, and an unsupported expression must never become client-side
filtering.

There is one unresolved compiler constraint behind the Proposed status. The stable C# interceptor
form used by SDK 11.0.100 replaces an invocation target and requires a compatible signature; it does
not rewrite the lowering of an argument. A `Func<TEntity, bool>` lambda has already become a delegate,
and an `Expression<Func<TEntity, bool>>` lambda has already become an expression-tree object, before
the replacement method receives it. Generated code in another file cannot name a call site's locals,
and inspecting a delegate closure would require reflection over compiler-generated implementation
details. Consequently, the intended source shape, captured values and the strict no-expression-tree
rule cannot all be delivered by a plain `Where(Func<...>)` or `Where(Expression<Func<...>>)`
interceptor with the currently verified compiler API. Decision 6 makes resolving this a gate rather
than hiding it behind a run-time fallback.

## Decision 1: one criteria surface, with compile-time-only lambda overloads

The intended public surface adds lambda overloads to the same immutable `ICriteria<TEntity>` returned
by `session.Query<TEntity>()`:

```csharp
ICriteria<TEntity> Where(Func<TEntity, bool> predicate);
ICriteria<TEntity> OrderBy<TValue>(Func<TEntity, TValue> member);
ICriteria<TEntity> OrderByDescending<TValue>(Func<TEntity, TValue> member);
```

`Skip`, `Take`, `List`, `UniqueResult`, `Count` and their asynchronous forms remain exactly the
ADR-0011 methods. There is no `ILinqCriteria`, `IQueryable<TEntity>`, `AsCompiledQuery`, or second
session entry point. Criteria and compiled LINQ therefore compose in either order and preserve the
same immutability, reuse, flush, tracking and result semantics.

The overloads are compile-time-only markers. Their unintercepted bodies throw `NotSupportedException`
before opening a connection, creating a command, flushing, enumerating an entity or invoking the
delegate. The message says that the call must be translated by Torpor.Generators and directs the user
to the descriptor criteria form. They must never evaluate the predicate in memory. The final delegate
shape is conditional on Decision 6's compiler probe; `Expression<T>` is not an acceptable substitute.

This keeps the user's entry point from the plan while retaining one executable query model. A
separate entry point would make mixed criteria/lambda composition awkward and would duplicate the
terminal contract merely to signal a generator feature.

## Decision 2: the 80/20 translation subset

Translation is structural and checked against Roslyn operations. Parentheses may alter grouping but
not the supported set.

| Source form | Criteria form |
|---|---|
| `member == value`, `!=`, `<`, `<=`, `>`, `>=` | `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge` |
| `left && right`, `left || right`, `!term` | `Restrictions.And`, `Or`, `Not` |
| `member == null`, `member != null` (either operand order) | `IsNull`, `IsNotNull` |
| `values.Contains(member)` | `member.In(values)`; the collection is snapshotted as criteria does |
| `member.StartsWith(value)` | `member.Like(Escape(value) + "%")` |
| `member.EndsWith(value)` | `member.Like("%" + Escape(value))` |
| `member.Contains(value)` for a string | `member.Like("%" + Escape(value) + "%")` |
| `OrderBy(x => x.Member)` | `OrderBy(column)` |
| `OrderByDescending(x => x.Member)` | `OrderBy(column.Desc())` |

String translation is available only when the mapped descriptor is a `TextColumn`. Torpor escapes
`%`, `_` and PostgreSQL's default LIKE escape character in the argument before passing the completed
pattern to the existing raw `TextColumn.Like(pattern)` call; otherwise `StartsWith("a%b")` would not
have CLR prefix semantics. It remains case-sensitive and uses the database collation. The explicit
criteria API stays raw and unchanged; its equivalent test supplies the same escaped pattern.

The non-member operand may be a literal, a parameter, a captured local, or a chain of captured
field/property reads that is independent of the lambda parameter. It is evaluated once when the
query is composed, then passed to the same descriptor binder and snapshot rules as explicit criteria.
Evaluation order is source order, left to right. The collection form accepts arrays and values whose
compile-time type implements `IEnumerable<TValue>`; null collections and null elements fail before
I/O rather than changing SQL semantics.

Single-column value objects compare as their domain type, including captured constants, and use the
descriptor's column-local converter. Component value objects may be addressed by mapped leaves, for
example `order.Total.Amount`; whole-component equality and ordering are outside the first subset
because ADR-0011 has no whole-component descriptor or binder. Relational operators are accepted only
when the corresponding descriptor operation type-checks.

Out of scope: arbitrary method calls; user-defined operator bodies whose operation is not one of the
listed forms; projections (`Select`); joins, aliases, subqueries and aggregates; navigation beyond a
many-to-one foreign-key identifier; collection navigation; entity or column-to-column comparisons;
conditional/coalesce expressions; arithmetic; invocation of another lambda; `StringComparison`
overloads; case-insensitive matching; and ordering by a computed expression. Adding one requires an
ADR amendment and criteria/AST support first, not a special LINQ execution path.

## Decision 3: resolve domain members through mapping-generated metadata

The lambda names domain properties or getters, while ADR-0011 descriptors are named from the mapped
field. Physical SQL names are never used for source-member matching. The mapping compilation extends
the `MappingReader` model with an emitted, generated-only member-resolution manifest. Each entry
contains the entity CLR identity, the mapped logical path, descriptor container/member, domain value
type, and member kind. It is emitted from the same `EntityMap`, `MemberMap.CriteriaNameOf` and physical
ordinal that produce `<Entity>Columns`; it is not independently inferred by the calling compilation.

The calling-compilation generator reads that manifest from referenced mapping assemblies and resolves:

- a mapped auto-property, including a `field` keyword-backed property, by its property symbol;
- a private field exposed by the conventional getter of the same normalized name (`_status` becomes
  `Status`), to the descriptor produced from that field;
- a component leaf such as `order.Total.Amount` to the flattened `OrderColumns.TotalAmount` entry;
- `order.CustomerId` and `order.Customer.Id` to the same `OrderColumns.CustomerId` foreign-key
  descriptor. Recognising the latter is syntactic only and never evaluates `Customer`, so it does not
  lazy-load. The terminal member must be the mapped target identifier;
- inherited mapped fields only through the logical name and declaring-type information already held
  by `MemberMap`.

An arbitrary getter whose name does not match the mapped logical member is not guessed to read a
private field. The user writes explicit descriptor criteria, or maps a property. Two candidate paths,
a computed getter, an unmapped property, a whole component, or navigation past the target identifier
is a build error at the member access. This is stricter than accepting a same-typed property and
silently querying the wrong column.

The manifest contains no values, SQL, delegates or reflection names and creates no run-time registry.
Descriptor types stay in the mapping assembly, where converters and the cached `EntityShape` already
live. Generated call-site code names those public descriptors directly. If a required descriptor is
internal because the entity or exposed value type is internal to another assembly, translation is
rejected with a diagnostic; visibility is not bypassed.

## Decision 4: translation failures are compiler errors

Both analyzer release files currently top out at TORP0040 (`Torpor.Generators`) and TORP0032
(`Torpor.Domain`). Compiled LINQ diagnostics therefore begin at TORP0041 and are emitted by
Torpor.Generators in category `Torpor.Query`, severity Error:

| Id | Location | Rule |
|---|---|---|
| TORP0041 | the smallest unsupported operation | The predicate or ordering expression is outside Decision 2; the message names the construct and shows the descriptor-criteria escape hatch |
| TORP0042 | the member access | The domain member/path cannot be resolved uniquely to accessible mapping metadata under Decision 3 |
| TORP0043 | the lambda or invocation | The call site cannot be intercepted or safely lowered: no interceptable location, dynamic binding, a method group, an expression-tree context, open entity/value type, or unavailable mapping manifest |

Diagnostics point into user source, not the generated interceptor. A lambda containing several
unsupported operations reports each independently when that remains useful; TORP0043 suppresses
translation diagnostics that depend on an unavailable call-site model.

No warning-and-fallback mode exists. If a diagnostic is suppressed or stale generated output causes
an untranslated marker call to reach run time, the marker throws the `NotSupportedException` from
Decision 1. There is no delegate invocation and no client-side filtering, ordering or paging.

## Decision 5: generated criteria, values and ordering

For a successfully translated call, generated code constructs precisely the criterion tree an
explicit user would construct from `<Entity>Columns`, `Restrictions` and `Order`. It then calls the
existing non-lambda `Where(Criterion<TEntity>)` or `OrderBy(Order<TEntity>)` overload. It neither
constructs a parallel query description nor emits SQL.

Captured values stay execution values, not generated literals baked into shared static state. Each
query composition snapshots them under ADR-0011's rules. The generated path therefore preserves
converter selection, parameter order, empty `IN`, immutable branching, render caching and tenant
filter insertion. A generated static field may cache only capture-free structural artifacts whose
equivalent criteria object is itself safe to share; it must not retain a session, closure or query
argument.

Repeated `Where` remains AND. Ordering calls append independent keys. `Skip` and `Take` keep their
replace-slot semantics. Compiled LINQ adds no LINQ-to-Objects semantics that differ from criteria or
SQL three-valued logic.

## Decision 6: interceptor placement and the compiler-mechanics gate

Interceptors must be emitted in the compilation containing the invocation. Emitting one beside a
mapping cannot intercept an application or repository source file compiled later. The mapping
assembly supplies descriptors and the manifest; the generator instance running in the caller finds
the call site and emits its replacement.

Generated interceptor holders are `file` types in `Torpor.Generated`, as ADR-0006 requires. The
Torpor package's `build/Torpor.targets` and `buildTransitive/Torpor.targets` append that namespace to
`InterceptorsNamespaces`; they do not rely on the consuming project to opt in or preserve a property
value. The generator uses the stable `InterceptsLocationAttribute` representation and
`CSharpExtensions.GetInterceptableLocation` provided by the repository's SDK/Roslyn combination,
rather than constructing file/line attributes or depending on experimental syntax. One generated
replacement may carry multiple locations only when its exact constructed signature, nullability and
lowered body are identical.

The incremental pipeline separates and value-keys:

1. mapping manifests by referenced assembly identity and manifest content;
2. candidate marker invocations by interceptable location and semantic operation;
3. translated criteria plans by entity, descriptor paths, operation shape and static types; and
4. emission by exact interceptor signature and translated plan.

Edits to an unrelated method or mapping must not re-emit every interceptor. Cancellation is observed
while reading operations and manifests. Generated names do not depend on traversal order.

**Implementation gate:** before adding the lambda overloads, Phase 8 must check in a minimal compiler
probe proving that the pinned stable interceptor API can pass every captured value to generated
criteria code without constructing an expression tree, reflecting over a closure, parsing source at
run time, or changing the source call shape. The probe must cover a local, a method parameter, a
captured property, an `IN` collection and separate predicate/order calls. The currently verified
target-replacement semantics do not establish that capability.

If the probe fails, as the current semantics indicate, Torpor does **not** ship a misleading lambda
API. The recommendation is to keep descriptor criteria as the supported surface and defer this ADR
until C# offers argument/body interception or a compile-time source-rewrite facility. An analyzer
code fix that visibly rewrites a lambda to criteria may be explored separately, but it is not the
transparent compiled LINQ promised here. `Expression<T>` compilation, closure reflection, generated
access to compiler display classes and client evaluation are rejected alternatives.

## Decision 7: verification required before acceptance

Acceptance requires tests written red first for every supported form in Decision 2 and every
diagnostic in Decision 4. For each supported predicate, logical operator, null check, `IN`, string
operation and ordering direction, a test builds both the lambda query and its explicit criteria
equivalent and asserts byte-identical SQL and the same ordered parameter values/types. Grouping,
escaping and value-object conversion receive dedicated PostgreSQL scenarios, not only golden text.

Member-resolution tests cover private-field conventional getters, mapped auto-properties including
`field`-backed properties, component leaves, nullable and non-null many-to-one identifiers through
both `CustomerId` and `Customer.Id`, inaccessible metadata, ambiguous names and forbidden navigation.
Incremental-generator tests prove unchanged plans are cached. Packed-package tests prove the generator
and `InterceptorsNamespaces` reach direct, adapter-only and transitive consumers, following ADR-0006.

The Ordering sample replaces one explicit Draft-order predicate and order with the compiled form while
keeping the domain port and criteria execution underneath. The shared JIT/AOT scenario proves tracked
identity, paging and conversion semantics. `scripts/test-npgsql-aot.sh` must exit 0 with zero IL
warnings, and generated output must contain no `System.Linq.Expressions`, reflection, dynamic code or
trimming suppressions.

## Deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| LINQ implementation | Runtime expression-tree query provider | Compile-time lowering to criteria | Native AOT and deterministic diagnostics |
| Unsupported expression | Provider exception, sometimes at execution | Build error at the source operation | No late SQL/client ambiguity |
| Client evaluation | Provider/version dependent | Never | Paging, tracking and database semantics must not change silently |
| Query surface | Separate `IQueryable<T>` LINQ provider | Lambda overloads on immutable `ICriteria<T>` | One executable model and composable explicit criteria |
| Navigation | Rich provider translation | Foreign-key identifier only | Phase 8's 80/20 scope; no join AST |
| String matching | Provider LINQ translation | Escaped LIKE preserving Starts/Ends/Contains wildcard semantics | Explicit SQL contract |

## Consequences

- Explicit criteria remains the semantic and execution authority. A future compiled-LINQ bug can be
  isolated by comparing the generated criteria call with hand-written criteria.
- The mapping package gains a generated-only member manifest, and its shape becomes part of the
  generator/runtime package version contract. It is compile-time metadata, not a public application
  API or run-time registry.
- Adding marker overloads to `ICriteria<TEntity>` breaks third-party implementations. If Decision 6's
  gate passes, the implementation commit is `feat!:` and the public break is called out. No overload
  is added while the ADR remains blocked.
- Calls compile only where Torpor.Generators runs and can see mapping metadata. A missing generator is
  loud at build time when analyzers run, and loud before I/O at run time if diagnostics were suppressed.
- Query composition may allocate the same criteria leaves and captured-value snapshots as explicit
  criteria. This ADR makes no allocation or throughput superiority claim; "compiled" means translated
  at build time, not globally cached.
- The proposed source experience remains unavailable until the compiler-mechanics gate is satisfied.
  This is preferable to an API that appears AOT-safe but constructs expression trees or reflects over
  closures.

## Open questions and recommendations

1. **Can stable interceptors transport captures?** Recommendation: run Decision 6's checked-in probe
   first. On the currently understood target-replacement model, treat failure as expected and defer;
   do not weaken Native AOT or the source shape to force the phase through.
2. **Should a source-rewriting analyzer/code fix ship if the probe fails?** Recommendation: prototype
   it only as an explicit developer action that leaves descriptor criteria in source. Do not call it
   compiled LINQ and do not make builds mutate source.
3. **Whole-component equality.** Recommendation: defer until criteria has a generated component
   criterion/binder in the mapping assembly; then lower equality to all leaves and define inequality
   and NULL semantics in that criteria ADR first.
4. **Arbitrary getter aliases.** Recommendation: require an explicit mapping alias in a future DSL
   rather than inspect method bodies or guess by type. Conventional same-name getters cover the 80/20.
5. **String escaping API.** Recommendation: add a dedicated criteria/AST match-mode primitive before
   implementing string translation, so compiled LINQ does not build provider-specific patterns on a
   path explicit criteria cannot express identically.
6. **Compiled-query delegates accepting parameters.** Recommendation: defer. Captured parameters on
   ordinary criteria composition cover the first use case; reusable precompiled delegates need an
   explicit lifetime/cache design and must not retain sessions.
