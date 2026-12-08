using System.Collections.Generic;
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
    /// Decision 5): after the entities' statement, one statement for the collections of all of them,
    /// filled before the call returns. Paging applies to the entities only; <c>Count</c> ignores it;
    /// fetching the same association twice is one fetch.
    /// </summary>
    /// <param name="association">A generated descriptor of the entity, from <c>&lt;Stem&gt;Associations</c>.</param>
    /// <returns>A new criteria with the fetch.</returns>
    /// <exception cref="System.ArgumentException">The descriptor does not describe this entity as the session compiled it.</exception>
    ICriteria<TEntity> Fetch(Association<TEntity> association);

    /// <summary>Returns tracked entities in database row order.</summary>
    IList<TEntity> List();

    /// <summary>Returns tracked entities asynchronously.</summary>
    ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns null, one instance, or throws for distinct instances.</summary>
    TEntity? UniqueResult();

    /// <summary>Returns a unique instance asynchronously.</summary>
    ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default);

    /// <summary>Counts database rows, ignoring ordering and paging and hydrating nothing.</summary>
    long Count();

    /// <summary>Counts database rows asynchronously.</summary>
    ValueTask<long> CountAsync(CancellationToken cancellationToken = default);
}
