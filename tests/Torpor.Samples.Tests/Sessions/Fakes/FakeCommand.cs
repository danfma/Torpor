using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A command that keeps its parameters, as bound by <see cref="FakeBinder"/>, and reports itself to
/// the <see cref="FakeDatabase"/> when enlisted, executed and disposed. The async methods are the
/// base ones, which run the sync ones unless the token is already cancelled.
/// </summary>
internal sealed class FakeCommand(FakeDatabase database) : DbCommand
{
    private readonly FakeParameters _parameters = new();

    private DbTransaction? _transaction;

    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection => _parameters;

    protected override DbTransaction? DbTransaction
    {
        get => _transaction;
        set
        {
            database.Enlist();
            FakeDatabase.ThrowIfCompleted(value);
            _transaction = value;
        }
    }

    public override void Cancel() { }

    public override int ExecuteNonQuery()
    {
        Record();
        database.CountWrite(CommandText, withReader: false);

        return database.NextAffectedRows();
    }

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() { }

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        try
        {
            if (disposing)
            {
                database.DisposeStatement();
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        Record();
        database.CountWrite(CommandText, withReader: true);

        return FakeDatabase.IsReturning(CommandText)
            ? database.ReturnedBy(database.NextAffectedRows())
            : database.NextResult();
    }

    private void Record() =>
        database.Execute(
            new ExecutedCommand(CommandText, [.. _parameters.Bound], DbTransaction is not null)
        );
}
