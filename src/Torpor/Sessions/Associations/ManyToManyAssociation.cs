using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>A many-to-many collection of <typeparamref name="TOwner"/> with members of <typeparamref name="TTarget"/> (ADR-0035).</summary>
/// <typeparam name="TOwner">The entity that has the collection.</typeparam>
/// <typeparam name="TTarget">The member entity.</typeparam>
/// <remarks>
/// <c>Fetch</c>, <c>Get</c> and <c>Initialize</c> load it. This version does not yet write its join
/// table, so the loaded list is read-only.
/// </remarks>
public sealed class ManyToManyAssociation<TOwner, TTarget> : Association<TOwner>
    where TOwner : class
    where TTarget : class
{
    private ManyToManyAssociation(EntityShape shape, int index, string name)
        : base(shape, index, name) { }

    internal override bool IsCollection => true;

    internal override void Validate(EntityShape shape, EntityAssociations associations)
    {
        if (!ReferenceEquals(Shape, shape))
        {
            throw NotOf("it was generated for another mapping");
        }

        if (Index >= associations.ManyToMany.Length)
        {
            throw NotOf(
                $"the entity has {associations.ManyToMany.Length} many-to-many collections"
            );
        }

        if (associations.ManyToMany[Index].Target != typeof(TTarget))
        {
            throw NotOf($"its collection holds '{associations.ManyToMany[Index].Target}'");
        }
    }

    internal override TResult Accept<TResult>(IAssociationVisitor<TOwner, TResult> visitor) =>
        visitor.ManyToMany(this);

    internal IEnumerable<TTarget> CollectionOf(TOwner entity, EntityAssociations associations) =>
        (IEnumerable<TTarget>?)associations.ManyToMany[Index].Field.Read(entity)
        ?? throw new InvalidOperationException(
            $"The association '{Name}' of entity '{typeof(TOwner).FullName}' has a null collection field: give the association its collection before initializing it."
        );

    /// <summary>
    /// Creates the descriptor for generated code; not an application extension point. It is public
    /// only because generated code lives in the mapping assembly.
    /// </summary>
    /// <param name="shape">The owner persistence's cached shape.</param>
    /// <param name="index">The edge's index among the owner's many-to-many edges.</param>
    /// <param name="name">The mapped member name.</param>
    /// <returns>The descriptor.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static ManyToManyAssociation<TOwner, TTarget> Generated(
        EntityShape shape,
        int index,
        string name
    ) => new(shape, index, name);
}
