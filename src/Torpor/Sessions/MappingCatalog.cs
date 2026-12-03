using System;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sessions;

/// <summary>
/// The set of entity persistences a session factory is built from. Registration is explicit and
/// belongs to configuration time: <see cref="Add{TPersistence, TEntity, TId, TSnapshot}"/> is not
/// thread-safe, and the catalog must not change once sessions read it.
/// </summary>
/// <remarks>
/// Models are stored by <see cref="EntitySlot{TEntity}"/> index. Slot indices are process-global,
/// assigned to every entity type any catalog has seen, so a catalog's array is sized to the highest
/// index it holds, not to its own number of entities; unused entries stay null.
/// </remarks>
public sealed class MappingCatalog
{
    private EntityModel?[] _models;

    /// <summary>Initializes an empty catalog.</summary>
    public MappingCatalog()
        : this([]) { }

    private MappingCatalog(EntityModel?[] models) => _models = models;

    /// <summary>Gets the registered models by slot index; unused slots are null.</summary>
    internal ReadOnlySpan<EntityModel?> Models => _models;

    /// <summary>Registers the persistence of one entity.</summary>
    /// <typeparam name="TPersistence">The generated persistence type.</typeparam>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <typeparam name="TId">The identifier type.</typeparam>
    /// <typeparam name="TSnapshot">The snapshot type.</typeparam>
    /// <exception cref="InvalidOperationException">The entity is already registered.</exception>
    public void Add<TPersistence, TEntity, TId, TSnapshot>()
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        var index = EntitySlot<TEntity>.Index;

        if (index < _models.Length && _models[index] is { } existing)
        {
            throw new InvalidOperationException(
                $"Entity '{existing.EntityName}' is already registered in this catalog (as {existing.PersistenceName}); "
                    + $"it cannot also be registered with {typeof(TPersistence).FullName ?? typeof(TPersistence).Name}."
            );
        }

        var model = new EntityModel<TEntity, TId, TSnapshot, TPersistence>();

        if (index >= _models.Length)
        {
            Array.Resize(ref _models, Math.Max(index + 1, _models.Length * 2));
        }

        _models[index] = model;
    }

    /// <summary>
    /// Finds the model of an entity. Returns <see langword="false"/> when the entity is not registered.
    /// </summary>
    /// <exception cref="InvalidOperationException">The entity is registered with another identifier type.</exception>
    internal bool TryGet<TEntity, TId>([NotNullWhen(true)] out EntityModel<TEntity, TId>? model)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var index = EntitySlot<TEntity>.Index;
        var found = index < _models.Length ? _models[index] : null;

        switch (found)
        {
            case null:
                model = null;

                return false;
            case EntityModel<TEntity, TId> typed:
                model = typed;

                return true;
            default:
                throw found.WrongIdentifier(typeof(TId));
        }
    }
}
