using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The associations of one entity type, as its generated persistence declares them (ADR-0008,
/// Decisions 3 and 6): the graph the session ranks flushes by and sizes its loaders from. It belongs to the
/// session side, not to <see cref="Sql.EntityShape"/>, which stays the table, its columns and its key.
/// Many-to-one edges today; the collection and cascade edges of later phases are added as members
/// here, without changing what the existing ones mean.
/// </summary>
/// <remarks>
/// Part of the binary contract with generated code, which breaks before 1.0 as
/// <see cref="MappingCatalog"/> documents. Immutable, so one instance serves every session.
/// </remarks>
public sealed class EntityAssociations
{
    private readonly ManyToOneEdge[] _manyToOne;

    private EntityAssociations(ManyToOneEdge[] manyToOne) => _manyToOne = manyToOne;

    /// <summary>Gets the associations of an entity that has none.</summary>
    public static EntityAssociations None { get; } = new([]);

    /// <summary>
    /// Gets the many-to-one edges, in declaration order: the position of an edge is the index its
    /// loader is asked for (<see cref="Loading.AssociationLoaders.Reference{TTarget, TId}"/>).
    /// </summary>
    public ReadOnlySpan<ManyToOneEdge> ManyToOne => _manyToOne;

    /// <summary>Gets whether the entity has no association at all.</summary>
    public bool IsEmpty => _manyToOne.Length == 0;

    /// <summary>Creates the associations of an entity.</summary>
    /// <param name="manyToOne">The many-to-one edges, in declaration order.</param>
    /// <returns>The associations; <see cref="None"/> when there is no edge.</returns>
    /// <exception cref="ArgumentException">An edge names no target.</exception>
    public static EntityAssociations Create(ReadOnlySpan<ManyToOneEdge> manyToOne)
    {
        foreach (var edge in manyToOne)
        {
            if (edge.Target is null)
            {
                throw new ArgumentException(
                    "An association edge must name its target.",
                    nameof(manyToOne)
                );
            }
        }

        return manyToOne.IsEmpty ? None : new EntityAssociations(manyToOne.ToArray());
    }
}
