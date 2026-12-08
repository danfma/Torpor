# ADR-0022: A many-to-one reference whose load state is explicit in the domain

- **Status:** Proposed (awaiting the owner on the open questions; the recommended defaults are implementable).
- **Date:** 2026-12-08
- **Replaces** `LazyRef<T, TId>` and the `Torpor.Domain` package. **Amends** [ADR-0008](0008-many-to-one.md) (Decisions 2, 3, 4, 5, 7 and 9; Open questions 2, 3, 7 and 8), [ADR-0017](0017-fetch-strategies.md) (Decision 4's reference half, the amended loader; Decision 5's reference half; Decision 6's `ReferenceKeyReader`; Amendment 2's unconfirmed "readable after dispose"), [ADR-0009](0009-one-to-many.md) (Decision 4: the "set both sides" check reads the child's reference through its public shape), [ADR-0019](0019-unidirectional-one-to-many.md) (Open question 1), [ADR-0001](0001-aot-member-access.md) (option B's generated lazy types) and [ADR-0003](0003-generator-placement.md) (the separate domain generator). `ManyToOneEdge`, `AssociationLoaders`, the generated persistence and `ISession` change, and every domain that holds a `LazyRef` changes: the commits are marked `!`.
- **Why now:** the owner (2026-12-08): "A filha referenciar o pai por uma chave escalar é algo que sempre me incomodou no EF, pois força uma propriedade no domínio para satisfazer um problema do EF (intromissão indireta) … Se quisermos deixar mais explícito, eu geraria alguns tipos imutáveis como union ou closed types, onde teríamos explicitamente no domínio a ideia de que uma referência ou coleção pode estar num estado diferente do estado normal em memória (Unloaded, Empty, Loaded, etc...; algo assim). Estaríamos forçando uma decisão no domínio também, mas me parece algo mais correto do que uma propriedade artificial que pode, inclusive, ficar em dessincronia com o ID da associação, se ambas forem definidas." And the first user's rule: its domain assemblies reference no Torpor package, analyzers included (ADR-0019, "Why now"), so they cannot hold today's generated `LazyRef`.
- **Evidence:**
  - the code at `9fae5d7` (`origin/main`): `src/Torpor.Domain/LazyLoading/{LazyRefSource,LazyRefGenerator,LazyRefFieldAnalyzer}.cs`, `src/Shared/LazyRefLayout.cs`, `src/Torpor.Generators/Mapping/Reading/{LazyRefs,MappingReader}.cs`, `src/Torpor.Generators/Mapping/Emission/{ReferenceMemberWriter,LazyRefState}.cs`, `src/Torpor/Sessions/Loading/{AssociationLoaders,IReferenceSource}.cs`, `src/Torpor/Sessions/ISession.cs` (`Initialize`), `samples/Ordering/Ordering.Domain/Orders/{Order,OrderLine}.cs`, `samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0059; TORP0060 is held free for ADR-0017's class-level `BatchSize`, ADR-0019 to ADR-0021 reserve TORP0061 to TORP0067), `src/Torpor.Generators/Mapping/Emission/CollectionMemberWriter.cs` and `src/Torpor/Sessions/Collections/BackReference.cs` (the "set both sides" check), `src/Torpor/Sessions/Associations/{ManyToOneEdge,IAssociationVisitor}.cs`;
  - **a throwaway proof, not committed** (2026-12-08, SDK 11.0.100, macOS arm64): a net11.0 domain assembly that references nothing of Torpor and declares the reference by hand; a second assembly playing the generated persistence (an `[UnsafeAccessor]` on the private field of a sealed entity, public constructors, `TryGetValue`); a net10.0 domain with the same source; a console app run under JIT and published with Native AOT. Its facts are marked **observed (P*n*)** and listed in "What the proof showed". Facts from the C# 15 language reference are marked **documented**; inferences are marked **reasoned**.

## Context

Today a many-to-one is a `LazyRef<T, TId>` field (ADR-0008): a mutable struct that `Torpor.Domain` generates into each domain assembly, holding the key, the cached target and the session's loader. Its `Value` loads synchronously on first access through a delegate that captures the session (ADR-0008, Decision 3). Three consequences follow:

1. **The domain must reference a Torpor analyzer package.** The first user's rule forbids it, so its children cannot point at their parents with a reference (ADR-0019, Open question 1, whose options were a reference always loaded with the child, a scalar key field, or nothing).
2. **The load is invisible.** Reading a property may run a `SELECT` on the calling thread (spec risk 13), and after the session is disposed it throws `LazyInitializationException`. ADR-0017 Decision 4 proposed to make a reference readable after dispose when the closed session still tracks its target; the owner has not confirmed it (Amendment 2).
3. **Two values can disagree.** `Set(entity, id)` takes both because the struct cannot read the target's identifier, so the flush must refuse a mismatch (ADR-0008, Decision 5). The owner's complaint about a scalar key next to a navigation property is the same disagreement in another form.

The owner proposes the opposite of transparency: the domain sees which state a reference is in, and a load is something code asks for. C# 15 (net11.0) brings union types and closed hierarchies, which can say "this field holds the target, or only its key, or nothing" in the type system with exhaustive matching. Torpor's per-row costs were just cut (`docs/benchmarks/0014`, `0015`), so the type must not allocate per entity.

## Decision 1: the type, its shape and how the domain reads it

**`Reference<T, TId>`**, a hand-written union in the domain's own code (its shared kernel), a `readonly struct` with the non-boxing access pattern. It is **one of three states**, and each state is a C# type, so matching on it is matching on the state:

| State | Contents | Meaning |
|---|---|---|
| no target | `null` (`default`) | the foreign key is NULL |
| key only | a `TId` | the row points at that key; the target was not handed to this reference |
| loaded | a `T` | the target instance |

The source Torpor documents (and compiles in its own tests, Decision 2), about 50 lines:

```csharp
using System;
using System.Runtime.CompilerServices;

namespace Shop.Kernel;

/// <summary>A many-to-one reference: nothing, the target's key only, or the target itself.</summary>
[Union]
public readonly struct Reference<T, TId> : IUnion
    where T : class
    where TId : notnull, IEquatable<TId>
{
    private readonly T? _target;
    private readonly TId _key;
    private readonly bool _hasKey;

    /// <summary>The loaded target; <see langword="null"/> gives no target.</summary>
    public Reference(T? target)
    {
        _target = target;
        _key = default!;
    }

    /// <summary>The target's key only.</summary>
    public Reference(TId key)
    {
        _key = key;
        _hasKey = true;
    }

    public object? Value => _target is not null ? _target : _hasKey ? _key : null;

    public bool HasValue => _target is not null || _hasKey;

    public bool TryGetValue(out T value)
    {
        value = _target!;
        return _target is not null;
    }

    public bool TryGetValue(out TId value)
    {
        value = _key;
        return _hasKey;
    }
}
```

What the domain writes (the implicit union conversions do the work; **observed, P1**):

```csharp
public sealed class Order
{
    private Reference<Customer, CustomerId> _customer;          // default: no customer

    public Reference<Customer, CustomerId> Customer => _customer;

    public void PlaceFor(Customer customer) => _customer = customer;        // loaded
    public void PlaceFor(CustomerId customer) => _customer = customer;      // key only: no load needed
    public void ClearCustomer() => _customer = default;                     // no customer

    public CustomerId? CustomerId => _customer switch
    {
        Customer customer => customer.Id,
        CustomerId key => key,
        null => null,
    };

    public string ShippingName => _customer switch
    {
        Customer customer => customer.Name,
        CustomerId => throw new InvalidOperationException("Load the customer before shipping."),
        null => throw new InvalidOperationException("The order has no customer."),
    };
}
```

- **Names.** `Reference` is the word of the owner ("a filha referencia o pai através de uma referência", ADR-0019) and of Fluent NHibernate's `References`; `Ref` is an abbreviation the naming rules reject; `LazyRef` would now lie, nothing in it is lazy. The type parameters keep `LazyRef`'s order and constraints (`T : class`, `TId : notnull, IEquatable<TId>`), so a migration touches the type name and the call sites only.
- **The states are the case types themselves (`T` and `TId`), not wrapper types** such as `Loaded<T>` and `Unloaded<TId>`. A match reads `Customer customer =>` and `CustomerId key =>`, the assignment needs no wrapper, and Torpor needs one type in the domain, not three. The wrapper spelling is Open question 1: it names the states literally, at the price of `Loaded<Customer>(var customer)` in every match and two more types.
- **No `Empty` case.** "No target" is the empty union: `default`, which a freshly constructed entity already holds, so no constructor needs to initialize the field. A separate empty case would give two spellings of NULL.
- **`default` and the `null` arm.** The `T?` parameter of the target constructor makes a case type nullable, so the compiler tracks the contents as "maybe null" and **warns CS8655 on a `switch` without a `null` arm** (**observed, P2**); under `TreatWarningsAsErrors` it does not build. Without the `?`, the same switch compiles silently and throws `SwitchExpressionException` on `default` (**observed, P2**; **documented** trap). That is why the documented source takes `T?`, and why assigning a `null` `Customer?` gives no target rather than an exception (**observed, P2**). Torpor cannot see the domain's `switch`, but it sees the constructor's annotation in metadata: a target constructor whose parameter is not `T?` is reported by the warning TORP0071 (Decision 2). A NOT NULL reference still needs the `null` arm: the type cannot say "required", only the mapping does.
- **Immutable, whole-value assignment.** The struct is `readonly`; the domain replaces the field. Because nothing caches inside the struct, a `readonly` field and a defensive copy are harmless: TORP0032 has no reason left (Decision 5). A domain may declare the field `readonly` when it never re-points it: Torpor writes through a `ref` that ignores `readonly` (ADR-0001, supported shapes).
- **Equality.** None, like the compiler-generated unions (**documented**). Whether a key-only reference equals a loaded one with that key is a domain question, answered by matching; the canonical source adds no `Equals`, no `==`, no `IEquatable`.
- **A naming trap (observed, P3).** Inside `Order`, which has a property named `Customer`, the bare type pattern `Customer => 1` is read as a constant and fails with CS0150; `Customer customer =>` or `Customer _ =>` binds the type. Documented with the type.
- **Size.** 32 bytes for `Reference<Customer, CustomerId>` (a `Guid` value object) and for `Reference<Customer, Guid>`, 24 for a `string` key, against 40 for today's `LazyRef` layout with the same arguments (**observed, P4**). No allocation for any state, under JIT and Native AOT (**observed, P5**).

**Rejected shapes:**

- **The compiler's `union Reference<T, TId>(T?, TId)`.** It stores a single `object?`, so a value-type key is **boxed**: 32 bytes per key-only reference stored in a field, under JIT and Native AOT (**observed, P5**; under Native AOT a box that never escapes the loop was elided, a box stored in a heap slot was not). Hydration would allocate once per row and reference, exactly what notes 0014 and 0015 removed.
- **A `closed record` hierarchy** (`closed record Reference<T, TId>`, `sealed record Loaded(T)`, `sealed record Unloaded(TId)`): one allocation per instance, and `null` as the third state of a reference type field. Same objection.
- **A nullable target plus a key field in the entity**: the two values the owner wants to stop disagreeing.

**net10.0 domains.** C# 15 is the default only for net11.0 (**documented**). What a net10.0 domain needs (**observed, P6**):
- `UnionAttribute` and `IUnion` declared in `System.Runtime.CompilerServices` (`internal` suffices, even for a net11.0 consumer in another assembly: its `switch` over the net10.0 union compiled and ran with union semantics); without them, CS0246;
- language version 15: `LangVersion` `latest` (or `15`) with SDK 11. With the default C# 14, the type compiles but every union conversion and pattern is CS9327. SDK 10.0.404 compiles it only with `LangVersion` `preview` (CS8652 otherwise, and `15` is not a valid value there), which is unsupported.

The persistence side needs none of this: generated code uses only constructors and `TryGetValue`, and compiled with `LangVersion` 14 (**observed, P6**). So Torpor's own targets (net10.0, net11.0) are unaffected. **The generator does not require `[Union]`** (Decision 2, rule 1): a net10.0 domain that will not pair C# 15 with net10.0 (a supported compiler switch, but a pairing of language and framework Microsoft does not support, **reasoned**) declares the same struct without the attribute and reads it with `TryGetValue` in C# 14 (**observed, P6**, build only); it loses the exhaustive `switch`, not the explicit state. The sample's domain is net10.0 and the repository already builds with `LangVersion` `latest` (`Directory.Build.props`), so the sample takes the polyfill. Open question 7.

## Decision 2: where it lives, how Torpor finds it, and what generated code emits

**The domain owns the type; Torpor recognizes it by shape; the infrastructure names it once.**

```csharp
// In the infrastructure (mapping) assembly, once:
[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Reference<,>))]
```

- **`ReferenceTypeAttribute`** (`Torpor.Mapping`, `AllowMultiple = false`, assembly target) takes the open generic type. The generator reads it from the semantic model; it never runs. A `ManyToOne` in an assembly without it is **TORP0068**.
- **Why a declaration and not a search.** The infrastructure generator cannot see the private field's type (ADR-0003), so it must be told which type to name. Today it searches the entity's assembly for a `LazyRef` in a `LazyLoading` namespace (TORP0030). A search by shape would have to walk every type of every assembly the domain references (the kernel may be its own assembly), and the shape is not unique: any two-case union whose first case is a class, such as a functional library's `Either<TLeft, TRight>`, matches it. One line is explicit, cheap and deterministic. Alternatives recorded: (a) search the entity's assembly and its direct references, fall back to the attribute on ambiguity: two paths for one fact; (b) name the type on each call, `ManyToOne<Reference<Customer, CustomerId>, Customer, CustomerId>("_customer")`: no assembly-level declaration and no one-kernel limit, but three type arguments on every reference, two of them repeated, for a fact that is the same on every call of the assembly.
- **One reference type per infrastructure assembly.** Two domains with two different kernels mapped by one infrastructure assembly are not supported (split the mappings); they share a kernel in the cases seen so far. Alternative (b) is the way out if a model needs it.

**The shape contract** (checked on metadata; struct members and public members survive in reference assemblies, ADR-0003 finding 2):

0. the type is **accessible from the infrastructure assembly** (public, or internal with `InternalsVisibleTo`), as every type generated code names (TORP0017's rule);
1. a generic **struct** definition with **exactly two** type parameters. `[System.Runtime.CompilerServices.Union]` (matched by full name from any assembly, a polyfill counts) is **not required**: the generator does not use it, only the language does (Decision 1, net10.0);
2. **exactly two** public instance constructors with one parameter: one whose parameter is the first type parameter (the target; nullable annotation allowed), one whose parameter is the second (the key). No other one-parameter public constructor (with `[Union]` it would be a third case, and matches would stop being exhaustive; the generator could not read it either way);
3. public instance `bool TryGetValue(out T)` and `bool TryGetValue(out TId)`: the generator reads through them;
4. closable over each `ManyToOne<TTarget, TId>` of the assembly: `TTarget` and `TId` satisfy the type's constraints.

What the language needs for the domain's matches, `object? Value` and `HasValue`, and the `T?` annotation that makes the `null` arm compulsory, are **not** persistence requirements: their absence on a `[Union]` type is a **warning** (TORP0071), because the domain's matches would box through `Value` (32 bytes per read of a key, **observed, P5**) or miss `default` silently (**observed, P2**).

The nested `IUnionMembers` provider form (private constructors, static `Create`) is **not** accepted: the public constructors are exactly what the domain writes anyway, and one creation form keeps the generated code and its tests single.

**Diagnostics** (category `Torpor.Mapping`; the ids follow those reserved by ADR-0019 to ADR-0021 and are allocated at implementation):

| Id | Severity | Rule |
|---|---|---|
| TORP0068 | Error | A `ManyToOne` (or an `.Inverse(...)` naming a reference field) and no `[assembly: ReferenceType(...)]` |
| TORP0069 | Error | The declared type does not have the shape: the message names the first failing rule (0 to 3) and what was found (inaccessible, a class, arity 3, a third one-parameter constructor, a private target constructor, `TryGetValue(out TId)` missing, the `IUnionMembers` form, a closed type such as `Reference<Customer, CustomerId>` instead of `Reference<,>`) |
| TORP0070 | Error | The type cannot be closed over a `ManyToOne`'s `TTarget` and `TId` (rule 4), reported on that call: for example `where TId : struct` and a `string` identifier |
| TORP0071 | Warning | A `[Union]` reference type without `HasValue` or `Value`, or whose target constructor's parameter is not annotated `T?`: the domain's matches will box, or a `switch` without a `null` arm will throw on `default` |

**What the generated persistence emits** (one accessor per reference, in the existing `Accessors` class; **observed, P1**, including Native AOT):

```csharp
[UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_customer")]
public static extern ref global::Shop.Kernel.Reference<Customer, CustomerId> Customer(Order entity);

// hydration, non-NULL key:
Customer(entity) = new global::Shop.Kernel.Reference<Customer, CustomerId>(key);

// the written key:
ref var reference = ref Customer(entity);
if (reference.TryGetValue(out Customer target)) return CustomerTargetId(target);   // the target's own identifier
return reference.TryGetValue(out CustomerId key) ? key : default(CustomerId?);
```

- **No private member of the reference type is named.** The generic accessor holder `LazyRefState<T, TId>`, the layout contract `src/Shared/LazyRefLayout.cs` and the layout probes of `Verify()` disappear: the contract with the domain is its public shape. `Verify()` keeps probing the entity's field by name, so a field declared with another type fails at startup naming it (ADR-0008's mechanism, unchanged).
- Generated code never matches with `switch` and never reads `Value`, so it needs no C# 15 and never boxes. The emitter writes every type name `global::`-qualified (the listing abbreviates the entity types), since the accessor named `Customer` would otherwise shadow the type `Customer` (the family of trap P3 shows).

**`Torpor.Domain` is removed**, with `LazyRef`, its generator, TORP0032's analyzer and `LazyRefLayout`. Generating `Reference` there as an option for domains that accept an analyzer would keep two paths (a generated type found by convention, a declared type found by attribute) for 50 lines of source. Open question 2.

## Decision 3: the mapping

- **`ManyToOne<TTarget, TId>("_field")` does not change**, nor `.Column(...)`, nor nullability from `TTarget`'s annotation (ADR-0008, Decision 1). The field's declared type must be the declared reference type closed over `TTarget` (unannotated) and `TId`; `Verify()` checks it at startup. `.Inverse("_order")` of a collection (ADR-0009, Decision 4) names a reference field the same way.
- **The field type does not choose between two behaviours.** There is no "`LazyRef` today, the union tomorrow" switch on the same mapping call: `LazyRef` goes (Decision 5). Coexistence would cost: two member writers and two hydration paths behind one DSL call; the lazy loader, `AssociationLoaders.Reference` and ADR-0017 Decision 4 kept alive for one of them; TORP0030 and TORP0032 kept; every reference test run twice; and two meanings of `order.Customer` in one model. Open question 6 records that the owner has not chosen between replacing and coexisting.
- **Diagnostics:** TORP0028 (target not mapped), TORP0029 (`TId` is not the target's identifier type) and TORP0031 (self-reference or cycle) are unchanged. **TORP0030 is retired** (replaced by TORP0068 to TORP0071), **TORP0032 is retired** with `Torpor.Domain`; retired ids are not reused.

## Decision 4: session semantics

### Hydration

- **A non-NULL key becomes key-only; NULL becomes no target**; NULL on a NOT NULL mapping throws at hydration as today (ADR-0008, Decision 1). The cost per row and reference is one 32-byte store through the accessor: no allocation, no lookup, and no loader write (today `AttachLoaders` writes a delegate into every reference of every hydrated entity).
- **The identity map is not consulted at hydration** (rejected for its cost): one tracker lookup and one hash probe per row and non-NULL reference on every query, for targets nobody asked for. A key-only reference whose target is tracked costs one `Initialize` call and no statement.
- **One exception, at no lookup cost: a child read through its owner's collection** (a lazy, batched or fetched load, ADR-0009/ADR-0017) through an `.Inverse` edge holds its owner as **loaded**: the owner is in hand (the touched bag's owner, or the slot owner chosen by the row's own foreign key, ADR-0017 Decision 3), so `line.Order` is the order the line was read through. The rule is the same for a newly hydrated child and for one already tracked whose reference is key-only **with the owner's key**: it becomes loaded (the key is unchanged, so the snapshot and dirty state are not touched; no column value is overwritten, ADR-0009 Decision 3). A tracked child whose reference is loaded, empty, or names another key (the domain moved it in memory) is left as it is. Open question 3 confirms it.

### Loading is an explicit session call: `Initialize`

```csharp
await session.InitializeAsync(order, OrderAssociations.Customer, cancellationToken);   // one owner
await session.InitializeAsync(orders, OrderAssociations.Customer, cancellationToken);  // many owners, one statement
```

- **The name is `Initialize`, not `Load`.** NHibernate's `session.Load<T>(id)` returns an uninitialized proxy for a key, which is the opposite (ADR-0008 declined it for that reason); `NHibernateUtil.Initialize(proxy)` is NHibernate's "load this association now", and Torpor already names it `ISession.Initialize(Async)` for collections (ADR-0009, Decision 3). The supervisor's working name `LoadAsync` is Open question 4.
- **Signatures** (`ISession`, sync and async twins, as every session call): `void Initialize<TEntity>(TEntity owner, Association<TEntity> association)`, `ValueTask InitializeAsync<TEntity>(TEntity owner, Association<TEntity> association, CancellationToken = default)`, and the same two with `IEnumerable<TEntity> owners`. The descriptors are ADR-0017's generated `<Stem>Associations` members; this ADR builds `ManyToOneAssociation<TEntity, TTarget>`, designed there and not built. Overload resolution is unambiguous: a list of owners cannot infer `TEntity` for the single-owner form against an `Association<Order>` (**reasoned**; slice 2 has the test).
- **Rules, for a reference descriptor:**
  1. each owner must be tracked by this session (`ArgumentException` naming the entity otherwise, as `Initialize` of another session's collection); a `null` owner is `ArgumentException` naming its position (`ArgumentNullException` for the one-owner form); the same instance twice counts once; an owner marked removed is accepted (nothing about it reaches the database; ADR-0017 accepts removed owners as candidates for the same reason); each owner's tenant ownership is checked with the throwing check (ADR-0017, Decision 5), before any statement;
  2. owners whose reference holds no target or a loaded target are skipped; key-only references give the keys;
  3. a key whose target the session tracks (not removed) costs no statement; a key whose target is **removed** throws `ObjectNotFoundException`, as ADR-0008 Decision 4 does for an unloaded reference to a deleted target;
  4. the remaining distinct keys: none, no statement; one, the target's `SelectById`; more, `SELECT … WHERE id = ANY($1) [AND tenant = $2]` through ADR-0017's `KeyCollector`, `SelectByKeys` and `CallStaging` (Decision 7 and 8 there), rows through the tracked entity path (identity map first, never overwritten, tenant rows checked at admission);
  5. **a key with no row throws `ObjectNotFoundException`** (the first missing key in the owners' order) and **nothing is written**: outside an explicit transaction nothing is published; inside one the rows already read stay tracked and the transaction is not affected (no driver failure). A key whose row belongs to another tenant is filtered out by the tenant predicate and is therefore "no row"; the message says "no row visible to this session" and names the session's tenant when it has one, so a cross-tenant key is not reported as plain corruption;
  6. only after every key resolved, each owner's field is rewritten to **loaded** through the generated accessor, in the owners' order.
- **For a collection descriptor** the many-owner form runs ADR-0017 Decision 5's collection rule over the given owners instead of a query's result (one `fk = ANY($1)` statement, empty bags initialized). The one-owner form does what `Initialize(order.Lines)` does. **The descriptor form is the canonical spelling** for both kinds of association; `Initialize(collection)` stays as NHibernate's shape and is a deliberate synonym. The descriptor form adds something the collection form cannot do: it works when the domain exposes its collection through a wrapper such as `AsReadOnly()`, which `Initialize(collection)` rejects (ADR-0009, Decision 2's trade-off).
- Like `Get`, it **never flushes**; it is refused while a statement of the session reads (`OpenReaderGuard`); a disposed session throws `ObjectDisposedException` as every other session call; a session that must be discarded throws its own exception. In a supplied-connection session (ADR-0018) its statements run in the application's transaction like every other read.
- **Generated contract and dispatch** (no reflection, no `MakeGenericType`):

  ```csharp
  public readonly record struct ManyToOneEdge(Type Target, string Column, ReferenceField Field);

  [EditorBrowsable(EditorBrowsableState.Never)]
  public abstract class ReferenceField                      // Torpor.Sessions.Associations
  {
      private protected ReferenceField() { }

      public static ReferenceField For<TEntity, TTarget, TId>(
          ReferenceKey<TEntity, TId> read, ReferenceTarget<TEntity, TTarget> write)
          where TEntity : class where TTarget : class where TId : notnull, IEquatable<TId>;
  }

  public delegate bool ReferenceKey<in TEntity, TId>(TEntity entity, [MaybeNullWhen(false)] out TId key);  // ADR-0017's, kept
  public delegate void ReferenceTarget<in TEntity, in TTarget>(TEntity entity, TTarget target);
  ```

  `For` returns an internal sealed `ReferenceField<TEntity, TTarget, TId>`. `read` yields the key of a **key-only** reference only; `write` stores a loaded target (generated: `static (e, t) => Accessors.Customer(e) = new(t)`). Generated code passes `static` lambdas over its accessors, so no delegate is allocated per call. **`TId` is closed by the field itself:** `ReferenceField` declares `internal abstract` operations (`InitializeAsync(...)`, `Initialize(...)`, `Fetch(...)`) that the sealed generic subclass implements by calling the generic loading code (`ReferenceInitialization.Run<TEntity, TTarget, TId>`, in `Torpor.Sessions.Loading`) with its own type arguments. `IAssociationVisitor<TEntity, TResult>` gains `ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget>)`; the loading visitor finds the edge by the descriptor's index in the compiled entity and calls its field's operation. So the descriptor stays free of `TId` and of loading (ADR-0017's slice 3 review fixes), and the one generic hop is a virtual call on an object the generated code created with closed types, which Native AOT compiles ahead of time. This replaces ADR-0017 Decision 6's `ReferenceKeyReader`, which only read; the factory guard (a field created for another entity, target or identifier type than the edge says throws when the factory builds) carries over.

### Query-level fetch (ADR-0017 Decision 5, reference half, amended)

`session.Query<Order>().Fetch(OrderAssociations.Customer)` and `session.GetAsync(orderId, OrderAssociations.Customer)` run rules 2 to 6 above over the returned parents, **and write the fields** in the composite statement's `Complete`, after the staging is published. ADR-0017 said "`LazyRef` fields are not written; the amended loader finds them": with no loader, the field is the only place the result can go. A dangling key fails the call with `ObjectNotFoundException` (ADR-0008: a dangling key is corruption, never a silent `null`); Open question 5.

### Reading, disposal and batching

- **Reading never touches the session.** A loaded reference reads after dispose; a key-only one stays key-only and says so; nothing throws `LazyInitializationException` for a reference (the type stays for collections). **ADR-0017 Decision 4's amended loader dissolves**: there is no loader to amend, and the question the owner left open needs no answer.
- **A hydrated entity no longer keeps its session alive through its references** (ADR-0001 and ADR-0008, Consequences); only uninitialized bags hold a loader.
- **Batched loading by the target's class-level `BatchSize`** (ADR-0017 Decision 4) **is moot** for references: batching amortizes an implicit trigger, and there is none. The many-owner `Initialize` and the query fetch are the explicit batches. `ClassMapping<T>.BatchSize` is not built; TORP0060, which ADR-0017 and ADR-0019 held free for its duplicate, stays unallocated and may be given to another rule.

### Writes, dirty checking, ordering, cascade, tenancy, queries

| Topic | Rule |
|---|---|
| Written key | No target: NULL (a NOT NULL mapping refuses the write before SQL, as today). Key only: the key. Loaded: the target's own identifier, through the target-id accessor that exists today. |
| `Set(entity, wrongId)` mismatch (ADR-0008, Decision 5) | **Gone by construction**: a loaded reference holds no separate key. The written-key check and its message are deleted. |
| "Set both sides" (ADR-0009, Decision 4) | The child's back-reference key is its **written key** (the row above), read through the reference's public shape by `CollectionMemberWriter`'s `…BackReference` accessor instead of `LazyRef`'s `HasValue`/`Id`: no target gives an empty `BackReference`, key-only gives the key, loaded gives the target's identifier. The check compares what the child's row will hold with the owner's key, which is what the database will see. A `ReferenceEquals(target, owner)` comparison for a loaded back-reference was considered and rejected: it would refuse a child pointing at another instance with the same key (an entity of another session the domain assigned), which writes a correct row, and Torpor's identifiers are assigned before `Add`, so an owner without its key does not occur. |
| Loaded target that is new and not added | As today: not detected; the database's foreign key decides (ADR-0008 Decision 5, Open question 4 unchanged). |
| Snapshot and dirty checking | The snapshot stores the nullable key, computed as the written key (ADR-0008, Decision 5). `Initialize` (key only → loaded, same key) does not dirty the row; assigning another key or a target with another identifier dirties the one column. |
| Flush ranks | Unchanged: `ManyToOneEdge` per reference (ADR-0008, Decision 6). |
| Cascade | None on a many-to-one, as today. |
| Tenancy | A loaded target's tenant is verified at the write as today (`WriteTenantVerification`, reading `TryGetValue(out T)` instead of `IsLoaded`/`Value`); `Initialize` and fetch statements carry the target's tenant predicate and check owners and rows (ADR-0017, Decision 8). |
| Criteria and DTO projections | Unchanged: `OrderColumns.CustomerId` filters on the key column and never loads; projections read columns. ADR-0014's `order.Customer.Id` path (deferred) no longer compiles with a `Reference` property; `order.CustomerId` remains. |
| `AttachLoaders` | Its reference half disappears (`AssociationLoaders.Reference`, the reference part of `IReferenceSource`); an entity whose only associations are references gets the empty body. |

### Explicit-state collections: out of scope

Collections stay the plain `IList<T>` field Torpor swaps for a `PersistentBag<T>` (ADR-0009, ADR-0019). An explicit-state collection is not built, because the trade differs from a reference's: a key-only reference costs one key and nothing else, while "not loaded" is the normal state of every hydrated owner's collection, and the bag already exposes it (`LazyCollections.IsInitialized`, `Initialize(Async)`). A union over a collection would also break what the bag does in place: `Add` on an unloaded bag is queued without a load (ADR-0009, Decision 2), orphans are detected from the bag's snapshot, and the delete cascade loads the bag of a removed owner. What it would take: a hand-written `Collection<T>` union with a loaded case (`IList<T>`, the bag) and an unloaded case (a marker: the session knows the owner); the domain matching before every read and every write; `Initialize` rewriting the field; a decision about queued adds (refuse them, or a third case); and a lazy-read path that no longer exists. Worth doing only if a model shows that hidden collection loads hurt; `BatchSize` and `Fetch` cover the cost today.

## Decision 5: what happens to `LazyRef`, `Torpor.Domain` and the earlier ADRs

- **Removed:** `LazyRef<T, TId>`, the `Torpor.Domain` package (generator, analyzer, `build/Torpor.Domain.props`), `src/Shared/LazyRefLayout.cs`, `LazyRefs`, `LazyRefState`, TORP0030, TORP0032, the reference loader (the reference cases of `LazyLoadReentrancyTests` are rewritten against `Initialize`, which the guard refuses the same way). `tests/Torpor.Spikes.AotAccess` keeps its historical fixtures.
- **Migration** (no customers; the sample and the fixture domains are the users):

  | `LazyRef` | `Reference` |
  |---|---|
  | `private LazyRef<Customer, CustomerId> _customer;` | `private Reference<Customer, CustomerId> _customer;` |
  | `_customer.Set(customer, customer.Id)` | `_customer = customer` |
  | `_customer.SetId(id)` | `_customer = id` |
  | `_customer.Clear()` | `_customer = default` |
  | `_customer.HasValue`, `_customer.Id` | a `switch` (Decision 1), or `_customer is not null` |
  | `_customer.Value` (loads) | a `switch`; load first with `InitializeAsync(order, OrderAssociations.Customer)` or `Fetch` |

  The domain adds the documented `Reference` source to its kernel (and, on net10.0, the two polyfill types); the infrastructure adds `[assembly: ReferenceType(typeof(Reference<,>))]`; the domain project drops the `Torpor.Domain` analyzer reference and the props import.
- **Sample:** `Ordering.Domain` gets `Kernel/Reference.cs` and the polyfill (net10.0); `Order.Customer` returns `Reference<Customer, CustomerId>`; the walkthrough step that read `order.Customer` after `GetAsync<Customer, CustomerId>` (an identity-map hit through the lazy loader) calls `InitializeAsync(order, OrderAssociations.Customer)` and matches; `OrderLine._order` becomes a `Reference<Order, OrderId>` loaded by its bag (Decision 4).
- **What the earlier ADRs must say after this one** (a one-line pointer in each header, written in the documentation slice):
  - **ADR-0008:** Decision 2 (`LazyRef`, `Torpor.Domain`, the layout contract) superseded by Decisions 1 and 2 here; Decision 3 (sync `Value`, loader, attach points) superseded by `Initialize`; Decision 4's rows about `Value` replaced by "reading never loads"; Decision 5's mismatch check gone; Decision 7's TORP0030 and TORP0032 retired; Open questions 2 (load or throw: neither, the domain matches), 3 (`LoadAsync(owner, selector)`: built as `Initialize(owner, association)`), 7 (`Value!` ergonomics) and 8 (`DiagnosticSuppressor`, gone with the package) answered.
  - **ADR-0017:** Decision 4's reference half withdrawn (no loader; class-level `BatchSize` not built; TORP0060 released); Decision 5's reference half amended (fields written, dangling key throws); Decision 6's `ReferenceKeyReader` replaced by `ReferenceField`; the "readable after dispose" deviation and Amendment 2's unconfirmed point dissolved.
  - **ADR-0019, Open question 1:** answered by neither A, B nor C as written: the child declares a `Reference` from its own kernel, without `Torpor.Domain`, with no hidden load and no scalar field. `.Key(...)` stays the unidirectional form.
  - **ADR-0009, Decision 4:** the "set both sides" check reads the child's reference through its public shape (its written key), no longer through `LazyRef`'s state accessors.
  - **ADR-0001 and ADR-0003:** option B's generated lazy types and the separate domain generator no longer exist for references; the infrastructure generator reads the domain's public shape only. ADR-0003's Consequences placed the `partial`-property sugar (ADR-0001 option E) in `Torpor.Domain`; with the package gone that path closes too, and would need a new decision (and an analyzer the first user's rule forbids).

## Decision 6: deviations from NHibernate

| Behaviour | NHibernate | Torpor | Reason |
|---|---|---|---|
| Lazy many-to-one | A proxy subclass, initialized transparently when a member other than the key is read (**observed**, ADR-0008) | A `Reference<T, TId>` field whose state the domain matches; no transparent load | No proxies under Native AOT and sealed entities (ADR-0001); the owner's choice of an explicit state over a hidden `SELECT` (spec risk 13) |
| `session.Load<T>(id)` | An uninitialized proxy for a key | None: the domain writes the key (`_customer = id`) | Same; a key-only reference is the proxy's honest equivalent |
| Initializing an association | `NHibernateUtil.Initialize(proxy)` | `session.Initialize(Async)(owner, association)`, and a many-owner form in one statement | No proxy object to pass; the session must rewrite the owner's field |
| Use after the session closed | `LazyInitializationException` for an uninitialized proxy (**observed**, ADR-0008) | No exception: a key-only reference reads as key-only | Reading never touches the session |
| Batch loading of references | `batch-size` on the target class batches proxy initialization (**observed**, ADR-0017) | Not offered; many-owner `Initialize` and `Fetch` are explicit batches | Nothing triggers a load implicitly |
| A child read through its parent's collection | Its many-to-one resolves to the parent instance the session holds (**reasoned**: the identity map) | Loaded with the owner the bag was read through | Same result, no lookup (Decision 4) |
| Missing row | `ObjectNotFoundException` at proxy initialization | `ObjectNotFoundException` from `Initialize` or a fetch, the field unchanged | Parity of name; the failure moves to the explicit call |

## Decision 7: implementation slices, in order, with their tests

Write each test first and keep its red evidence; each slice ends green, under `dotnet build` with 0 warnings. Mutation checks follow `tasks/lessons.md` (assert the mutated text changed and the mutated build has 0 errors; restore and rebuild).

Slices 1 and 2 are **one merge** (two commits on one branch): slice 1 removes the lazy loader, and without slice 2's `Initialize` nothing could load a reference and the sample's walkthrough would have no replacement for its `order.Customer` step. `main` never holds a state in which references cannot load.

1. **Shape recognition and the generated reference (`feat(mapping)!`, first commit of the merge).** `ReferenceTypeAttribute`; the shape reader; TORP0068 to TORP0071; `ReferenceMemberWriter` rewritten (hydration, written key, snapshot key, tenant verification); `CollectionMemberWriter`'s back-reference accessor rewritten (ADR-0009 Decision 4); `LazyRefState`, `LazyRefs`, `LazyRefLayout`, TORP0030 and the reference loader removed; every fixture domain that holds a `LazyRef` (`Torpor.Testing.Publishing`, `Torpor.Testing.Albums`, the generator tests' domains, the sample) migrated to a kernel `Reference`; `Torpor.Domain` and its project references deleted in the same commit, since this commit removes its last use. Tests:
   - generator: the documented source recognized from a project reference, from a metadata-only reference, from a net10.0 domain with the internal polyfill (a test with `InternalsVisibleTo` to the infrastructure under warnings as errors, to catch a CS0436 clash with the runtime's types) and from a net10.0 domain without `[Union]`; one test per near miss (inaccessible; a class; arity 1 and 3; a third one-parameter constructor; a private target constructor; `TryGetValue(out TId)` missing; the `IUnionMembers` form; a closed type in the attribute); TORP0071 for a `[Union]` type without `HasValue` and for a target constructor taking `T`; no attribute with a `ManyToOne`, and with an `.Inverse` naming a reference field (TORP0068); a `struct`-constrained key with a `string` identifier (TORP0070, on the call); emitted code compiles with warnings as errors; incremental caching unchanged; the sample's generated code changes only in reference members;
   - fake database: NULL and non-NULL keys hydrate to no target and key-only; NOT NULL and NULL throws; written key for each state; assigning a target with the same key is not dirty, another key dirties one column; a loaded target of another tenant is refused at the write; "set both sides" with a back-reference in each state (empty and another key refused, key-only and loaded with the owner's key accepted, a loaded target of another instance with the owner's key accepted); flush ranks unchanged (existing ordering tests green, ADR-0008's rank mutation re-run);
   - mutations: (1) write the key-only key for a loaded target → the "loaded writes the target's identifier" test fails; (2) hydrate every key as no target → the hydration test fails; (3) build the back-reference from the key-only case only → the loaded "set both sides" test fails.
2. **`Initialize` (`feat(sessions)!`, second commit of the merge).** `ManyToOneAssociation`, `ReferenceField` and its dispatch, `IAssociationVisitor.ManyToOne`, the four `ISession` members, generated `<Stem>Associations` for entities with only references (ADR-0017's announced TORP0012 source break), the sample walkthrough step. Fake database, sync and async: one owner with a tracked target sends nothing and writes loaded; untracked sends one `= $1`; many owners send one `= ANY($1)` with distinct untracked keys in owner order; skipped states; a removed target throws; a missing key throws `ObjectNotFoundException` naming it, writes no field, tracks nothing outside a transaction and leaves the explicit transaction usable; a key of another tenant gives the "not visible to this session" message; an owner of another session throws `ArgumentException`; a `null` owner, a duplicated owner, a removed owner; tenant predicate bound; refused by the guard during hydration; disposed and discarded sessions; overload resolution with a `List<Order>` and with one `Order`; the many-owner form with a collection descriptor sends one `fk = ANY($1)`; the one-owner form with a collection descriptor over an `AsReadOnly()` exposure. Mutation: write the fields before the statement → the missing-key test fails.
3. **Reference fetch and the owner of a bag's children (`feat(queries)!`).** Criteria `Fetch(Customer)` and `Get(id, Customer)`: round trips counted (2 and 2; 1 on a tracked target), fields loaded after `Complete`, a failed fetch writes no field, a dangling key throws. Children read by a lazy, batched or fetched bag load hold their owner as loaded; an already tracked child with the owner's key becomes loaded, one with another key or a loaded target keeps it. Mutation: write before publication → the failure test fails.
4. **PostgreSQL, Native AOT, documentation (`test`/`docs`).** Scenarios under JIT and `scripts/test-npgsql-aot.sh` (exit 0, 0 IL warnings): hydration, `InitializeAsync` of one and of many owners with a `Guid` value-object key and a plain `Guid`, fetch with paging, tenant-scoped targets, a supplied-connection session, the sample walkthrough; the ADR headers of Decision 5 updated; spec §2.3 and §6 rewritten. Benchmark gate (`--compare main`): get-by-id and list of an entity with one reference, allocations not above today's (expected lower: 8 bytes less per reference in the entity, no loader write), time within noise.

## What the proof showed

| # | Fact (observed, JIT and Native AOT unless stated) |
|---|---|
| P1 | A net11.0 domain referencing nothing of Torpor declared the union by hand; the second assembly wrote key-only and loaded values into the private field of a sealed class through `[UnsafeAccessor]` with the public constructors, read them back with `TryGetValue`, and the domain's exhaustive `switch` with a `null` arm read all three states. Implicit conversions `_customer = customer`, `= key`, `= default` compiled. Native AOT publish (`osx-arm64`): 0 IL warnings, same output as JIT. |
| P2 | With a `T` constructor, a `switch` without a `null` arm compiled with no warning and threw `SwitchExpressionException` on `default`. With a `T?` constructor, the same switch warned CS8655; assigning a `null` `Customer?` gave no target; type patterns still used `TryGetValue` (0 bytes). |
| P3 | `Customer => 1` inside a class with a `Customer` property: CS0150 (constant expected); `Customer _ =>` compiles. |
| P4 | `Unsafe.SizeOf`: `Reference<Customer, CustomerId>` 32, `Reference<Customer, Guid>` 32, `Reference<Customer, string>` 24; a struct with `LazyRef`'s fields over `<Customer, CustomerId>` or `<Customer, Guid>` 40. |
| P5 | Allocated bytes over 100,000 iterations (`GC.GetAllocatedBytesForCurrentThread`): domain `switch` on key-only and on loaded, 0; hydrate + initialize + written key, 0; storing a key into a heap slot, 0; reading `Value` of a key-only reference, 3,200,000 (32 B per read, boxing). The compiler's `union (Customer, CustomerId)`: creating from a key 3,200,000 under JIT and 0 under Native AOT when the value never escapes; stored into a heap slot 3,200,000 under both. A generic `Reference<T, TId>` with a struct key (`CustomerId`, `Guid`) works with the pattern. |
| P6 | net10.0 domain, SDK 11: without the polyfill CS0246 (`Union`, `IUnion`); with an `internal` polyfill and the default C# 14, CS9327 at each conversion and pattern; with `LangVersion` `latest`, it builds and a net11.0 consumer's `switch` over it uses union matching. SDK 10.0.404: CS8652 unless `LangVersion` `preview`. The persistence assembly compiled with `LangVersion` 14. The same struct without `[Union]`/`IUnion` in a net10.0 project with the default C# 14 compiled and was read with `TryGetValue` (build only). |

Not verified: a net10.0 *application* published with Native AOT (the proof's net10.0 domain ran inside the net11.0 AOT app); Roslyn's `ForAttributeWithMetadataName` on an assembly-level attribute (slice 1 confirms, or the generator reads `Compilation.Assembly.GetAttributes()`); the Torpor session path end to end (slices 2 to 4).

## Consequences

- The domain sees whether a reference is loaded, and every load is a visible, asynchronous-capable session call: no sync I/O in a getter (spec risk 13 closed for references), no `LazyInitializationException` for references, no session kept alive by them.
- The first user's domain holds references with no Torpor package; every domain carries about 50 lines of kernel source (and two polyfill types on net10.0) instead of an analyzer reference.
- **Breaking:** every `LazyRef` field, call and package reference; `ManyToOneEdge`, `AssociationLoaders`, `ISession` (four members), the generated persistence; `Torpor.Domain` disappears; reading a reference that was lazily loaded now needs an `Initialize` or a fetch, or the domain's `switch` reports key-only.
- Code that relied on transparent loading must now load explicitly; forgetting it is not an exception at the read but a key-only state that the domain must handle, which is the point.
- Hydration of a reference writes one 32-byte struct and no delegate.
- A NOT NULL reference still costs every domain `switch` a `null` arm (the type cannot express "required"; only the mapping and the write refuse an empty one).

## Open questions (for the owner)

1. **Case types: `T`/`TId` or named states `Loaded<T>`/`Unloaded<TId>`.** The owner asked for states "Unloaded, Empty, Loaded … algo assim". Named wrappers say it literally but cost two more kernel types and `Loaded<Customer>(var customer)` in every match. **Recommendation:** `T`/`TId`, the types already name the states. **Default:** `T`/`TId`.
2. **`Torpor.Domain` generating the documented source** for domains that accept an analyzer. **Recommendation:** no; one path, 50 lines of source. **Default:** the package is removed (slice 1).
3. **Children read through their owner's collection hold the owner as loaded** (Decision 4). **Recommendation:** yes, it costs a store and no lookup. **Default:** yes (slice 3).
4. **`Initialize` versus `LoadAsync`.** **Recommendation:** `Initialize(Async)`, NHibernate's and Torpor's existing name; `Load` means a proxy in NHibernate. **Default:** `Initialize(Async)`.
5. **A dangling key in a fetch or a many-owner `Initialize`:** throw, or leave that owner key-only. **Recommendation:** throw (ADR-0008: dangling keys are corruption). **Default:** throw.
6. **Replace or coexist** with `LazyRef`. **Recommendation:** replace (Decision 3 lists what coexistence costs). **Default:** replace.
7. **net10.0 domains: the polyfill and `LangVersion` 15, or the struct without `[Union]`.** Both are recognized (Decision 2, rule 1). The first gives exhaustive matching on a language and framework pairing Microsoft does not support; the second stays on supported C# 14 and reads with `TryGetValue`. **Recommendation:** document both, show the first in the sample (the repository already builds with `latest`), and move domains to net11.0 when they can. **Default:** as recommended.
