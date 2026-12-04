using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// A replica of <c>EntityTracker&lt;TEntity, TId, TSnapshot, TPersistence&gt;</c>'s hydration call:
/// the same type parameters and constraints, so over a class entity and a class persistence type it
/// runs as shared generic code and reaches <c>TPersistence.Hydrate</c> through the class's generic
/// dictionary, as the session does. <see cref="Load"/> is never inlined, so that shared body is what
/// runs even when the caller's virtual call is devirtualized.
/// </summary>
internal sealed class GeneratedEntityLoader<TEntity, TId, TSnapshot, TPersistence>
    : EntityLoader<TEntity, TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public override TEntity Load(DbDataReader reader) => TPersistence.Hydrate(reader);
}
