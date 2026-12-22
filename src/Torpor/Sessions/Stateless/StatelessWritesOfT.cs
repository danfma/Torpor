using System.Collections.Generic;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of a stateless session for one entity type, without the persistence types: the session
/// admits an entity for a call, the executions write it, and the session accepts what the database
/// stored or releases the call.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal abstract class StatelessWrites<TEntity> : StatelessWrites, IStatelessAdmission<TEntity>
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
    ) => TryBeginFrom(kind, entities, out first);

    /// <summary>
    /// <see cref="TryBeginMany"/> for a collection of this type or of one derived from it: the
    /// operation is refused before the caller's <c>Count</c> is read, and the count is that of the
    /// collection as given, which widened to <typeparamref name="TEntity"/> would report none.
    /// </summary>
    /// <typeparam name="TElement">The element type of the caller's sequence.</typeparam>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="first">The first write of the call when non-empty.</param>
    /// <returns><see langword="true"/> when at least one entity was admitted; <see langword="false"/> when empty.</returns>
    public bool TryBeginFrom<TElement>(
        WriteKind kind,
        IEnumerable<TElement> entities,
        out PendingWrite first
    )
        where TElement : class, TEntity
    {
        var operation = Refuse(kind);

        return TryBeginCounted(
            kind,
            operation,
            entities,
            StatelessWrites<TElement>.ReportedCountOf(entities),
            out first
        );
    }

    /// <summary>
    /// What the type refuses for a kind of write whatever the entity (usage errors, before any SQL),
    /// and the tenant operation the write is verified for.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <returns>The tenant operation.</returns>
    protected abstract string Refuse(WriteKind kind);

    /// <summary>
    /// Admits the entities of a multiple call that was not refused, with the count the caller's
    /// collection reports already read.
    /// </summary>
    /// <param name="kind">An insert, an update or a delete.</param>
    /// <param name="operation">The tenant operation <see cref="Refuse"/> gave.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="reportedCount">The count the collection reported, or <see langword="null"/> for an uncounted sequence.</param>
    /// <param name="first">The first write of the call when non-empty.</param>
    /// <returns><see langword="true"/> when at least one entity was admitted; <see langword="false"/> when empty.</returns>
    protected abstract bool TryBeginCounted(
        WriteKind kind,
        string operation,
        IEnumerable<TEntity> entities,
        int? reportedCount,
        out PendingWrite first
    );

    // The count a counted collection reports, or null for a sequence that reports none.
    private static int? ReportedCountOf(IEnumerable<TEntity> entities) =>
        entities switch
        {
            ICollection<TEntity> collection => collection.Count,
            IReadOnlyCollection<TEntity> readOnly => readOnly.Count,
            _ => null,
        };
}
