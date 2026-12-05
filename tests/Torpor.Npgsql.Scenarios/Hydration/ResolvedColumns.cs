using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Npgsql.Scenarios.Hydration;

/// <summary>
/// Reads one row through a generated persistence and a <see cref="ColumnMap"/>, the resolved map
/// that Phase 5's queries will build. Only Torpor creates one, so this test hook reaches its
/// internal constructor with <see cref="UnsafeAccessorAttribute"/>, which works under Native AOT
/// and needs no <c>InternalsVisibleTo</c>.
/// </summary>
internal static class ResolvedColumns
{
    /// <summary>Reads the key, then hydrates with it, both through <paramref name="columns"/>.</summary>
    public static TEntity Read<TPersistence, TEntity, TId, TSnapshot>(
        DbDataReader reader,
        ColumnMap columns
    )
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct =>
        TPersistence.Hydrate(reader, columns, TPersistence.ReadId(reader, columns));

    /// <summary>Creates a map the way Torpor does, through its internal constructor.</summary>
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern ColumnMap Map(int[] readerOrdinals);
}
