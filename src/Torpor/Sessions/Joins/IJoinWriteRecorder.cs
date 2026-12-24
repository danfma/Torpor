namespace Torpor.Sessions.Joins;

/// <summary>What the cascade pass and the diff of a bag record a join write through (ADR-0035).</summary>
internal interface IJoinWriteRecorder
{
    /// <summary>Records the delete of every link of an owner.</summary>
    void DeleteByOwner(in JoinOwner owner);

    /// <summary>Records the delete of one link, whose target identifier the keys hold.</summary>
    void Delete(in JoinOwner owner, IJoinKeys keys, int position);

    /// <summary>Records the insert of one link, whose target identifier the keys hold.</summary>
    void Insert(in JoinOwner owner, IJoinKeys keys, int position);
}
