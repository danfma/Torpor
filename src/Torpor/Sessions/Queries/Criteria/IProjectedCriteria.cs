using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// An immutable criteria that reads a projection of each row, made by
/// <see cref="ICriteria{TEntity}.SetProjection{TRow}(Projection{TEntity, TRow})"/>. It has only
/// terminals: filters, order and paging are set before the projection. Nothing it reads is
/// tracked, and the identity map is not read.
/// </summary>
/// <typeparam name="TRow">What one row is read as.</typeparam>
public interface IProjectedCriteria<TRow>
{
    /// <summary>Returns the rows in database row order.</summary>
    /// <exception cref="System.InvalidOperationException">
    /// A NULL was read where the projection does not allow one, or a distinct criteria sorts by a
    /// column it does not select.
    /// </exception>
    IList<TRow> List();

    /// <summary>Returns the rows asynchronously; see <see cref="List"/>.</summary>
    ValueTask<IList<TRow>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the single row, or <see langword="null"/> when no row matches. A second row throws
    /// <see cref="NonUniqueResultException"/>, and no row throws
    /// <see cref="System.InvalidOperationException"/> when <typeparamref name="TRow"/> is a
    /// non-nullable value type.
    /// </summary>
    TRow? UniqueResult();

    /// <summary>Returns the single row asynchronously; see <see cref="UniqueResult"/>.</summary>
    ValueTask<TRow?> UniqueResultAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the rows, ignoring ordering and paging: the matching rows, or the distinct values of
    /// a distinct projection, NULL being one of them.
    /// </summary>
    long Count();

    /// <summary>Counts the rows asynchronously; see <see cref="Count"/>.</summary>
    ValueTask<long> CountAsync(CancellationToken cancellationToken = default);
}
