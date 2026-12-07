namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of the session: the members of a child type.</summary>
internal interface ICascadeTrackers
{
    /// <summary>Finds or creates the tracker of a child entity.</summary>
    /// <typeparam name="TChild">The child entity.</typeparam>
    /// <returns>The tracker's cascade view.</returns>
    ICascadeMembers<TChild> MembersOf<TChild>()
        where TChild : class;
}
