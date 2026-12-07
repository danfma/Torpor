using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// What a member that is an association writes beyond the columns it shares with every member: its
/// edge in the entity's associations and the statement that wires it to the session's loader. A
/// separate capability, not part of <see cref="IMemberWriter"/>, so a scalar or a component does not
/// carry methods it would leave empty; the emitter selects the writers that have it with
/// <c>OfType&lt;IAssociationWriter&gt;</c>. Many-to-one only: collections have their own capability, <see cref="ICollectionWriter"/>, as their edges are another type.
/// </summary>
internal interface IAssociationWriter
{
    /// <summary>The position of the association among its kind, in declaration order: its edge's place and its loader's index.</summary>
    int Index { get; }

    /// <summary>
    /// The expression of the association's edge, as <c>EntityAssociations.Create</c> takes it. The
    /// edges are written in the order of the association's index.
    /// </summary>
    string Edge();

    /// <summary>
    /// Writes the statement that gives the member's lazy reference the session's loader, inside
    /// <c>AttachLoaders</c>, where <c>loaders</c> is the session's <c>AssociationLoaders</c>.
    /// </summary>
    void WriteLoaderAttachment(CodeWriter code);
}
