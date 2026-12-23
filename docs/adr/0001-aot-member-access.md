# ADR-0001: Member access for hydration under Native AOT

- **Status:** Accepted (option B, chosen by the owner on 2026-12-03)
- **Date:** 2026-12-03
- **Amended by** [ADR-0022](0022-explicit-reference-state.md) (2026-12-10): option B's generated lazy types no longer exist for references; the domain declares its own `Reference<T, TId>`, which the infrastructure generator reads by shape.
- **Amended by** [ADR-0002, "Diagnostics on mapped fields"](0002-mapping-dsl.md#amendment-diagnostics-on-mapped-fields-2026-12-10-revised-2026-12-11) (2026-12-11): the promised `DiagnosticSuppressor` ships in the `Torpor` package's analyzer and suppresses only fields that a mapping of the **same compilation** maps; a domain project built apart from its mappings keeps the diagnostics.
- **Risks addressed:** specification §7 risks 1 and 8
- **Evidence:** `tests/Torpor.Spikes.AotAccess`, with fixtures in
  `tests/Torpor.Spikes.AotAccess.Fixtures`. It runs under JIT (`dotnet test`) and as a Native AOT
  executable (`ci.yml` job `aot-spikes`).
- **Environment verified:** SDK 11.0.100 building `net10.0`, runtime Microsoft.NETCore.App 10.0.15,
  RID `osx-arm64` locally and `linux-x64` in CI. `net11.0` was **not** exercised; the AOT suites are
  single-TFM (`net10.0`) by convention.
  *(Since 2026-12-23 the Npgsql AOT suite also publishes and runs on `net11.0`; the AOT spikes stay
  on `net10.0`.)*

## Context

Generated infrastructure code must create entities and write their state without running domain
rules (spec §2.2). It must also fill lazy-reference fields that load themselves on first access
(spec §2.3). The specification assumed the lazy reference would be an **internal** struct generated
into each domain assembly, reached from the infrastructure through `[UnsafeAccessor]` and
`[UnsafeAccessorType]`.

## Findings

Every row holds under both JIT and Native AOT, with 0 IL warnings.

### Supported shapes

| Shape | Works | Test |
|---|---|---|
| Private parameterless constructor of a `sealed` entity | Yes | `CreatesEntityThroughPrivateConstructor` |
| Write to a `readonly` field | Yes | `WritesReadonlyField` |
| Write to an `init`-only auto-property (`<Name>k__BackingField`) | Yes | `WritesInitOnlyPropertyBackingField` |
| Write state that a business method would reject (rules bypassed) | Yes | `HydratedStateBypassesBusinessRules` |
| Private constructor of a value object (`readonly record struct`), no re-validation | Yes | `RebuildsValueObjectWithoutRevalidating` |
| Replace a private `IList<T>` field (the future `PersistentBag<T>`) | Yes | `ReplacesCollectionField` |
| Field of a generic entity closed over a reference type and over a value type (accessors on a generic class) | Yes | `WritesFieldOfGenericEntityOverReferenceType`, `...OverValueType` |
| Private fields of a **generic base class in another assembly**, accessor declared on the base type | Yes | `WritesBaseClassFieldsThroughDeclaringType` |
| Same base-class field, accessor declared on the **derived** type | **No**: `MissingFieldException` | `CannotReachBaseClassFieldThroughDerivedType` |

### `UnsafeAccessorType` limits

| Shape | Works | Test |
|---|---|---|
| Control: `UnsafeAccessorType` on a constructor of an internal class | Yes | `ResolvesInternalTypeWhereSupported` |
| Field whose type is an internal **struct** of another assembly (the §2.3 design) | **No**: `NotSupportedException` | `CannotReachFieldOfInternalStructType` |
| Option D: field whose type is an internal **class** of another assembly | **No**: `NotSupportedException` | `CannotReachFieldOfInternalClassType` |

The control test uses the same attribute and the same type-name string as option D, so the two
negative rows fail because of the field shape, not because of a typo. The root cause is the
inaccessible **field type**: value types are not supported, and a `ref object` cannot stand for a
field of another reference type (no byref variance). The exception messages are only specific
under JIT, so the tests assert the exception type:

| Case | JIT message | Native AOT message |
|---|---|---|
| Internal struct | `ValueTypes are not supported with UnsafeAccessorTypeAttribute.` | `Specified method is not supported.` |
| Internal class | `Invalid usage of UnsafeAccessorTypeAttribute.` | `Specified method is not supported.` |
| Base field through derived type | `Field not found: 'Torpor.Spikes.Shipping.Shipment._version'.` | `Field not found: '_version'.` |

### Lazy references with a loader (options B and C)

Both options were built with the same minimal `LazyRef<T, TId>`. It holds the cached value, the
foreign key as `TId`, and the loader as a **BCL delegate** `Func<TId, T>?`, and it loads on first
access. The session creates one delegate per mapped reference and hands the same instance to every
entity, so hydration does not allocate a delegate per entity. A first draft used a loader interface
(`IReferenceLoader<T, TId>`). The delegate replaced it, so neither option puts a Torpor port in the
domain. The infrastructure writes the private fields `_value`, `_id` and `_loader` through
`[UnsafeAccessor]`, so neither option needs a public mutation API.

| Behaviour | B | C | Tests |
|---|---|---|---|
| Foreign key readable without loading; loads once; cached afterwards | Yes | Yes | `OptionBLoadsOnFirstAccessOnly`, `OptionCLoadsOnFirstAccessOnly` |
| Eagerly fetched value written directly (no loader call) | Not tested (same field shape as C) | Yes | `OptionCAcceptsEagerlyFetchedValue` |
| Load plus cached read allocate **0 bytes** (value-type id, no boxing) | Yes | Yes | `OptionBLoadsWithoutAllocating`, `OptionCLoadsWithoutAllocating` |
| Two domain assemblies, each with its own generated type | Yes, when each uses **its own namespace** | n/a (one shared type) | `OptionBCoexistsAcrossDomainAssemblies` |
| A lazy field declared `readonly` reloads on **every** access | Yes (same struct) | Yes | `ReadonlyFieldReloadsOnEveryAccess` |

**`readonly` lazy fields are a silent N+1.** The `Value` getter mutates the struct. On a
`readonly` field, C# runs it on a defensive copy, so the cache is lost after every read. Hydration
still works, because the `ref` write ignores `readonly`, so nothing fails. IDE0044 suggests exactly
that `readonly`. Suppressing IDE0044 for lazy fields is therefore **required**, and the generator
must report a compile-time error on a `readonly` lazy field.

**CS0433 with option B.** If two domain assemblies generate the same fully qualified name, any
project that references both fails to compile. Reproduce it with two class libraries that each
declare `namespace Generated; public struct LazyRef<T> { }`, plus a third library that references
both and uses `Generated.LazyRef<int>`. `dotnet build` then fails with
`error CS0433: The type 'LazyRef<T>' exists in both 'DupA, ...' and 'DupB, ...'` (verified on SDK
11.0.100). Option B must therefore generate into the domain assembly's own namespace.

### Other findings

1. **Compiler diagnostics on ORM-written fields.** Fields written only by the ORM are reported as
   never assigned (CS0649) and as candidates for `readonly` (IDE0044). With warnings as errors the
   build fails. This happens in the user's domain **and** in Torpor's own lazy struct (the option C
   stand-in needed the same `NoWarn`). Whatever the option, Torpor must ship a Roslyn
   `DiagnosticSuppressor` for mapped fields. (Shipped as `MappedFieldSuppressor`, same compilation
   only: see the ADR-0002 amendment "Diagnostics on mapped fields".)
2. **Domain requirements for hydration.**
   - Every mapped entity needs a parameterless constructor; it may be private.
   - A base class needs a parameterless constructor reachable from the derived class (`protected`).
   - The generator must declare each field accessor on the type that **declares** the field,
     walking the hierarchy across assemblies.
3. **Value-object defaults during hydration.** The private constructor leaves value-object fields at
   `default(T)`, which the domain rules treat as invalid. Hydration must write every mapped field
   before the entity becomes visible to user code. The generator owns that invariant.

## Options

| | A. Internal + `InternalsVisibleTo` | B. Public types generated into each domain assembly | C. Public types in a tiny runtime package | D. Internal class via `UnsafeAccessorType` | E. Flattened BCL fields |
|---|---|---|---|---|---|
| Works under AOT | Yes | Yes | Yes | **No** | Mechanically yes (see below) |
| Domain references | Nothing new | `Torpor.Domain`, analyzer only (no runtime DLL) | `Torpor.Domain`, the **same package**, now also shipping a runtime DLL | — | `Torpor.Domain`, analyzer only |
| Torpor-shaped public types in the domain | None (internal) | `LazyRef<T, TId>` (and `LazyValue<T>`), generated into the domain | Torpor's `LazyRef<T, TId>` (and `LazyValue<T>`) | — | None (fields typed with BCL types) |
| Torpor ports (interfaces) in the domain | None | None (loader is `Func<TId, T>`) | None (loader is `Func<TId, T>`) | — | None |
| Domain names the infrastructure | **Yes** (IVT exposes *all* internals) | No | No | — | No |
| Lazy-loading code | Per assembly | One template, emitted per assembly | Written once | — | Emitted per property |
| Private field names the infrastructure depends on | Yes | Yes, from the template version in the **domain's** analyzer | Yes, from the **runtime package** version (may arrive transitively) | — | Yes |
| Several domain assemblies | Distinct types | Distinct types, one namespace each (CS0433 otherwise) | One shared type | — | No types |
| Spec §2 ("no infrastructure packages, no public Torpor interfaces") | Partly (names the infrastructure) | Partly: no runtime DLL, but public generated types | No: a runtime DLL **and** public Torpor types | — | Yes |

Both B and C fail the same way when the domain and the infrastructure were built with different
versions: `MissingFieldException` at run time. They differ in whether that mismatch can be
**prevented**:

- **C:** the field layout comes from one package that NuGet unifies across the application. If the
  `Torpor` package depends on the exact version of `Torpor.Domain`, a mismatch is impossible by
  construction.
- **B:** the layout is frozen into each domain assembly when it compiles. Assemblies built with
  different analyzer versions can coexist in one application, for example a domain shipped
  precompiled as a NuGet package by another team. The mismatch can only be **detected**: the
  infrastructure generator reads each assembly's lazy type from metadata, reports a compile-time
  diagnostic if the layout is unknown, and must handle every supported layout that is present.

Option E is the `partial`-property sugar of spec §2.3 taken to the end. Instead of a struct, the
generator emits the value, the key and the loader delegate as three private fields and writes the
property body. It is covered mechanically by the shapes above, since it only uses private fields of
BCL types. It was not built here because it depends on the mapping DSL and on the `partial`
property generator, so it belongs to ADR-0002 (Phase 2). Its costs are a heavier generator and no
support for properties with hand-written getters.

## Decision

The decision covers where every lazy type of spec §2.3 lives (`LazyRef<T, TId>` and `LazyValue<T>`).
Only `LazyRef<T, TId>` was tested. `LazyValue<T>` has no foreign key: its loader needs the owner's
key and probably a different signature. That signature is pending for ADR-0002 / Phase 2.

**Rejected:**

- The original §2.3 design (an internal struct reached through `UnsafeAccessorType`) and option D:
  the runtime does not support them.
- Option A: it couples the domain to the infrastructure assembly name and opens every internal
  member to it.

**B and C are now technically equivalent.** With the delegate loader, both:

- work under JIT and Native AOT;
- allocate nothing;
- have no Torpor port in the domain;
- have the same version-mismatch failure mode (`MissingFieldException`), though only C can prevent it;
- relax spec §2 (public Torpor-shaped types in the domain).

The real difference:

| | B | C |
|---|---|---|
| Runtime DLL in the domain | No | Yes: one more DLL in the `Torpor.Domain` package the domain already references (data structures only) |
| Lazy types | One per domain assembly, in its own namespace | One shared type |
| Version mismatch | Detectable only; several layouts may coexist (precompiled domain packages) | Preventable (exact package dependency) |
| Template fix | Rebuild every domain assembly, including precompiled ones published by others | Update one package |
| Generator | Emits the lazy types into the domain too | Only emits accessors |

**Chosen: option B** (the owner's decision; it was the slight recommendation). It is the spec's own §2.3 design with `internal` changed to
`public`, and the domain needs the Torpor analyzer package anyway, for the generator and the
`DiagnosticSuppressor`. B therefore adds no DLL. Its real cost is that version mismatches can
only be detected, not prevented. If domains will be shared as precompiled packages, that cost
favours C. If the owner prefers one shared type and a
simpler generator, C is equally sound. In both cases, §2 must be reworded to "no infrastructure
packages; generated or data-only public lazy types are allowed".

For option B, the generated types go in `<RootNamespace>.LazyLoading`. This is a technical grouping
below the first level, which the coding rules normally reject. The exception is deliberate: it is
code that Torpor generates into the user's domain, and it must not collide with the user's business
namespaces. Mark the types `[EditorBrowsable(Never)]`.

The owner chose B: domains do not reference a Torpor runtime DLL. Precompiled domain packages
remain possible; the infrastructure generator then detects and handles their lazy-type layouts. Option E is decided later, in ADR-0002, as sugar on top of the chosen option.

## Consequences

- Spec §2, §2.3 and §6 are updated: public lazy types generated into `<RootNamespace>.LazyLoading`,
  loader as a BCL delegate, `Torpor.Domain` stays analyzer-only.
- Spec risks 1 and 8 are resolved by this ADR (§7).
- The supported shapes for generated hydration are the "Yes" rows above. The Phase 2 generator
  emits exactly those accessor forms, declares accessors on the declaring type, and writes every
  mapped field during hydration.
- The generator reports an error for a `readonly` lazy field and a diagnostic when a lazy type's
  field layout does not match the expected shape.
- Every loader delegate captures the session, so a hydrated entity keeps its session alive, and
  accessing an unloaded reference after the session is disposed fails. The lifetime and the
  behaviour after disposal are defined together with `ISession` (Phase 3).
- Torpor ships a `DiagnosticSuppressor` for mapped fields (CS0649, IDE0044) whatever the option.
  Shipped by the ADR-0002 amendment "Diagnostics on mapped fields", which narrows it to mappings
  in the same compilation as the domain and adds CS0169, CS0414, IDE0051 and IDE0052.
- Deviation from the plan: the fixtures live in `tests/Torpor.Spikes.AotAccess.Fixtures` and not in
  `samples/Ordering`. The fixtures contain deliberately broken shapes (options A and D, the internal
  struct, the `readonly` lazy field). `samples/Ordering` will be a clean domain, created in Phase 2
  with the option chosen here.
