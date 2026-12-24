using System;
using System.Collections;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A reader of <see cref="ScriptedDriver.Rows"/> rows without columns, whose reads and close follow
/// the driver's script. Its async read and dispose yield first, so they complete asynchronously, as
/// a driver waiting for the network does, unless <see cref="ScriptedDriver.AnswersAtOnce"/> is set;
/// its async read honours the token, as a driver that cancels the statement does.
/// </summary>
internal sealed class ScriptedReader(ScriptedDriver driver) : DbDataReader
{
    private int _reads;

    public override int FieldCount => driver.Scalar is null ? 0 : 1;

    public override bool HasRows => driver.Rows > 0;

    public override bool IsClosed => false;

    public override int Depth => 0;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => throw new NotSupportedException();

    public override object this[string name] => throw new NotSupportedException();

    public override bool Read()
    {
        var call = _reads++;

        driver.Read(call);

        return call < driver.Rows;
    }

    public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (!driver.AnswersAtOnce)
        {
            await Task.Yield();
        }

        cancellationToken.ThrowIfCancellationRequested();

        return Read();
    }

    public override bool NextResult() => false;

    public override bool IsDBNull(int ordinal) => throw new NotSupportedException();

    public override object GetValue(int ordinal) =>
        driver.Scalar ?? throw new NotSupportedException();

    public override string GetName(int ordinal) => throw new NotSupportedException();

    public override int GetOrdinal(string name) => throw new NotSupportedException();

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

    public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

    public override double GetDouble(int ordinal) => throw new NotSupportedException();

    public override float GetFloat(int ordinal) => throw new NotSupportedException();

    public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

    public override short GetInt16(int ordinal) => throw new NotSupportedException();

    public override int GetInt32(int ordinal) => throw new NotSupportedException();

    public override long GetInt64(int ordinal) => (long)GetValue(ordinal);

    public override string GetString(int ordinal) => throw new NotSupportedException();

    public override IEnumerator GetEnumerator() => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        if (!driver.AnswersAtOnce)
        {
            await Task.Yield();
        }

        await base.DisposeAsync();
    }

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                driver.Close();
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}
