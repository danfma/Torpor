using System;

namespace Torpor.Testing.Kernel;

/// <summary>
/// A many-to-one association whose load state the domain can see (ADR-0022): no target (<c>default</c>),
/// only the key of the target (<see cref="Unloaded{TId}"/>), or the target itself (<see cref="Loaded{T}"/>).
/// This is the variant for a domain on C# 14 (net10.0): the same struct without the <c>[Union]</c> attribute, which
/// Torpor does not need (ADR-0022, Decision 1); it loses the exhaustive <c>switch</c>, not the explicit state.
/// Read it through <see cref="Target"/>, <see cref="Key"/> and <see cref="HasValue"/>, which never load
/// anything, or match on the states where each one means something else.
/// </summary>
/// <typeparam name="T">The target entity.</typeparam>
/// <typeparam name="TId">The identifier type of the target.</typeparam>
public readonly struct Reference<T, TId>
    where T : class, IIdentified<TId>
    where TId : notnull, IEquatable<TId>
{
    private readonly T? _target;
    private readonly TId _key;
    private readonly bool _hasKey;

    /// <summary>Creates a reference that holds its target, or none.</summary>
    /// <param name="loaded">The loaded state, or <see langword="null"/> for no target.</param>
    public Reference(Loaded<T>? loaded)
    {
        if (loaded is { Target: null })
        {
            throw new ArgumentException("A loaded reference needs its target.", nameof(loaded));
        }

        _target = loaded?.Target;
        _key = default!;
    }

    /// <summary>Creates a reference that holds only the key of its target, or none.</summary>
    /// <param name="unloaded">The key-only state, or <see langword="null"/> for no target.</param>
    public Reference(Unloaded<TId>? unloaded)
    {
        // A value-type key is never null; saying so keeps the check from boxing it in an unoptimized build.
        if (!typeof(TId).IsValueType && unloaded is { Key: null })
        {
            throw new ArgumentException("A key-only reference needs its key.", nameof(unloaded));
        }

        _key = unloaded is { } state ? state.Key : default!;
        _hasKey = unloaded.HasValue;
    }

    /// <summary>Gets the state as the boxing view the language falls back to; read it through the members instead.</summary>
    public object? Value =>
        _target is not null ? new Loaded<T>(_target)
        : _hasKey ? new Unloaded<TId>(_key)
        : null;

    /// <summary>Gets whether the reference points at something: a target or a key.</summary>
    public bool HasValue => _target is not null || _hasKey;

    /// <summary>Gets whether the target instance is held.</summary>
    public bool IsLoaded => _target is not null;

    /// <summary>Gets the target; throws when only the key is held or nothing is.</summary>
    public T Target => _target ?? throw NotLoaded();

    /// <summary>Gets the target, or <see langword="null"/> when it is not held.</summary>
    public T? TargetOrDefault => _target;

    /// <summary>Gets the key of the target; throws when the reference is empty.</summary>
    public TId Key =>
        _target is not null ? _target.Id
        : _hasKey ? _key
        : throw Empty();

    /// <summary>Makes a reference that holds <paramref name="target"/>; <see langword="null"/> gives no target.</summary>
    /// <param name="target">The target.</param>
    public static implicit operator Reference<T, TId>(T? target) =>
        new(target is null ? null : new Loaded<T>(target));

    /// <summary>Makes a reference that holds only <paramref name="key"/>.</summary>
    /// <param name="key">The key of the target.</param>
    public static implicit operator Reference<T, TId>(TId key) => new(new Unloaded<TId>(key));

    /// <summary>Reads the loaded state.</summary>
    /// <param name="value">The state when the target is held.</param>
    /// <returns><see langword="true"/> when the target is held.</returns>
    public bool TryGetValue(out Loaded<T> value)
    {
        value = new Loaded<T>(_target!);

        return _target is not null;
    }

    /// <summary>Reads the key-only state.</summary>
    /// <param name="value">The state when only the key is held.</param>
    /// <returns><see langword="true"/> when only the key is held.</returns>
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
