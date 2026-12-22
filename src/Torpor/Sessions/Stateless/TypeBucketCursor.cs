using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>Walks the writes of the current type group after its first.</summary>
internal struct TypeBucketCursor(TypeBuckets buckets) : IPendingWrites
{
    private int _next = 1;

    /// <inheritdoc />
    public PendingWrite Next() => _next < buckets.Count ? buckets.WriteAt(_next++) : default;
}
