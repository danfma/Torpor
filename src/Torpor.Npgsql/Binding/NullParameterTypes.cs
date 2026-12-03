using System;
using System.Collections.Generic;
using NpgsqlTypes;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// The default Npgsql type mapping of the value types with an unambiguous PostgreSQL type. The
/// integration tests assert each entry against the type Npgsql sends for a non-null value.
/// </summary>
internal static class NullParameterTypes
{
    private static readonly Dictionary<Type, NpgsqlDbType> DbTypesByValueType = new()
    {
        [typeof(bool)] = NpgsqlDbType.Boolean,
        [typeof(byte)] = NpgsqlDbType.Smallint,
        [typeof(sbyte)] = NpgsqlDbType.Smallint,
        [typeof(short)] = NpgsqlDbType.Smallint,
        [typeof(int)] = NpgsqlDbType.Integer,
        [typeof(long)] = NpgsqlDbType.Bigint,
        [typeof(float)] = NpgsqlDbType.Real,
        [typeof(double)] = NpgsqlDbType.Double,
        [typeof(decimal)] = NpgsqlDbType.Numeric,
        [typeof(char)] = NpgsqlDbType.Text,
        [typeof(Guid)] = NpgsqlDbType.Uuid,
        [typeof(DateTimeOffset)] = NpgsqlDbType.TimestampTz,
        [typeof(DateOnly)] = NpgsqlDbType.Date,
        [typeof(TimeOnly)] = NpgsqlDbType.Time,
        [typeof(TimeSpan)] = NpgsqlDbType.Interval,
    };

    /// <summary>Looks the type of a NULL of <paramref name="valueType"/> up.</summary>
    /// <param name="valueType">The value type.</param>
    /// <returns>The type, or <see langword="null"/> to leave the NULL untyped.</returns>
    public static NpgsqlDbType? Of(Type valueType) =>
        DbTypesByValueType.TryGetValue(valueType, out var dbType) ? dbType : null;
}
