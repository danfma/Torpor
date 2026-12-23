using System;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>
/// An association of an entity, named by generated code for query-level fetch (ADR-0017, Decision 5):
/// Criteria fetch and get-by-id with a fetch take one. It holds the owner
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

    /// <summary>Gets whether this association describes a one-to-many or many-to-many collection edge.</summary>
    internal virtual bool IsCollection => false;

    /// <summary>Checks the descriptor against the session's compiled entity.</summary>
    /// <param name="shape">The compiled entity's shape.</param>
    /// <param name="associations">The compiled entity's associations.</param>
    /// <exception cref="ArgumentException">The descriptor describes another entity or edge.</exception>
    internal abstract void Validate(EntityShape shape, EntityAssociations associations);

    internal abstract TResult Accept<TResult>(IAssociationVisitor<TEntity, TResult> visitor);

    internal bool SameEdge(Association<TEntity> other) =>
        ReferenceEquals(Shape, other.Shape) && Index == other.Index && GetType() == other.GetType();

    /// <summary>
    /// Refuses a descriptor of a type that does not have the member: in a table-per-hierarchy the
    /// root's associations also hold those its subtypes declare (ADR-0034, §4.2).
    /// </summary>
    private protected void RequireDeclaredBy(Type declaring)
    {
        if (!typeof(TEntity).IsAssignableTo(declaring))
        {
            throw NotOf($"'{declaring.FullName}' declares it");
        }
    }

    /// <summary>The exception a descriptor that does not describe the compiled entity gives.</summary>
    private protected ArgumentException NotOf(string reason) =>
        new(
            $"The association '{Name}' does not describe the entity '{typeof(TEntity).FullName}' this session compiled: {reason}."
        );
}
