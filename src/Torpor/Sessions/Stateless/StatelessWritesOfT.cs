using System.Collections.Generic;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of a stateless session for one entity type, without the persistence types: the session
/// admits an entity for a call, the executions write it, and the session accepts what the database
/// stored or releases the call.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal abstract class StatelessWrites<TEntity> : StatelessWrites
    where TEntity : class
{
    /// <summary>
    /// Admits an entity for a single write: refuses what the call cannot do (usage errors), verifies
    /// or fills its tenant, and holds it until <see cref="StatelessWrites.Release"/>. Nothing is held when it throws.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entity">The entity.</param>
    /// <returns>The first, and only, write of the call.</returns>
    /// <exception cref="System.InvalidOperationException">The write is refused for this entity type.</exception>
    /// <exception cref="TenantMismatchException">The entity belongs to another tenant.</exception>
    public abstract PendingWrite Begin(WriteKind kind, TEntity entity);

    /// <summary>
    /// Admits the entities of a multiple call: refuses what the call cannot do for the type (usage
    /// errors), checks every element (none is null, none belongs to another tenant) and only then fills
    /// the unset tenants, so a refusal leaves every element as it was. It holds the collection until
    /// <see cref="StatelessWrites.Release"/>: the references of the collection, copied once through its
    /// enumerator, so the call writes what it verified whatever the caller does to the collection
    /// afterwards. Nothing is held when it throws.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entities">The entities, at least one.</param>
    /// <param name="count">The number of entities, as the collection reported it.</param>
    /// <returns>The first write of the call.</returns>
    /// <exception cref="System.ArgumentException">An element is null.</exception>
    /// <exception cref="System.InvalidOperationException">The write is refused for this entity type.</exception>
    /// <exception cref="TenantMismatchException">An entity belongs to another tenant.</exception>
    public abstract PendingWrite BeginMany(
        WriteKind kind,
        IReadOnlyCollection<TEntity> entities,
        int count
    );
}
