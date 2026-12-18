using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Writes the owner of a collection into the reference of a child the collection loaded (ADR-0022,
/// Decision 4): generated code creates one for an edge whose child holds a full reference to the
/// owner, from a static method over its accessors. It writes the owner only when the child's
/// reference holds only that owner's key, so the key, the snapshot and the dirty state do not change.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class OwnerReference
{
    private protected OwnerReference() { }

    /// <summary>Creates the writer of one edge.</summary>
    /// <typeparam name="TOwner">The entity that owns the collection.</typeparam>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="write">Writes the owner into the child's reference when it holds only the owner's key.</param>
    /// <returns>The writer.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static OwnerReference For<TOwner, TChild>(Action<TChild, TOwner> write)
        where TOwner : class
        where TChild : class
    {
        ArgumentNullException.ThrowIfNull(write);

        return new Typed<TOwner, TChild>(write);
    }

    /// <summary>Gets the entity type that owns the collection.</summary>
    internal abstract Type OwnerType { get; }

    /// <summary>Gets the member entity.</summary>
    internal abstract Type ChildType { get; }

    /// <summary>Gives the child the owner it was read through.</summary>
    internal abstract void Write(object child, object owner);

    /// <summary>
    /// Writes <paramref name="owner"/> into each inverse member's reference when that reference holds
    /// only the owner's key (ADR-0022, Decision 4).
    /// </summary>
    internal void WriteAll<TChild>(IList<TChild> members, object owner)
        where TChild : class
    {
        foreach (var member in members)
        {
            Write(member, owner);
        }
    }

    private sealed class Typed<TOwner, TChild>(Action<TChild, TOwner> write) : OwnerReference
        where TOwner : class
        where TChild : class
    {
        internal override Type OwnerType => typeof(TOwner);

        internal override Type ChildType => typeof(TChild);

        internal override void Write(object child, object owner) =>
            write((TChild)child, (TOwner)owner);
    }
}
