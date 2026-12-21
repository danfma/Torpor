# ADR-0022: A many-to-one reference whose load state is explicit in the domain

- **Status:** Accepted (2026-12-10; every open question takes its recommended default, see "Owner decisions (2026-12-10)") and implemented in five slices (the pull request is added at merge). Revised on 2026-12-08 after the owner's first answers (see "Owner decisions").
- **Date:** 2026-12-08
- **Replaces** `LazyRef<T, TId>` and the `Torpor.Domain` package (owner decision). **Amends** [ADR-0008](0008-many-to-one.md) (Decisions 2, 3, 4, 5, 7 and 9; Open questions 2, 3, 7 and 8), [ADR-0017](0017-fetch-strategies.md) (Decision 4's reference half, the amended loader; Decision 5's reference half; Decision 6's `ReferenceKeyReader`; Amendment 2's unconfirmed "readable after dispose"), [ADR-0009](0009-one-to-many.md) (Decision 4: the "set both sides" check reads the child's reference through its public shape), [ADR-0019](0019-unidirectional-one-to-many.md) (Open question 1), [ADR-0001](0001-aot-member-access.md) (option B's generated lazy types) and [ADR-0003](0003-generator-placement.md) (the separate domain generator). `ManyToOneEdge`, `AssociationLoaders`, the generated persistence and `ISession` change, and every domain that holds a `LazyRef` changes: the commits are marked `!`.
- **Amended by** [ADR-0026](0026-composite-keys.md) (2026-12-11): `ManyToOneEdge.Reference` and
  `KeyOnly` take `KeyColumns`; a composite reference is generated on this model. Issue #96
  (2026-12-21) lifted the catalog refusal of a full reference to a composite-key target.
- **Why now:** the owner (2026-12-08): "A filha referenciar o pai por uma chave escalar é algo que sempre me incomodou no EF, pois força uma propriedade no domínio para satisfazer um problema do EF (intromissão indireta) … Se quisermos deixar mais explícito, eu geraria alguns tipos imutáveis como union ou closed types, onde teríamos explicitamente no domínio a ideia de que uma referência ou coleção pode estar num estado diferente do estado normal em memória (Unloaded, Empty, Loaded, etc...; algo assim). Estaríamos forçando uma decisão no domínio também, mas me parece algo mais correto do que uma propriedade artificial que pode, inclusive, ficar em dessincronia com o ID da associação, se ambas forem definidas." And the first user's rule: its domain assemblies reference no Torpor package, analyzers included (ADR-0019, "Why now"), so they cannot hold today's generated `LazyRef`.
- **Evidence:**
  - the code at `9fae5d7` (`origin/main`): `src/Torpor.Domain/LazyLoading/{LazyRefSource,LazyRefGenerator,LazyRefFieldAnalyzer}.cs`, `src/Shared/LazyRefLayout.cs`, `src/Torpor.Generators/Mapping/Reading/{LazyRefs,MappingReader}.cs`, `src/Torpor.Generators/Mapping/Emission/{ReferenceMemberWriter,LazyRefState,CollectionMemberWriter,MappingVerificationWriter}.cs`, `src/Torpor/Sessions/Loading/{AssociationLoaders,IReferenceSource}.cs`, `src/Torpor/Sessions/Associations/{ManyToOneEdge,IAssociationVisitor}.cs`, `src/Torpor/Sessions/Collections/BackReference.cs`, `src/Torpor/Sessions/ISession.cs` (`Initialize`), `samples/Ordering/Ordering.Domain/Orders/{Order,OrderLine}.cs`, `samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0059; TORP0060 is held free for ADR-0017's class-level `BatchSize`, ADR-0019 to ADR-0021 reserve TORP0061 to TORP0067);
  - **a throwaway proof, not committed** (2026-12-08, SDK 11.0.100, macOS arm64), extended for this revision: net11.0 domain assemblies that reference nothing of Torpor and declare the reference by hand (first with the target and key as raw case types, then with named state types and convenience members); a second assembly playing the generated persistence (an `[UnsafeAccessor]` on the private field of a sealed entity, public constructors, `TryGetValue`); a deliberately malformed copy and a behavioural probe; net10.0 domains with and without `[Union]`; a console app run under JIT and published with Native AOT. Its facts are marked **observed (P*n*)** and listed in "What the proof showed". Facts from the C# 15 language reference are marked **documented**; inferences are marked **reasoned**.

## Context

Today a many-to-one is a `LazyRef<T, TId>` field (ADR-0008): a mutable struct that `Torpor.Domain` generates into each domain assembly, holding the key, the cached target and the session's loader. Its `Value` loads synchronously on first access through a delegate that captures the session (ADR-0008, Decision 3). Three consequences follow:

1. **The domain must reference a Torpor analyzer package.** The first user's rule forbids it, so its children cannot point at their parents with a reference (ADR-0019, Open question 1, whose options were a reference always loaded with the child, a scalar key field, or nothing).
2. **The load is invisible.** Reading a property may run a `SELECT` on the calling thread (spec risk 13), and after the session is disposed it throws `LazyInitializationException`. ADR-0017 Decision 4 proposed to make a reference readable after dispose when the closed session still tracks its target; the owner has not confirmed it (Amendment 2).
3. **Two values can disagree.** `Set(entity, id)` takes both because the struct cannot read the target's identifier, so the flush must refuse a mismatch (ADR-0008, Decision 5). The owner's complaint about a scalar key next to a navigation property is the same disagreement in another form.

The owner proposes the opposite of transparency: the domain sees which state a reference is in, and a load is something code asks for. C# 15 (net11.0) brings union types and closed hierarchies, which can say "this field holds the target, or only its key, or nothing" in the type system with exhaustive matching. Torpor's per-row costs were just cut (`docs/benchmarks/0014`, `0015`), so the type must not allocate per entity.

## Owner decisions (2026-12-08)

Answers to the first version of this ADR:

1. **`LazyRef` is replaced**, not kept beside the new type. His follow-up question, "de onde viria o tipo registrado? Seria gerado pelo source-gen, seria baseado em tipos do usuário, convenções?", is answered by Decision 2.
2. **Explicit, named states**: "Eu iria de estados explícitos, já que o C# já possui mecanismo de decomposição e extração de valores internos. No entanto, a parte chata seria ter que forçar o pattern matching em todo uso da variável. Correto, mas trabalhoso. Além disso, como a desreferência seria feita? Através do uso da Session para resolver valores com métodos async? Outra opção que vejo é a possibilidade de definirmos convenções e deixar o usuário escolher o que trabalhar do tipo. Internamente, trataríamos todos os estados, se houver o tipo de destino (case), o sistema usa ele; senão, lança uma exceção." Decision 1 (named states with optional matching), Decision 3 (the readings of "convenções") and Decision 4 (the dereference) answer it.
3. **A dangling key throws** when it is loaded (`ObjectNotFoundException`).
4. **The name is `Initialize`**, not `Load`; to his "seria Initialize ou InitializeAsync?": both, as every session operation is paired (Decision 4).

## Owner decisions (2026-12-10)

The owner accepted the ADRs ("ADRs OK"). Every remaining open question takes its recommended default:

1. **How a loaded value knows its key: K2.** The kernel's own `IIdentified<TId>` constraint on every target entity; `Key` reads `Target.Id`. Torpor's contract never reads `Key`.
2. **No generator writes the type into the user's assembly.** Recognition by shape plus the startup probe; `Torpor.Domain` is removed (slice 1).
3. **A target-only member is not offered.** The DSL has no form for it; a field of the target's type mapped as a full reference fails `Verify()` naming the expected type.
4. **Children read through their owner's collection hold the owner as loaded** (slice 4).
5. **net10.0 domains: both forms are recognized and documented**, the polyfill with `LangVersion` 15 shown in the sample; domains move to net11.0 when they can.
6. **`Target`'s exception names the target type and key**, not the owner and association; it stays a property.
7. **Key-only members (`.KeyOnly()`) are built** (slice 3).

## Decision 1: the type, its named states, and matching made optional

**`Reference<T, TId>`**, a hand-written union in the domain's own code (its shared kernel), a `readonly struct` with the non-boxing access pattern, whose cases are **named state types** that deconstruct:

| State | Case type | Meaning |
|---|---|---|
| no target | `null` contents (`default`) | the foreign key is NULL |
| key only | `Unloaded<TId>(TId Key)` | the row points at that key; the target was not handed to this reference |
| loaded | `Loaded<T>(T Target)` | the target instance |

The documented source (Decision 2 says where it comes from), about 60 lines:

```csharp
namespace Shop.Kernel;

public interface IIdentified<out TId> { TId Id { get; } }        // the kernel's own; Torpor never calls it

public readonly record struct Loaded<T>(T Target) where T : class;
public readonly record struct Unloaded<TId>(TId Key) where TId : notnull;

[Union]
public readonly struct Reference<T, TId> : IUnion
    where T : class, IIdentified<TId>
    where TId : notnull, IEquatable<TId>
{
    private readonly T? _target;
    private readonly TId _key;
    private readonly bool _hasKey;

    public Reference(Loaded<T>? loaded)
    {
        if (loaded is { Target: null }) throw new ArgumentException("A loaded reference needs its target.", nameof(loaded));
        _target = loaded?.Target;
        _key = default!;
    }

    public Reference(Unloaded<TId>? unloaded)
    {
        if (!typeof(TId).IsValueType && unloaded is { Key: null }) throw new ArgumentException("A key-only reference needs its key.", nameof(unloaded));
        _key = unloaded is { } state ? state.Key : default!;
        _hasKey = unloaded.HasValue;
    }

    public static implicit operator Reference<T, TId>(T? target) => new(target is null ? null : new Loaded<T>(target));
    public static implicit operator Reference<T, TId>(TId key) => new(new Unloaded<TId>(key));

    public object? Value => _target is not null ? new Loaded<T>(_target) : _hasKey ? new Unloaded<TId>(_key) : null;
    public bool HasValue => _target is not null || _hasKey;
    public bool TryGetValue(out Loaded<T> value) { value = new Loaded<T>(_target!); return _target is not null; }
    public bool TryGetValue(out Unloaded<TId> value) { value = new Unloaded<TId>(_key); return _hasKey; }

    public bool IsLoaded => _target is not null;
    public T Target => _target ?? throw NotLoaded();
    public T? TargetOrDefault => _target;
    public TId Key => _target is not null ? _target.Id : _hasKey ? _key : throw Empty();

    private InvalidOperationException NotLoaded() => _hasKey
        ? new($"The {typeof(T).Name} '{_key}' is not loaded: initialize the association or fetch it with the query.")
        : Empty();

    private static InvalidOperationException Empty() => new($"The reference to {typeof(T).Name} is empty.");
}
```

**The recommended default for domain code**: write the association by assignment, read it through the convenience members, and match only where the domain must decide per state.

```csharp
public sealed class Order
{
    private Reference<Customer, CustomerId> _customer;                      // default: no customer

    public Reference<Customer, CustomerId> Customer => _customer;

    public void PlaceFor(Customer customer) => _customer = customer;        // loaded
    public void PlaceFor(CustomerId customer) => _customer = customer;      // key only: no load needed
    public void ClearCustomer() => _customer = default;                     // no customer

    public CustomerId? CustomerId => _customer.HasValue ? _customer.Key : null;   // never loads, never throws
    public string ShippingName => _customer.Target.Name;                         // throws if not loaded

    public bool CanShipTo(Address address) => _customer switch                   // where the state matters
    {
        Loaded<Customer>(var customer) => customer.Ships(address),
        Unloaded<CustomerId> => throw new InvalidOperationException("Load the customer before checking the address."),
        null => false,
    };
}
```

### The convenience members, state by state

`Value` is reserved by the union pattern (it is the boxing, `object?` view the language falls back to), so the target is read through **`Target`**.

| Member | no target | key only | loaded |
|---|---|---|---|
| `HasValue` | `false` | `true` | `true` |
| `IsLoaded` | `false` | `false` | `true` |
| `Key` | throws `InvalidOperationException` ("The reference to Customer is empty.") | the key | the target's `Id` |
| `Target` | throws `InvalidOperationException` ("… is empty.") | throws `InvalidOperationException` ("The Customer '<key>' is not loaded: initialize the association or fetch it with the query.") | the target |
| `TargetOrDefault` | `null` | `null` | the target |

- **None of them does I/O.** "Not loaded" is an explicit, synchronous exception, never a `SELECT`; reading never touches the session (Decision 4).
- **The message names the target type and the key, not the owner type or the association.** The struct (32 bytes with a 16-byte key) does not know which entity holds it or under which name; storing either costs bytes or a write per row and reference. The stack trace names the owner's property. Alternative recorded: a method `GetTarget([CallerMemberName] string? member = null)` that names the calling member, at the price of a method where a property reads better (Open question 6).
- **How a loaded value knows its key.** The kernel's own `IIdentified<TId>` constraint lets `Key` read `Target.Id`, so a target the **domain** assigns has its key with no storage and no chance of disagreement. Options considered:

  | Option | How | Cost |
  |---|---|---|
  | **K1** store the key next to the target | `Loaded<T, TId>(T Target, TId Key)`; Torpor writes both; the domain must too | The mismatch of ADR-0008 Decision 5 returns (a flush check is needed again); the domain types the key twice |
  | **K2** a constraint on the kernel's own interface (recommended default) | `where T : IIdentified<TId>`; `Key` reads `Target.Id` | Every target entity implements one interface of the domain's own kernel (many kernels already have an `Entity<TId>` base); Torpor neither knows nor calls it |
  | **K3** no key for a loaded value | `Key` throws when loaded, or the domain reads `Target.Id` itself | No constraint; `Key` stops being "available in every non-empty state" |

  Torpor's contract does not depend on the choice: it reads the written key from the target's mapped identifier (Decision 4), never from `Key`. A domain that rejects K2 drops the constraint and the `Key` member's loaded branch (K3). One risk of K2: an `IIdentified.Id` that is not the mapped identifier (an explicit implementation, a derived id) makes `Key` disagree with the written column; the documented source and the docs say that `Id` must be the mapped identifier. Open question 1.

### Three ways to write the same method, compared

```csharp
// (a) raw case types (the first version of this ADR): case types T and TId
public string ShippingName => _customer switch
{
    Customer customer => customer.Name,
    CustomerId key => throw new InvalidOperationException($"Customer {key} is not loaded."),
    null => throw new InvalidOperationException("The order has no customer."),
};

// (b) named states, matched
public string ShippingName => _customer switch
{
    Loaded<Customer>(var customer) => customer.Name,
    Unloaded<CustomerId>(var key) => throw new InvalidOperationException($"Customer {key} is not loaded."),
    null => throw new InvalidOperationException("The order has no customer."),
};

// (c) named states, convenience members
public string ShippingName => _customer.Target.Name;
```

| | (a) raw | (b) named, `switch` | (c) named, members |
|---|---|---|---|
| Characters typed (non-blank) | 221 | 249 | 48 |
| The compiler checks | every case handled (a missing case is a warning); a missing `null` arm is CS8655 | the same | nothing about the state |
| Can throw at run time | only what the domain throws | only what the domain throws | `InvalidOperationException` from `Target` when key only or empty |
| States named in the code | by their types (`Customer`, `CustomerId`) | literally (`Loaded`, `Unloaded`) | by the member chosen (`Target`, `Key`) |

**Recommendation: (b) and (c) on the same type, (c) the documented default.** (c) is the owner's "deixar o usuário escolher o que trabalhar do tipo": code that has loaded what it needs (an application service after `InitializeAsync` or a fetch) says so in one member access, and a mistake is an immediate, named exception, never I/O. (b) is for the domain rules where each state means something different: there the compiler checks every case. (a) is dropped (the owner prefers named states, and it cannot offer `Key` on a loaded value without K2 anyway).

### The rest of the type

- **Names.** `Reference` is the word of the owner ("a filha referencia o pai através de uma referência", ADR-0019) and of Fluent NHibernate's `References`; `Ref` is an abbreviation the naming rules reject; `LazyRef` would now lie. `Loaded`/`Unloaded` are the owner's words. The type parameters keep `LazyRef`'s order and constraints, plus K2's.
- **No `Empty` case.** "No target" is `default`, which a freshly constructed entity already holds. A third state type would give two spellings of NULL.
- **`default` and the `null` arm.** The case constructors take `Loaded<T>?` and `Unloaded<TId>?` (nullable value types). That makes the contents "maybe null" to the compiler, so **a `switch` without a `null` arm warns CS8655** (**observed, P8**), an error under `TreatWarningsAsErrors`. With non-nullable parameters the same switch compiles silently and throws `SwitchExpressionException` on `default` (**observed, P2 and P8**; **documented** trap). The language still calls `TryGetValue(out Loaded<T>)` for the nullable case type (it unwraps `Nullable<T>`, **documented**), and nothing boxes (**observed, P7**). A NOT NULL reference still needs the `null` arm: the type cannot say "required", only the mapping does.
- **Implicit conversions.** User-defined `implicit operator`s from `T?` and from `TId` beat the union conversions (**documented**), so `_customer = customer` and `_customer = key` work as with raw cases (**observed, P8**); assigning a `null` `Customer?` gives no target. **`= default` is the documented way to clear**: with a reference-type key (`string`) a bare `= null` is ambiguous between the two operators (**reasoned**), and a key-only state with a `null` key is refused by the constructor (it would write NULL while `HasValue` says the reference is set).
- **Immutable, whole-value assignment.** The struct is `readonly`; the domain replaces the field. Nothing caches inside it, so a `readonly` field and a defensive copy are harmless: TORP0032 has no reason left. Torpor writes through a `ref` that ignores `readonly` (ADR-0001, supported shapes).
- **Equality.** None on `Reference`, like the compiler-generated unions (**documented**): whether a key-only reference equals a loaded one with that key is a domain question. The state records have record-struct equality.
- **A naming trap (observed, P3).** Inside `Order`, which has a property named `Customer`, a bare type pattern on a type named like a member is read as a constant (CS0150). Named state types make it rare (`Loaded<Customer>` is not a member name).
- **Size and allocation.** 32 bytes for `Reference<Customer, CustomerId>` with named states, as with raw cases, against 40 for today's `LazyRef` layout (**observed, P4 and P7**). Matching, positional deconstruction and the convenience members allocate nothing, under JIT and Native AOT (**observed, P7**).

**Rejected shapes:**

- **The compiler's `union Reference<T, TId>(…)`.** It stores a single `object?`, so a value-type case is **boxed**: 32 bytes per key-only reference stored in a field, under JIT and Native AOT (**observed, P5**). With struct state types both cases would box. Hydration would allocate once per row and reference, exactly what notes 0014 and 0015 removed.
- **A `closed record` hierarchy** (`closed record Reference`, `sealed record Loaded`, `sealed record Unloaded`): one allocation per instance. Same objection.
- **A nullable target plus a key field in the entity**: the two values the owner wants to stop disagreeing.

**net10.0 domains.** C# 15 is the default only for net11.0 (**documented**). A net10.0 domain needs `UnionAttribute` and `IUnion` declared in `System.Runtime.CompilerServices` (`internal` suffices, even for a net11.0 consumer in another assembly) and `LangVersion` `latest` or `15` with SDK 11; otherwise CS0246 or CS9327 (**observed, P6**). Pairing C# 15 with net10.0 is a supported compiler switch but not a pairing Microsoft supports (**reasoned**). **The generator does not require `[Union]`** (Decision 2): a net10.0 domain on C# 14 declares the same struct without the attribute and uses the convenience members and `TryGetValue`, losing the exhaustive `switch`, not the explicit state (**observed, P6**, build only). With named states the convenience members make that variant pleasant, which raw case types did not. Generated code uses only constructors and `TryGetValue` and compiles with C# 14 (**observed, P6**). Open question 5.

## Decision 2: where the type comes from, how Torpor recognizes it, and what generated code emits

The owner's question: "de onde viria o tipo registrado? Seria gerado pelo source-gen, seria baseado em tipos do usuário, convenções?"

| | (i) the user's type from documented source, recognized by shape | (ii) generated into the user's assembly by an analyzer-only package | (iii) a run-time type in a tiny Torpor package | (iv) convention by name |
|---|---|---|---|---|
| A domain that references nothing of Torpor | Yes | Only where an analyzer is allowed (perhaps the kernel; never the first user's domain) | No | Yes |
| Malformed copy (the compiler trusts the union rules without checking them) | Signatures checked at build (TORP0069), behaviour checked at startup (the probe below) | Generated, so well-formed by construction; still needs (i)'s checks for old or edited output | Well-formed by construction | As (i) |
| Upgrade when the documented source changes | The user edits it; TORP0069/TORP0071 and the probe flag what matters | A package update | A package update, and a version pinned in every domain | As (i) |
| net10.0 consumers | Polyfill or no `[Union]` (Decision 1) | The generator can emit the polyfill | The package multi-targets | As (i) |
| Variants to support (Decision 3) | One type shape | One generated shape | One | One |
| What the infrastructure must learn | One attribute line | The same line (it cannot see the domain's generator output, ADR-0003) | Nothing | Nothing, but a scan of every referenced assembly and a name that another library may also use |

**Decision: (i).** The type is the user's, in the user's namespace and name; **recognition by shape is the one mechanism** in the generator and at run time; the infrastructure names the type once:

```csharp
// In the infrastructure (mapping) assembly, once:
[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Reference<,>))]
```

- **Why not (iii):** the first user's rule, and the owner's earlier choice of option B in ADR-0001 (domains carry no Torpor run-time DLL).
- **Why not (iv):** the kernel may be its own assembly, so a convention by name means scanning every assembly the domain references, and `Reference<,>` is a name another library may also declare. A declaration is explicit, cheap and deterministic. Also recorded: naming the type on each call, `ManyToOne<Reference<Customer, CustomerId>, Customer, CustomerId>(...)`, which removes the attribute and the one-kernel-per-assembly limit at the price of three type arguments on every reference.
- **Alternative considered: keep `Torpor.Domain` alive as an optional generator** that completes a `partial struct Reference<T, TId>` the user declares (name and namespace the user's), next to recognition by shape. It is sound and compatible with (i), since the generator's output is just one more conforming type. **It is not built now**: it removes no check (hand-written, edited and older generated types still need TORP0069 and the probe), it cannot serve the first user's domain, and it adds a package, a trigger (an attribute the generator must also emit at post-initialization), its own tests and its own versioning, to save copying about 60 lines once. Its real benefit is upgrades; the source has not changed yet. Open question 2 (default: not built; `Torpor.Domain` is removed).
- **One reference type per infrastructure assembly** (`AllowMultiple = false`). Two kernels mapped by one infrastructure assembly are not supported (split the mappings); the per-call alternative above is the way out if a model needs it.

**The shape contract** (checked on metadata; public members and struct members survive in reference assemblies, ADR-0003 finding 2):

0. the type is **accessible from the infrastructure assembly** (public, or internal with `InternalsVisibleTo`), as every type generated code names (TORP0017's rule);
1. a generic **struct** definition with **exactly two** type parameters (target, key). `[System.Runtime.CompilerServices.Union]` (matched by full name, a polyfill counts) is **not required**: the generator does not use it, only the language does;
2. **exactly two** public instance constructors with one parameter, each taking a **state type**, optionally as `Nullable<>`: a struct with a public constructor taking exactly the target type parameter and a public instance property of that type (the loaded state), and one likewise for the key (the key-only state). The generator reads each state through its property, found as the single public instance property of that type. No other one-parameter public constructor: a third case would stop matches from being exhaustive, and the generator could not write it;
3. public instance `bool TryGetValue(out TLoaded)` and `bool TryGetValue(out TUnloaded)` over the two state types, and a public instance `bool HasValue`: the generator reads the states through the first two and the probe (below) checks all three; the C# 14 variant without `[Union]` keeps `HasValue` too;
4. closable over each `ManyToOne<TTarget, TId>` of the assembly **without `.KeyOnly()`** (Decision 3): `TTarget` and `TId` satisfy the type's constraints (K2's `IIdentified<TId>` included).

Raw case types (the target and key type parameters themselves) are **not** accepted: one spelling of the states, following the owner's preference (Decision 1). The nested `IUnionMembers` provider form is not accepted either: one creation form keeps the generated code single.

**What TORP0069 cannot check, and the probe that does.** The compiler trusts the union's well-formedness rules (soundness, stability, `HasValue`/`TryGetValue` consistent with `Value`) without checking them (**documented**), and method bodies are not in metadata (ADR-0003 finding 4), so a build-time check stops at signatures. The proof's malformed copy, whose `TryGetValue(out Unloaded<TId>)` answers `true` for every value, compiled without a warning, and a domain `switch` then classified a **loaded** value as `Unloaded` (**observed, P9**): a silent, wrong branch. So **`Verify()` runs a behavioural probe** per reference type and mapping at startup: it builds the three states through the constructors (the key from the identifier's converter applied to the provider type's default; the target through the target persistence, whose `InstantiateForProbe` calls the `Instantiate` accessor that hydration already uses) and checks that the two set states answer `HasValue` and exactly one `TryGetValue`, that "no target" (`default`, or the constructor given `null` when the parameters are nullable) answers neither, and that the state's property reads back what went in. The probe key is `default(TId)` for a value-type key (no converter runs, so a value object that validates its input is not invoked) and, for a reference-type key, the identifier converter applied to a fixed non-default provider sample; a failure to build the key or the target is reported as "could not build a probe value for <type>", separate from "<type> is not a well-formed reference: <member>". Either is a `Verify()` problem. The same three-line probe caught the malformed copy (**observed, P9**). It checks three values, not every value: a type whose behaviour depends on the key's value can still pass; the documented source has no such branch.

**Diagnostics** (category `Torpor.Mapping`; ids allocated at implementation):

| Id | Severity | Rule |
|---|---|---|
| TORP0068 | Error | A `ManyToOne` without `.KeyOnly()` (or an `.Inverse(...)` naming such a field) and no `[assembly: ReferenceType(...)]` |
| TORP0069 | Error | The declared type does not have the shape: the message names the first failing rule (0 to 3) and what was found (inaccessible, a class, arity 3, raw case types, a third one-parameter constructor, a private constructor, a state type without its property, a `TryGetValue` or `HasValue` missing, the `IUnionMembers` form, a closed type such as `Reference<Customer, CustomerId>` instead of `Reference<,>`) |
| TORP0070 | Error | The type cannot be closed over the `TTarget` and `TId` of a `ManyToOne` without `.KeyOnly()` (rule 4), reported on that call: for example `TTarget` does not implement the kernel's `IIdentified<TId>`, or `where TId : struct` and a `string` identifier |
| TORP0071 | Warning | A `[Union]` reference type whose case constructors take non-nullable state types: a domain `switch` without a `null` arm compiles silently and throws on `default` |

**What the generated persistence emits** (one accessor per reference, in the existing `Accessors` class; **observed, P7**, including Native AOT):

```csharp
[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_customer")]
public static extern ref global::Shop.Kernel.Reference<global::Shop.Customer, global::Shop.CustomerId> Customer(global::Shop.Order entity);

// hydration, non-NULL key:
Customer(entity) = new(new global::Shop.Kernel.Unloaded<global::Shop.CustomerId>(key));

// the written key:
ref var reference = ref Customer(entity);
if (reference.TryGetValue(out global::Shop.Kernel.Loaded<global::Shop.Customer> loaded)) return CustomerTargetId(loaded.Target);   // the target's mapped identifier
return reference.TryGetValue(out global::Shop.Kernel.Unloaded<global::Shop.CustomerId> unloaded) ? unloaded.Key : null;
```

- **No private member of the reference type is named.** The generic accessor holder `LazyRefState<T, TId>`, the layout contract `src/Shared/LazyRefLayout.cs` and the layout probes of `Verify()` disappear. `Verify()` keeps probing the entity's field by name, so a field declared with another type fails at startup naming it.
- Generated code never matches with `switch`, never reads `Value` or the convenience members, so it needs no C# 15 and never boxes. Every type name is `global::`-qualified (an accessor named `Customer` would otherwise shadow the type `Customer`, the family of trap P3).

## Decision 3: the mapping, and what "convenções" can mean

`ManyToOne<TTarget, TId>("_field")`, `.Column(...)` and nullability from `TTarget`'s annotation do not change (ADR-0008, Decision 1). TORP0028, TORP0029 and TORP0031 are unchanged; **TORP0030 is retired** (replaced by TORP0068 to TORP0071), **TORP0032 is retired** with `Torpor.Domain`; retired ids are not reused.

The owner's sentence "definirmos convenções e deixar o usuário escolher o que trabalhar do tipo. Internamente, trataríamos todos os estados, se houver o tipo de destino (case), o sistema usa ele; senão, lança uma exceção" has two plausible readings.

**Reading 1 (the most plausible): the user chooses what to work with from the type**, the target or the key, and Torpor's type handles every state: asking for a state the value holds returns it, asking for one it does not hold throws. That is the convenience members of Decision 1 (`Target`, `Key`, `TargetOrDefault`, `IsLoaded`), with `Value`'s name taken by the language. Built.

**Reading 2: the shape of the member chooses the contract.** The member the user declares for one `ManyToOne<TTarget, TId>` holds some subset of {no target, key only, loaded}; Torpor writes the states that member can hold and throws when it would need one it cannot. A closed set of shapes:

| Member shape | DSL | Hydration writes | A write reads | Throws | Verdict |
|---|---|---|---|---|---|
| **full reference** (`Reference<Customer, CustomerId>`) | `ManyToOne<Customer, CustomerId>("_customer")` | key only, or no target | the written key (Decision 4) | NULL on NOT NULL at hydration; an empty NOT NULL reference at the write (ADR-0008) | **In**: Decisions 1 and 4 |
| **key only** (`CustomerId`, or `CustomerId?` when nullable) | `ManyToOne<Customer, CustomerId>("_customerId").KeyOnly()` | the key, or `null` | the key | as above; nothing else can fail | **In, pending the owner** (Open question 7) |
| **target only** (`Customer`, `Customer?`) | (none) | (i) the target, loaded with the owner, or (ii) nothing unless fetched | the target's identifier | (ii): every path that hydrates without the fetch | **Out for now**: Open question 3 |
| **a union with fewer cases** (loaded-or-nothing, key-or-nothing) | (none) | | | | **Refused** (TORP0069): key-or-nothing is the key-only shape with `TId?`, loaded-or-nothing is the target-only shape; a struct cannot drop "nothing" (`default` exists) |

- **How the generator knows the shape.** It cannot see a private field's type (ADR-0003), so the DSL says it: no modifier means the registered reference type; `.KeyOnly()` means a field of type `TId` (or `TId?` for a nullable mapping). `Verify()` checks the field's actual type at startup and fails naming the field and the expected type. Everything else about the rule is decided at build time: the generator knows the shape and the nullability from the mapping, so no combination is left to fail at run time except a NULL on a NOT NULL mapping, which the database can always produce.
- **Key only is not the scalar key the owner rejected.** There the key was a **second** member next to the navigation, two values that can disagree. Here it is the association's **only** member: one source of truth, which DDD's "reference other aggregates by identity" asks for. Torpor still knows the edge: flush ranking (`ManyToOneEdge`, ADR-0008 Decision 6), the criteria column (`OrderColumns.CustomerId`), TORP0031's cycle check, and `.Inverse("_orderId")` of a collection may name a key-only reference (ADR-0019 Open question 1, option B). What it gives up is loading: `<Stem>Associations` has **no member** for a key-only association, so `Initialize` and `Fetch` of it cannot be written (a build-time refusal, by construction); the domain loads the target itself with `GetAsync(order.CustomerId)` if it ever needs it. It costs nothing new: hydration writes the key as a scalar column would, and the write reads it.
- **Target only, the two behaviours.**
  - **(i) Load it with the owner** (ADR-0019 Open question 1, option A; NHibernate's `lazy="false"`, rejected for the general case by ADR-0017 Decision 9). After the owner's rows, one batched `id = ANY($1)` per target-only edge through ADR-0017's machinery, keys already tracked skipped, staged with the owner. Cost per read path: `Get` gains a round trip (2 instead of 1, unless the target is tracked: the `Get` gate ADR-0017 protects); a criteria list gains one statement per target-only edge; native entity rows the same; a bag load the same, except the inverse owner, who is in hand. **Chains** A → B → C, all target-only, cost one statement per level and per call, transitively: loading an A loads its B and C. **Cycles** cannot occur: TORP0031 already rejects a cycle or self-reference of `ManyToOne` edges at build time.
  - **(ii) Throw unless the query fetched it** ("senão, lança uma exceção", literally). A plain `Get` of an owner with a non-NULL target-only reference would always throw; only `Get(id, association)` and criteria with `Fetch` would work, and forgetting the fetch would fail at run time on the first read, with no build-time check possible (the generator cannot know what a query fetches). It makes the plain `Get` unusable for that entity.
  - **Recommendation:** not now. If a model needs the target always present, (i) is the only coherent behaviour, and its cost is visible in the mapping; (ii) turns every forgotten fetch into a run-time failure. The full reference with `.Target` already gives "always the object" wherever the code loaded it first.
- **The field type never chooses between `LazyRef` and the union**: `LazyRef` is gone (owner decision 1).

## Decision 4: session semantics

### How the dereference is done (owner's question)

Through the session, explicitly; asynchronous first in the documentation, with the synchronous twin beside it, as every session operation is paired (`Get`/`GetAsync`, `Flush`/`FlushAsync`, and `Initialize`/`InitializeAsync` for collections today):

```csharp
// 1. One reference: load it, then read it.
var order = await session.GetAsync<Order, OrderId>(orderId, ct);
await session.InitializeAsync(order!, OrderAssociations.Customer, ct);
var name = order!.Customer.Target.Name;

// 2. The references of many owners, in one statement (id = ANY($1)).
var orders = await session.Query<Order>().Where(OrderColumns.Status.Eq(OrderStatus.Placed)).ListAsync(ct);
await session.InitializeAsync(orders, OrderAssociations.Customer, ct);
foreach (var each in orders) Console.WriteLine(each.Customer.Target.Name);

// 3. Fetched by the query itself (a second statement keyed by the returned orders).
var page = await session.Query<Order>().OrderBy(OrderColumns.Number).Take(20)
    .Fetch(OrderAssociations.Customer).ListAsync(ct);

// 4. Get with a fetch.
var one = await session.GetAsync(orderId, OrderAssociations.Customer, ct);

// Reading never loads: after the session is disposed a loaded reference still reads,
// a key-only one still says so (IsLoaded == false, Key available, Target throws).
```

### Hydration

- **A non-NULL key becomes key only; NULL becomes no target**; NULL on a NOT NULL mapping throws at hydration as today (ADR-0008, Decision 1). The cost per row and reference is one 32-byte store through the accessor: no allocation, no lookup, and no loader write (today `AttachLoaders` writes a delegate into every reference of every hydrated entity).
- **The identity map is not consulted at hydration** (rejected for its cost): one tracker lookup and one hash probe per row and non-NULL reference on every query, for targets nobody asked for. A key-only reference whose target is tracked costs one `Initialize` call and no statement.
- **One exception, at no lookup cost: a child read through its owner's collection** (a lazy, batched or fetched load, ADR-0009/ADR-0017) through an `.Inverse` edge holds its owner as **loaded**: the owner is in hand (the touched bag's owner, or the slot owner chosen by the row's own foreign key, ADR-0017 Decision 3). The rule is the same for a newly hydrated child and for one already tracked whose reference is key only **with the owner's key**: it becomes loaded (the key is unchanged, so the snapshot and dirty state are not touched; no column value is overwritten, ADR-0009 Decision 3). A tracked child whose reference is loaded, empty, or names another key is left as it is. A key-only member (Decision 3) stays a key. Open question 4 confirms it.

### `Initialize` and `InitializeAsync`

- **The name is `Initialize`** (owner decision 4): NHibernate's `session.Load<T>(id)` returns an uninitialized proxy for a key, the opposite; `NHibernateUtil.Initialize(proxy)` is NHibernate's "load this association now", and Torpor already names it `ISession.Initialize(Async)` for collections (ADR-0009, Decision 3).
- **Both exist**: `void Initialize<TEntity>(TEntity owner, Association<TEntity> association)`, `ValueTask InitializeAsync<TEntity>(TEntity owner, Association<TEntity> association, CancellationToken = default)`, and the same two with `IEnumerable<TEntity> owners`. XML docs and samples lead with `InitializeAsync`; the synchronous form blocks the thread on I/O, which is the caller's explicit choice, never a getter's. The descriptors are ADR-0017's generated `<Stem>Associations` members; this ADR builds `ManyToOneAssociation<TEntity, TTarget>`, designed there and not built. Overload resolution is unambiguous: a list of owners cannot infer `TEntity` for the single-owner form against an `Association<Order>` (**reasoned**; slice 2 has the test).
- **Rules, for a reference descriptor:**
  1. each owner must be tracked by this session (`ArgumentException` naming the entity otherwise, as `Initialize` of another session's collection); a `null` owner is `ArgumentException` naming its position (`ArgumentNullException` for the one-owner form); the same instance twice counts once; an owner marked removed is accepted (nothing about it reaches the database; ADR-0017 accepts removed owners as candidates for the same reason); each owner's tenant ownership is checked with the throwing check (ADR-0017, Decision 5), before any statement;
  2. owners whose reference holds no target or a loaded target are skipped; key-only references give the keys;
  3. a key whose target the session tracks (not removed) costs no statement; a key whose target is **removed** throws `ObjectNotFoundException`, as ADR-0008 Decision 4 does for an unloaded reference to a deleted target;
  4. the remaining distinct keys: none, no statement; one, the target's `SelectById`; more, `SELECT … WHERE id = ANY($1) [AND tenant = $2]` through ADR-0017's `KeyCollector`, `SelectByKeys` and `CallStaging` (Decisions 7 and 8 there), rows through the tracked entity path (identity map first, never overwritten, tenant rows checked at admission);
  5. **a key with no row throws `ObjectNotFoundException`** (owner decision 3; the first missing key in the owners' order) and **nothing is written**: outside an explicit transaction nothing is published; inside one the rows already read stay tracked and the transaction is not affected (no driver failure). A key whose row belongs to another tenant is filtered out by the tenant predicate and is therefore "no row"; the message says "no row visible to this session" and names the session's tenant when it has one;
  6. only after every key resolved, each owner's field is rewritten to **loaded** through the generated accessor, in the owners' order.
- **For a collection descriptor** the many-owner form runs ADR-0017 Decision 5's collection rule over the given owners instead of a query's result (one `fk = ANY($1)` statement, empty bags initialized); the one-owner form does what `Initialize(order.Lines)` does. **The descriptor form is the canonical spelling** for both kinds; `Initialize(collection)` stays as NHibernate's shape, a deliberate synonym. The descriptor form also works when the domain exposes its collection through a wrapper such as `AsReadOnly()`, which `Initialize(collection)` rejects (ADR-0009, Decision 2's trade-off).
- Like `Get`, it **never flushes**; it is refused while a statement of the session reads (`OpenReaderGuard`); a disposed session throws `ObjectDisposedException` as every other session call; a session that must be discarded throws its own exception. In a supplied-connection session (ADR-0018) its statements run in the application's transaction like every other read.
- **Generated contract and dispatch** (no reflection, no `MakeGenericType`):

  ```csharp
  public readonly record struct ManyToOneEdge                // created only through its two factories
  {
      public static ManyToOneEdge Reference(Type target, string column, ReferenceField field);   // field required
      public static ManyToOneEdge KeyOnly(Type target, string column);                          // no field: not loadable
      public Type Target { get; }
      public string Column { get; }
      public bool IsKeyOnly { get; }
  }

  [EditorBrowsable(EditorBrowsableState.Never)]
  public abstract class ReferenceField                      // Torpor.Sessions.Associations
  {
      private protected ReferenceField() { }

      public static ReferenceField For<TEntity, TTarget, TId>(
          ReadReferenceKey<TEntity, TId> read, WriteReferenceTarget<TEntity, TTarget> write)
          where TEntity : class where TTarget : class where TId : notnull, IEquatable<TId>;

      internal abstract TResult Accept<TResult>(IReferenceFieldVisitor<TResult> visitor);   // the one generic hop
  }

  public delegate bool ReadReferenceKey<in TEntity, TId>(TEntity entity, [MaybeNullWhen(false)] out TId key);  // ADR-0017's ReferenceKey, renamed
  public delegate void WriteReferenceTarget<in TEntity, in TTarget>(TEntity entity, TTarget target);
  ```

  `For` returns an internal sealed `ReferenceField<TEntity, TTarget, TId>`. `read` yields the key of a **key-only** reference only; `write` stores a loaded target (generated: `static (e, t) => Accessors.Customer(e) = new(new Loaded<Customer>(t))`). Generated code passes `static` lambdas over its accessors, so no delegate is allocated per call. **`TId` is closed by the field itself, through one visitor hop:** the sealed generic subclass implements `Accept` as `visitor.Visit<TEntity, TTarget, TId>(this)`, where `IReferenceFieldVisitor<TResult>` is an internal port in `Torpor.Sessions.Associations` and the loading code (`Torpor.Sessions.Loading`) implements it for `Initialize`, `InitializeAsync` and `Fetch`. So `Associations` does not depend on `Loading`, and a later operation that needs the closed `TId` adds a visitor, not an abstract member. `IAssociationVisitor<TEntity, TResult>` gains `ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget>)`; the loading visitor finds the edge by the descriptor's index, **its position in the entity's full list of `ManyToOneEdge`s, key-only edges included** (the generator's `ReferenceMap.Index`, as today), and the factory rejects, when it builds, a descriptor whose edge is key-only. The descriptor stays free of `TId` and of loading (ADR-0017's slice 3 review fixes), and the hop is a generic virtual call on an object generated code created with closed types, which Native AOT compiles ahead of time. This replaces ADR-0017 Decision 6's `ReferenceKeyReader` and its rule that `EntityAssociations.Create` rejects an edge with a `null` reader: an edge without a field now exists only as `ManyToOneEdge.KeyOnly`, so a generator that forgot the field of a full reference cannot produce a silently key-only edge. The factory guard (a field created for another entity, target or identifier type than the edge says throws when the factory builds) carries over.

### Query-level fetch (ADR-0017 Decision 5, reference half, amended)

`session.Query<Order>().Fetch(OrderAssociations.Customer)` and `session.GetAsync(orderId, OrderAssociations.Customer)` run rules 2 to 6 above over the returned parents, **and write the fields** in the composite statement's `Complete`, after the staging is published. ADR-0017 said "`LazyRef` fields are not written; the amended loader finds them": with no loader, the field is the only place the result can go. A dangling key fails the call with `ObjectNotFoundException` (owner decision 3).

### Reading, disposal and batching

- **Reading never touches the session.** A loaded reference reads after dispose; a key-only one stays key only and says so; nothing throws `LazyInitializationException` for a reference (the type stays for collections). **ADR-0017 Decision 4's amended loader dissolves**: there is no loader to amend.
- **A hydrated entity no longer keeps its session alive through its references** (ADR-0001 and ADR-0008, Consequences); only uninitialized bags hold a loader.
- **Batched loading by the target's class-level `BatchSize`** (ADR-0017 Decision 4) **is moot** for references: batching amortizes an implicit trigger, and there is none. The many-owner `Initialize` and the query fetch are the explicit batches. `ClassMapping<T>.BatchSize` is not built; TORP0060, held free for its duplicate, stays unallocated and may be given to another rule.

### Writes, dirty checking, ordering, cascade, tenancy, queries

| Topic | Rule |
|---|---|
| Written key | No target: NULL (a NOT NULL mapping refuses the write before SQL, as today). Key only: the key. Loaded: the target's mapped identifier, through the target-id accessor that exists today (never the domain's `Key` member). A key-only member: the field's value. |
| `Set(entity, wrongId)` mismatch (ADR-0008, Decision 5) | **Gone by construction**: a loaded reference holds no separate key. The written-key check and its message are deleted. |
| "Set both sides" (ADR-0009, Decision 4) | The child's back-reference key is its **written key**, read through the reference's public shape by `CollectionMemberWriter`'s `…BackReference` accessor instead of `LazyRef`'s `HasValue`/`Id`. The check compares what the child's row will hold with the owner's key, which is what the database will see. `ReferenceEquals(target, owner)` for a loaded back-reference was rejected: it would refuse a child pointing at another instance with the same key, which writes a correct row, and Torpor's identifiers are assigned before `Add`. |
| Loaded target that is new and not added | As today: not detected; the database's foreign key decides (ADR-0008 Decision 5, Open question 4 unchanged). |
| Snapshot and dirty checking | The snapshot stores the nullable key, computed as the written key. `Initialize` (key only → loaded, same key) does not dirty the row; assigning another key or a target with another identifier dirties the one column. |
| Flush ranks | Unchanged: `ManyToOneEdge` per reference, key-only members included (ADR-0008, Decision 6). |
| Cascade | None on a many-to-one, as today. |
| Tenancy | A loaded target's tenant is verified at the write as today (`WriteTenantVerification`, reading `TryGetValue(out Loaded<T>)` instead of `IsLoaded`/`Value`); `Initialize` and fetch statements carry the target's tenant predicate and check owners and rows (ADR-0017, Decision 8). |
| Criteria and DTO projections | Unchanged: `OrderColumns.CustomerId` filters on the key column and never loads; projections read columns. ADR-0014's `order.Customer.Id` path (deferred) no longer compiles with a `Reference` property; `order.CustomerId` remains. |
| `AttachLoaders` | Its reference half disappears (`AssociationLoaders.Reference`, the reference part of `IReferenceSource`); an entity whose only associations are references gets the empty body. |

### Explicit-state collections: out of scope

Collections stay the plain `IList<T>` field Torpor swaps for a `PersistentBag<T>` (ADR-0009, ADR-0019). An explicit-state collection is not built, because the trade differs from a reference's: a key-only reference costs one key and nothing else, while "not loaded" is the normal state of every hydrated owner's collection, and the bag already exposes it (`LazyCollections.IsInitialized`, `Initialize(Async)`). A union over a collection would also break what the bag does in place: `Add` on an unloaded bag is queued without a load (ADR-0009, Decision 2), orphans are detected from the bag's snapshot, and the delete cascade loads the bag of a removed owner. What it would take: a hand-written `Collection<T>` union with a loaded case (the bag) and an unloaded case (a marker: the session knows the owner); the domain matching, or calling a `Target`-like member, before every read and every write; `Initialize` rewriting the field; a decision about queued adds (refuse them, or a third case); and a lazy-read path that no longer exists. Worth doing only if a model shows that hidden collection loads hurt; `BatchSize` and `Fetch` cover the cost today.

## Decision 5: what happens to `LazyRef`, `Torpor.Domain` and the earlier ADRs

- **Removed:** `LazyRef<T, TId>`, the `Torpor.Domain` package (generator, analyzer, `build/Torpor.Domain.props`), `src/Shared/LazyRefLayout.cs`, `LazyRefs`, `LazyRefState`, TORP0030, TORP0032, the reference loader (the reference cases of `LazyLoadReentrancyTests` are rewritten against `Initialize`, which the guard refuses the same way). `tests/Torpor.Spikes.AotAccess` keeps its historical fixtures.
- **Migration** (no customers; the sample and the fixture domains are the users):

  | `LazyRef` | `Reference` |
  |---|---|
  | `private LazyRef<Customer, CustomerId> _customer;` | `private Reference<Customer, CustomerId> _customer;` |
  | `_customer.Set(customer, customer.Id)` | `_customer = customer` |
  | `_customer.SetId(id)` | `_customer = id` |
  | `_customer.Clear()` | `_customer = default` |
  | `_customer.HasValue`, `_customer.Id` | `_customer.HasValue`, `_customer.Key` |
  | `_customer.Value` (loads) | `_customer.Target` (throws if not loaded); load first with `InitializeAsync(order, OrderAssociations.Customer)` or `Fetch` |

  The domain adds the documented source to its kernel (and, on net10.0, the polyfill or a C# 14 variant without `[Union]`), and its target entities implement the kernel's `IIdentified<TId>` (K2); the infrastructure adds `[assembly: ReferenceType(typeof(Reference<,>))]`; the domain project drops the `Torpor.Domain` analyzer reference and the props import.
- **Sample:** `Ordering.Domain` gets `Kernel/{Reference,Loaded,Unloaded,IIdentified}.cs` and the polyfill (net10.0); `Customer` and `Order` implement `IIdentified<…>`; `Order.Customer` returns `Reference<Customer, CustomerId>`; the walkthrough step that read `order.Customer` after `GetAsync<Customer, CustomerId>` (an identity-map hit through the lazy loader) calls `InitializeAsync(order, OrderAssociations.Customer)` and reads `Target`; `OrderLine._order` becomes a `Reference<Order, OrderId>`; the walkthrough reads it only from slice 4 on, when a bag load writes it as loaded (Decision 4), so slices 1 to 3 never read a line's order.
- **What the earlier ADRs must say after this one** (a one-line pointer in each header, written in the documentation slice):
  - **ADR-0008:** Decision 2 (`LazyRef`, `Torpor.Domain`, the layout contract) superseded by Decisions 1 and 2 here; Decision 3 (sync `Value`, loader, attach points) superseded by `Initialize(Async)`; Decision 4's rows about `Value` replaced by "reading never loads"; Decision 5's mismatch check gone; Decision 7's TORP0030 and TORP0032 retired; Decision 9's `LazyRef` tests replaced by Decision 7's here; Open questions 2 (load or throw: `Target` throws, nothing loads), 3 (`LoadAsync(owner, selector)`: built as `InitializeAsync(owner, association)`), 7 (`Value!` ergonomics: `Target`) and 8 (`DiagnosticSuppressor`, gone with the package) answered.
  - **ADR-0017:** Decision 4's reference half withdrawn (no loader; class-level `BatchSize` not built; TORP0060 unallocated); Decision 5's reference half amended (fields written, dangling key throws); Decision 6's `ReferenceKeyReader` replaced by `ReferenceField`, `ManyToOneEdge(Type, string, ReferenceKeyReader)` by the two factories, and `Create`'s null-reader rule by `ManyToOneEdge.KeyOnly`; the "readable after dispose" deviation and Amendment 2's unconfirmed point dissolved.
  - **ADR-0009, Decision 4:** the "set both sides" check reads the child's reference through its public shape (its written key).
  - **ADR-0019, Open question 1:** answered if Open question 7 here is accepted: option B is built as a key-only member (`.KeyOnly()`, Decision 3) that `.Inverse(...)` may name; the full reference gives the child a navigable parent without `Torpor.Domain` and without a hidden load; option A (target always loaded) stays deferred (Open question 3 here).
  - **ADR-0001 and ADR-0003:** option B's generated lazy types and the separate domain generator no longer exist for references; the infrastructure generator reads the domain's public shape only. ADR-0003's Consequences placed the `partial`-property sugar (ADR-0001 option E) in `Torpor.Domain`; with the package gone that path closes too, and would need a new decision (and an analyzer the first user's rule forbids).

## Decision 6: deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Lazy many-to-one | A proxy subclass, initialized transparently when a member other than the key is read (**observed**, ADR-0008) | A `Reference<T, TId>` field with named states; `Target` throws when not loaded; no transparent load | No proxies under Native AOT and sealed entities (ADR-0001); the owner's choice of an explicit state over a hidden `SELECT` (spec risk 13) |
| `session.Load<T>(id)` | An uninitialized proxy for a key | None: the domain writes the key (`_customer = id`) | A key-only reference is the proxy's honest equivalent |
| Initializing an association | `NHibernateUtil.Initialize(proxy)` | `session.InitializeAsync`/`Initialize(owner, association)`, and a many-owner form in one statement | No proxy object to pass; the session must rewrite the owner's field |
| Use after the session closed | `LazyInitializationException` for an uninitialized proxy (**observed**, ADR-0008) | A key-only reference reads as key only; `Target` throws `InvalidOperationException` whatever the session's state | Reading never touches the session |
| Batch loading of references | `batch-size` on the target class batches proxy initialization (**observed**, ADR-0017) | Not offered; many-owner `Initialize` and `Fetch` are explicit batches | Nothing triggers a load implicitly |
| A child read through its parent's collection | Its many-to-one resolves to the parent instance the session holds (**reasoned**: the identity map) | Loaded with the owner the bag was read through | Same result, no lookup (Decision 4) |
| Key-only many-to-one | No such mapping (a many-to-one is an entity reference) | `.KeyOnly()`: the member is the key; the edge still ranks the flush | One source of truth for a reference by identity (Decision 3) |
| Missing row | `ObjectNotFoundException` at proxy initialization | `ObjectNotFoundException` from `Initialize` or a fetch, the field unchanged | Parity of name; the failure moves to the explicit call (owner decision 3) |

## Decision 7: implementation slices, in order, with their tests

Write each test first and keep its red evidence; each slice ends green, under `dotnet build` with 0 warnings. Mutation checks follow `tasks/lessons.md` (assert the mutated text changed and the mutated build has 0 errors; restore and rebuild).

Slices 1 and 2 are **one merge** (two commits on one branch): slice 1 removes the lazy loader, and without slice 2's `Initialize` nothing could load a reference and the sample's walkthrough would have no replacement for its `order.Customer` step.

1. **Shape recognition and the generated reference (`feat(mapping)!`, first commit of the merge).** `ReferenceTypeAttribute`; the shape reader (state types, their properties, `TryGetValue`); TORP0068 to TORP0071; the behavioural probe in the generated `Verify()`; `ReferenceMemberWriter` rewritten (hydration, written key, snapshot key, tenant verification); `CollectionMemberWriter`'s back-reference accessor rewritten (ADR-0009 Decision 4); `LazyRefState`, `LazyRefs`, `LazyRefLayout`, TORP0030 and the reference loader removed; every fixture domain that holds a `LazyRef` (`Torpor.Testing.Publishing`, `Torpor.Testing.Albums`, the generator tests' domains, the sample) migrated to a kernel `Reference`; `Torpor.Domain` and its project references deleted. Tests:
   - generator: the documented source recognized from a project reference, from a metadata-only reference, from a net10.0 domain with the internal polyfill (with `InternalsVisibleTo` to the infrastructure under warnings as errors, to catch a CS0436 clash) and from a net10.0 domain without `[Union]`; one test per near miss (inaccessible; a class; arity 1 and 3; raw case types; a third one-parameter constructor; a private constructor; a state type without its property; a `TryGetValue` or `HasValue` missing; the `IUnionMembers` form; a closed type in the attribute); TORP0071 for non-nullable state parameters on a `[Union]` type; TORP0068 without the attribute (and none for a key-only member); TORP0070 for a target that does not implement the constraint's interface, on the call; emitted code compiles with warnings as errors; incremental caching unchanged;
   - `Verify()` probe: the documented source passes; the proof's malformed `TryGetValue` and a `HasValue` that is always `true` each fail naming the member; a value-object key whose constructor refuses `Guid.Empty` does not break the probe (no converter for value-type keys); a target or key the probe cannot build is reported as such, not as a malformed type; the documented constructor refuses a key-only state with a `null` key;
   - fake database: NULL and non-NULL keys hydrate to no target and key only; NOT NULL and NULL throws; written key for each state; same key not dirty, another key dirties one column; a loaded target of another tenant is refused at the write; "set both sides" with a back-reference in each state; flush ranks unchanged (ADR-0008's rank mutation re-run);
   - mutations: (1) write the key-only key for a loaded target → the "loaded writes the target's identifier" test fails; (2) hydrate every key as no target → the hydration test fails; (3) make the probe skip `TryGetValue(out Unloaded)` on a loaded value → the malformed-copy test fails.
2. **`Initialize` and `InitializeAsync` (`feat(sessions)!`, second commit of the merge).** `ManyToOneAssociation`, `ReferenceField` and its dispatch, `IAssociationVisitor.ManyToOne`, the four `ISession` members (XML docs lead with the async forms), generated `<Stem>Associations` for entities with only references (ADR-0017's announced TORP0012 source break), the sample walkthrough step. Fake database, sync and async: one owner with a tracked target sends nothing and writes loaded; untracked sends one `= $1`; many owners send one `= ANY($1)` with distinct untracked keys in owner order; skipped states; a removed target throws; a missing key throws `ObjectNotFoundException` naming it, writes no field, tracks nothing outside a transaction and leaves the explicit transaction usable; a key of another tenant gives the "not visible to this session" message; an owner of another session; a `null`, a duplicated and a removed owner; tenant predicate bound; refused by the guard during hydration; disposed and discarded sessions; overload resolution with a `List<Order>` and with one `Order`; the collection descriptor in both forms, the one-owner form over an `AsReadOnly()` exposure. Mutation: write the fields before the statement → the missing-key test fails.
3. **Key-only members (`feat(mapping)`).** `.KeyOnly()`; generated hydration and write of a `TId`/`TId?` field; the edge ranks; no `<Stem>Associations` member; `.Inverse(...)` naming a key-only reference; `Verify()` naming a field of the wrong type; `ManyToOneEdge.Reference` with a `null` field throws; a hand-written catalog whose descriptor points at a key-only edge fails when the factory builds; descriptor indexes stay aligned when a key-only edge precedes a full reference; a target without `IIdentified` mapped `.KeyOnly()` reports no TORP0070. Fake database and generator tests for each; the "set both sides" check with a key-only back-reference.
4. **Reference fetch and the owner of a bag's children (`feat(queries)!`).** Criteria `Fetch(Customer)` and `Get(id, Customer)`: round trips counted (2 and 2; 1 on a tracked target), fields loaded after `Complete`, a failed fetch writes no field, a dangling key throws. Children read by a lazy, batched or fetched bag load hold their owner as loaded; an already tracked child with the owner's key becomes loaded, one with another key or a loaded target keeps it. Mutation: write before publication → the failure test fails.
5. **PostgreSQL, Native AOT, documentation (`test`/`docs`).** Scenarios under JIT and `scripts/test-npgsql-aot.sh` (exit 0, 0 IL warnings): hydration, `InitializeAsync` of one and of many owners with a `Guid` value-object key and a plain `Guid`, a key-only member under a real `FOREIGN KEY`, fetch with paging, tenant-scoped targets, a supplied-connection session, the sample walkthrough; the ADR headers of Decision 5 updated; spec §2.3 and §6 rewritten; the documented source published in the docs with the three spellings of Decision 1. Benchmark gate (`--compare main`): get-by-id and list of an entity with one reference, allocations not above today's (expected lower: 8 bytes less per reference in the entity, no loader write), time within noise.

## What the proof showed

| # | Fact (observed, JIT and Native AOT unless stated) |
|---|---|
| P1 | A net11.0 domain referencing nothing of Torpor declared the union by hand (raw cases); the second assembly wrote key-only and loaded values into the private field of a sealed class through `[UnsafeAccessor]` with the public constructors, read them back with `TryGetValue`, and the domain's exhaustive `switch` with a `null` arm read all three states. Native AOT publish (`osx-arm64`): 0 IL warnings, same output as JIT. |
| P2 | Raw cases: with a `T` constructor, a `switch` without a `null` arm compiled with no warning and threw `SwitchExpressionException` on `default`; with `T?`, CS8655. |
| P3 | `Customer => 1` inside a class with a `Customer` property: CS0150; `Customer _ =>` compiles. |
| P4 | `Unsafe.SizeOf`: `Reference<Customer, CustomerId>` 32, `<Customer, Guid>` 32, `<Customer, string>` 24 (raw cases); a struct with `LazyRef`'s fields over `<Customer, CustomerId>` or `<Customer, Guid>` 40. |
| P5 | Allocated bytes over 100,000 iterations: raw-case matches 0; reading `Value` of a key-only reference 3,200,000 (boxing). The compiler's `union (Customer, CustomerId)`: a key stored into a heap slot 3,200,000 under both JIT and Native AOT (a box that never escaped was elided under Native AOT only). |
| P6 | net10.0 domain, SDK 11: without the polyfill CS0246; with an `internal` polyfill and C# 14, CS9327; with `LangVersion` `latest`, it builds and a net11.0 consumer's `switch` over it uses union matching. SDK 10.0.404: CS8652 unless `preview`. The persistence assembly compiled with C# 14. The struct without `[Union]`/`IUnion` on net10.0 with C# 14 compiled and was read with `TryGetValue` (build only). |
| P7 | **Named states** (`Loaded<T>`, `Unloaded<TId>` readonly record structs; `Reference` with `IIdentified<TId>` constraint and convenience members): 0 bytes over 100,000 iterations for a `switch` on key only and on loaded, the positional deconstruction `Loaded<Customer>(var customer)`, `Target`/`Key`/`HasValue`, hydrate + initialize + written key through `[UnsafeAccessor]`, and a key stored into a heap slot; size still 32 bytes; Native AOT 0 IL warnings, same output. |
| P8 | Named states with `Loaded<T>?`/`Unloaded<TId>?` constructor parameters: a `switch` without a `null` arm warned CS8655, and on `default` threw `SwitchExpressionException`. Implicit operators from `T?` and `TId` compiled beside the union conversions; `Target` on a key-only value threw `InvalidOperationException` naming the type and the key; `Key` of a target the domain assigned returned its `Id`. |
| P9 | A copy whose `TryGetValue(out Unloaded<TId>)` returns `true` for every value compiled without any diagnostic; a domain `switch` classified a loaded value as `Unloaded`. A three-state probe (constructors, then `HasValue` and both `TryGetValue`) reported the documented source well-formed and the copy malformed. |

Not verified: a net10.0 *application* published with Native AOT; Roslyn's `ForAttributeWithMetadataName` on an assembly-level attribute (slice 1 confirms, or the generator reads `Compilation.Assembly.GetAttributes()`); the Torpor session path end to end (slices 2 to 5); overload resolution of the four `Initialize` members (reasoned).

## Consequences

- The domain sees whether a reference is loaded, and every load is a visible session call, asynchronous first: no sync I/O in a getter (spec risk 13 closed for references), no `LazyInitializationException` for references, no session kept alive by them.
- Matching is optional: `Target` and `Key` read the common case in one member access and fail with a named exception, never I/O; a `switch` checks every state where the domain needs to.
- The first user's domain holds references with no Torpor package; every domain carries about 60 lines of kernel source (and the polyfill on net10.0), and its target entities implement the kernel's `IIdentified<TId>` (K2, Open question 1).
- **Breaking:** every `LazyRef` field, call and package reference; `ManyToOneEdge`, `AssociationLoaders`, `ISession` (four members), the generated persistence; `Torpor.Domain` disappears; reading a reference that was lazily loaded now needs an `Initialize` or a fetch, or `Target` throws.
- A NOT NULL reference still costs every domain `switch` a `null` arm (the type cannot express "required").
- Hydration of a reference writes one 32-byte struct and no delegate; `Verify()` runs, once per reference type and mapping at startup, three state constructions and about ten member calls.

## Open questions (for the owner)

Closed by the owner on 2026-12-08: replace `LazyRef` (yes); a dangling key throws (yes); the name is `Initialize` (both `Initialize` and `InitializeAsync`); named, explicit states (yes). Closed on 2026-12-10: all seven below take their stated default (see "Owner decisions (2026-12-10)"); the text is kept as the record of the options.

1. **How a loaded value knows its key** (Decision 1): K2, the kernel's own `IIdentified<TId>` on every target entity, or K1 (key stored, the domain passes both, a flush check returns) or K3 (`Key` only for key-only values). **Recommendation:** K2. **Default:** K2 in the documented source; Torpor's contract works with all three.
2. **A generator that writes the type into the user's assembly** (`Torpor.Domain` kept as an analyzer-only package completing a user-declared `partial struct`). **Recommendation:** not now; recognition by shape plus the startup probe already guards hand-written types, and the first user cannot use an analyzer in its domain. Build it when the documented source first changes or a second user asks. **Default:** not built; `Torpor.Domain` is removed (slice 1).
3. **A target-only member** (`Customer` as the association's member): (i) loaded with the owner on every read path, (ii) throws unless fetched, or not offered. **Recommendation:** not offered; if needed later, (i). **Default:** not offered (the DSL has no form for it; a `Customer` field mapped as a full reference fails `Verify()` naming the expected type).
4. **Children read through their owner's collection hold the owner as loaded** (Decision 4). **Recommendation:** yes, it costs a store and no lookup. **Default:** yes (slice 4).
5. **net10.0 domains: the polyfill with `LangVersion` 15, or the struct without `[Union]` on C# 14.** Both are recognized. **Recommendation:** document both, show the first in the sample (the repository already builds with `latest`), move domains to net11.0 when they can. **Default:** as recommended.
6. **`Target`'s exception names the target type and key, not the owner and association.** Alternative: a `GetTarget([CallerMemberName])` method. **Recommendation:** keep the property (the stack trace names the owner's member). **Default:** the property.
7. **Key-only members (`.KeyOnly()`, Decision 3).** The association's only member is the key: one source of truth, unlike the scalar key beside a navigation he rejected, and the edge still ranks the flush, names the criteria column and can be an `.Inverse`; it cannot be initialized or fetched. **Recommendation:** build it (slice 3); it is DDD's reference by identity and answers ADR-0019's Open question 1, option B. **Default:** built in slice 3.

## Follow-ups recorded after the first review

- **Composite-key targets (shipped in #96, 2026-12-21).** The catalog refusal in
  `CompiledCatalog.VerifyReferenceIdentifier` is lifted. `Initialize`, `InitializeAsync`,
  `ICriteria.Fetch`, `Get(id, association)`, `GetAsync(id, association)`, and
  `IStatelessSession.Query().Fetch` load composite-key targets through `SelectById` for one
  distinct key and `SelectByKeys` (`unnest` with one array per leaf) for two or more. When a
  composite key has a database-typed leaf such as a native PostgreSQL enum, `KeyCollector` collects
  its label (when enabled by `EntityReader` via `CompositeKeyBatch`) and `PostgreSqlDialect` casts
  the unnested column (`"v"."c0"::"schema"."type"`). On a data source without array support
  (`NpgsqlSlimDataSourceBuilder` without `EnableArrays()`), loading two or more distinct composite
  keys propagates the driver's raw `InvalidCastException` rather than wrapping it like
  `CollectionBatchQuery`; a single distinct key uses `SelectById` and succeeds.
- **Targets staged in the same call.** A target an earlier fetch of the call staged answers a later fetch of the same target type through the tracker's open staging (a second reference to one type asks for nothing it already has). A self-reference cannot occur: TORP0031 refuses it.
- **`Initialize` and a reference changed meanwhile.** The fields are written only where the reference still holds the key read when the call resolved, so an `InitializeAsync` that is awaited never overwrites a reference assigned in the meantime.
- **`Torpor.Layout`.** `CascadeFlags` still lives in a namespace named for the layout contract of `LazyRef`, which is gone; renaming it is a separate change.
- **Where the owner of a bag's children is written.** The generated persistence passes an `OwnerReference` to the edge (`OneToManyEdge.OwnerReference`), separate from the collection's field reader; only an inverse full reference has one.
- **Matching a row to its key.** A target row is matched to the requested key with .NET equality of the identifier the row hydrates to. A key the database or a converter normalises (a `citext` column, a padded `char(n)`, a converter that trims or lowercases) must come back identical, or the call throws `ObjectNotFoundException` although the row exists. Inside a user transaction a failed call leaves the other targets it read tracked, as any read does; no field is written.
