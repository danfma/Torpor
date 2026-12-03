namespace Ordering.Domain.Versioning;

/// <summary>Base class of versioned entities; the persistence layer maintains the version.</summary>
public abstract class VersionedEntity
{
    private int _version;

    public int Version => _version;
}
