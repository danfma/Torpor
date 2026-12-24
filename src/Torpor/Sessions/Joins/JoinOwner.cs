using System;
using Torpor.Diagnostics;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Joins;

/// <summary>The owner a join write belongs to, and the edge of it that is written.</summary>
/// <param name="Host">The tracker of the owner.</param>
/// <param name="EntryIndex">The entry of the owner in its tracker.</param>
/// <param name="JoinIndex">The position of the edge among the owner's many-to-many edges.</param>
/// <param name="OwnerType">The type of the owner, for messages.</param>
/// <param name="IsAdded">Whether the owner is being inserted, so no row links it yet.</param>
internal readonly record struct JoinOwner(
    ICollectionWriteHost Host,
    int EntryIndex,
    int JoinIndex,
    Type OwnerType,
    bool IsAdded
)
{
    /// <summary>The failure of a delete whose link of this owner was already gone.</summary>
    public Exception LinkGone() =>
        TorporTelemetry.Raised(
            new StaleObjectStateException(
                OwnerType,
                Host.OwnerKey.Identify(Host.EntityAt(EntryIndex))
            ),
            OwnerType
        );
}
