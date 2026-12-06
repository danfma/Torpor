using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// Flushes as <see cref="ISession.Flush"/> does, then runs the statement: <see cref="FlushMode.Auto"/>
/// inside the user's transaction, which both join. A failed flush makes that transaction
/// rollback-only, as any failed flush inside it does, and the statement does not run.
/// </summary>
internal sealed class FlushThenExecute : QueryExecution
{
    private FlushThenExecute() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static FlushThenExecute Instance { get; } = new();

    public override bool BeforeStatement(IFlushTarget target)
    {
        target.Flush();

        return false;
    }

    public override async ValueTask<bool> BeforeStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    )
    {
        await target.FlushAsync(cancellationToken).ConfigureAwait(false);

        return false;
    }
}
