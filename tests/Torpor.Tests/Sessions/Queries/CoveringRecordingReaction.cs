using Torpor.Sessions.Transactions;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// A <see cref="RecordingReaction"/> that covers the whole statement, as the reaction of a write
/// does: it also runs for what fails after the driver was invoked.
/// </summary>
internal readonly struct CoveringRecordingReaction(ReactionLog log) : IStatementFailureReaction
{
    public static bool CoversTheWholeStatement => true;

    public bool DriverCallFailed()
    {
        log.React();

        return false;
    }
}
