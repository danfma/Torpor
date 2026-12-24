using System;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Refusals of a tracker, one message each, for one entity type and its identifier; those that other
/// types of the tracking code raise too are shared from here. Not every refusal is here: some are
/// built where they are raised. They are built, not thrown: the caller throws.
/// </summary>
internal static class TrackingRefusals<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    public static InvalidOperationException BeingWritten(TId id, string action) =>
        new(
            $"The '{typeof(TEntity).FullName}' with identifier '{id}' is being written by a flush; {action} it after the flush returns."
        );

    public static InvalidOperationException IdentifierAltered(TId tracked, TId current) =>
        new(
            $"The identifier of an instance of '{typeof(TEntity).FullName}' was altered from '{tracked}' to '{current}'."
        );

    public static InvalidOperationException MarkedForDeletion(TId id) =>
        new(
            $"An instance of '{typeof(TEntity).FullName}' with identifier '{id}' is marked for deletion; flush before adding another instance with this identifier."
        );

    public static WrongClassException WrongClass(
        Type expectedType,
        TId id,
        object? discriminatorValue
    ) => new(typeof(TEntity), expectedType, id, discriminatorValue);

    public static InvalidOperationException AlreadyTracked(TId id) =>
        new(
            $"Another instance of '{typeof(TEntity).FullName}' with identifier '{id}' is already tracked by this session."
        );

    /// <summary>A new child of a key-owning collection that no owner holds (ADR-0019).</summary>
    public static InvalidOperationException UnownedChild(
        TEntity child,
        TId id,
        OwnerKeyEdge edge
    ) =>
        new(
            $"'{child.GetType().Name}' with identifier '{id}' is a child of the collection {edge.Owner}.{edge.Collection}, which owns its key {edge.Columns}, but it is in no {edge.Owner}'s collection: add it to its owner's collection."
        );
}
