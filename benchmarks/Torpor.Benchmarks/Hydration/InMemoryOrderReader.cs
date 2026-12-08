using System;
using System.Collections;
using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// A <see cref="DbDataReader"/> over one <c>orders</c> row held in typed fields, so the typed
/// getters and <see cref="GetFieldValue{T}"/> never box: what the microbenchmark measures is the
/// hydration code, not the driver. <see cref="GetValue"/> boxes, as every reader does. Columns
/// are in the Torpor shape's order, named like the Dapper row's properties; the last one, the
/// customer's key, is null and only Torpor's generated code reads it. Like Npgsql for
/// <c>timestamptz</c>, <c>PlacedAt</c> reports <see cref="DateTime"/> as its field type and value,
/// and also reads as a <see cref="DateTimeOffset"/> through <see cref="GetFieldValue{T}"/>.
/// </summary>
internal sealed class InMemoryOrderReader : DbDataReader
{
    private static readonly string[] Names =
    [
        "Id",
        "Number",
        "Status",
        "Notes",
        "PlacedAt",
        "Version",
        "TotalAmount",
        "TotalCurrency",
        "CustomerId",
    ];

    private static readonly Type[] Types =
    [
        typeof(Guid),
        typeof(string),
        typeof(string),
        typeof(string),
        typeof(DateTime),
        typeof(int),
        typeof(decimal),
        typeof(string),
        typeof(Guid),
    ];

    private const int CustomerId = 8;

    private readonly Guid _id = Guid.Parse("00000000-0000-4000-8000-000000000001");
    private readonly DateTimeOffset _placedAt = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private bool _beforeRow = true;

    public override int FieldCount => Names.Length;

    public override bool HasRows => true;

    public override bool IsClosed => false;

    public override int RecordsAffected => -1;

    public override int Depth => 0;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool Read()
    {
        var hadRow = _beforeRow;

        _beforeRow = false;

        return hadRow;
    }

    public override bool NextResult() => false;

    public override string GetName(int ordinal) => Names[ordinal];

    public override int GetOrdinal(string name) => Array.IndexOf(Names, name);

    public override Type GetFieldType(int ordinal) => Types[ordinal];

    public override string GetDataTypeName(int ordinal) => Types[ordinal].Name;

    // Only the customer is null, as in the seeded rows: the order belongs to no customer.
    public override bool IsDBNull(int ordinal) => ordinal == CustomerId;

    public override Guid GetGuid(int ordinal) => ordinal == 0 ? _id : throw Mismatch(ordinal);

    public override string GetString(int ordinal) =>
        ordinal switch
        {
            1 => "2026-000001",
            2 => "placed",
            3 => "Seeded order",
            7 => "BRL",
            _ => throw Mismatch(ordinal),
        };

    public override int GetInt32(int ordinal) => ordinal == 5 ? 1 : throw Mismatch(ordinal);

    public override decimal GetDecimal(int ordinal) =>
        ordinal == 6 ? 100.90m : throw Mismatch(ordinal);

    public override T GetFieldValue<T>(int ordinal)
    {
        if (typeof(T) == typeof(DateTimeOffset) && ordinal == 4)
        {
            var placedAt = _placedAt;

            return Unsafe.As<DateTimeOffset, T>(ref placedAt);
        }

        if (typeof(T) == typeof(Guid) && ordinal == 0)
        {
            var id = _id;

            return Unsafe.As<Guid, T>(ref id);
        }

        if (typeof(T) == typeof(int) && ordinal == 5)
        {
            var version = GetInt32(ordinal);

            return Unsafe.As<int, T>(ref version);
        }

        if (typeof(T) == typeof(decimal) && ordinal == 6)
        {
            var amount = GetDecimal(ordinal);

            return Unsafe.As<decimal, T>(ref amount);
        }

        if (typeof(T) == typeof(string))
        {
            return (T)(object)GetString(ordinal);
        }

        throw Mismatch(ordinal);
    }

    public override object GetValue(int ordinal) =>
        ordinal switch
        {
            0 => _id,
            4 => _placedAt.UtcDateTime,
            5 => GetInt32(ordinal),
            6 => GetDecimal(ordinal),
            CustomerId => DBNull.Value,
            _ => GetString(ordinal),
        };

    public override int GetValues(object[] values)
    {
        for (var ordinal = 0; ordinal < FieldCount; ordinal++)
        {
            values[ordinal] = GetValue(ordinal);
        }

        return FieldCount;
    }

    public override bool GetBoolean(int ordinal) => throw Mismatch(ordinal);

    public override byte GetByte(int ordinal) => throw Mismatch(ordinal);

    public override long GetBytes(
        int ordinal,
        long dataOffset,
        byte[]? buffer,
        int bufferOffset,
        int length
    ) => throw Mismatch(ordinal);

    public override char GetChar(int ordinal) => throw Mismatch(ordinal);

    public override long GetChars(
        int ordinal,
        long dataOffset,
        char[]? buffer,
        int bufferOffset,
        int length
    ) => throw Mismatch(ordinal);

    public override DateTime GetDateTime(int ordinal) =>
        ordinal == 4 ? _placedAt.UtcDateTime : throw Mismatch(ordinal);

    public override double GetDouble(int ordinal) => throw Mismatch(ordinal);

    public override float GetFloat(int ordinal) => throw Mismatch(ordinal);

    public override short GetInt16(int ordinal) => throw Mismatch(ordinal);

    public override long GetInt64(int ordinal) => throw Mismatch(ordinal);

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    private static InvalidCastException Mismatch(int ordinal) =>
        new($"Column {ordinal} ({Names[ordinal]}) is a {Types[ordinal].Name}.");
}
