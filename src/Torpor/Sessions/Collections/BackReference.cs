using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The key a child's back-reference (its <c>ManyToOne</c> to the owner of a collection) holds, as
/// generated code reads it for the cascade's "set both sides" check (ADR-0009, Decision 4).
/// </summary>
/// <typeparam name="TOwnerId">The identifier type of the owner.</typeparam>
public readonly struct BackReference<TOwnerId>
    where TOwnerId : notnull, IEquatable<TOwnerId>
{
    private readonly TOwnerId? _key;

    /// <summary>Creates the back-reference of a child that points at <paramref name="key"/>.</summary>
    /// <param name="key">The key the child holds.</param>
    public BackReference(TOwnerId key)
    {
        _key = key;
        HasKey = true;
    }

    /// <summary>Gets whether the back-reference holds a key.</summary>
    public bool HasKey { get; }

    /// <summary>Tells whether the child points at <paramref name="owner"/>.</summary>
    /// <param name="owner">The key of the owner.</param>
    /// <returns><see langword="true"/> when the back-reference holds exactly that key.</returns>
    public bool Names(TOwnerId owner) =>
        HasKey && EqualityComparer<TOwnerId>.Default.Equals(_key!, owner);

    /// <inheritdoc />
    public override string ToString() => HasKey ? $"'{_key}'" : "empty";
}
