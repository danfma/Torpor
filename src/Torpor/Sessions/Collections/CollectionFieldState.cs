namespace Torpor.Sessions.Collections;

/// <summary>The pure classification of a collection field before either visitor processes it.</summary>
internal enum CollectionFieldState
{
    /// <summary>The flush cannot accept this field.</summary>
    Refused,

    /// <summary>The field needs no membership visit.</summary>
    Untouched,

    /// <summary>The field may contain changed membership or a member refusal.</summary>
    Changed,
}
