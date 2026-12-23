namespace Torpor.Sessions.Associations;

/// <summary>A typed port for association operations; descriptors depend on no session implementation.</summary>
internal interface IAssociationVisitor<TEntity, out TResult>
    where TEntity : class
{
    TResult OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class;

    TResult ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class;

    TResult ManyToMany<TTarget>(ManyToManyAssociation<TEntity, TTarget> association)
        where TTarget : class;

    TResult ElementCollection<TElement>(
        ElementCollectionAssociation<TEntity, TElement> association
    );
}
