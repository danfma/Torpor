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
            _catalog.CreateUntrackedEntities<TEntity>(_tenant)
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
        where TId : notnull, IEquatable<TId>
    {
        // ADR-0034: refused whether or not a query already cached the subclass's reader.
        if (_catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass))
        {
            throw new InvalidOperationException(
                $"Get of the subclass '{subclass.EntityName}' on a stateless session is not supported yet: get its root '{subclass.RootModel.EntityName}' instead."
            );
        }

        return _cache.Existing<TEntity>() switch
        {
            UntrackedEntities<TEntity, TId> reader => reader,
            null => _cache.Store<TEntity, UntrackedEntities<TEntity, TId>>(
                _catalog.CreateUntrackedEntities<TEntity, TId>(_tenant)
            ),
            _ => throw _catalog.WrongIdentifier<TEntity, TId>(),
        };
    }
}
