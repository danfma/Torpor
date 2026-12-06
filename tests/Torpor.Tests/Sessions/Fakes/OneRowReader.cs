using System;
using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A reader of one row of text columns, already positioned on it: what a query's header and row
/// look like to a column map and a hydrate method. Only the names, the count and the text getters
/// work; everything else throws, so a test notices any other call.
/// </summary>
/// <param name="names">The column names, in reader order.</param>
/// <param name="values">The row's values, one per column; a null value reads as SQL NULL.</param>
internal sealed class OneRowReader(string[] names, string?[] values) : DbDataReader
{
    /// <summary>Creates a reader with column names only, for the header checks.</summary>
    /// <param name="names">The column names, in reader order.</param>
    /// <returns>A reader whose values are all SQL NULL.</returns>
    public static OneRowReader WithHeader(params string[] names) =>
        new(names, new string?[names.Length]);

    public override int FieldCount => names.Length;

    public override bool HasRows => true;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => throw new NotSupportedException();

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read() => throw new NotSupportedException();

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal) => values[ordinal] is null;

    public override object GetValue(int ordinal) => throw new NotSupportedException();

    public override string GetName(int ordinal) => names[ordinal];

    public override int GetOrdinal(string name) => throw new NotSupportedException();

    [return: DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties
    )]
    public override Type GetFieldType(int ordinal) => typeof(string);

    public override string GetDataTypeName(int ordinal) => "text";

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

    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override int GetInt32(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => throw new NotSupportedException();

    public override string GetString(int ordinal) =>
        values[ordinal] ?? throw new InvalidCastException($"Column {ordinal} is NULL.");

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
