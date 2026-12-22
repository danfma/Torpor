namespace Torpor.Sessions.Stateless;

/// <summary>
/// A bounded per-entity-type cache indexed by <see cref="EntitySlot{TEntity}"/>, shared by a
/// stateless session's write sources and untracked readers (ADR-0033, Decision 1).
/// </summary>
/// <typeparam name="TBase">Common base of the cached per-type objects.</typeparam>
/// <param name="slotCount">The catalog's entity slot count.</param>
internal readonly struct EntitySlotCache<TBase>(int slotCount)
    where TBase : class
{
    private readonly TBase?[] _bySlot = new TBase?[slotCount];

    /// <summary>Gets the cached instance for <typeparamref name="TEntity"/> if present; otherwise <see langword="null"/>.</summary>
    public TBase? Existing<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;

        return (uint)index < (uint)_bySlot.Length ? _bySlot[index] : null;
    }

    /// <summary>Gets the cached instance at an entity slot, such as a hierarchy root's.</summary>
    public TBase? At(int slot) => _bySlot[slot];

    /// <summary>Caches an entry at an entity slot.</summary>
    public TBase StoreAt(int slot, TBase created) => _bySlot[slot] = created;

    /// <summary>Caches an entry created by <see cref="CompiledCatalog"/> for <typeparamref name="TEntity"/>.</summary>
    public TValue Store<TEntity, TValue>(TValue created)
        where TEntity : class
        where TValue : TBase
    {
        _bySlot[EntitySlot<TEntity>.Index] = created;

        return created;
    }
}
