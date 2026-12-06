using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// Runs the statement without flushing: <see cref="FlushMode.Commit"/> and
/// <see cref="FlushMode.Manual"/>, inside or outside a transaction. The statement does not see the
/// pending changes.
/// </summary>
internal sealed class ExecuteOnly : QueryExecution
{
    private ExecuteOnly() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static ExecuteOnly Instance { get; } = new();

    public override bool BeforeStatement(IFlushTarget target) => false;

    public override ValueTask<bool> BeforeStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(false);
}
