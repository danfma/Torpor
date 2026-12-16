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
    private readonly StatelessWrites?[] _bySlot;

    /// <summary>Initializes the sources of a session.</summary>
    /// <param name="catalog">The compiled catalog the sources are created from.</param>
    /// <param name="tenant">The tenant of the session, which tenant-scoped entities are written for.</param>
    public StatelessWriteSources(CompiledCatalog catalog, TenantIdentifier? tenant)
    {
        _catalog = catalog;
        _tenant = tenant;
        _bySlot = new StatelessWrites?[catalog.SlotCount];
    }

    /// <summary>Finds or creates the write source of an entity type.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <returns>The source.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The entity is not registered, or is tenant-scoped and the session is an explicit global one.
    /// </exception>
    public StatelessWrites<TEntity> For<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;

        if ((uint)index < (uint)_bySlot.Length && _bySlot[index] is StatelessWrites<TEntity> found)
        {
            return found;
        }

        var created = _catalog.CreateStatelessWrites<TEntity>(_tenant);

        _bySlot[index] = created;

        return created;
    }
}
