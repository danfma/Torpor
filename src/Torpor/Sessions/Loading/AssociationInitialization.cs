using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>Initializes a tracked owner's association through its session, including lazy batching.</summary>
internal sealed class AssociationInitialization<TEntity>(
    TEntity entity,
    ISession session,
    EntityAssociations associations
) : IAssociationVisitor<TEntity, bool>
    where TEntity : class
{
    public bool OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class
    {
        session.Initialize(association.CollectionOf(entity, associations));

        return true;
    }

    public bool ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class
    {
        session.Initialize(entity, association);

        return true;
    }

    public bool ManyToMany<TTarget>(ManyToManyAssociation<TEntity, TTarget> association)
        where TTarget : class => throw ManyToManyNotSupported.Of(typeof(TEntity), association.Name);

    public bool ElementCollection<TElement>(
        ElementCollectionAssociation<TEntity, TElement> association
    )
    {
        session.Initialize(association.CollectionOf(entity, associations));

        return true;
    }
}

/// <summary>The asynchronous initializer of a tracked owner's association.</summary>
internal sealed class AsyncAssociationInitialization<TEntity>(
    TEntity entity,
    ISession session,
    EntityAssociations associations,
    CancellationToken cancellationToken
) : IAssociationVisitor<TEntity, ValueTask>
    where TEntity : class
{
    public ValueTask OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class =>
        session.InitializeAsync(association.CollectionOf(entity, associations), cancellationToken);

    public ValueTask ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class => session.InitializeAsync(entity, association, cancellationToken);

    public ValueTask ManyToMany<TTarget>(ManyToManyAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        ValueTask.FromException(ManyToManyNotSupported.Of(typeof(TEntity), association.Name));

    public ValueTask ElementCollection<TElement>(
        ElementCollectionAssociation<TEntity, TElement> association
    ) => session.InitializeAsync(association.CollectionOf(entity, associations), cancellationToken);
}
