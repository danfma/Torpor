using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The associations of one entity type, as its generated persistence declares them (ADR-0008,
/// Decisions 3 and 6): the graph the session ranks flushes by and sizes its loaders from. It belongs to the
/// session side, not to <see cref="Sql.EntityShape"/>, which stays the table, its columns and its key.
/// Many-to-one edges (ADR-0008) and inverse one-to-many collections (ADR-0009).
/// </summary>
/// <remarks>
/// Part of the binary contract with generated code, which breaks before 1.0 as
/// <see cref="MappingCatalog"/> documents. Immutable, so one instance serves every session.
/// </remarks>
public sealed class EntityAssociations
{
    private readonly ManyToOneEdge[] _manyToOne;
    private readonly OneToManyEdge[] _oneToMany;
    private readonly ElementCollectionEdge[] _elementCollections;

    private EntityAssociations(
        ManyToOneEdge[] manyToOne,
        OneToManyEdge[] oneToMany,
        ElementCollectionEdge[] elementCollections
    )
    {
        _manyToOne = manyToOne;
        _oneToMany = oneToMany;
        _elementCollections = elementCollections;
    }

    /// <summary>
    /// Gets the many-to-one edges, in declaration order: the position of an edge is the index of its
    /// association descriptor.
    /// </summary>
    public ReadOnlySpan<ManyToOneEdge> ManyToOne => _manyToOne;

    /// <summary>
    /// Gets the one-to-many edges, in declaration order: the position of an edge is the index its
    /// loader is asked for (<see cref="Loading.AssociationLoaders.Collection{TChild}"/>).
    /// </summary>
    public ReadOnlySpan<OneToManyEdge> OneToMany => _oneToMany;

    /// <summary>
    /// Gets the element collection edges, in declaration order: the position of an edge is the index
    /// its loader is asked for (<see cref="Loading.AssociationLoaders.ElementCollection{TElement}"/>).
    /// </summary>
    public ReadOnlySpan<ElementCollectionEdge> ElementCollections => _elementCollections;

    /// <summary>Gets whether the entity has no association at all.</summary>
    public bool IsEmpty =>
        _manyToOne.Length == 0 && _oneToMany.Length == 0 && _elementCollections.Length == 0;

    /// <summary>Gets whether the entity owns at least one collection (entity or element).</summary>
    public bool HasCollections => _oneToMany.Length > 0 || _elementCollections.Length > 0;

    /// <summary>Gets whether the entity owns at least one element collection.</summary>
    internal bool HasElementCollections => _elementCollections.Length > 0;

    /// <summary>Gets the associations of an entity that has none.</summary>
    public static EntityAssociations None { get; } = new([], [], []);

    /// <summary>Creates the associations of an entity without element collections.</summary>
    /// <param name="manyToOne">The many-to-one edges, in declaration order.</param>
    /// <param name="oneToMany">The one-to-many edges, in declaration order.</param>
    /// <returns>The associations; <see cref="None"/> when there is no edge.</returns>
    /// <exception cref="ArgumentException">An edge names no target, child or foreign key column.</exception>
    public static EntityAssociations Create(
        ReadOnlySpan<ManyToOneEdge> manyToOne,
        ReadOnlySpan<OneToManyEdge> oneToMany = default
    ) => Create(manyToOne, oneToMany, default);

    /// <summary>Creates the associations of an entity.</summary>
    /// <param name="manyToOne">The many-to-one edges, in declaration order.</param>
    /// <param name="oneToMany">The one-to-many edges, in declaration order.</param>
    /// <param name="elementCollections">The element collection edges, in declaration order.</param>
    /// <returns>The associations; <see cref="None"/> when there is no edge.</returns>
    /// <exception cref="ArgumentException">An edge is invalid or null.</exception>
    public static EntityAssociations Create(
        ReadOnlySpan<ManyToOneEdge> manyToOne,
        ReadOnlySpan<OneToManyEdge> oneToMany,
        ReadOnlySpan<ElementCollectionEdge> elementCollections
    )
    {
        foreach (var edge in manyToOne)
        {
            if (edge.Target is null || edge.Columns is not { } columns || !columns.IsComplete())
            {
                throw new ArgumentException(
                    "An association edge must name its target and the column that holds the key; create it with ManyToOneEdge.Reference or ManyToOneEdge.KeyOnly.",
                    nameof(manyToOne)
                );
            }
        }

        foreach (var edge in oneToMany)
        {
            if (edge.Child is null || edge.ForeignKey is not { } key || !key.IsComplete())
            {
                throw new ArgumentException(
                    "A collection edge must name its child and the child's foreign key column.",
                    nameof(oneToMany)
                );
            }

            if (edge.Field is null || !edge.BatchSize.IsValid)
            {
                throw new ArgumentException(
                    "A collection edge must have a field reader and a batch size made by BatchSize.From or BatchSize.One.",
                    nameof(oneToMany)
                );
            }
        }

        foreach (var edge in elementCollections)
        {
            if (edge is null)
            {
                throw new ArgumentException(
                    "An element collection edge cannot be null.",
                    nameof(elementCollections)
                );
            }
        }

        return manyToOne.IsEmpty && oneToMany.IsEmpty && elementCollections.IsEmpty
            ? None
            : new EntityAssociations(
                manyToOne.ToArray(),
                oneToMany.ToArray(),
                elementCollections.ToArray()
            );
    }
}
