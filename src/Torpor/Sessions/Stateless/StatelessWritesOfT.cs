using Torpor.Sessions.Tracking;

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
}
