using System.Threading;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Gives each projection type a process-wide index into a factory's projection column maps,
/// assigned on first use, so an execution finds its cache by indexing an array instead of hashing a
/// <see cref="System.Type"/> (ADR-0006, Decision 8). Indices are never reused.
/// </summary>
/// <typeparam name="TProjection">The projection type.</typeparam>
internal static class ProjectionCacheSlot<TProjection>
{
    public static readonly int Index = ProjectionCacheSlotCounter.Next();
}

internal static class ProjectionCacheSlotCounter
{
    private static int _next = -1;

    public static int Next() => Interlocked.Increment(ref _next);
}
