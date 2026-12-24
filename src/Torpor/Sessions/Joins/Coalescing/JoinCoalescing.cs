using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>
/// Gives the join writes of a flush that can go together one command each, before the flush picks
/// how to send its writes (ADR-0035, Slice 5). The data source is asked only when a group exists.
/// </summary>
internal static class JoinCoalescing
{
    /// <returns>
    /// Whether a delete was grouped: the flush then reads its results, in a transaction.
    /// </returns>
    public static bool Apply(JoinWriteSource? joins, IWriteTarget target)
    {
        if (joins is null || !joins.Group(target.Binder is IColumnArrayBinder))
        {
            return false;
        }

        var supported = ArrayBindingSupport.TryKnown(target.Connection, out var known)
            ? known
            : ArrayBindingSupport.Ask(target.Connection, target.Binder);

        return joins.Confirm(supported);
    }

    /// <summary>Asynchronous <see cref="Apply"/>.</summary>
    public static async ValueTask<bool> ApplyAsync(
        JoinWriteSource? joins,
        IWriteTarget target,
        CancellationToken cancellationToken
    )
    {
        if (joins is null || !joins.Group(target.Binder is IColumnArrayBinder))
        {
            return false;
        }

        var supported = ArrayBindingSupport.TryKnown(target.Connection, out var known)
            ? known
            : await ArrayBindingSupport
                .AskAsync(target.Connection, target.Binder, cancellationToken)
                .ConfigureAwait(false);

        return joins.Confirm(supported);
    }
}
