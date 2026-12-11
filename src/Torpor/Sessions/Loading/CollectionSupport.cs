using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>What the collection loaders of one entity type need beyond the session: the rendered select of each edge and the owner's key.</summary>
/// <param name="Selects">The select of each collection edge, in declaration order.</param>
/// <param name="ArraySelects">The select of each collection edge by an array of owner keys, in declaration order.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
/// <param name="OwnedKeys">By edge, which leaves of the owner's key its children's <c>INSERT</c> carries; <see langword="null"/> for all of them.</param>
internal sealed record CollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey,
    bool[]?[] OwnedKeys
);
