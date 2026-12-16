using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions;

/// <summary>
/// A database transaction of a session. On an <see cref="ISession"/>, commit flushes the session
/// first, unless its <see cref="ISession.FlushMode"/> is <see cref="FlushMode.Manual"/>, and rolling
/// it back, disposing it without a commit, or a commit that fails, discards the session. On an
/// <see cref="IStatelessSession"/> nothing is pending, so a commit flushes nothing, an explicit
/// rollback or a dispose without a commit leaves the session open, and only a commit or a rollback
/// that fails (an unknown outcome) discards it. Like its session, it is not thread-safe.
/// </summary>
/// <remarks>
/// Disposing it without a commit rolls it back. If that rollback throws, the exception escapes
/// <c>Dispose</c>, as usual in .NET, and replaces any exception already propagating through the
/// <c>using</c> block.
/// </remarks>
public interface ISessionTransaction : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Flushes the session, then commits the transaction; a stateless session flushes nothing. Under
    /// <see cref="FlushMode.Manual"/> it does not flush: the changes stay pending for a later flush. A
    /// commit that fails has an unknown outcome, so it discards the session before the exception
    /// propagates.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The transaction already completed, or is rollback-only because a flush, a read or a native
    /// statement inside it failed at the database.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    void Commit();

    /// <summary>
    /// Flushes the session, unless its mode is <see cref="FlushMode.Manual"/>, then commits the
    /// transaction, asynchronously; see <see cref="Commit"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    /// <exception cref="InvalidOperationException">
    /// The transaction already completed, or is rollback-only because a flush, a read or a native
    /// statement inside it failed at the database.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Rolls the transaction back. It discards an <see cref="ISession"/>, whose snapshots describe the
    /// writes it undid, and leaves an <see cref="IStatelessSession"/> open; a rollback that fails
    /// discards both.
    /// </summary>
    /// <exception cref="InvalidOperationException">The transaction already completed.</exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    void Rollback();

    /// <summary>Rolls the transaction back, asynchronously; see <see cref="Rollback"/>.</summary>
    /// <param name="cancellationToken">
    /// Not passed to the rollback itself: a cancelled rollback would leave the transaction open with
    /// an unknown outcome.
    /// </param>
    /// <returns>A task that completes when the transaction is rolled back.</returns>
    /// <exception cref="InvalidOperationException">The transaction already completed.</exception>
    /// <exception cref="ObjectDisposedException">The transaction is disposed.</exception>
    ValueTask RollbackAsync(CancellationToken cancellationToken = default);
}
