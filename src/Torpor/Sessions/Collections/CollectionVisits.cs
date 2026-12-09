namespace Torpor.Sessions.Collections;

/// <summary>Creates the context of a generated collection visit from its visitor contract.</summary>
internal static class CollectionVisits
{
    public static CollectionCascade Enter(
        this ICollectionVisitor visitor,
        object owner,
        CascadeMode mode,
        ICollectionLoaders loaders,
        bool ownerIsVersioned = false
    ) => new(visitor, owner, mode, loaders, ownerIsVersioned);
}
