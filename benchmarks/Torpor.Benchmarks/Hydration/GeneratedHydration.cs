using System;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Calls a generated <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.ReadId"/> and then
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.Hydrate"/> with the identifier it read,
/// over <see cref="OrderedColumns"/>, through a generic method constrained to the static abstract
/// contract. Called with exact type arguments, it lets both compilers resolve the calls statically;
/// <see cref="GeneratedEntityLoader{TEntity, TId, TSnapshot, TPersistence}"/> reproduces the
/// session's shared-generic shape instead.
/// </summary>
internal static class GeneratedHydration
{
    public static TEntity ReadIdAndHydrate<TPersistence, TEntity, TId, TSnapshot>(
        DbDataReader reader
    )
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        var columns = default(OrderedColumns);

        return TPersistence.Hydrate(reader, columns, TPersistence.ReadId(reader, columns));
    }
}
