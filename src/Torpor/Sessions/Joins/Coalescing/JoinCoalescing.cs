using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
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
        if (!Group(joins, target, out var ask))
        {
            return;
        }

        if (ask && !ArrayBindingSupport.Ask(target.Connection, target.Binder))
        {
            joins!.Ungroup();
        }
    }

    /// <summary>Asynchronous <see cref="Apply"/>.</summary>
    public static async ValueTask ApplyAsync(
        JoinWriteSource? joins,
        IWriteTarget target,
        CancellationToken cancellationToken
    )
    {
        if (!Group(joins, target, out var ask))
        {
            return;
        }

        if (
            ask
            && !await ArrayBindingSupport
                .AskAsync(target.Connection, target.Binder, cancellationToken)
                .ConfigureAwait(false)
        )
        {
            joins!.Ungroup();
        }
    }

    // Whether there is a group, and whether the data source still has to be asked about arrays.
    private static bool Group(JoinWriteSource? joins, IWriteTarget target, out bool ask)
    {
        ask = false;

        if (joins is null || target.Binder is not IColumnArrayBinder)
        {
            return false;
        }

        var known = ArrayBindingSupport.TryKnown(target.Connection, out var supported);

        if (known && !supported)
        {
            return false;
        }

        ask = !known;

        // What a supplied connection answers is remembered for that connection only, and an
        // application may open one for each unit of work: asking it must pay for itself.
        var atLeast =
            ask && target.Connection is SuppliedConnection ? JoinArrayThresholds.WorthAsking : 0;

        return joins.Group(atLeast);
    }
}
