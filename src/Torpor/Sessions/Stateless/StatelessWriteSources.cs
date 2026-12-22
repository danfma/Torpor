using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The write sources of one stateless session, one per entity type it wrote, created from the
/// catalog on first use. A bounded set of per-type objects: nothing in it grows with the rows a job
/// writes, and it never creates a tracker (ADR-0033, Decision 1).
/// </summary>
internal sealed class StatelessWriteSources
{
    private readonly CompiledCatalog _catalog;
    private readonly TenantIdentifier? _tenant;
    private readonly EntitySlotCache<StatelessWrites> _cache;

    /// <summary>Initializes the sources of a session.</summary>
    /// <param name="catalog">The compiled catalog the sources are created from.</param>
    /// <param name="tenant">The tenant of the session, which tenant-scoped entities are written for.</param>
    public StatelessWriteSources(CompiledCatalog catalog, TenantIdentifier? tenant)
    {
        _catalog = catalog;
        _tenant = tenant;
        _cache = new EntitySlotCache<StatelessWrites>(catalog.SlotCount);
    }

    /// <summary>Finds or creates the write source of an entity type.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The source.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The entity is not registered, or is tenant-scoped and the session is an explicit global one.
    /// </exception>
    public StatelessWrites<TEntity> For<TEntity>()
        where TEntity : class =>
        _cache.Existing<TEntity>() as StatelessWrites<TEntity>
        ?? _cache.Store<TEntity, StatelessWrites<TEntity>>(Create<TEntity>());

    // A subclass owns no source of its own: its adapter shares the one of the hierarchy's root.
    private StatelessWrites<TEntity> Create<TEntity>()
        where TEntity : class =>
        _catalog.TryGetSubclass(EntitySlot<TEntity>.Index, out var subclass)
            ? (StatelessWrites<TEntity>)subclass.CreateSubtypeWrites(RootAt(subclass.RootSlot))
            : _catalog.CreateStatelessWrites<TEntity>(_tenant);

    private StatelessWrites RootAt(int slot) =>
        _cache.At(slot) ?? _cache.StoreAt(slot, _catalog.CreateStatelessWritesAt(slot, _tenant));
}
