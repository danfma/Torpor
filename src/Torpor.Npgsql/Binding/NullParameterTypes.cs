using System;
using System.Collections.Generic;
using NpgsqlTypes;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// The PostgreSQL type of a NULL of each value type with an unambiguous one: Npgsql's default
/// mapping, and <c>xid</c> for a <see cref="uint"/>, which the binder types so (ADR-0030, Decision 2).
/// The scenarios assert each entry against the type a non-null value is sent as.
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
        [typeof(uint)] = NpgsqlDbType.Xid,
    };

    /// <summary>Looks the type of a NULL of <paramref name="valueType"/> up.</summary>
    /// <param name="valueType">The value type.</param>
    /// <returns>The type, or <see langword="null"/> to leave the NULL untyped.</returns>
    public static NpgsqlDbType? Of(Type valueType) =>
        DbTypesByValueType.TryGetValue(valueType, out var dbType) ? dbType : null;
}
