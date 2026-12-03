using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// What a <see cref="SessionTransaction"/> needs from the session that began it: a flush before
/// commit, and word of how the transaction ended. It keeps the transaction independent of the
/// session class.
/// </summary>
internal interface ITransactionOwner
{
    /// <summary>Writes the session's pending changes inside the transaction, before it commits.</summary>
    void FlushBeforeCommit();

    /// <summary>Writes the session's pending changes inside the transaction, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when every change is written.</returns>
    ValueTask FlushBeforeCommitAsync(CancellationToken cancellationToken);

    /// <summary>Reports that the transaction ended.</summary>
    /// <param name="transaction">The transaction.</param>
    /// <param name="committed">
    /// <see langword="true"/> if it committed; <see langword="false"/> if it rolled back or its
    /// commit failed with an unknown outcome.
    /// </param>
    void TransactionEnded(SessionTransaction transaction, bool committed);
}
