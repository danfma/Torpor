using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The key of the owner of a collection, as its entity type's generated persistence reads and binds
/// it, so a collection loader shared by every owner of the type needs no type argument for the key.
/// </summary>
internal interface ICollectionOwnerKey
{
    /// <summary>Binds the owner's key as the one parameter of the collection's select.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <param name="sink">Where to add the parameter.</param>
    void Bind(object owner, ParameterSink sink);

    /// <summary>Reads the owner's key, for messages.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>The key.</returns>
    object Identify(object owner);
}
