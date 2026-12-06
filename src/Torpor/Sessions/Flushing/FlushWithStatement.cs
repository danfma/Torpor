using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// <see cref="FlushMode.Auto"/> outside the user's transaction, for a query read in full or a
/// command (ADR-0006, Decision 9, D2 option (iii)). With nothing pending, the statement runs alone
/// in autocommit: one round trip, no transaction. Otherwise it begins the implicit transaction,
/// writes the pending changes in it and runs the statement in it; the caller reads the result in
/// full, then this commits and accepts the writes. When the statement fails (on the server or on
/// the client), it rolls back and every change returns to pending, so the failed call leaves no
/// write committed. When the commit itself fails, its outcome is unknown: no rollback runs, the
/// writes may have committed, and the session is discarded, as after a failed flush.
/// </summary>
internal sealed class FlushWithStatement : QueryExecution
{
    private FlushWithStatement() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static FlushWithStatement Instance { get; } = new();

    public override bool BeforeStatement(IFlushTarget target) =>
        target.FlushIntoImplicitTransaction();

    public override ValueTask<bool> BeforeStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => target.FlushIntoImplicitTransactionAsync(cancellationToken);

    public override void AfterStatement(IFlushTarget target) => target.CommitImplicitTransaction();

    public override ValueTask AfterStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => target.CommitImplicitTransactionAsync(cancellationToken);

    public override void StatementFailed(IFlushTarget target) =>
        target.RollBackImplicitTransaction();

    public override ValueTask StatementFailedAsync(IFlushTarget target) =>
        target.RollBackImplicitTransactionAsync();
}
