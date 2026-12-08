using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>A one-to-many collection of <typeparamref name="TEntity"/> with members of <typeparamref name="TChild"/> (ADR-0017, Decision 5).</summary>
/// <typeparam name="TEntity">The entity that owns the collection.</typeparam>
/// <typeparam name="TChild">The member entity.</typeparam>
public sealed class OneToManyAssociation<TEntity, TChild> : Association<TEntity>
    where TEntity : class
    where TChild : class
{
    private OneToManyAssociation(EntityShape shape, int index, string name)
        : base(shape, index, name) { }

    /// <summary>
    /// Creates the descriptor for generated code; not an application extension point. It is public
    /// only because generated code lives in the mapping assembly.
    /// </summary>
    /// <param name="shape">The owner persistence's cached shape.</param>
    /// <param name="index">The edge's index among the owner's one-to-many edges.</param>
    /// <param name="name">The mapped member name.</param>
    /// <returns>The descriptor.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static OneToManyAssociation<TEntity, TChild> Generated(
        EntityShape shape,
        int index,
        string name
    ) => new(shape, index, name);

    /// <summary>
    /// Checks the descriptor against the session's compiled entity: the same cached shape, an index in
    /// range, and an edge whose child is <typeparamref name="TChild"/>.
    /// </summary>
    /// <param name="shape">The compiled entity's shape.</param>
    /// <param name="associations">The compiled entity's associations.</param>
    /// <exception cref="System.ArgumentException">The descriptor describes another entity or edge.</exception>
    internal void Validate(EntityShape shape, EntityAssociations associations)
    {
        if (!ReferenceEquals(Shape, shape))
        {
            throw NotOf("it was generated for another mapping");
        }

        if (Index >= associations.OneToMany.Length)
        {
            throw NotOf($"the entity has {associations.OneToMany.Length} collections");
        }

        if (associations.OneToMany[Index].Child != typeof(TChild))
        {
            throw NotOf($"its collection holds '{associations.OneToMany[Index].Child}'");
        }
    }
}
