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
    /// Gets the source that writes what this one admits: itself, except for the adapter of a subtype,
    /// which admits for the source of its hierarchy's root (ADR-0034, §3.4).
    /// </summary>
    public virtual StatelessWrites Target => this;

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
    /// errors), enumerates the sequence once (fast-pathing <see cref="ICollection{T}"/> and
    /// <see cref="IReadOnlyCollection{T}"/> counts), checks every element (none is null, none belongs
    /// to another tenant) and only then fills the unset tenants, so a refusal leaves every element as
    /// it was. An empty sequence releases the source and returns <see langword="false"/>. Otherwise it
    /// holds the references until <see cref="StatelessWrites.Release"/> so the call writes what it
    /// verified whatever the caller does afterwards. Nothing is held when it throws.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="first">The first write of the call when non-empty.</param>
    /// <returns><see langword="true"/> when at least one entity was admitted; <see langword="false"/> when empty.</returns>
    /// <exception cref="System.ArgumentException">An element is null.</exception>
    /// <exception cref="System.InvalidOperationException">The write is refused for this entity type, or a counted collection misreported its count.</exception>
    /// <exception cref="TenantMismatchException">An entity belongs to another tenant.</exception>
    public bool TryBeginMany(
        WriteKind kind,
        IEnumerable<TEntity> entities,
        out PendingWrite first
    ) => TryBeginCounted(kind, entities, ReportedCountOf(entities), out first);

    /// <summary>
    /// <see cref="TryBeginMany"/> with the count the caller's collection reports already read, so an
    /// adapter that widens the element type keeps the count of the collection it was given.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="reportedCount">The count the collection reported, or <see langword="null"/> for an uncounted sequence.</param>
    /// <param name="first">The first write of the call when non-empty.</param>
    /// <returns><see langword="true"/> when at least one entity was admitted; <see langword="false"/> when empty.</returns>
    public abstract bool TryBeginCounted(
        WriteKind kind,
        IEnumerable<TEntity> entities,
        int? reportedCount,
        out PendingWrite first
    );

    /// <summary>Reads the count a counted collection reports.</summary>
    /// <param name="entities">The caller's sequence.</param>
    /// <returns>The count, or <see langword="null"/> for a sequence that reports none.</returns>
    protected static int? ReportedCountOf(IEnumerable<TEntity> entities) =>
        entities switch
        {
            ICollection<TEntity> collection => collection.Count,
            IReadOnlyCollection<TEntity> readOnly => readOnly.Count,
            _ => null,
        };
}
