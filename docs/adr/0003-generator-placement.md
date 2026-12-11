# ADR-0003: Where the generator runs and what it can see

- **Status:** Accepted (2026-12-03)
- **Amended by** [ADR-0022](0022-explicit-reference-state.md) (2026-12-10): the separate domain generator (`Torpor.Domain`) is removed; the infrastructure generator reads the domain's public shape only. The `partial`-property sugar (ADR-0001 option E) that the Consequences placed in `Torpor.Domain` closes with it and would need a new decision.
- **Risks addressed:** specification §7 risks 3 and 4
- **Evidence:**
  - `ReferenceAssemblyVisibilityTests`;
  - the `csc` command line of this repository's build;
  - a scratch Roslyn 5.0 experiment (results below).

## Context

The mapping generator runs in the compilation that contains the mappings. It must know the shape of
domain types that live in another project.

## Findings

1. **MSBuild compiles a referencing project against the reference assembly** of a project
   reference. This repository's build passes
   `/reference:…/Torpor.Spikes.Ordering/obj/Release/net10.0/ref/Torpor.Spikes.Ordering.dll`.
2. **Reference assemblies keep only some private members.** Class private fields, private
   constructors and auto-property backing fields are stripped. Struct fields are kept, because they
   are needed for layout.
3. **Roslyn hides private members of metadata by default.** With the default
   `MetadataImportOptions.Public`, even a full assembly exposes no private members to the
   compilation. A generator cannot change how the compiler host imports metadata.
4. **Method bodies are not in metadata.** Even with full import, the generator cannot tell that
   `Status => _status` reads `_status`.

| Assembly / import | Private class fields visible | Struct fields visible |
|---|---|---|
| full, `Public` (default) | No | Yes |
| full, `All` | Yes | Yes |
| reference, `Public` | No | Yes |
| reference, `All` | No | Yes |

## Decision

- Mappings and the mapping generator live in the **infrastructure** project. The generator ships
  inside the `Torpor` package (`analyzers/dotnet/cs/Torpor.Generators.dll`). There is no separate
  generator package, and the package has no dependencies.
- The generator verifies only what metadata shows: public members, type relationships and struct
  fields. Private class members are declared in the mapping by name and type and verified at
  startup (ADR-0002).
- `Torpor.Domain` (ADR-0001, option B) is a **separate** generator. It runs in the domain
  compilation and emits the lazy types there. The infrastructure generator sees them only as
  metadata (risk 4). The two never need to see each other's output in the same compilation.
- **Interceptors (risk 3)** are per compilation. Projects that call query APIs must reference the
  `Torpor` package so its generator runs there too. Packaging the generator inside `Torpor` makes
  that automatic for any project that uses the API. Nothing about interceptors was built yet;
  their placement is confirmed when queries arrive.

## Consequences

- Generated code depends on the field names and types written in mappings. `Verify()` turns
  drift into a startup failure, and a test calling `Verify()` for every mapping catches it in CI.
- The `partial`-property sugar and option E of ADR-0001 cannot rely on the infrastructure
  generator: they belong to `Torpor.Domain`.
- If Roslyn or MSBuild ever let a generator import private members (or a domain opts out of
  reference assemblies), compile-time checks for fields become possible. The DSL would not change.
