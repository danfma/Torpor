using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The cascade pass as one entity sees it (ADR-0009, Decision 5): a value the session hands to the
/// generated persistence for that entity, which passes each of its collection fields to
/// <c>Visit</c>. Its visitor executes the cascade or inspects the writes; this value only says
/// which entity is visited and how.
/// </summary>
/// <remarks>Public only because generated code names it; <c>default</c> is not usable.</remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct CollectionCascade
{
    private readonly ICollectionVisitor _visitor;

    internal CollectionCascade(
        ICollectionVisitor visitor,
        object owner,
        CascadeMode mode,
        ICollectionLoaders loaders,
        int entryIndex = -1,
        IElementWriteRecorder? elementWrites = null,
        ICollectionWriteHost? host = null
    )
    {
        _visitor = visitor;
        Owner = owner;
        Mode = mode;
        Loaders = loaders;
        EntryIndex = entryIndex;
        ElementWrites = elementWrites;
        Host = host;
    }

    internal object Owner { get; }

    internal CascadeMode Mode { get; }

    internal ICollectionLoaders Loaders { get; }

    internal int EntryIndex { get; }

    internal IElementWriteRecorder? ElementWrites { get; }

    /// <summary>The tracker of the owner, in a flush's pass and in the check before a promotion.</summary>
    internal ICollectionWriteHost? Host { get; }

    /// <summary>
    /// Applies the collection's cascade to its owner's current state: persists, orphans and
    /// removes as the mapping says. Called by generated persistence for each collection field.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <typeparam name="TOwnerId">The identifier type of the owner.</typeparam>
    /// <param name="index">The position of the collection among the owner's one-to-many edges.</param>
    /// <param name="field">The collection field of the owner.</param>
    /// <param name="ownerId">The key of the owner.</param>
    /// <param name="backReference">Reads the key a member's back-reference holds.</param>
    /// <exception cref="InvalidOperationException">
    /// A member does not point back at the owner, a deleted member is still in a modified cascading
    /// collection, the field was replaced under orphan deletion, or two owners share a list.
    /// </exception>
    public void Visit<TChild, TOwnerId>(
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>> backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        VisitCollection(index, ref field, ownerId, backReference);

    /// <summary>
    /// Applies the cascade of a key-owning collection (ADR-0019), which has no back-reference to check:
    /// the child does not know its owner, and the session links it when the collection admits it.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <typeparam name="TOwnerId">The identifier type of the owner.</typeparam>
    /// <param name="index">The position of the collection among the owner's one-to-many edges.</param>
    /// <param name="field">The collection field of the owner.</param>
    /// <param name="ownerId">The key of the owner.</param>
    public void Visit<TChild, TOwnerId>(int index, ref IList<TChild> field, TOwnerId ownerId)
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        VisitCollection(index, ref field, ownerId, backReference: null);

    /// <summary>
    /// Visits a many-to-many field of the owner (ADR-0035). Called by generated persistence for each
    /// <c>ManyToMany</c> field: a flush writes the join rows of an owning side from it.
    /// </summary>
    /// <typeparam name="TTarget">The member entity.</typeparam>
    /// <param name="index">The position of the edge among the owner's many-to-many edges.</param>
    /// <param name="field">The collection field of the owner.</param>
    /// <exception cref="InvalidOperationException">
    /// A deleted entity is still in a changed owning collection, which holds a target twice, or the
    /// list of another owner, or a read-only owner's collection changed.
    /// </exception>
    public void VisitManyToMany<TTarget>(int index, ref IList<TTarget> field)
        where TTarget : class
    {
        if (_visitor is CollectionCascadePass pass)
        {
            pass.VisitManyToMany(in this, index, ref field);
        }
        else
        {
            _visitor.VisitManyToMany(in this, index, ref field);
        }
    }

    /// <summary>
    /// Lets go of what the session holds of an owning side's join rows, and detaches the owner's own
    /// bag, for an owner that was evicted or whose delete was accepted. Another session's bag, or
    /// another owner's, is left as it is.
    /// </summary>
    internal void DetachManyToMany<TTarget>(int index, IList<TTarget> field)
        where TTarget : class
    {
        Loaders.ManyToMany<TTarget>(index).CreatedJoin?.OwnerGone(Owner);

        if (
            field is PersistentBag<TTarget> bag
            && ReferenceEquals(bag.Owner, Owner)
            && Loaders.HoldsManyToMany(index, bag.Loader)
        )
        {
            bag.Detach();
        }
    }

    /// <summary>
    /// Visits an element collection field of the owner (ADR-0036). Called by generated persistence
    /// for each <c>Bag&lt;TElement&gt;</c> field.
    /// </summary>
    /// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
    /// <typeparam name="TOwnerId">The identifier type of the owner.</typeparam>
    /// <param name="index">The position of the edge among the owner's element collections.</param>
    /// <param name="field">The collection field of the owner.</param>
    /// <param name="ownerId">The key of the owner.</param>
    public void VisitElement<TElement, TOwnerId>(
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (_visitor is CollectionCascadePass pass)
        {
            pass.VisitElement(in this, index, ref field, ownerId);
        }
        else
        {
            _visitor.VisitElement(in this, index, ref field, ownerId);
        }
    }

    // Keep the sealed write pass out of generic virtual dispatch. Only inspection uses the port.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void VisitCollection<TChild, TOwnerId>(
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (_visitor is CollectionCascadePass pass)
        {
            pass.Visit(in this, index, ref field, ownerId, backReference);
        }
        else
        {
            _visitor.Visit(in this, index, ref field, ownerId, backReference);
        }
    }
}
