using System.Threading;

namespace Torpor.Sessions;

/// <summary>
/// Gives each entity type a process-wide array index, assigned on first use, so a catalog finds a
/// model by indexing an array instead of hashing a <see cref="System.Type"/>.
/// </summary>
internal static class EntitySlot<TEntity>
    where TEntity : class
{
    public static readonly int Index = EntitySlotCounter.Next();
}

internal static class EntitySlotCounter
{
    private static int _next = -1;

    public static int Next() => Interlocked.Increment(ref _next);
}
