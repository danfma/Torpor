using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Samples.Tests.Orders;

/// <summary>
/// A one-row <see cref="DbDataReader"/> without System.Data.DataTable, so the tests also run as a
/// Native AOT executable. Only what the generated hydrator uses is implemented. It counts how each
/// column is read, so tests can prove that typed getters are used and <see cref="GetValue"/>, the
/// boxing path, is not. With <c>hasRow</c> false it is an empty result: the first
/// <see cref="Read"/> returns false. With <c>failure</c>, its <see cref="Read"/> or its dispose
/// throws, as a driver that loses the connection there would. Its async read and dispose yield
/// before they run, so they complete asynchronously, as a driver waiting for the network does.
/// </summary>
internal sealed class RowReader(
    IReadOnlyList<(string Name, object? Value)> columns,
    bool hasRow = true,
    ReaderFailure failure = ReaderFailure.None
) : DbDataReader
{
    private readonly List<string> _typedReads = [];
    private readonly List<int> _fieldValueReads = [];

    private bool _read = !hasRow;

    public override int FieldCount => columns.Count;

    public override bool HasRows => hasRow;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    /// <summary>How many times <see cref="GetValue"/> (or an indexer) was called.</summary>
    public int ValueReads { get; private set; }

    /// <summary>The typed getter calls, in order: <c>GetGuid(0)</c>, <c>GetString(1)</c>, ...</summary>
    public string TypedReads => string.Join(",", _typedReads);

    /// <summary>The ordinals read with <see cref="GetFieldValue{T}"/>, in order.</summary>
    public string FieldValueReads => string.Join(",", _fieldValueReads);

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool Read()
    {
        if (failure.HasFlag(ReaderFailure.Read))
        {
            throw new InvalidOperationException("Injected read failure.");
        }

        var hasRow = !_read;

        _read = true;

        return hasRow;
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await Task.Yield();

        return Read();
    }

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal) => columns[ordinal].Value is null or DBNull;

    public override object GetValue(int ordinal)
    {
        ValueReads++;

        return columns[ordinal].Value ?? DBNull.Value;
    }

    public override T GetFieldValue<T>(int ordinal)
    {
        _fieldValueReads.Add(ordinal);

        return ValueAt<T>(ordinal);
    }

    public override string GetName(int ordinal) => columns[ordinal].Name;

    public override int GetOrdinal(string name) =>
        columns
            .Select((column, index) => (column.Name, index))
            .First(column => column.Name == name)
            .index;

    [return: DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties
    )]
    public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

    public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

    public override int GetValues(object[] values) => throw new NotSupportedException();

    public override bool GetBoolean(int ordinal) => Typed<bool>(nameof(GetBoolean), ordinal);

    public override byte GetByte(int ordinal) => Typed<byte>(nameof(GetByte), ordinal);

    public override long GetBytes(
        int ordinal,
        long dataOffset,
        byte[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override char GetChar(int ordinal) => Typed<char>(nameof(GetChar), ordinal);

    public override long GetChars(
        int ordinal,
        long dataOffset,
        char[]? buffer,
        int bufferOffset,
        int length
    ) => throw new NotSupportedException();

    public override DateTime GetDateTime(int ordinal) =>
        Typed<DateTime>(nameof(GetDateTime), ordinal);

    public override decimal GetDecimal(int ordinal) => Typed<decimal>(nameof(GetDecimal), ordinal);

    public override double GetDouble(int ordinal) => Typed<double>(nameof(GetDouble), ordinal);

    public override float GetFloat(int ordinal) => Typed<float>(nameof(GetFloat), ordinal);

    public override Guid GetGuid(int ordinal) => Typed<Guid>(nameof(GetGuid), ordinal);

    public override short GetInt16(int ordinal) => Typed<short>(nameof(GetInt16), ordinal);

    public override int GetInt32(int ordinal) => Typed<int>(nameof(GetInt32), ordinal);

    public override long GetInt64(int ordinal) => Typed<long>(nameof(GetInt64), ordinal);

    public override string GetString(int ordinal) => Typed<string>(nameof(GetString), ordinal);

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing && failure.HasFlag(ReaderFailure.Dispose))
            {
                throw new InvalidOperationException("Injected reader dispose failure.");
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await Task.Yield();
        await base.DisposeAsync();
    }

    private T Typed<T>(string getter, int ordinal)
    {
        _typedReads.Add($"{getter}({ordinal})");

        return ValueAt<T>(ordinal);
    }

    private T ValueAt<T>(int ordinal) => (T)columns[ordinal].Value!;
}
