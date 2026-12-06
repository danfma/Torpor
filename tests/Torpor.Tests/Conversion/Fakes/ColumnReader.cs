using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;

namespace Torpor.Tests.Conversion.Fakes;

/// <summary>
/// A <see cref="DbDataReader"/> positioned on one row of the given values, where
/// <see cref="DBNull.Value"/> is SQL NULL. It records every call that reads a column, in order
/// (<c>IsDBNull(0)</c>, <c>GetInt32(0)</c>, <c>GetFieldValue&lt;SByte&gt;(0)</c>), so a test sees
/// which getter the core chose and whether it asked for NULL first. A typed getter on a NULL
/// throws <see cref="InvalidCastException"/>, as a driver's does.
/// </summary>
internal sealed class ColumnReader(params object[] values) : DbDataReader
{
    private readonly List<string> _calls = [];

    public IReadOnlyList<string> Calls => _calls;

    public override int FieldCount => values.Length;

    public override bool HasRows => true;

    public override bool IsClosed => false;

    public override int RecordsAffected => -1;

    public override int Depth => 0;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read() => throw new NotSupportedException();

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal)
    {
        _calls.Add($"IsDBNull({ordinal})");

        return values[ordinal] is DBNull;
    }

    public override bool GetBoolean(int ordinal) => Typed<bool>(nameof(GetBoolean), ordinal);

    public override byte GetByte(int ordinal) => Typed<byte>(nameof(GetByte), ordinal);

    public override short GetInt16(int ordinal) => Typed<short>(nameof(GetInt16), ordinal);

    public override int GetInt32(int ordinal) => Typed<int>(nameof(GetInt32), ordinal);

    public override long GetInt64(int ordinal) => Typed<long>(nameof(GetInt64), ordinal);

    public override float GetFloat(int ordinal) => Typed<float>(nameof(GetFloat), ordinal);

    public override double GetDouble(int ordinal) => Typed<double>(nameof(GetDouble), ordinal);

    public override decimal GetDecimal(int ordinal) => Typed<decimal>(nameof(GetDecimal), ordinal);

    public override char GetChar(int ordinal) => Typed<char>(nameof(GetChar), ordinal);

    public override string GetString(int ordinal) => Typed<string>(nameof(GetString), ordinal);

    public override Guid GetGuid(int ordinal) => Typed<Guid>(nameof(GetGuid), ordinal);

    public override DateTime GetDateTime(int ordinal) =>
        Typed<DateTime>(nameof(GetDateTime), ordinal);

    public override T GetFieldValue<T>(int ordinal) =>
        Typed<T>($"GetFieldValue<{typeof(T).Name}>", ordinal);

    public override object GetValue(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override long GetBytes(
        int ordinal,
        long dataOffset,
        byte[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override long GetChars(
        int ordinal,
        long dataOffset,
        char[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override string GetName(int ordinal) => throw new NotSupportedException();

    public override int GetOrdinal(string name) => throw new NotSupportedException();

    public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

    public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    private T Typed<T>(string getter, int ordinal)
    {
        _calls.Add($"{getter}({ordinal})");

        return values[ordinal] is T value
            ? value
            : throw new InvalidCastException($"{getter} cannot read {values[ordinal]}.");
    }
}
