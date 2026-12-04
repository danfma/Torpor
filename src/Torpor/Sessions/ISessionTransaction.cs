using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions;

/// <summary>
/// A database transaction of a session. Commit flushes the session first. Rolling it back,
/// disposing it without a commit, or a commit that fails, discards the session (see
/// <see cref="ISession"/>). Like its session, it is not thread-safe.
/// </summary>
/// <remarks>
/// Disposing it without a commit rolls it back. If that rollback throws, the exception escapes
/// <c>Dispose</c>, as usual in .NET, and replaces any exception already propagating through the
/// <c>using</c> block.
/// </remarks>
public interface ISessionTransaction : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Flushes the session, then commits the transaction. A commit that fails has an unknown
    /// outcome, so it discards the session before the exception propagates.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transaction already completed, or is rollback-only because a flush or a read inside it
    /// failed at the database.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    void Commit();

    /// <summary>Flushes the session, then commits the transaction, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The transaction already completed, or is rollback-only because a flush or a read inside it
    /// failed at the database.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>Rolls the transaction back and discards the session.</summary>
    /// <exception cref="InvalidOperationException">The transaction already completed.</exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    void Rollback();

    /// <summary>Rolls the transaction back and discards the session, asynchronously.</summary>
    /// <param name="cancellationToken">
    /// Not passed to the rollback itself: a cancelled rollback would leave the transaction open with
    /// an unknown outcome.
    /// </param>
    /// <returns>A task that completes when the transaction is rolled back.</returns>
    /// <exception cref="InvalidOperationException">The transaction already completed.</exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    ValueTask RollbackAsync(CancellationToken cancellationToken = default);
}
