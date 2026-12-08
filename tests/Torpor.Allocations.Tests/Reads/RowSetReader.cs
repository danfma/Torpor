using System;
using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>A reader over a <see cref="RowSet"/>: one result set, read forward, no boxing of any value.</summary>
internal sealed class RowSetReader(RowSet rows) : DbDataReader
{
    private int _row = -1;

    public override int FieldCount => rows.Names.Length;

    public override bool HasRows => rows.Count > 0;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => throw new NotSupportedException();

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read() => ++_row < rows.Count;

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal) => rows.IsNull(_row, ordinal);

    public override string GetName(int ordinal) => rows.Names[ordinal];

    public override int GetOrdinal(string name) => Array.IndexOf(rows.Names, name);

    public override Guid GetGuid(int ordinal) => rows.Guid(_row, ordinal);

    public override string GetString(int ordinal) => rows.Text(_row, ordinal);

    public override int GetInt32(int ordinal) => rows.Integer(_row, ordinal);

    public override decimal GetDecimal(int ordinal) => rows.Decimal(_row, ordinal);

    public override T GetFieldValue<T>(int ordinal)
    {
        if (typeof(T) == typeof(Guid))
        {
            return (T)(object)GetGuid(ordinal);
        }

        if (typeof(T) == typeof(DateTimeOffset))
        {
            return (T)(object)rows.Moment(_row, ordinal);
        }

        throw new NotSupportedException();
    }

    public override object GetValue(int ordinal) => throw new NotSupportedException();

    [return: DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties
    )]
    public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

    public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

    public override byte GetByte(int ordinal) => throw new NotSupportedException();

    public override long GetBytes(
        int ordinal,
        long dataOffset,
        byte[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override char GetChar(int ordinal) => throw new NotSupportedException();

    public override long GetChars(
        int ordinal,
        long dataOffset,
        char[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
