using System;
using System.Data.Common;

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
}
