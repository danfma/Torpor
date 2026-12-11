using Torpor.Sessions.Transactions;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>A reaction that records each failed driver call, and the live state it saw, in a log.</summary>
internal readonly struct RecordingReaction(ReactionLog log) : IStatementFailureReaction
{
    public static bool CoversTheWholeStatement => false;

    public bool DriverCallFailed()
    {
        log.React();

        return false;
    }
}
