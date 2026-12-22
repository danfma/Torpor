using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>A reader over scripted rows, with the values as the provider would give them.</summary>
internal sealed class ArrayRowReader(
    string[] names,
    List<object[]> rows,
    List<string>? textReads = null
) : DbDataReader
{
    private int _index = -1;

    public override int FieldCount => names.Length;

    public override bool HasRows => rows.Count > 0;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => rows[_index][ordinal];

    public override object this[string name] => rows[_index][Array.IndexOf(names, name)];

    public override bool Read()
    {
        _index++;

        return _index < rows.Count;
    }

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal) => rows[_index][ordinal] is DBNull;

    public override object GetValue(int ordinal) => rows[_index][ordinal];

    public override string GetName(int ordinal) => names[ordinal];

    public override int GetOrdinal(string name) => Array.IndexOf(names, name);

    [return: DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties
    )]
    public override Type GetFieldType(int ordinal) => typeof(object);

    public override string GetDataTypeName(int ordinal) => "object";

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override bool GetBoolean(int ordinal) => (bool)rows[_index][ordinal];

    public override byte GetByte(int ordinal) => (byte)rows[_index][ordinal];

    public override long GetBytes(
        int ordinal,
        long dataOffset,
        byte[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override char GetChar(int ordinal) => (char)rows[_index][ordinal];

    public override long GetChars(
        int ordinal,
        long dataOffset,
        char[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) => (DateTime)rows[_index][ordinal];

    public override decimal GetDecimal(int ordinal) => (decimal)rows[_index][ordinal];

    public override double GetDouble(int ordinal) => (double)rows[_index][ordinal];

    public override float GetFloat(int ordinal) => (float)rows[_index][ordinal];

    public override Guid GetGuid(int ordinal) => (Guid)rows[_index][ordinal];

    public override short GetInt16(int ordinal) => (short)rows[_index][ordinal];

    public override int GetInt32(int ordinal) => (int)rows[_index][ordinal];

    public override long GetInt64(int ordinal) => (long)rows[_index][ordinal];

    public override string GetString(int ordinal)
    {
        textReads?.Add(names[ordinal]);

        return (string)rows[_index][ordinal];
    }

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
