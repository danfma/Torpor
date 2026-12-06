using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary><see cref="FlushMode.Commit"/>: flushes before a commit only, never before a native statement.</summary>
internal sealed class CommitFlushPolicy : FlushPolicy
{
    private CommitFlushPolicy() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static CommitFlushPolicy Instance { get; } = new();

    public override FlushMode Mode => FlushMode.Commit;

    public override QueryExecution ExecutionFor(StatementKind kind, bool inTransaction) =>
        ExecuteOnly.Instance;

    public override void BeforeCommit(IFlushTarget target) => target.Flush();

    public override ValueTask BeforeCommitAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => target.FlushAsync(cancellationToken);
}
