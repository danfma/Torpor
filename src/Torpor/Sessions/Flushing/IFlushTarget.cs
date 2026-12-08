using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// What a <see cref="FlushPolicy"/> and its <see cref="QueryExecution"/>s need from the session they
/// flush. It keeps them independent of the session class, as <c>IWriteTarget</c> does for the
/// writes.
/// </summary>
internal interface IFlushTarget
{
    /// <summary>Verifies tracked tenant ownership before an autocommit stream, without I/O or admission.</summary>
    void VerifyStreamOwnership();

    /// <summary>Writes the pending changes as <see cref="ISession.Flush"/> does.</summary>
    void Flush();

    /// <summary>Writes the pending changes as <see cref="ISession.FlushAsync"/> does.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every change is written.</returns>
    ValueTask FlushAsync(CancellationToken cancellationToken);

    /// <summary>Tells whether a change is pending, without writing or marking anything.</summary>
    /// <returns><see langword="true"/> when a flush would write.</returns>
    /// <remarks>
    /// It reads the trackers' pending writes and runs no cascade pass, so it ignores a change that
    /// only collection membership holds until a flush turns it into writes: a new child in a
    /// <c>Persist</c> collection of a loaded owner, or an orphan under <c>DeleteOrphans</c>. A caller
    /// that must not miss them has to run the cascade pass first (ADR-0009, Consequences).
    /// </remarks>
    bool HasPendingWrites();

    /// <summary>
    /// Begins the implicit transaction and writes the pending changes in it, even a single one, so
    /// the statement that follows joins it. With nothing pending it begins nothing. A failed write
    /// returns every change to pending and rolls the transaction back before the exception
    /// propagates.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> when it began the transaction, which
    /// <see cref="CommitImplicitTransaction"/> or <see cref="RollBackImplicitTransaction"/> must
    /// then end.
    /// </returns>
    bool FlushIntoImplicitTransaction();

    /// <summary>
    /// Begins the implicit transaction and writes the pending changes in it, asynchronously; see
    /// <see cref="FlushIntoImplicitTransaction"/>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns><see langword="true"/> when it began the transaction.</returns>
    ValueTask<bool> FlushIntoImplicitTransactionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Commits the implicit transaction and accepts the writes it holds. A failed commit discards
    /// the session, as after a flush; so does a transaction that is no longer active, which throws
    /// instead of committing nothing silently.
    /// </summary>
    void CommitImplicitTransaction();

    /// <summary>Commits the implicit transaction asynchronously; see <see cref="CommitImplicitTransaction"/>.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the writes are committed and accepted.</returns>
    ValueTask CommitImplicitTransactionAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Returns the writes of the implicit transaction to pending and rolls it back, without ever
    /// throwing. A failed rollback discards the session.
    /// </summary>
    void RollBackImplicitTransaction();

    /// <summary>Rolls the implicit transaction back asynchronously; see <see cref="RollBackImplicitTransaction"/>.</summary>
    /// <returns>A task that completes when the transaction is rolled back.</returns>
    ValueTask RollBackImplicitTransactionAsync();
}
