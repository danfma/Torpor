using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// <see cref="FlushMode.Manual"/>: never flushes on its own. A commit leaves the changes pending, and
/// a later flush writes them, as in NHibernate.
/// </summary>
internal sealed class ManualFlushPolicy : FlushPolicy
{
    private ManualFlushPolicy() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static ManualFlushPolicy Instance { get; } = new();

    public override FlushMode Mode => FlushMode.Manual;

    public override QueryExecution ExecutionFor(StatementKind kind, bool inTransaction) =>
        ExecuteOnly.Instance;

    public override void BeforeCommit(IFlushTarget target) { }

    public override ValueTask BeforeCommitAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;
}
