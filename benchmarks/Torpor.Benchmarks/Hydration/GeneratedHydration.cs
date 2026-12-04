using System;
using System.Data.Common;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Calls a generated <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.Hydrate"/> the way the
/// session does: through a generic method constrained to the static abstract contract.
/// </summary>
internal static class GeneratedHydration
{
    public static TEntity Hydrate<TPersistence, TEntity, TId, TSnapshot>(DbDataReader reader)
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => TPersistence.Hydrate(reader);
}
