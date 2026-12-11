using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Runs a fetched association over given owners, outside a query (ADR-0022, Decision 4): the one
/// staged call that <c>Initialize</c> shares with a query's fetch. The rows stage into the call's
/// staging; a failure drops it, so nothing is tracked outside an explicit transaction and no field or
/// bag is written; a success publishes it and then fills.
/// </summary>
internal static class StagedFetchRun
{
    /// <summary>Executes the fetch over the owners, publishes what it read, and fills.</summary>
    public static void Run(
        FetchedAssociation fetch,
        IReadOnlyList<object> owners,
        AssociationLoadScope scope
    )
    {
        var staging = scope.Staging();

        try
        {
            fetch.Execute(owners, staging);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        staging?.Publish();
        fetch.Fill();
    }

    /// <summary>Runs the fetch asynchronously; a data error faults the task like any read of the call.</summary>
    public static async ValueTask RunAsync(
        FetchedAssociation fetch,
        IReadOnlyList<object> owners,
        AssociationLoadScope scope,
        CancellationToken cancellationToken
    )
    {
        var staging = scope.Staging();

        try
        {
            await fetch.ExecuteAsync(owners, staging, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        staging?.Publish();
        fetch.Fill();
    }
}
