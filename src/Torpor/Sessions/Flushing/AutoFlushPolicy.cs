using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// <see cref="FlushMode.Auto"/>: flushes before every native statement and before a commit. Torpor
/// does not parse native SQL, so it has no query spaces to narrow the flush (ADR-0006, D1).
/// </summary>
internal sealed class AutoFlushPolicy : FlushPolicy
{
    private AutoFlushPolicy() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static AutoFlushPolicy Instance { get; } = new();

    public override FlushMode Mode => FlushMode.Auto;

    public override QueryExecution ExecutionFor(StatementKind kind, bool inTransaction) =>
        (kind, inTransaction) switch
        {
            (StatementKind.Query or StatementKind.Stream or StatementKind.Command, true) =>
                FlushThenExecute.Instance,
            (StatementKind.Query or StatementKind.Command, false) => FlushWithStatement.Instance,
            (StatementKind.Stream, false) => RejectPendingThenExecute.Instance,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Unknown statement kind."
            ),
        };

    public override void BeforeCommit(IFlushTarget target) => target.Flush();

    public override ValueTask BeforeCommitAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => target.FlushAsync(cancellationToken);
}
