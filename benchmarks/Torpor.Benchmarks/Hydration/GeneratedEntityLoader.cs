using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// A replica of <c>EntityTracker&lt;TEntity, TId, TSnapshot, TPersistence&gt;</c>'s load: the same
/// type parameters and constraints, so over a class entity and a class persistence type it runs as
/// shared generic code and reaches <c>TPersistence.ReadId</c> and <c>TPersistence.Hydrate</c>
/// through the class's generic dictionary, as the session does. It reads the key once and compares
/// it with the requested one, as the tracker does; it has no identity map, so a different key
/// throws instead of probing one. <see cref="Load"/> is never inlined, so that shared body is what
/// runs even when the caller's virtual call is devirtualized.
/// <para>
/// <see cref="Materialize"/> replicates the query path's miss: <c>ReadId</c>, a probe of the
/// identity map that misses (<c>TryFindIndex</c>, as the tracker probes), then <c>Hydrate</c>.
/// The probe goes to a real <see cref="EntityEntryTable{TEntity, TId, TSnapshot}"/> holding other
/// entities, so it hashes
/// and misses as in a session that has loaded rows. It leaves out what makes a repeated call a
/// hit: <c>Capture</c> and adding the entry.
/// </para>
/// </summary>
internal sealed class GeneratedEntityLoader<TEntity, TId, TSnapshot, TPersistence>
    : EntityLoader<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    private readonly EntityEntryTable<TEntity, TId, TSnapshot> _entries;

    /// <summary>Creates the replica, its identity map holding <paramref name="tracked"/>.</summary>
    /// <param name="tracked">Entities tracked before the measured row; none has its key.</param>
    public GeneratedEntityLoader(params TEntity[] tracked)
    {
        _entries = new EntityEntryTable<TEntity, TId, TSnapshot>();

        foreach (var entity in tracked)
        {
            _entries.AddLoaded(TPersistence.IdOf(entity), entity, TPersistence.Capture(entity));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override TEntity Load(DbDataReader reader, TId requestedId)
    {
        var columns = default(OrderedColumns);
        var id = TPersistence.ReadId(reader, columns);

        if (!EqualityComparer<TId>.Default.Equals(id, requestedId))
        {
            throw new InvalidOperationException(
                "The replica has no identity map: the row's key must be the requested one."
            );
        }

        return TPersistence.Hydrate(reader, columns, id);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override TEntity Materialize(DbDataReader reader, ColumnMap columns, out bool added)
    {
        var id = TPersistence.ReadId(reader, columns);

        if (_entries.TryFindIndex(id, out _))
        {
            throw TrackedRow();
        }

        var entity = TPersistence.Hydrate(reader, columns, id);

        added = true;

        return entity;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public override TEntity MaterializeWithoutProbe(DbDataReader reader, ColumnMap columns)
    {
        var id = TPersistence.ReadId(reader, columns);

        return TPersistence.Hydrate(reader, columns, id);
    }

    // Out of the measured method, so the throw adds no code to its body.
    private static InvalidOperationException TrackedRow() =>
        new("The replica measures a miss, but the row's key is tracked.");
}
