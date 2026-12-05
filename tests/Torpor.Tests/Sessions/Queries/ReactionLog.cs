namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The state a test's materializer and reaction share: the rows taken so far, and what the reaction
/// saw each time it ran. It plays the part of a stream's added entities (ADR-0006, Decision 9).
/// </summary>
internal sealed class ReactionLog
{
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
