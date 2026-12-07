using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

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
