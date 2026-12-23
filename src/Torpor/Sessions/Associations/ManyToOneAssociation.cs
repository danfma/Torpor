using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>A many-to-one reference of <typeparamref name="TEntity"/> to <typeparamref name="TTarget"/> (ADR-0022, Decision 4).</summary>
/// <typeparam name="TEntity">The entity that owns the reference.</typeparam>
/// <typeparam name="TTarget">The target entity.</typeparam>
public sealed class ManyToOneAssociation<TEntity, TTarget> : Association<TEntity>
    where TEntity : class
    where TTarget : class
{
    private ManyToOneAssociation(EntityShape shape, int index, string name)
        : base(shape, index, name) { }

    /// <summary>
    /// Checks the same cached shape, an index in range, and a loadable edge whose target is
    /// <typeparamref name="TTarget"/>.
    /// </summary>
    internal override void Validate(EntityShape shape, EntityAssociations associations) =>
        _ = FieldOf(shape, associations);

    /// <summary>
    /// Validates the descriptor against the entity as the session compiled it and gives the field of
    /// its reference: the one place a key-only member, which has no target to load, is refused.
    /// </summary>
    /// <param name="associations">The compiled entity's associations.</param>
    /// <returns>The field that reads the key of a key-only reference and writes a loaded target.</returns>
    /// <exception cref="ArgumentException">The descriptor does not describe a loadable reference of the entity.</exception>
    internal ReferenceField FieldOf(EntityAssociations associations) =>
        FieldOf(Shape, associations);

    private ReferenceField FieldOf(EntityShape shape, EntityAssociations associations)
    {
        if (!ReferenceEquals(Shape, shape))
        {
            throw NotOf("it was generated for another mapping");
        }

        if (Index >= associations.ManyToOne.Length)
        {
            throw NotOf($"the entity has {associations.ManyToOne.Length} references");
        }

        var edge = associations.ManyToOne[Index];

        if (edge.Target != typeof(TTarget))
        {
            throw NotOf($"its reference points to '{edge.Target}'");
        }

        var field = edge.Field
            ?? throw NotOf("its member holds only the key, so there is no target to load");

        RequireDeclaredBy(field.EntityType);

        return field;
    }

    internal override TResult Accept<TResult>(IAssociationVisitor<TEntity, TResult> visitor) =>
        visitor.ManyToOne(this);

    /// <summary>
    /// Creates the descriptor for generated code; not an application extension point. It is public
    /// only because generated code lives in the mapping assembly.
    /// </summary>
    /// <param name="shape">The owner persistence's cached shape.</param>
    /// <param name="index">The edge's index among the owner's many-to-one edges, key-only ones included.</param>
    /// <param name="name">The mapped member name.</param>
    /// <returns>The descriptor.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static ManyToOneAssociation<TEntity, TTarget> Generated(
        EntityShape shape,
        int index,
        string name
    ) => new(shape, index, name);
}
