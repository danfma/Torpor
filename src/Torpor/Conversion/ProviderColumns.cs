using System;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Torpor.Conversion;

/// <summary>
/// Reads a non-NULL column as its provider type with the typed <see cref="DbDataReader"/> getter
/// of ADR-0004, Decision 2, where one exists, and with
/// <see cref="DbDataReader.GetFieldValue{T}"/> otherwise (<see cref="sbyte"/>,
/// <see cref="DateTimeOffset"/>, an enum, any other type). It never boxes and never calls
/// <see cref="DbDataReader.GetValue"/>.
/// </summary>
/// <remarks>
/// Each <c>typeof(T) == typeof(X)</c> test is a constant for a value-type instantiation, under the
/// JIT and Native AOT alike, so such an instantiation compiles to the one getter it needs. Each
/// matching branch reinterprets the value it read as <c>T</c>, which is that very
/// type.
/// </remarks>
internal static class ProviderColumns
{
    public static T Read<T>(DbDataReader reader, int ordinal)
    {
        if (typeof(T) == typeof(bool))
        {
            var value = reader.GetBoolean(ordinal);

            return Unsafe.As<bool, T>(ref value);
        }

        if (typeof(T) == typeof(byte))
        {
            var value = reader.GetByte(ordinal);

            return Unsafe.As<byte, T>(ref value);
        }

        if (typeof(T) == typeof(short))
        {
            var value = reader.GetInt16(ordinal);

            return Unsafe.As<short, T>(ref value);
        }

        if (typeof(T) == typeof(int))
        {
            var value = reader.GetInt32(ordinal);

            return Unsafe.As<int, T>(ref value);
        }

        if (typeof(T) == typeof(long))
        {
            var value = reader.GetInt64(ordinal);

            return Unsafe.As<long, T>(ref value);
        }

        if (typeof(T) == typeof(float))
        {
            var value = reader.GetFloat(ordinal);

            return Unsafe.As<float, T>(ref value);
        }

        if (typeof(T) == typeof(double))
        {
            var value = reader.GetDouble(ordinal);

            return Unsafe.As<double, T>(ref value);
        }

        if (typeof(T) == typeof(decimal))
        {
            var value = reader.GetDecimal(ordinal);

            return Unsafe.As<decimal, T>(ref value);
        }

        if (typeof(T) == typeof(char))
        {
            var value = reader.GetChar(ordinal);

            return Unsafe.As<char, T>(ref value);
        }

        if (typeof(T) == typeof(Guid))
        {
            var value = reader.GetGuid(ordinal);

            return Unsafe.As<Guid, T>(ref value);
        }

        if (typeof(T) == typeof(DateTime))
        {
            var value = reader.GetDateTime(ordinal);

            return Unsafe.As<DateTime, T>(ref value);
        }

        if (typeof(T) == typeof(string))
        {
            var value = reader.GetString(ordinal);

            return Unsafe.As<string, T>(ref value);
        }

        return reader.GetFieldValue<T>(ordinal);
    }
}
