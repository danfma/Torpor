using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The fetch of one association for one query call (ADR-0017, Decision 5; ADR-0022, Decision 4): it
/// runs one statement for the collections, or the reference targets, of the returned parents after
/// their reader closed, then fills the collections or writes the reference fields once the whole call
/// succeeded.
/// </summary>
internal abstract class FetchedAssociation
{
    /// <summary>
    /// Selects the parents whose collection is an uninitialized bag of this session, verifies each
    /// one's ownership, and reads their children: none, the scalar statement for one, the array
    /// statement for more.
    /// </summary>
    /// <param name="parents">The parents the query returned, in result order.</param>
    /// <param name="staging">The call's staging outside an explicit transaction; otherwise <see langword="null"/>.</param>
    public abstract void Execute(IReadOnlyList<object> parents, CallStaging? staging);

    /// <summary>Reads the children asynchronously; see <see cref="Execute"/>.</summary>
    public abstract ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    );

    /// <summary>Completes the fetch once the call succeeded: fills each selected parent's collection (empty when it has no children), or writes each reference's loaded target.</summary>
    public abstract void Fill();
}
