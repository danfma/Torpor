using System;
using System.Data.Common;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Calls a generated <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.Hydrate"/> through a
/// generic method constrained to the static abstract contract. Called with exact type arguments, it
/// lets both compilers resolve the call statically; <see cref="GeneratedEntityLoader{TEntity, TId,
/// TSnapshot, TPersistence}"/> reproduces the session's shared-generic shape instead.
/// </summary>
internal static class GeneratedHydration
{
    public static TEntity Hydrate<TPersistence, TEntity, TId, TSnapshot>(DbDataReader reader)
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => TPersistence.Hydrate(reader);
}
