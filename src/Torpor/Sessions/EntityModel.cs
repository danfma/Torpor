using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions;

/// <summary>The non-generic root, so a catalog can hold models of different entities in one array.</summary>
internal abstract class EntityModel
{
    protected EntityModel(
        Type entityType,
        string entityName,
        Type idType,
        string persistenceName,
        EntityShape shape,
        EntityAssociations associations,
        IReadOnlyList<ColumnDefinition> columnDefinitions
    )
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(associations);
        ArgumentNullException.ThrowIfNull(columnDefinitions);

        ColumnDefinitions = DefinitionsOf(entityName, shape, columnDefinitions);
        EntityType = entityType;
        EntityName = entityName;
        IdType = idType;
        IdName = idType.FullName ?? idType.Name;
        PersistenceName = persistenceName;
        Shape = shape;
        Associations = associations;

        // A table-per-hierarchy root also holds the associations its subtypes declare (ADR-0034).
        bool Declares(Type declaring) =>
            declaring == entityType
            || (shape.DiscriminatorOrdinal >= 0 && declaring.IsAssignableTo(entityType));

        foreach (var edge in associations.ManyToOne)
        {
            if (
                edge.Field is { } field
                && (!Declares(field.EntityType) || field.TargetType != edge.Target)
            )
            {
                throw new InvalidOperationException(
                    $"The field of the reference to '{edge.Target}' of entity '{entityName}' reads '{field.EntityType}' and '{field.TargetType}': it must read the owner and the target of its edge."
                );
            }

            if (edge.Field is null && edge.DeclaringType is { } declaring && !Declares(declaring))
            {
                throw new InvalidOperationException(
                    $"The key-only reference to '{edge.Target}' of entity '{entityName}' is declared by '{declaring}', which is not the entity or one of its subtypes."
                );
            }
        }

        foreach (var edge in associations.OneToMany)
        {
            if (!Declares(edge.Field.EntityType) || edge.Field.ChildType != edge.Child)
            {
                throw new InvalidOperationException(
                    $"The field reader of the collection '{edge.Collection}' of entity '{entityName}' reads '{edge.Field.EntityType}' and '{edge.Field.ChildType}': it must read the owner and the child of its edge."
                );
            }

            if (
                edge.OwnerReference is { } ownerReference
                && (
                    ownerReference.OwnerType != edge.Field.EntityType
                    || ownerReference.ChildType != edge.Child
                )
            )
            {
                throw new InvalidOperationException(
                    $"The owner reference of the collection '{edge.Collection}' of entity '{entityName}' writes '{ownerReference.OwnerType}' into '{ownerReference.ChildType}': it must write the owner into the child of its edge."
                );
            }
        }

        foreach (var edge in associations.ElementCollections)
        {
            if (!Declares(edge.OwnerType))
            {
                throw new InvalidOperationException(
                    $"The element collection '{edge.Collection}' of entity '{entityName}' belongs to '{edge.OwnerType}', not '{entityType}'."
                );
            }
        }
    }

    /// <summary>The entity type; the references of other models name their targets by it.</summary>
    public Type EntityType { get; }

    public string EntityName { get; }

    /// <summary>The identifier type; the references of other models name it for their targets.</summary>
    public Type IdType { get; }

    public string IdName { get; }

    /// <summary>The generated persistence type the model closes over, for diagnostics.</summary>
    public string PersistenceName { get; }

    public EntityShape Shape { get; }

    /// <summary>
    /// What the mapping says about each shape column, in shape order, for schema validation
    /// (ADR-0029); empty when the persistence describes none.
    /// </summary>
    public IReadOnlyList<ColumnDefinition> ColumnDefinitions { get; }

    /// <summary>The associations of the entity: the graph flush ranks and lazy loaders come from (ADR-0008).</summary>
    public EntityAssociations Associations { get; }

    public virtual int ConcreteTypeCount => 1;

    public virtual ColumnSet UpdatableColumnsFor(byte typeTag) => default;

    public virtual ColumnSet InsertColumnsFor(byte typeTag) => default;

    public abstract void Verify();

    /// <summary>Queries an entity's tenant membership without creating a tracker or assigning ownership.</summary>
    public abstract bool HasValidMembership(object entity, MultiTenancy.TenantIdentifier? tenant);

    /// <summary>The definitions, refused unless they name the shape's columns in order, or none.</summary>
    private static ColumnDefinition[] DefinitionsOf(
        string entityName,
        EntityShape shape,
        IReadOnlyList<ColumnDefinition> definitions
    )
    {
        if (definitions.Count == 0)
        {
            return [];
        }

        var matches = definitions.Count == shape.ColumnCount;

        for (var ordinal = 0; matches && ordinal < definitions.Count; ordinal++)
        {
            matches =
                definitions[ordinal] is { } definition
                && string.Equals(
                    definition.Name,
                    shape.ColumnAt(ordinal),
                    StringComparison.Ordinal
                );
        }

        return matches
            ? [.. definitions]
            : throw new InvalidOperationException(
                $"The column definitions of entity '{entityName}' do not name the columns of table '{shape.Table}' in order: the persistence lists [{string.Join(", ", definitions.Select(definition => definition?.Name))}], the shape [{string.Join(", ", shape.Columns.ToArray())}]."
            );
    }

    /// <summary>Creates the error for a caller that named another identifier type for this entity.</summary>
    /// <param name="requested">The identifier type the caller named.</param>
    /// <returns>The exception, naming both identifier types.</returns>
    public InvalidOperationException WrongIdentifier(Type requested) =>
        new(
            $"Entity '{EntityName}' is identified by '{IdName}', not '{requested.FullName ?? requested.Name}'."
        );

    /// <summary>Creates the per-session tracker of this entity, typed by the closed persistence.</summary>
    /// <param name="statements">The SQL the owning factory rendered for this entity.</param>
    /// <param name="flushRank">Where the entity type stands in a flush, from its references (ADR-0008, Decision 6).</param>
    /// <param name="session">The session whose loaders the entity's lazy associations use.</param>
    /// <returns>A tracker that is an <see cref="EntityTracker{TEntity}"/> of the model's entity.</returns>
    public abstract EntityTracker CreateTracker(
        EntityStatements statements,
        int flushRank,
        ILoaderSession session
    );

    /// <summary>Creates the write source of this entity for a stateless session, typed by the closed persistence (ADR-0033).</summary>
    /// <param name="statements">The SQL the owning factory rendered for this entity.</param>
    /// <param name="tenant">The tenant of the session, if any.</param>
    /// <returns>A source that is a <see cref="StatelessWrites{TEntity}"/> of the model's entity.</returns>
    /// <exception cref="InvalidOperationException">The entity is tenant-scoped and the session has no tenant.</exception>
    public abstract StatelessWrites CreateStatelessWrites(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    );

    /// <summary>Creates the untracked reader of this entity for a stateless session, typed by the closed persistence (ADR-0033, Decision 5).</summary>
    /// <param name="statements">The SQL the owning factory rendered for this entity.</param>
    /// <param name="tenant">The tenant of the session, if any.</param>
    /// <returns>A reader that is an <see cref="UntrackedEntities{TEntity}"/> of the model's entity.</returns>
    /// <exception cref="InvalidOperationException">The entity is tenant-scoped and the session has no tenant.</exception>
    public abstract UntrackedEntities CreateUntrackedEntities(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    );
}

/// <summary>
/// What the session knows about an entity without naming its snapshot or persistence types. The
/// operations that need them (hydrate, capture, compare, bind) live on the tracker the model creates,
/// which is closed over both, so the session reaches them with one virtual call per operation.
/// </summary>
internal abstract class EntityModel<TEntity, TId>
    : EntityModel,
        ISubtypeTrackerSource<TEntity>,
        ISubtypeReaderSource<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    protected EntityModel(
        string persistenceName,
        EntityShape shape,
        EntityAssociations associations,
        IReadOnlyList<ColumnDefinition> columnDefinitions
    )
        : base(
            typeof(TEntity),
            typeof(TEntity).FullName ?? typeof(TEntity).Name,
            typeof(TId),
            persistenceName,
            shape,
            associations,
            columnDefinitions
        ) { }

    /// <inheritdoc />
    public EntityTracker CreateSubtypeTracker<TSub>(
        EntityTracker rootTracker,
        DiscriminatorFilter? discriminator
    )
        where TSub : class, TEntity =>
        new SubtypeTracker<TEntity, TSub, TId>(
            (EntityTracker<TEntity, TId>)rootTracker,
            discriminator
        );

    /// <inheritdoc />
    public UntrackedEntities<TSub> CreateSubtypeReader<TSub>(
        UntrackedEntities rootReader,
        DiscriminatorFilter? discriminator
    )
        where TSub : class, TEntity =>
        new SubtypeUntrackedEntities<TEntity, TSub, TId>(
            (UntrackedEntities<TEntity, TId>)rootReader,
            discriminator
        );

    /// <inheritdoc />
    public abstract override EntityTracker<TEntity, TId> CreateTracker(
        EntityStatements statements,
        int flushRank,
        ILoaderSession session
    );

    /// <inheritdoc />
    public abstract override UntrackedEntities<TEntity, TId> CreateUntrackedEntities(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    );
}

/// <summary>
/// Closes the generated persistence, so calls through <typeparamref name="TPersistence"/> are
/// resolved statically and the inner loops stay monomorphic.
/// </summary>
internal sealed class EntityModel<TEntity, TId, TSnapshot, TPersistence> : EntityModel<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    public EntityModel()
        : base(
            typeof(TPersistence).FullName ?? typeof(TPersistence).Name,
            TPersistence.Shape,
            TPersistence.Associations,
            TPersistence.ColumnDefinitions
        ) { }

    public override int ConcreteTypeCount => TPersistence.ConcreteTypeCount;

    public override ColumnSet UpdatableColumnsFor(byte typeTag) =>
        TPersistence.UpdatableColumnsFor(typeTag);

    public override ColumnSet InsertColumnsFor(byte typeTag) =>
        TPersistence.InsertColumnsFor(typeTag);

    public override void Verify() => TPersistence.Verify();

    public override bool HasValidMembership(object entity, MultiTenancy.TenantIdentifier? tenant) =>
        !Shape.IsTenantScoped
        || tenant is { } identifier
            && IsOwned(
                (TEntity)entity,
                new ColumnOwnership<TEntity, TId, TSnapshot, TPersistence>(identifier.Value)
            );

    /// <inheritdoc />
    public override EntityTracker<TEntity, TId> CreateTracker(
        EntityStatements statements,
        int flushRank,
        ILoaderSession session
    ) =>
        CreateOwned<TrackerCreation, EntityTracker<TEntity, TId>>(
            new TrackerCreation(this, statements, flushRank, session),
            session.TenantIdentifier
        );

    /// <inheritdoc />
    public override StatelessWrites CreateStatelessWrites(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    ) => CreateOwned<StatelessWritesCreation, StatelessWrites>(new(statements), tenant);

    /// <inheritdoc />
    public override UntrackedEntities<TEntity, TId> CreateUntrackedEntities(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    ) =>
        CreateOwned<UntrackedEntitiesCreation, UntrackedEntities<TEntity, TId>>(
            new(this, statements),
            tenant
        );

    /// <summary>
    /// Chooses how the entity type is owned in a session (no tenant column, or the session's tenant) in
    /// the one place that decides it, and hands the choice to what is created from it: ownership is a
    /// struct type argument, so each creation closes its type over it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The type is tenant-scoped and the session has no tenant.</exception>
    private TResult CreateOwned<TCreation, TResult>(
        TCreation creation,
        MultiTenancy.TenantIdentifier? tenant
    )
        where TCreation : struct, IOwnedCreation<TResult>
    {
        if (!Shape.IsTenantScoped)
        {
            return creation.With(new NoOwnership<TEntity>());
        }

        if (tenant is { } identifier)
        {
            return creation.With(
                new ColumnOwnership<TEntity, TId, TSnapshot, TPersistence>(identifier.Value)
            );
        }

        throw new InvalidOperationException(
            "An explicit global session cannot access tenant-scoped entities."
        );
    }

    private EntityTracker<TEntity, TId> CreateTrackerWith<TOwnership>(
        EntityStatements statements,
        int flushRank,
        ILoaderSession session,
        TOwnership ownership
    )
        where TOwnership : struct, IEntityOwnership<TEntity> =>
        new EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
            statements,
            flushRank,
            AssociationLoaders.For(
                session,
                typeof(TEntity),
                Associations,
                CollectionSupportOf(statements, ownership)
            ),
            ownership
        );

    private CollectionSupport? CollectionSupportOf<TOwnership>(
        EntityStatements statements,
        TOwnership ownership
    )
        where TOwnership : struct, IEntityOwnership<TEntity>
    {
        if (!Associations.HasCollections)
        {
            return null;
        }

        if (!Associations.HasElementCollections)
        {
            return CollectionSupport.For(
                statements.CollectionSelects,
                statements.CollectionArraySelects,
                OwnerKeyOf(ownership),
                statements.HasDatabaseTypedKeys
            );
        }

        var ownerTenant = ownership.TenantGuid is { } tenant
            ? (ITenantBinder)new ColumnTenantBinder(tenant)
            : NoTenantBinder.Instance;

        return CollectionSupport.ForElements(
            statements.CollectionSelects,
            statements.CollectionArraySelects,
            OwnerKeyOf(ownership),
            statements.HasDatabaseTypedKeys,
            statements.ElementSelects,
            statements.ElementArraySelects,
            ownerTenant
        );
    }

    private UntrackedEntities<TEntity, TId> CreateUntrackedWith<TOwnership>(
        EntityStatements statements,
        TOwnership ownership
    )
        where TOwnership : struct, IEntityOwnership<TEntity> =>
        new UntrackedEntities<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
            statements,
            AssociationLoaders.Stateless(
                typeof(TEntity),
                Associations,
                CollectionSupportOf(statements, ownership)
            ),
            ownership
        );

    private static CollectionOwnerKey<
        TEntity,
        TId,
        TSnapshot,
        TPersistence,
        TOwnership
    > OwnerKeyOf<TOwnership>(TOwnership ownership)
        where TOwnership : struct, IEntityOwnership<TEntity> => new(ownership);

    private static bool IsOwned<TOwnership>(TEntity entity, TOwnership ownership)
        where TOwnership : struct, IEntityOwnership<TEntity> => ownership.IsOwned(entity);

    /// <summary>What is created once the ownership of the entity type is chosen.</summary>
    private interface IOwnedCreation<out TResult>
    {
        TResult With<TOwnership>(TOwnership ownership)
            where TOwnership : struct, IEntityOwnership<TEntity>;
    }

    private readonly struct TrackerCreation(
        EntityModel<TEntity, TId, TSnapshot, TPersistence> model,
        EntityStatements statements,
        int flushRank,
        ILoaderSession session
    ) : IOwnedCreation<EntityTracker<TEntity, TId>>
    {
        public EntityTracker<TEntity, TId> With<TOwnership>(TOwnership ownership)
            where TOwnership : struct, IEntityOwnership<TEntity> =>
            model.CreateTrackerWith(statements, flushRank, session, ownership);
    }

    private readonly struct StatelessWritesCreation(EntityStatements statements)
        : IOwnedCreation<StatelessWrites>
    {
        public StatelessWrites With<TOwnership>(TOwnership ownership)
            where TOwnership : struct, IEntityOwnership<TEntity> =>
            TPersistence.Shape.DiscriminatorOrdinal >= 0
                ? new HierarchyStatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
                    statements,
                    ownership
                )
                : new StatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>(
                    statements,
                    ownership
                );
    }

    private readonly struct UntrackedEntitiesCreation(
        EntityModel<TEntity, TId, TSnapshot, TPersistence> model,
        EntityStatements statements
    ) : IOwnedCreation<UntrackedEntities<TEntity, TId>>
    {
        public UntrackedEntities<TEntity, TId> With<TOwnership>(TOwnership ownership)
            where TOwnership : struct, IEntityOwnership<TEntity> =>
            model.CreateUntrackedWith(statements, ownership);
    }
}
