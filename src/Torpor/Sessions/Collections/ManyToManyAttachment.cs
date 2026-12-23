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
    /// Refuses an added entity whose list has members, or had them in a row it was loaded from,
    /// without changing the field.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="entity">The entity that has the field.</param>
    /// <param name="collection">The field's name, for messages.</param>
    /// <param name="origin">How the entity reaches the session.</param>
    /// <exception cref="NotSupportedException">The entity is added with members to link.</exception>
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
        if (field is UnloadableList<T> || field.Count > 0)
        {
            throw ManyToManyNotSupported.Of(entity.GetType(), collection);
        }
    }

    /// <summary>
    /// Replaces the field of a loaded or added entity with a list that refuses every use. An instance
    /// the session never saw, which is being deleted, keeps its field.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="entity">The entity that has the field.</param>
    /// <param name="collection">The field's name, for messages.</param>
    /// <param name="origin">How the entity reaches the session.</param>
    public static void Attach<T>(
        ref IList<T> field,
        object entity,
        string collection,
        EntityOrigin origin
    )
        where T : class
    {
        if (origin != EntityOrigin.Unseen)
        {
            field = new UnloadableList<T>(entity, collection, origin == EntityOrigin.Loaded);
        }
    }

    /// <summary>
    /// Refuses at the flush a field the domain replaced, and the delete of an owning side, whose join
    /// rows nothing would delete. <c>IsDirty</c> answers <see langword="true"/> for either instead of
    /// throwing (ADR-0025, item 6). Other collection visits pass.
    /// </summary>
    /// <typeparam name="T">The member entity.</typeparam>
    /// <param name="field">The collection field of the entity.</param>
    /// <param name="cascade">The visit of the entity.</param>
    /// <param name="entity">The entity that has the field.</param>
    /// <param name="collection">The field's name, for messages.</param>
    /// <param name="owning">Whether this side writes the join table.</param>
    /// <exception cref="NotSupportedException">The flush would have to write the join table.</exception>
    public static void EnsureUnchanged<T>(
        IList<T>? field,
        in CollectionCascade cascade,
        object entity,
        string collection,
        bool owning
    )
        where T : class
    {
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

        if ((field is null || !IsOwnList(field, entity)) && !cascade.TryReportRefusal())
        {
            throw ManyToManyNotSupported.Of(entity.GetType(), collection);
        }
    }

    private static bool IsOwnList<T>(IList<T> field, object entity)
        where T : class => field is UnloadableList<T> list && list.BelongsTo(entity);
}
