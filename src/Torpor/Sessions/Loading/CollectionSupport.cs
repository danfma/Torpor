using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>What the collection loaders of one entity type need beyond the session: the rendered select of each edge and the owner's key.</summary>
/// <param name="Selects">The select of each collection edge, in declaration order.</param>
/// <param name="ArraySelects">The select of each collection edge by an array of owner keys, in declaration order.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
internal record CollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey
)
{
    /// <summary>
    /// Gets whether the owner's composite key has any database-typed leaf (such as a native enum).
    /// Carried by the derived type rather than a field so ordinary entities keep this record at 40 bytes.
    /// </summary>
    public virtual bool HasDatabaseTypedKeys => false;

    /// <summary>Creates the collection support matching whether the owner's composite key has database-typed leaves.</summary>
    public static CollectionSupport For(
        string[] selects,
        string[] arraySelects,
        ICollectionOwnerKey ownerKey,
        bool hasDatabaseTypedKeys
    ) =>
        hasDatabaseTypedKeys
            ? new DatabaseTypedCollectionSupport(selects, arraySelects, ownerKey)
            : new CollectionSupport(selects, arraySelects, ownerKey);
}

internal sealed record DatabaseTypedCollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey
) : CollectionSupport(Selects, ArraySelects, OwnerKey)
{
    public override bool HasDatabaseTypedKeys => true;
}
