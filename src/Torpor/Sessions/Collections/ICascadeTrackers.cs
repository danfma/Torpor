using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of the session: the tracker of a child type.</summary>
internal interface ICascadeTrackers
{
    /// <summary>Finds or creates the tracker of a child entity.</summary>
    /// <typeparam name="TChild">The child entity.</typeparam>
    /// <returns>The tracker.</returns>
    EntityTracker<TChild> TrackerOf<TChild>()
        where TChild : class;
}
