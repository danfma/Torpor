namespace Torpor.Samples.Tests.Revisions;

/// <summary>A base class with an auto-property, which mappings reach through its backing field.</summary>
public abstract class RevisedEntity
{
    public int Revision { get; private set; }

    public void Revise() => Revision++;
}
