using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Wires the collection fields of an entity as it reaches the session (ADR-0009, Decision 2).
/// Generated persistence calls it from <c>AttachLoaders</c>; the domain never does.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CollectionAttachment
{
    /// <summary>
    /// Refuses a field that <see cref="Attach"/> would refuse, and changes nothing. Generated
    /// persistence checks every collection of an entity before it attaches any, so an entity the
    /// session rejects is not left partly adopted.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the collection edge.</param>
    /// <param name="origin">Whether the entity was loaded, added, or is an instance the session never saw that is being deleted.</param>
    /// <exception cref="InvalidOperationException">The list is the bag of another owner.</exception>
    public static void EnsureAdoptable<T>(
        IList<T> field,
        object owner,
        CollectionLoader<T> loader,
        EntityOrigin origin
    )
        where T : class
    {
        switch (origin)
        {
            case EntityOrigin.Loaded:
                break;
            case EntityOrigin.Unseen or EntityOrigin.Added:
                PersistentBag<T>.EnsureNotShared(field, owner, loader);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
        }
    }

    /// <summary>
    /// Puts a <see cref="PersistentBag{T}"/> in a collection field: an uninitialized one for a loaded
    /// entity, whose domain-built list is discarded; one that wraps the domain's list for an added
    /// entity, so its members are kept and nothing loads; an uninitialized one for an instance the
    /// session never saw and deletes, so the delete cascade loads the children the database holds.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the collection edge.</param>
    /// <param name="origin">Whether the entity was loaded, added, or is an instance the session never saw that is being deleted.</param>
    /// <remarks>
    /// A bag of another session, in an entity this session meets through <c>Add</c> or the delete of an
    /// instance it never saw, is replaced by one of this session over the same members.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The list of an added entity is the bag of another owner.</exception>
    public static void Attach<T>(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader,
        EntityOrigin origin
    )
        where T : class
    {
        switch (origin)
        {
            case EntityOrigin.Loaded:
                field = new PersistentBag<T>(owner, loader, items: null, modified: false);

                break;
            case EntityOrigin.Unseen:
                PersistentBag<T>.AdoptUnseen(ref field, owner, loader);

                break;
            case EntityOrigin.Added:
                PersistentBag<T>.AdoptAdded(ref field, owner, loader);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
        }
    }

    /// <summary>
    /// Refuses an element collection field that <see cref="AttachElement{TElement}"/> would refuse,
    /// without mutating it (ADR-0036).
    /// </summary>
    /// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the element collection edge.</param>
    /// <param name="origin">Whether the entity was loaded, added, or unseen.</param>
    public static void EnsureElementAdoptable<TElement>(
        IList<TElement> field,
        object owner,
        ElementCollectionLoader<TElement> loader,
        EntityOrigin origin
    )
    {
        switch (origin)
        {
            case EntityOrigin.Loaded:
                break;
            case EntityOrigin.Unseen:
                PersistentElementBag<TElement>.EnsureNotShared(field, owner, loader);

                break;
            case EntityOrigin.Added:
                PersistentElementBag<TElement>.EnsureAdoptable(field, owner, loader);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
        }
    }

    /// <summary>
    /// Wires an element collection field to a <see cref="PersistentElementBag{TElement}"/> according
    /// to <paramref name="origin"/> (ADR-0036): <see cref="EntityOrigin.Loaded"/> starts unloaded
    /// with <c>Unknown</c> stored rows; <see cref="EntityOrigin.Added"/> starts initialized and
    /// modified, also with <c>Unknown</c> stored rows (copying fixed/read-only arrays); <see cref="EntityOrigin.Unseen"/>
    /// leaves the field untouched so delete never loads or inserts.
    /// </summary>
    /// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the element collection edge.</param>
    /// <param name="origin">Whether the entity was loaded, added, or unseen.</param>
    public static void AttachElement<TElement>(
        ref IList<TElement> field,
        object owner,
        ElementCollectionLoader<TElement> loader,
        EntityOrigin origin
    )
    {
        switch (origin)
        {
            case EntityOrigin.Loaded:
                field = PersistentElementBag<TElement>.Hydrated(owner, loader);

                break;
            case EntityOrigin.Unseen:
                PersistentElementBag<TElement>.EnsureNotShared(field, owner, loader);

                break;
            case EntityOrigin.Added:
                PersistentElementBag<TElement>.AdoptAdded(ref field, owner, loader);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
        }
    }
}
