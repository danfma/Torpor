using System;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Reads one row into an entity through the generated persistence: the key with
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.ReadId"/>, then
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}.Hydrate"/> with that identifier, through
/// generic methods constrained to the static abstract contract. Called with exact type arguments,
/// they let both compilers resolve the calls statically;
/// <see cref="GeneratedEntityLoader{TEntity, TId, TSnapshot, TPersistence}"/> reproduces the
/// session's shared-generic shape instead.
/// </summary>
internal static class GeneratedHydration
{
    /// <summary>Over <see cref="OrderedColumns"/>, as get-by-id reads.</summary>
    public static TEntity Load<TPersistence, TEntity, TId, TSnapshot>(DbDataReader reader)
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => Load<TPersistence, TEntity, TId, TSnapshot, OrderedColumns>(
        reader,
        default
    );

    /// <summary>Over any column map, a resolved <see cref="ColumnMap"/> included.</summary>
    public static TEntity Load<TPersistence, TEntity, TId, TSnapshot, TColumns>(
        DbDataReader reader,
        TColumns columns
    )
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
        where TColumns : struct, IColumnMap =>
        TPersistence.Hydrate(reader, columns, TPersistence.ReadId(reader, columns));
}
