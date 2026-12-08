using System.Threading;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Gives each projection of a result type a process-wide index into a factory's projection column
/// maps, assigned on first use, so an execution finds its cache by indexing an array instead of
/// hashing a <see cref="System.Type"/> (ADR-0006, Decision 8). Indices are never reused.
/// </summary>
/// <remarks>
/// The result type is part of the key: one hand-written type may implement
/// <see cref="IProjection{TResult}"/> for two result types, each with its own shape, and their
/// column maps must never meet in one cache.
/// </remarks>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
/// <typeparam name="TProjection">The projection type.</typeparam>
internal static class ProjectionCacheSlot<TResult, TProjection>
    where TResult : class
    where TProjection : IProjection<TResult>
{
    public static readonly int Index = ProjectionCacheSlotCounter.Next();
}

internal static class ProjectionCacheSlotCounter
{
    private static int _next = -1;

    public static int Next() => Interlocked.Increment(ref _next);
}
