using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Runs a fetched association over given owners, outside a query (ADR-0022, Decision 4). The rows
/// stage into the call's staging; a failure drops it, so nothing is tracked outside an explicit
/// transaction and no field or bag is written; a success publishes it and then fills. The ending
/// (<see cref="Complete(CallStaging?, FetchedAssociation)"/>) is the one a query's fetch shares: a
/// query runs its own parents' statement first, so only the ending is common.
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

        Complete(staging, fetch);
    }

    /// <summary>
    /// Ends a call that succeeded: publishes what it staged, so every tracker is validated before any
    /// is changed, and only then fills each fetch.
    /// </summary>
    public static void Complete(CallStaging? staging, FetchedAssociation fetch)
    {
        staging?.Publish();
        fetch.Fill();
    }

    /// <summary>Ends a query's call that succeeded; see <see cref="Complete(CallStaging?, FetchedAssociation)"/>.</summary>
    public static void Complete(CallStaging? staging, FetchedAssociation[] fetches)
    {
        staging?.Publish();

        foreach (var fetch in fetches)
        {
            fetch.Fill();
        }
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

        Complete(staging, fetch);
    }
}
