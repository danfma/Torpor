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
    public static void Apply(JoinWriteSource? joins, IWriteTarget target)
    {
        if (joins is null || !joins.Group(target.Binder is IColumnArrayBinder))
        {
            return;
        }

        var supported = ArrayBindingSupport.TryKnown(target.Connection, out var known)
            ? known
            : ArrayBindingSupport.Ask(target.Connection, target.Binder);

        if (!supported)
        {
            joins.Ungroup();
        }
    }

    /// <summary>Asynchronous <see cref="Apply"/>.</summary>
    public static async ValueTask ApplyAsync(
        JoinWriteSource? joins,
        IWriteTarget target,
        CancellationToken cancellationToken
    )
    {
        if (joins is null || !joins.Group(target.Binder is IColumnArrayBinder))
        {
            return;
        }

        var supported = ArrayBindingSupport.TryKnown(target.Connection, out var known)
            ? known
            : await ArrayBindingSupport
                .AskAsync(target.Connection, target.Binder, cancellationToken)
                .ConfigureAwait(false);

        if (!supported)
        {
            joins.Ungroup();
        }
    }
}
