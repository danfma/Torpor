namespace Torpor.Sessions.Collections;

/// <summary>
/// Records staged element collection writes during a cascade pass round without coupling
/// <c>Torpor.Sessions.Collections</c> to <c>Torpor.Sessions.Tracking</c> (ADR-0036).
/// </summary>
internal interface IElementWriteRecorder
{
    void RecordDelete(int entryIndex, int edgeIndex);

    void RecordMembership(
        int entryIndex,
        int edgeIndex,
        IElementCollectionBag bag,
        bool ownerIsAdded
    );
}
