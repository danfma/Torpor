using System;
using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// The result sets a write returns (<c>RETURNING "xmin"</c>), one per returning command in order: a
/// set holds one row with the version, or none when it is <see langword="null"/>. It reports the
/// field count and the affected rows it was given, and keeps the latter after it is disposed, as
/// Npgsql's reader does. Its async members complete asynchronously, as a driver does.
/// </summary>
internal sealed class WriteReturningReader(
    uint?[] sets,
    int fieldCount,
    int recordsAffected,
    bool columnIsText = false,
    bool valueIsNull = false
) : DbDataReader
{
    private int _set;
    private bool _read;

    private uint? Current => _set < sets.Length ? sets[_set] : null;

    public override int FieldCount => sets.Length == 0 ? 0 : fieldCount;

    public override bool HasRows => Current is not null;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => recordsAffected;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read()
    {
        if (_read || Current is null)
        {
            return false;
        }

        _read = true;

        return true;
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();

        return Read();
    }

    public override bool NextResult()
    {
        if (_set + 1 >= sets.Length)
        {
            return false;
        }

        _set++;
        _read = false;

        return true;
    }

    public override async Task<bool> NextResultAsync(CancellationToken cancellationToken)
    {
        await Task.Yield();
        cancellationToken.ThrowIfCancellationRequested();

        return NextResult();
    }

    public override bool IsDBNull(int ordinal) => valueIsNull;

    public override object GetValue(int ordinal) =>
        _read ? Current!.Value : throw new InvalidOperationException("No row is read.");

    /// <summary>Reads the version as <typeparamref name="T"/>; a text column, or a null, is an invalid cast, as a driver's is.</summary>
    public override T GetFieldValue<T>(int ordinal) =>
        !_read ? throw new InvalidOperationException("No row is read.")
        : valueIsNull || (columnIsText && typeof(T) != typeof(string))
            ? throw new InvalidCastException("The column does not hold the requested type.")
        : (T)(object)Current!.Value;

    public override string GetName(int ordinal) => "xmin";

    public override int GetOrdinal(string name) => 0;

    [return: DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicProperties
    )]
    public override Type GetFieldType(int ordinal) => columnIsText ? typeof(string) : typeof(uint);

    public override string GetDataTypeName(int ordinal) => "xid";

    public override async ValueTask DisposeAsync()
    {
        await Task.Yield();
        await base.DisposeAsync();
    }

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

    public override string GetString(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
