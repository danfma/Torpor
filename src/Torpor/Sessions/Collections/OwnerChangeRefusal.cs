using System;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The refusals of a key-owning collection (ADR-0019, Decision 5), one wording for every guard.
/// </summary>
internal static class OwnerChangeRefusal
{
    /// <summary>A child with no row yet is in the collection of one owner and was added to another's.</summary>
    /// <param name="childType">The child's type name.</param>
    /// <param name="childId">The child's identifier.</param>
    /// <param name="ownerType">The owner's type name.</param>
    /// <param name="collection">The collection the child was added to.</param>
    /// <param name="first">The owner whose collection holds the child already.</param>
    /// <param name="second">The owner of the collection the child was added to.</param>
    /// <param name="key">Reads the owners' identifiers.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException AlreadyInAnotherCollection(
        string childType,
        object childId,
        string ownerType,
        string collection,
        object first,
        object second,
        ICollectionOwnerKey key
    ) =>
        new(
            $"'{childType}' with identifier '{childId}' is already in the collection of {ownerType} '{key.Identify(first)}' and cannot also be in {Target(ownerType, collection, second, key)}: a child has one owner. Remove it from the first collection."
        );

    /// <summary>A child whose row belongs to an owner is added to the collection of another one.</summary>
    /// <param name="childType">The child's type name.</param>
    /// <param name="childId">The child's identifier.</param>
    /// <param name="ownerType">The owner's type name.</param>
    /// <param name="collection">The collection the child was added to.</param>
    /// <param name="rowOwner">The owner of the child's row, or <see langword="null"/> when it is known to be another one only (the child is in the initialized collection of its owner or of none).</param>
    /// <param name="target">The owner of the collection the child was added to.</param>
    /// <param name="key">Reads the owners' identifiers.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException BelongsToAnotherOwner(
        string childType,
        object childId,
        string ownerType,
        string collection,
        object? rowOwner,
        object target,
        ICollectionOwnerKey key
    )
    {
        var owner = rowOwner is null
            ? $"another {ownerType}"
            : $"{ownerType} '{key.Identify(rowOwner)}'";

        return new InvalidOperationException(
            $"'{childType}' with identifier '{childId}' belongs to {owner} (the key of its row) and cannot move to {Target(ownerType, collection, target, key)}: a key-owning collection never updates its key. Delete it and add a new child."
        );
    }

    /// <summary>A child that was deleted by identifier without being loaded, and added again, whose row's owner nobody verified.</summary>
    /// <param name="childType">The child's type name.</param>
    /// <param name="childId">The child's identifier.</param>
    /// <param name="ownerType">The owner's type name.</param>
    /// <param name="collection">The collection the child was added to.</param>
    /// <param name="target">The owner of the collection the child was added to.</param>
    /// <param name="key">Reads the owner's identifier.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException UnseenChild(
        string childType,
        object childId,
        string ownerType,
        string collection,
        object target,
        ICollectionOwnerKey key
    ) =>
        new(
            $"'{childType}' with identifier '{childId}' was deleted by its identifier without being loaded, so the session does not know which {ownerType} owns its row, and it cannot be in {Target(ownerType, collection, target, key)}: a key-owning collection never updates its key. Load it through its owner's collection instead."
        );

    /// <summary>A loaded child no load of a collection returned, added to the unloaded collection of an owner.</summary>
    /// <param name="childType">The child's type name.</param>
    /// <param name="childId">The child's identifier.</param>
    /// <param name="ownerType">The owner's type name.</param>
    /// <param name="collection">The collection the child was added to.</param>
    /// <param name="target">The owner of the collection the child was added to.</param>
    /// <param name="key">Reads the owner's identifier.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException UnknownOwner(
        string childType,
        object childId,
        string ownerType,
        string collection,
        object target,
        ICollectionOwnerKey key
    ) =>
        new(
            $"'{childType}' with identifier '{childId}' was loaded by a query of its own, so the session does not know which {ownerType} owns its row, and it cannot be added to the collection '{collection}' of {ownerType} '{key.Identify(target)}': a key-owning collection never updates its key. Initialize the collection first (session.Initialize(...)), so it returns the children it holds."
        );

    private static string Target(
        string ownerType,
        string collection,
        object owner,
        ICollectionOwnerKey key
    ) => $"{ownerType} '{key.Identify(owner)}' (the collection '{collection}')";
}
