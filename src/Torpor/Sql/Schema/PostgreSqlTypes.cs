using System;
using System.Collections.Generic;

namespace Torpor.Sql.Schema;

/// <summary>
/// Which PostgreSQL types hold each provider type (ADR-0029, Decision 5), by <c>pg_type.typname</c>.
/// Integer widths are exact; text lengths, numeric precision and the time zone of a
/// <see cref="DateTime"/> are tolerated, because a mapping declares none of them.
/// </summary>
internal static class PostgreSqlTypes
{
    private static readonly Dictionary<Type, string[]> Accepted = new()
    {
        [typeof(bool)] = ["bool"],
        [typeof(byte)] = ["int2"],
        [typeof(sbyte)] = ["int2"],
        [typeof(short)] = ["int2"],
        [typeof(int)] = ["int4"],
        [typeof(long)] = ["int8"],
        [typeof(float)] = ["float4"],
        [typeof(double)] = ["float8"],
        [typeof(decimal)] = ["numeric"],
        [typeof(char)] = ["bpchar", "varchar", "text", "char"],
        [typeof(string)] = ["text", "varchar", "bpchar", "citext", "name"],
        [typeof(Guid)] = ["uuid"],
        [typeof(DateTime)] = ["timestamptz", "timestamp"],
        [typeof(DateTimeOffset)] = ["timestamptz"],
        [typeof(DateOnly)] = ["date"],
        [typeof(TimeOnly)] = ["time"],
        [typeof(TimeSpan)] = ["interval", "time"],
        [typeof(byte[])] = ["bytea"],
        [typeof(uint)] = ["xid", "oid", "cid"],
    };

    /// <summary>Whether a column of <paramref name="column"/>'s type holds <paramref name="providerType"/>; a type not listed is not compared.</summary>
    public static bool Stores(Type providerType, DatabaseColumn column)
    {
        if (Accepted.TryGetValue(providerType, out var names))
        {
            return Array.IndexOf(names, column.Type.Name) >= 0;
        }

        if (providerType.IsArray && providerType.GetElementType() is { } element)
        {
            return column.ElementType is { } actualElement
                && (
                    !Accepted.TryGetValue(element, out var elementNames)
                    || Array.IndexOf(elementNames, actualElement.Name) >= 0
                );
        }

        return true;
    }

    /// <summary>Names the types that hold <paramref name="providerType"/>, for a message.</summary>
    public static string Describe(Type providerType)
    {
        if (Accepted.TryGetValue(providerType, out var names))
        {
            return Join(names);
        }

        if (providerType.IsArray && providerType.GetElementType() is { } element)
        {
            return Accepted.TryGetValue(element, out var elementNames)
                ? $"an array of {Join(elementNames)}"
                : "an array";
        }

        return "any type (not compared)";
    }

    private static string Join(string[] names) =>
        names.Length == 1
            ? names[0]
            : $"{string.Join(", ", names, 0, names.Length - 1)} or {names[^1]}";
}
