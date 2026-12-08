using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// An association of an entity, named by generated code for query-level fetch (ADR-0017, Decision 5):
/// <c>ICriteria.Fetch</c> and <c>ISession.Get</c> with a fetch take one. It holds the owner
/// persistence's cached shape and the edge's index, checked against the session's compiled entity
/// where it is used.
/// </summary>
/// <typeparam name="TEntity">The entity that owns the association.</typeparam>
public abstract class Association<TEntity>
    where TEntity : class
{
    private protected Association(EntityShape shape, int index, string name)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        Shape = shape;
        Index = index;
        Name = name;
    }

    /// <summary>Gets the mapped member name, for messages.</summary>
    public string Name { get; }

    internal EntityShape Shape { get; }

    internal int Index { get; }

    /// <summary>Checks the descriptor against the session's compiled entity.</summary>
    /// <param name="shape">The compiled entity's shape.</param>
    /// <param name="associations">The compiled entity's associations.</param>
    /// <exception cref="ArgumentException">The descriptor describes another entity or edge.</exception>
    internal abstract void Validate(EntityShape shape, EntityAssociations associations);

    /// <summary>Creates the fetch of this association for one query call.</summary>
    /// <param name="loaders">The session's loaders of the entity's associations.</param>
    /// <returns>The fetch.</returns>
    internal abstract CollectionFetch FetchIn(AssociationLoaders loaders);

    /// <summary>Loads the association of a tracked entity as its first access would (ADR-0017, Decision 5).</summary>
    /// <param name="entity">The tracked entity.</param>
    /// <param name="session">The session that tracks it.</param>
    /// <param name="loaders">The session's loaders of the entity's associations.</param>
    internal abstract void LoadOf(TEntity entity, ISession session, AssociationLoaders loaders);

    /// <summary>Loads the association of a tracked entity asynchronously; see <see cref="LoadOf"/>.</summary>
    internal abstract ValueTask LoadOfAsync(
        TEntity entity,
        ISession session,
        AssociationLoaders loaders,
        CancellationToken cancellationToken
    );

    /// <summary>The exception a descriptor that does not describe the compiled entity gives.</summary>
    private protected ArgumentException NotOf(string reason) =>
        new(
            $"The association '{Name}' does not describe the entity '{typeof(TEntity).FullName}' this session compiled: {reason}."
        );
}
