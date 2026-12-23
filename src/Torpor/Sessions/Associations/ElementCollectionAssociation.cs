using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>An element collection association of <typeparamref name="TEntity"/> holding <typeparamref name="TElement"/> values (ADR-0036).</summary>
/// <typeparam name="TEntity">The entity that owns the collection.</typeparam>
/// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
public sealed class ElementCollectionAssociation<TEntity, TElement> : Association<TEntity>
    where TEntity : class
{
    private ElementCollectionAssociation(EntityShape shape, int index, string name)
        : base(shape, index, name) { }

    internal override bool IsCollection => true;

    internal override void Validate(EntityShape shape, EntityAssociations associations)
    {
        if (!ReferenceEquals(Shape, shape))
        {
            throw NotOf("it was generated for another mapping");
        }

        if (Index >= associations.ElementCollections.Length)
        {
            throw NotOf(
                $"the entity has {associations.ElementCollections.Length} element collections"
            );
        }

        var edge = associations.ElementCollections[Index];

        if (edge.ElementType != typeof(TElement))
        {
            throw NotOf($"its element collection holds '{edge.ElementType}'");
        }

        RequireDeclaredBy(edge.OwnerType);
    }

    internal override TResult Accept<TResult>(IAssociationVisitor<TEntity, TResult> visitor) =>
        visitor.ElementCollection(this);

    internal IEnumerable<TElement> CollectionOf(TEntity entity, EntityAssociations associations) =>
        (IEnumerable<TElement>?)associations.ElementCollections[Index].ReadField(entity)
        ?? throw new InvalidOperationException(
            $"The association '{Name}' of entity '{typeof(TEntity).FullName}' has a null collection field: give the association its collection before initializing it."
        );

    /// <summary>
    /// Creates the descriptor for generated code; not an application extension point. It is public
    /// only because generated code lives in the mapping assembly.
    /// </summary>
    /// <param name="shape">The owner persistence's cached shape.</param>
    /// <param name="index">The edge's index among the owner's element collection edges.</param>
    /// <param name="name">The mapped member name.</param>
    /// <returns>The descriptor.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static ElementCollectionAssociation<TEntity, TElement> Generated(
        EntityShape shape,
        int index,
        string name
    ) => new(shape, index, name);
}
