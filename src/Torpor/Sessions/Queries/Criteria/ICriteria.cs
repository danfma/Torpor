using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>An immutable, reusable typed query bound to one session.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
public interface ICriteria<TEntity>
    where TEntity : class
{
    /// <summary>Appends a predicate with AND.</summary>
    ICriteria<TEntity> Where(Criterion<TEntity> criterion);

    /// <summary>Appends an ascending column sort key.</summary>
    ICriteria<TEntity> OrderBy<TValue>(Column<TEntity, TValue> column)
        where TValue : notnull;

    /// <summary>Appends an independent sort key.</summary>
    ICriteria<TEntity> OrderBy(Order<TEntity> order);

    /// <summary>Replaces the number of rows skipped; rejects negatives.</summary>
    /// <remarks>Paging without ordering is permitted but nondeterministic. Use a unique tie-breaker for stable pages.</remarks>
    ICriteria<TEntity> Skip(int count);

    /// <summary>Replaces the maximum row count; rejects negatives.</summary>
    /// <remarks>Paging without ordering is permitted but nondeterministic. Use a unique tie-breaker for stable pages.</remarks>
    ICriteria<TEntity> Take(int count);

    /// <summary>
    /// Loads <paramref name="association"/> of every returned entity with the result (ADR-0017,
    /// Decision 5): after the entities' statement, one statement for the references or collections of
    /// all of them, filled before the call returns. Paging applies to the entities only; <c>Count</c>
    /// ignores it; fetching the same association twice is one fetch.
    /// </summary>
    /// <remarks>
    /// On an <see cref="IStatelessSession"/>, a fetched collection is returned initialized and
    /// read-only: reads, <c>Count</c>, and enumeration work, and every mutating member
    /// (<c>Add</c>, <c>Insert</c>, <c>Remove</c>, <c>RemoveAt</c>, <c>Clear</c>, and the indexer
    /// setter) throws <see cref="System.NotSupportedException"/> (ADR-0033, Decision 5).
    /// </remarks>
    /// <param name="association">A generated descriptor of the entity, from <c>&lt;Stem&gt;Associations</c>.</param>
    /// <returns>A new criteria with the fetch.</returns>
    /// <exception cref="System.ArgumentException">The descriptor does not describe this entity as the session compiled it.</exception>
    ICriteria<TEntity> Fetch(Association<TEntity> association);

    /// <summary>
    /// Locks every returned row until the transaction ends (ADR-0020, Decision 5); NHibernate's name.
    /// Like every modifier it returns a new criteria, and the last call wins;
    /// <see cref="LockMode.None"/> takes the lock away.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A locked criteria needs a transaction of the session when it runs: <c>List</c> and
    /// <c>UniqueResult</c> throw <see cref="System.InvalidOperationException"/> before any command
    /// without one. The lock applies to the rows the statement returns, after paging, and to them
    /// only: <c>Count</c> ignores it and is never refused, and the statement of a
    /// <see cref="Fetch"/>, like every lazy or batched load, is not locked.
    /// </para>
    /// <para>
    /// A returned row whose entity the session already tracks gives the tracked instance, which is
    /// never refreshed. When the entity is versioned, the row's version is compared with it: a
    /// difference throws <see cref="StaleObjectStateException"/> once the rows were read, before
    /// any fetch runs, and, like a failed driver call, makes the session's transaction
    /// rollback-only or discards a session over a supplied transaction. A lock that cannot be taken
    /// is the driver's exception, unchanged.
    /// </para>
    /// </remarks>
    /// <param name="lockMode">The lock to take on every returned row.</param>
    /// <returns>A new criteria with the lock.</returns>
    /// <exception cref="System.ArgumentOutOfRangeException">
    /// <paramref name="lockMode"/> is not a defined value, or is <see cref="LockMode.Force"/>, which
    /// increments the version of a loaded entity and locks no rows of a query.
    /// </exception>
    ICriteria<TEntity> SetLockMode(LockMode lockMode);

    /// <summary>
    /// Reads the entities of this criteria read-only, or writable, whatever the session's
    /// <see cref="ISession.DefaultReadOnly"/> says (ADR-0032, Decision 1); NHibernate's name. Like
    /// every modifier it returns a new criteria, and the last call wins; a criteria that never calls
    /// it reads in the session's default mode as it is when the criteria runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A read-only entity is tracked (the identity map returns it, its lazy collections load) but
    /// keeps no snapshot, so the session <b>never writes a change made to it</b>: the change is
    /// ignored without notice. The rows of the criteria's <see cref="Fetch"/> statements are read in
    /// the same mode; a later lazy or batched load, or <c>Initialize</c>, reads in the session's
    /// default.
    /// </para>
    /// <para>
    /// A returned row whose entity the session already tracks gives the tracked instance. A
    /// read-only criteria leaves its mode as it is; a writable one makes a read-only instance
    /// writable, with its current state as the state to compare with (a promotion, ADR-0032,
    /// Decision 5), and so do its fetches. <c>Count</c> reads no entity and ignores the mode.
    /// </para>
    /// </remarks>
    /// <param name="readOnly"><see langword="true"/> for read-only entities, <see langword="false"/> for writable ones.</param>
    /// <returns>A new criteria with the mode.</returns>
    [SuppressMessage(
        "Naming",
        "CA1716:Identifiers should not match keywords",
        Justification = "ADR-0032 Decision 1 keeps NHibernate's parameter name; Torpor targets C# consumers."
    )]
    ICriteria<TEntity> SetReadOnly(bool readOnly);

    /// <summary>
    /// Reads <paramref name="projection"/> of each matching row instead of the entity (ADR-0041),
    /// NHibernate's <c>SetProjection</c>. It comes last: the result has only terminals, with this
    /// criteria's filter, order and paging, and the discriminator and tenant predicates of an entity
    /// query. Nothing is tracked, and <see cref="SetReadOnly"/> has no effect.
    /// </summary>
    /// <typeparam name="TRow">What one row is read as.</typeparam>
    /// <param name="projection">A projection of a column of this entity, from <see cref="Projections"/>.</param>
    /// <returns>A criteria of the projection.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The criteria has a lock mode or a <see cref="Fetch"/>, or the projection's column is not of
    /// this entity as the session compiled it.
    /// </exception>
    IProjectedCriteria<TRow> SetProjection<TRow>(Projection<TEntity, TRow> projection);

    /// <summary>
    /// Reads the columns of <paramref name="projections"/> of each matching row, for
    /// <see cref="IProjectionListCriteria.SetResultTransformer{TResult}"/> to read into a result;
    /// see <see cref="SetProjection{TRow}(Projection{TEntity, TRow})"/> for what it keeps of the
    /// criteria.
    /// </summary>
    /// <param name="projections">The columns, from <see cref="Projections.ProjectionList{TEntity}"/>.</param>
    /// <returns>A criteria of the columns, without terminals.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The list is empty, the criteria has a lock mode or a <see cref="Fetch"/>, or a column is not
    /// of this entity as the session compiled it.
    /// </exception>
    IProjectionListCriteria SetProjection(ProjectionList<TEntity> projections);

    /// <summary>
    /// Returns matching entities in database row order: tracked by an <see cref="ISession"/>, or
    /// fresh untracked instances on an <see cref="IStatelessSession"/>.
    /// </summary>
    IList<TEntity> List();

    /// <summary>Returns matching entities asynchronously; see <see cref="List"/>.</summary>
    ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns <see langword="null"/> when no row matches, the single matching entity, or throws
    /// <see cref="NonUniqueResultException"/> when rows belong to different entities.
    /// </summary>
    /// <remarks>
    /// Several rows that all belong to one entity (the same tracked instance on an
    /// <see cref="ISession"/>, or the same mapped identifier on an <see cref="IStatelessSession"/>)
    /// return the first instance, as NHibernate's <c>UniqueResult</c> does; it reads until a
    /// different entity or the end.
    /// </remarks>
    TEntity? UniqueResult();

    /// <summary>Returns the unique matching entity asynchronously; see <see cref="UniqueResult"/>.</summary>
    ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default);

    /// <summary>Counts database rows, ignoring ordering and paging and hydrating nothing.</summary>
    long Count();

    /// <summary>Counts database rows asynchronously.</summary>
    ValueTask<long> CountAsync(CancellationToken cancellationToken = default);
}
