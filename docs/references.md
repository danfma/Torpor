# Many-to-one references in the domain

A many-to-one association is a field of a type **the domain declares itself**, so the domain
references nothing of Torpor, analyzers included ([ADR-0022](adr/0022-explicit-reference-state.md)).
This page publishes that type, how the infrastructure names it, and how a reference is read and
loaded. The working copy is the Ordering sample's kernel
(`samples/Ordering/Ordering.Domain/Kernel`).

## The type

Keep these files in the domain's own kernel (about 60 lines). The generator recognizes the type by
its **shape** (two public one-parameter constructors over a loaded and a key-only state, a
`TryGetValue` for each, and `HasValue`); `[Union]` is optional and only gives the compiler an
exhaustive `switch`. A startup probe in the generated `Verify()` checks that the type behaves as its
shape says.

```csharp
namespace Ordering.Domain.Kernel;

public interface IIdentified<out TId>
{
        TId Id { get; }
}
```

```csharp
namespace Ordering.Domain.Kernel;

public readonly record struct Loaded<T>(T Target)
    where T : class;

namespace Ordering.Domain.Kernel;

public readonly record struct Unloaded<TId>(TId Key)
    where TId : notnull;
```

```csharp
using System;
using System.Runtime.CompilerServices;

namespace Ordering.Domain.Kernel;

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
        if (loaded is { Target: null })
        {
            throw new ArgumentException("A loaded reference needs its target.", nameof(loaded));
        }

        _target = loaded?.Target;
        _key = default!;
    }

            public Reference(Unloaded<TId>? unloaded)
    {
        if (!typeof(TId).IsValueType && unloaded is { Key: null })
        {
            throw new ArgumentException("A key-only reference needs its key.", nameof(unloaded));
        }

        _key = unloaded is { } state ? state.Key : default!;
        _hasKey = unloaded.HasValue;
    }

        public object? Value =>
        _target is not null ? new Loaded<T>(_target)
        : _hasKey ? new Unloaded<TId>(_key)
        : null;

        public bool HasValue => _target is not null || _hasKey;

        public bool IsLoaded => _target is not null;

        public T Target => _target ?? throw NotLoaded();

        public T? TargetOrDefault => _target;

        public TId Key =>
        _target is not null ? _target.Id
        : _hasKey ? _key
        : throw Empty();

            public static implicit operator Reference<T, TId>(T? target) =>
        new(target is null ? null : new Loaded<T>(target));

            public static implicit operator Reference<T, TId>(TId key) => new(new Unloaded<TId>(key));

                public bool TryGetValue(out Loaded<T> value)
    {
        value = new Loaded<T>(_target!);

        return _target is not null;
    }

                public bool TryGetValue(out Unloaded<TId> value)
    {
        value = new Unloaded<TId>(_key);

        return _hasKey;
    }

    private InvalidOperationException NotLoaded() =>
        _hasKey
            ? new(
                $"The {typeof(T).Name} '{_key}' is not loaded: initialize the association or fetch it with the query."
            )
            : Empty();

    private static InvalidOperationException Empty() =>
        new($"The reference to {typeof(T).Name} is empty.");
}
```

On **net10.0** the language's union types are not in the runtime: either declare the polyfill below
and build with `LangVersion` `latest` (the repository does), or declare the same struct **without**
`[Union]` and `IUnion` on C# 14, which loses the exhaustive `switch` and keeps the explicit state.
Generated code uses only the constructors and `TryGetValue`, so it compiles with C# 14 either way.

```csharp
// C# 15 declares these in the runtime of net11.0; a net10.0 domain declares them itself (ADR-0022,
// Decision 1). They are internal: the language finds them by name, and a consumer on net11.0
// meets the runtime's own.
namespace System.Runtime.CompilerServices;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
internal sealed class UnionAttribute : Attribute;

internal interface IUnion
{
    object? Value { get; }
}
```

The target entities implement the kernel's `IIdentified<TId>`; `Id` must be the identifier the
mapping declares. A domain that rejects that constraint drops it and the loaded branch of `Key`: Torpor
reads the written key from the target's mapped identifier, never from `Key`.

## The infrastructure names it once

```csharp
[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Reference<,>))]
```

One reference type per infrastructure assembly. A refused declaration is TORP0068 (none),
TORP0069 (not the shape, with the first rule it breaks), TORP0070 (it cannot be closed over a
mapping's target and key) or TORP0071 (a `[Union]` whose constructors take non-nullable states, so
a `switch` without a `null` arm compiles silently and throws on `default`).

## Three ways to write the same method

```csharp
// (a) read it: never loads, never does I/O, throws a named exception when the state is wrong
public string ShippingName => _customer.Target.Name;

// (b) match it, where each state means something else: the compiler checks every case
public bool CanShipTo(Address address) => _customer switch
{
    Loaded<Customer>(var customer) => customer.Ships(address),
    Unloaded<CustomerId> => throw new InvalidOperationException("Load the customer first."),
    null => false,
};

// (c) write it by assignment
public void PlaceFor(Customer customer) => _customer = customer;      // loaded
public void PlaceFor(CustomerId customer) => _customer = customer;    // key only
public void ClearCustomer() => _customer = default;                   // no target
```

## Loading

Reading never touches the session. Loading is a session call, asynchronous first:

```csharp
await session.InitializeAsync(order, OrderAssociations.Customer, ct);                 // one owner
await session.InitializeAsync(orders, OrderAssociations.Customer, ct);                // many owners, one id = ANY($1)
var page = await session.Query<Order>().Take(20).Fetch(OrderAssociations.Customer).ListAsync(ct);
var one = await session.GetAsync(orderId, OrderAssociations.Customer, ct);
```

A target the session tracks costs no statement; a key with no row visible to the session throws
`ObjectNotFoundException` and writes no field. A child read through its owner's collection holds
its owner as loaded.

## A key only

`ManyToOne<Customer?, CustomerId>("_customerId").KeyOnly()` maps a field of type `CustomerId?` as the
association's only member: no reference type, no descriptor. Load the target with
`GetAsync(order.CustomerId)` if it is ever needed.
