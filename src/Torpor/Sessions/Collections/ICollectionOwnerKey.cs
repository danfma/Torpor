using Torpor.Sql.Binding;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The key of the owner of a collection, as its entity type's generated persistence reads and binds
/// it, so a loader or a tracker shared by every owner of the type needs no type argument for the key:
/// the parameter of the collection's select, and, for a key-owning collection (ADR-0019), the last
/// parameter of its children's <c>INSERT</c>.
/// </summary>
internal interface ICollectionOwnerKey
{
    /// <summary>Verifies the owner's tenant ownership, then binds its key as the one parameter of the collection's select.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <param name="sink">Where to add the parameter.</param>
    void Bind(object owner, ParameterSink sink);

    /// <summary>
    /// Binds the owner's key as a parameter of a child's <c>INSERT</c>, with no ownership check: the
    /// flush verified the owner already, and the cascade verified the member.
    /// </summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <param name="sink">Where to add the parameter.</param>
    void BindForInsert(object owner, ParameterSink sink);

    /// <summary>Reads the owner's key, for messages.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>The key.</returns>
    object Identify(object owner);
}
