namespace Torpor.Sessions.Loading;

/// <summary>A collection loader that keeps something about the tracked entities, which a <c>Clear</c> forgets.</summary>
internal interface ISessionClearListener
{
    /// <summary>The session was cleared: it tracks none of the entities it tracked.</summary>
    void SessionCleared();
}
