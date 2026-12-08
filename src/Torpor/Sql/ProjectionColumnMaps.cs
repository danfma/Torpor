using System;
using System.Threading;

namespace Torpor.Sql;

/// <summary>
/// The column maps of every projection one session factory ran (ADR-0006, Decisions 7 and 8): one
/// <see cref="ColumnMapCache{TMap}"/> per projection, at the projection's process-wide slot, so
/// finding it costs one array read and no <see cref="Type"/> is hashed. Each cache has the key,
/// bound and header validation of an entity's. Thread-safe.
/// </summary>
/// <remarks>
/// The array is replaced, never changed, when a projection runs for the first time in this factory:
/// a reader sees the old array or the new one, both complete. It grows to the highest slot used
/// here; slots are assigned in order of first use in the process, so it stays as small as the
/// number of projections the process ran.
/// </remarks>
internal sealed class ProjectionColumnMaps
{
    private readonly Lock _growth = new();

    private ColumnMapCache<ProjectionColumnMap>?[] _caches = [];

    /// <summary>Gets the cache of a projection, creating it on the projection's first use.</summary>
    /// <param name="slot">The projection's slot.</param>
    /// <param name="shape">The projection's shape, which resolves its headers.</param>
    /// <returns>The projection's cache in this factory.</returns>
    public ColumnMapCache<ProjectionColumnMap> Of(int slot, ProjectionShape shape)
    {
        var caches = Volatile.Read(ref _caches);

        return (uint)slot < (uint)caches.Length && caches[slot] is { } cache
            ? cache
            : Add(slot, shape);
    }

    private ColumnMapCache<ProjectionColumnMap> Add(int slot, ProjectionShape shape)
    {
        lock (_growth)
        {
            var current = _caches;

            if (slot < current.Length && current[slot] is { } raced)
            {
                return raced;
            }

            var grown = new ColumnMapCache<ProjectionColumnMap>?[
                Math.Max(current.Length, slot + 1)
            ];

            var added = new ColumnMapCache<ProjectionColumnMap>(header =>
                ProjectionColumnResolver.Resolve(shape, header)
            );

            current.CopyTo(grown, 0);
            grown[slot] = added;
            Volatile.Write(ref _caches, grown);

            return added;
        }
    }
}
