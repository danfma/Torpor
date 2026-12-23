using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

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
        IElementWriteRecorder? elementWrites = null
    )
    {
        _visitor = visitor;
        Owner = owner;
        Mode = mode;
        Loaders = loaders;
        EntryIndex = entryIndex;
        ElementWrites = elementWrites;
    }

    internal object Owner { get; }

    internal CascadeMode Mode { get; }

    internal ICollectionLoaders Loaders { get; }

    internal int EntryIndex { get; }

    internal IElementWriteRecorder? ElementWrites { get; }

    /// <summary>Whether the visit is the flush or its dry run, which decide what gets written.</summary>
    internal bool ChecksWrites => _visitor.DecidesWrites;

    /// <summary>Whether the visit evicts the entity, so a field detaches what the session put in it.</summary>
    internal bool Evicts => _visitor.Detaches;

    /// <summary>
    /// Tells the dirty check that the flush would refuse the field being visited, so it answers that
    /// something is pending instead of throwing (ADR-0025, item 6).
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if the visit is the dirty check, which has now recorded the refusal;
    /// <see langword="false"/> if it is a flush, whose caller must throw.
    /// </returns>
    internal bool TryReportRefusal()
    {
        if (_visitor is not ICollectionInspection inspection)
        {
            return false;
        }

        inspection.CountRefusal();

        return true;
    }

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
