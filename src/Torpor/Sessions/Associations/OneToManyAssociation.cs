using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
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
    /// Checks the same cached shape, an index in range, and an edge whose child is
    /// <typeparamref name="TChild"/>.
    /// </summary>
    internal override void Validate(EntityShape shape, EntityAssociations associations)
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

    internal override CollectionFetch FetchIn(AssociationLoaders loaders) =>
        loaders.Fetch<TChild>(Index);

    /// <summary>Initializes the collection exactly as <see cref="ISession.Initialize{TElement}"/> does, its batch included.</summary>
    internal override void LoadOf(TEntity entity, ISession session, AssociationLoaders loaders) =>
        session.Initialize(CollectionOf(entity, loaders));

    internal override ValueTask LoadOfAsync(
        TEntity entity,
        ISession session,
        AssociationLoaders loaders,
        CancellationToken cancellationToken
    ) => session.InitializeAsync(CollectionOf(entity, loaders), cancellationToken);

    private IEnumerable<TChild> CollectionOf(TEntity entity, AssociationLoaders loaders) =>
        (IEnumerable<TChild>)loaders.Associations.OneToMany[Index].Field.Read(entity)!;
}
