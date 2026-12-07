using System;
using System.Data.Common;
using Torpor.Sql;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// A replica of the abstract <c>EntityTracker&lt;TEntity, TId&gt;</c> that <c>Session</c> calls
/// <c>Load(DbDataReader, TId)</c> on. The real tracker is internal to Torpor (the benchmark project
/// gets no <c>InternalsVisibleTo</c> into the core), and its <c>Load</c> also tracks the entity, so a
/// second call would return the tracked instance instead of hydrating again.
/// </summary>
internal abstract class EntityLoader<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    public abstract TEntity Load(DbDataReader reader, TId requestedId);

    /// <summary>
    /// The miss path of <c>EntityTracker&lt;TEntity, TId&gt;.Materialize</c>, the query path, over a
    /// resolved <see cref="ColumnMap"/>.
    /// </summary>
    public abstract TEntity Materialize(DbDataReader reader, ColumnMap columns, out bool added);

    /// <summary>
    /// <see cref="Materialize"/> without the identity-map probe: the same shared code, virtual call
    /// and hydration, so <c>Materialize</c> minus this row is the probe alone, measured like the
    /// hand-written probe.
    /// </summary>
    public abstract TEntity MaterializeWithoutProbe(DbDataReader reader, ColumnMap columns);
}
