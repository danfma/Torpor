using System;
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

    /// <summary>The exception a descriptor that does not describe the compiled entity gives.</summary>
    private protected ArgumentException NotOf(string reason) =>
        new(
            $"The association '{Name}' does not describe the entity '{typeof(TEntity).FullName}' this session compiled: {reason}."
        );
}
