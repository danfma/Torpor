namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The state a test's materializer and reaction share: whether the materializer began, the rows
/// it took so far, and what the reaction saw each time it ran. The rows taken play the part of a
/// stream's added entities (ADR-0006, Decision 9).
/// </summary>
internal sealed class ReactionLog
{
    /// <summary>Gets or sets the number of times the materializer began an execution.</summary>
    public int Begun { get; set; }

    /// <summary>Gets or sets the rows the materializer took.</summary>
    public int RowsTaken { get; set; }

    /// <summary>Gets the number of times the reaction ran.</summary>
    public int Reactions { get; private set; }

    /// <summary>Gets the rows taken when the reaction last ran; -1 if it never ran.</summary>
    public int RowsTakenAtLastReaction { get; private set; } = -1;

    public void React()
    {
        Reactions++;
        RowsTakenAtLastReaction = RowsTaken;
    }
}
