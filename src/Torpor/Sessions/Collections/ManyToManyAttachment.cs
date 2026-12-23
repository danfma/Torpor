using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Wires the many-to-many fields of an entity as it reaches the session, and checks them at the
/// flush (ADR-0035). Until Torpor loads and writes join tables, a session refuses whatever would
/// need either. Generated persistence calls it; the domain never does.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ManyToManyAttachment
{
    /// <summary>
    /// Throws when an entity being added holds a list with members nothing would write, or the
    /// list a session made for another row, before the session tracks the entity.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field.</param>
    /// <param name="entity">The entity that holds it.</param>
    /// <param name="collection">The name of the collection's field.</param>
    /// <param name="origin">How the entity reached the session.</param>
    /// <exception cref="NotSupportedException">The join rows of the list would have to be written.</exception>
    public static void EnsureAdoptable<T>(
        IList<T>? field,
        object entity,
        string collection,
        EntityOrigin origin
    )
        where T : class
    {
        if (
            origin != EntityOrigin.Added
            || field is null
            || (IsOwnList(field, entity) && !((UnloadableList<T>)field).HidesStoredMembers)
        )
        {
            return;
        }

        // A session's list is checked first: counting it would blame the entity it came from.
        if (field is UnloadableList<T> or PersistentBag<T> || field.Count > 0)
        {
            throw ManyToManyNotSupported.Of(entity.GetType(), collection);
        }
    }

    /// <summary>
    /// Wires the collection field of an entity: a lazy read-only bag for a loaded one, a list that
    /// refuses every use for an added one. An entity the session never saw keeps its list, unless
    /// it is the bag an earlier session gave this entity.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field.</param>
    /// <param name="entity">The entity that holds it.</param>
    /// <param name="loader">The session's loader of the collection.</param>
    /// <param name="collection">The name of the collection's field.</param>
    /// <param name="origin">How the entity reached the session.</param>
    public static void Attach<T>(
        ref IList<T> field,
        object entity,
        CollectionLoader<T> loader,
        string collection,
        EntityOrigin origin
    )
        where T : class
    {
        switch (origin)
        {
            case EntityOrigin.Loaded:
                field = new PersistentBag<T>(entity, loader, items: null, modified: false);

                break;
            case EntityOrigin.Added:
                field = new UnloadableList<T>(entity, collection, fromLoad: false);

                break;
            case EntityOrigin.Unseen:
                // A read-only bag holds nothing the database does not, so a fresh one loses nothing.
                if (
                    field is PersistentBag<T> bag
                    && ReferenceEquals(bag.Owner, entity)
                    && !ReferenceEquals(bag.Loader, loader)
                )
                {
                    field = new PersistentBag<T>(entity, loader, items: null, modified: false);
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(origin), origin, null);
        }
    }

    /// <summary>
    /// Refuses, in a flush, a change that would need join rows written: a replaced list, or the
    /// delete of an owning side. An eviction detaches the session's bag.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field.</param>
    /// <param name="cascade">The session's pass over the entity's collections.</param>
    /// <param name="entity">The entity that holds the field.</param>
    /// <param name="index">The position of the edge among the entity's many-to-many edges.</param>
    /// <param name="collection">The name of the collection's field.</param>
    /// <param name="owning">Whether the entity's side owns the join table.</param>
    /// <exception cref="NotSupportedException">The join table would have to be written.</exception>
    public static void EnsureUnchanged<T>(
        IList<T>? field,
        in CollectionCascade cascade,
        object entity,
        int index,
        string collection,
        bool owning
    )
        where T : class
    {
        if (cascade.Evicts)
        {
            Detach(field, in cascade, index);

            return;
        }

        if (!cascade.ChecksWrites || cascade.Mode == CascadeMode.Forgotten)
        {
            return;
        }

        if (cascade.Mode == CascadeMode.Removed)
        {
            if (owning && !cascade.TryReportRefusal())
            {
                throw ManyToManyNotSupported.OfDelete(entity.GetType(), collection);
            }

            return;
        }

        if (!IsSessionList(field, in cascade, entity, index) && !cascade.TryReportRefusal())
        {
            throw ManyToManyNotSupported.Of(entity.GetType(), collection);
        }
    }

    private static void Detach<T>(IList<T>? field, in CollectionCascade cascade, int index)
        where T : class
    {
        // Another session's bag is not this session's to touch.
        if (field is PersistentBag<T> bag && cascade.Loaders.HoldsManyToMany(index, bag.Loader))
        {
            bag.Detach();
        }
    }

    private static bool IsSessionList<T>(
        IList<T>? field,
        in CollectionCascade cascade,
        object entity,
        int index
    )
        where T : class =>
        field switch
        {
            UnloadableList<T> list => list.BelongsTo(entity),
            PersistentBag<T> bag => ReferenceEquals(bag.Owner, entity)
                && cascade.Loaders.HoldsManyToMany(index, bag.Loader),
            _ => false,
        };

    private static bool IsOwnList<T>(IList<T> field, object entity)
        where T : class => field is UnloadableList<T> list && list.BelongsTo(entity);
}
