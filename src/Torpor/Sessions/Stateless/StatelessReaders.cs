using System;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The untracked readers of one stateless session, one per entity type it read, created from the
/// catalog on first use and cached by entity slot via <see cref="EntitySlotCache{TBase}"/>
/// (ADR-0033, Decisions 1 and 5).
/// </summary>
internal sealed class StatelessReaders
{
    private readonly CompiledCatalog _catalog;
    private readonly TenantIdentifier? _tenant;
    private readonly EntitySlotCache<UntrackedEntities> _cache;

    /// <summary>Initializes the readers of a session.</summary>
    /// <param name="catalog">The compiled catalog the readers are created from.</param>
    /// <param name="tenant">The tenant of the session, which tenant-scoped reads are filtered by.</param>
    public StatelessReaders(CompiledCatalog catalog, TenantIdentifier? tenant)
    {
        _catalog = catalog;
        _tenant = tenant;
        _cache = new EntitySlotCache<UntrackedEntities>(catalog.SlotCount);
    }

    /// <summary>Finds or creates the untracked reader of an entity whose identifier type is not named.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The reader.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity is not registered, or is tenant-scoped and the session is an explicit global one.
    /// </exception>
    public UntrackedEntities<TEntity> For<TEntity>()
        where TEntity : class =>
        _cache.Existing<TEntity>() as UntrackedEntities<TEntity>
        ?? _cache.Store<TEntity, UntrackedEntities<TEntity>>(
            _catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass)
                ? SubtypeReader<TEntity>(subclass)
                : _catalog.CreateUntrackedEntities<TEntity>(_tenant)
        );

    /// <summary>Finds or creates the untracked reader of an entity, verifying its identifier type.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type.</typeparam>
    /// <returns>The reader.</returns>
    /// <exception cref="InvalidOperationException">
    /// The entity is not registered, is identified by another type, or is tenant-scoped and the
    /// session is an explicit global one.
    /// </exception>
    public UntrackedEntities<TEntity, TId> For<TEntity, TId>()
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        _cache.Existing<TEntity>() switch
        {
            UntrackedEntities<TEntity, TId> reader => reader,
            null => _cache.Store<TEntity, UntrackedEntities<TEntity, TId>>(Create<TEntity, TId>()),
            _ => throw _catalog.WrongIdentifier<TEntity, TId>(),
        };

    private UntrackedEntities<TEntity, TId> Create<TEntity, TId>()
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        if (!_catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass))
        {
            return _catalog.CreateUntrackedEntities<TEntity, TId>(_tenant);
        }

        return SubtypeReader<TEntity>(subclass) as UntrackedEntities<TEntity, TId>
            ?? throw _catalog.WrongIdentifier<TEntity, TId>();
    }

    /// <summary>Finds or creates the reader a criteria query of an entity type runs through.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The reader.</returns>
    /// <exception cref="NotSupportedException">
    /// The type is a subclass: its criteria need the discriminator predicate (ADR-0034, Slice 4),
    /// without which a query would read the rows of sibling types.
    /// </exception>
    public UntrackedEntities<TEntity> ForCriteria<TEntity>()
        where TEntity : class =>
        _catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass)
            ? throw new NotSupportedException(
                $"Criteria queries over the subclass '{subclass.EntityName}' are not supported yet: query '{subclass.RootModel.EntityName}' or use CreateSQLQuery with AddEntity<{typeof(TEntity).Name}>()."
            )
            : For<TEntity>();

    // A subclass owns no reader of its own: its adapter reads through the one of the hierarchy's root.
    private UntrackedEntities<TEntity> SubtypeReader<TEntity>(SubclassModel subclass)
        where TEntity : class
    {
        var root = _cache.At(subclass.RootSlot)
            ?? _cache.StoreAt(
                subclass.RootSlot,
                _catalog.CreateUntrackedEntitiesAt(subclass.RootSlot, _tenant)
            );

        return (UntrackedEntities<TEntity>)subclass.CreateSubtypeReader(root);
    }
}
